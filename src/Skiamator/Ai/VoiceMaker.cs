using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skiamator.Document;
using Skiamator.Timing;

namespace Skiamator.Ai;

/// <summary>A finished voice line and its pauses (start and end in seconds), which help to time an animation to a phrase.</summary>
public sealed record VoiceTake(string SceneId, string File, double Seconds, IReadOnlyList<(double From, double To)> Pauses);

/// <summary>
/// Records the narration of a document with ElevenLabs: one WAV per scene in the folder from audio.voice.
/// A new request gives a different take, so a recording that exists is replaced only when its scene is named.
/// </summary>
public sealed class VoiceMaker(LoadedDocument doc)
{
    private readonly AudioSpec _audio = doc.Doc.Audio is { Voice.Length: > 0 } a ? a
        : throw new InvalidOperationException("The document has no audio.voice folder. Add audio: { voice: voice/NAME }.");

    public string Folder => doc.Project.Resolve(_audio.Voice!);

    public List<SceneSpec> Missing() => [.. Spoken().Where(s => !File.Exists(Wav(s.Id)))];

    public List<SceneSpec> Spoken() => [.. doc.Doc.Scenes.Where(s => !string.IsNullOrWhiteSpace(s.Narration))];

    private string Wav(string id) => Path.Combine(Folder, id + ".wav");

    public async Task<VoiceTake> MakeAsync(SceneSpec scene, CancellationToken ct = default)
    {
        var key = Environment.GetEnvironmentVariable("ELEVENLABS_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Set ELEVENLABS_API_KEY to record the voiceover.");
        var profileFile = doc.Project.Resolve(_audio.VoiceProfile);
        if (!File.Exists(profileFile)) throw new FileNotFoundException($"Voice settings not found: {profileFile}");
        var profile = JsonNode.Parse(await File.ReadAllTextAsync(profileFile, ct))!;

        // The lines before and after make the joins between clips sound natural.
        var spoken = Spoken();
        var i = spoken.FindIndex(s => s.Id == scene.Id);
        var body = new JsonObject
        {
            ["text"] = scene.Narration,
            ["model_id"] = (string?)profile["model_id"],
            ["voice_settings"] = profile["voice_settings"]?.DeepClone(),
        };
        if (i > 0) body["previous_text"] = spoken[i - 1].Narration;
        if (i + 1 < spoken.Count) body["next_text"] = spoken[i + 1].Narration;

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://api.elevenlabs.io/v1/text-to-speech/{(string?)profile["voice_id"]}?output_format={(string?)profile["output_format"] ?? "mp3_44100_128"}")
        { Content = JsonContent.Create(body) };
        request.Headers.Add("xi-api-key", key.Trim());
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"ElevenLabs returned {(int)response.StatusCode} for '{scene.Id}': {await response.Content.ReadAsStringAsync(ct)}");

        var raw = Path.Combine(Folder, "raw", scene.Id + ".mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(raw)!);
        await File.WriteAllBytesAsync(raw, await response.Content.ReadAsByteArrayAsync(ct), ct);
        var wav = Wav(scene.Id);
        await Ffmpeg(["-y", "-loglevel", "error", "-i", raw, "-af", (string?)profile["ffmpeg_filter"] ?? "anull", "-ar", "44100", "-c:a", "pcm_s16le", wav], ct);
        var take = await Inspect(scene.Id, ct);
        if (CutAt(take.Seconds, take.Pauses) is not { } end) return take;
        var cut = wav + ".cut.wav";
        await Ffmpeg(["-y", "-loglevel", "error", "-i", wav, "-t", end.ToString("0.###", CultureInfo.InvariantCulture), "-c:a", "pcm_s16le", cut], ct);
        File.Move(cut, wav, true);
        return await Inspect(scene.Id, ct);
    }

    /// <summary>
    /// The model sometimes starts the next word after the end of a line, which sounds like a short blip.
    /// Gives the second at which to cut the recording when a very short sound follows a long last pause, or null.
    /// </summary>
    public static double? CutAt(double seconds, IReadOnlyList<(double From, double To)> pauses) =>
        pauses.Count > 0 && pauses[^1] is var (from, to) && to - from >= 0.3 && seconds - to is > 0.005 and < 0.25 ? from + 0.1 : null;

    /// <summary>Length and pauses of an existing recording.</summary>
    public async Task<VoiceTake> Inspect(string sceneId, CancellationToken ct = default)
    {
        var wav = Wav(sceneId);
        var log = await Ffmpeg(["-hide_banner", "-i", wav, "-af", "silencedetect=noise=-40dB:d=0.12", "-f", "null", "-"], ct);
        double N(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
        var pauses = Regex.Matches(log, @"silence_start: ([\d.]+)[\s\S]*?silence_end: ([\d.]+)").Select(m => (N(m.Groups[1]), N(m.Groups[2]))).ToList();
        return new VoiceTake(sceneId, wav, VoiceClip.WavSeconds(wav), pauses);
    }

    private async Task<string> Ffmpeg(string[] args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(doc.Project.Ffmpeg) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ffmpeg.");
        var log = await p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return p.ExitCode == 0 ? log : throw new InvalidOperationException($"ffmpeg failed: {log}");
    }
}
