using System.Diagnostics;
using System.Globalization;
using Skiamator.Timing;
using SkiaSharp;

namespace Skiamator.Rendering;

public sealed record ExportOptions
{
    public double Scale { get; init; } = 1;
    /// <summary>x264 constant rate factor: lower is better quality. 18 is visually lossless for motion graphics.</summary>
    public int Crf { get; init; } = 18;
    /// <summary>x264 preset. veryfast keeps renders quick; use slow for final delivery.</summary>
    public string Preset { get; init; } = "veryfast";
    public int? FromFrame { get; init; }
    public int? ToFrame { get; init; }
    public int Threads { get; init; } = Environment.ProcessorCount;
    public bool IncludeAudio { get; init; } = true;
    /// <summary>Renders every Nth frame at a lower frame rate. 2 takes about half the time.</summary>
    public int Step { get; init; } = 1;
}

public sealed record ExportProgress(int Done, int Total, double FramesPerSecond);

/// <summary>Renders frames in parallel and streams them, in order, into FFmpeg.</summary>
public static class VideoExporter
{
    public static async Task ExportAsync(Timeline tl, string outputPath, ExportOptions? options = null,
        IProgress<ExportProgress>? progress = null, CancellationToken ct = default)
    {
        options ??= new ExportOptions();
        var renderer = new FrameRenderer(tl, options.Scale);
        var from = Math.Clamp(options.FromFrame ?? 0, 0, tl.TotalFrames - 1);
        var to = Math.Clamp(options.ToFrame ?? tl.TotalFrames, from + 1, tl.TotalFrames);
        var step = Math.Max(1, options.Step);
        var total = (to - from + step - 1) / step;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);

        var args = BuildArgs(tl, renderer, outputPath, options, from / tl.Fps, (to - from) / tl.Fps);
        var psi = new ProcessStartInfo(tl.Source.Project.Ffmpeg)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var ffmpeg = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ffmpeg. Install it or set SKIAMATOR_FFMPEG.");
        var stderrTask = ffmpeg.StandardError.ReadToEndAsync(ct);
        var stdin = ffmpeg.StandardInput.BaseStream;

        var sw = Stopwatch.StartNew();
        var batch = Math.Max(2, options.Threads * 2);
        var writeTask = Task.CompletedTask;
        try
        {
            for (int start = 0; start < total; start += batch)
            {
                ct.ThrowIfCancellationRequested();
                var count = Math.Min(batch, total - start);
                var buffers = new byte[count][];
                var batchStart = start;
                Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = options.Threads, CancellationToken = ct },
                    i => buffers[i] = renderer.RenderToBgra(from + (batchStart + i) * step));
                // Encode the previous batch while the next one renders.
                await writeTask;
                var done = start + count;
                writeTask = Task.Run(async () =>
                {
                    foreach (var b in buffers) await stdin.WriteAsync(b, ct);
                    progress?.Report(new ExportProgress(done, total, done / Math.Max(0.001, sw.Elapsed.TotalSeconds)));
                }, ct);
            }
            await writeTask;
            await stdin.FlushAsync(ct);
        }
        catch (IOException) when (ffmpeg.HasExited)
        {
            // ffmpeg died; its stderr explains why.
        }
        finally
        {
            stdin.Close();
        }
        await ffmpeg.WaitForExitAsync(ct);
        var stderr = await stderrTask;
        if (ffmpeg.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg failed (exit {ffmpeg.ExitCode}):\n{string.Join('\n', stderr.Split('\n').TakeLast(15))}");
    }

    private static List<string> BuildArgs(Timeline tl, FrameRenderer r, string output, ExportOptions o, double startSeconds, double lengthSeconds)
    {
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{r.Width}x{r.Height}", "-r", F(tl.Fps / Math.Max(1, o.Step)), "-i", "-",
        };

        var mixed = o.IncludeAudio && AddAudio(tl, args, 1, startSeconds, lengthSeconds);
        args.AddRange(["-map", "0:v"]);
        args.AddRange(["-c:v", "libx264", "-preset", o.Preset, "-crf", o.Crf.ToString(CultureInfo.InvariantCulture),
            "-pix_fmt", "yuv420p", "-movflags", "+faststart", "-tune", "animation"]);
        if (mixed) args.AddRange(["-map", "[mix]", "-c:a", "aac", "-b:a", "192k"]);
        args.Add(output);
        return args;
    }

    /// <summary>Writes the mixed music and voice of the whole video to an audio file. Returns false when the video has no sound.</summary>
    public static async Task<bool> ExportAudioAsync(Timeline tl, string outputPath, CancellationToken ct = default)
    {
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error" };
        if (!AddAudio(tl, args, 0, 0, tl.DurationSeconds)) return false;
        args.AddRange(["-map", "[mix]", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", outputPath]);
        var psi = new ProcessStartInfo(tl.Source.Project.Ffmpeg) { RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var ffmpeg = Process.Start(psi) ?? throw new InvalidOperationException("Could not start ffmpeg. Install it or set SKIAMATOR_FFMPEG.");
        var stderr = await ffmpeg.StandardError.ReadToEndAsync(ct);
        await ffmpeg.WaitForExitAsync(ct);
        return ffmpeg.ExitCode == 0 ? true : throw new InvalidOperationException($"ffmpeg failed (exit {ffmpeg.ExitCode}):\n{stderr}");
    }

    /// <summary>
    /// Volume of the music over time, as an FFmpeg expression: down to duck × volume while a voice line plays,
    /// with a ramp before and after it. A plain number when nothing ducks.
    /// </summary>
    public static string MusicVolume(double volume, double duck, IEnumerable<(double Start, double End)> voice)
    {
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        const double ramp = 0.35;
        var lines = voice.ToList();
        if (lines.Count == 0 || Math.Abs(duck - 1) < 1e-6) return F(volume);
        var talking = string.Join('+', lines.Select(v => $"clip(min(t-({F(v.Start - ramp)}),{F(v.End + ramp)}-t)/{F(ramp)},0,1)"));
        return $"'{F(volume)}*(1-{F(1 - Math.Max(0, duck))}*min(1,{talking}))':eval=frame";
    }

    /// <summary>Adds the sound inputs and a filter graph that ends in [mix]. Returns false when there is no sound.</summary>
    private static bool AddAudio(Timeline tl, List<string> args, int firstInput, double startSeconds, double lengthSeconds)
    {
        string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        // Music and voice lines become inputs, then one filter graph places and mixes them.
        var audio = tl.Source.Doc.Audio;
        if (audio == null) return false;
        var graph = new List<string>();
        var labels = new List<string>();
        void AddTrack(string file, double seek, string filters, string first = "")
        {
            if (seek > 0) args.AddRange(["-ss", F(seek)]);
            args.AddRange(["-i", file]);
            graph.Add($"[{labels.Count + firstInput}:a]{first}aformat=sample_rates=48000:channel_layouts=stereo,{filters}[a{labels.Count + 1}]");
            labels.Add($"[a{labels.Count + 1}]");
        }
        var voice = tl.Entries.Select(e => e.Voice).OfType<VoiceClip>()
            .Where(v => v.Start + v.Seconds > startSeconds && v.Start < startSeconds + lengthSeconds).ToList();
        if (audio.Music != null && tl.Source.Project.Resolve(audio.Music) is var music && File.Exists(music))
        {
            var volume = MusicVolume(audio.Volume, audio.Duck, voice.Select(v => (v.Start - startSeconds, v.Start + v.Seconds - startSeconds)));
            var filters = new List<string> { $"volume={volume}" };
            if (audio.FadeIn is { } fi && startSeconds < 0.01) filters.Add($"afade=t=in:st=0:d={F(fi.Seconds)}");
            if (audio.FadeOut is { } fo) filters.Add($"afade=t=out:st={F(Math.Max(0, lengthSeconds - fo.Seconds))}:d={F(fo.Seconds)}");
            AddTrack(music, (audio.Offset?.Seconds ?? 0) + startSeconds, string.Join(',', filters));
        }
        foreach (var v in voice)
        {
            var delay = (int)Math.Round(Math.Max(0, v.Start - startSeconds) * 1000);
            AddTrack(v.File, Math.Max(0, startSeconds - v.Start), $"volume={F(audio.VoiceVolume)},adelay={delay}:all=1",
                "pan=stereo|c0=c0|c1=c0,"); // the default mono to stereo mix is 3 dB quieter
        }
        if (labels.Count == 0) return false;
        graph.Add($"{string.Concat(labels)}amix=inputs={labels.Count}:duration=longest:normalize=0,alimiter=limit=0.95:level=0,apad,atrim=0:{F(lengthSeconds)}[mix]");
        args.AddRange(["-filter_complex", string.Join(';', graph)]);
        return true;
    }

    /// <summary>Renders one frame to a PNG or JPEG file.</summary>
    public static void Still(Timeline tl, int frame, string path, double scale = 1)
    {
        var r = new FrameRenderer(tl, scale);
        var fmt = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png;
        using var data = r.Encode(frame, fmt, 92);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }

    /// <summary>
    /// A grid of evenly spaced frames labelled with time and scene id. Handy for reviewing a whole
    /// video at a glance, by people and by coding agents.
    /// </summary>
    public static void ContactSheet(Timeline tl, string path, int columns = 4, int rows = 4, int thumbWidth = 480, IReadOnlyList<int>? frames = null)
    {
        var count = frames?.Count ?? columns * rows;
        rows = (int)Math.Ceiling(count / (double)columns);
        var scale = thumbWidth / (double)tl.Width;
        var r = new FrameRenderer(tl, scale);
        const int label = 30, pad = 12;
        var sheetW = columns * (r.Width + pad) + pad;
        var sheetH = rows * (r.Height + label + pad) + pad;
        using var surface = SKSurface.Create(new SKImageInfo(sheetW, sheetH));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(20, 24, 33));
        var list = frames ?? Enumerable.Range(0, count).Select(i => (int)Math.Round(i * (tl.TotalFrames - 1) / (double)Math.Max(1, count - 1))).ToList();
        var images = new SKImage[list.Count];
        Parallel.For(0, list.Count, i =>
        {
            using var s = SKSurface.Create(r.Info);
            r.RenderFrame(list[i], s.Canvas);
            images[i] = s.Snapshot();
        });
        using var font = new SKFont(tl.Fonts.Get(FontRole.Mono, 500), 15);
        using var paint = new SKPaint { Color = new SKColor(200, 210, 230), IsAntialias = true };
        for (int i = 0; i < list.Count; i++)
        {
            int cx = i % columns, cy = i / columns;
            float x = pad + cx * (r.Width + pad), y = pad + cy * (r.Height + label + pad);
            canvas.DrawImage(images[i], x, y);
            var (a, _, _) = tl.At(list[i]);
            var text = $"{list[i] / tl.Fps:0.00}s  f{list[i]}  {a?.Id}";
            canvas.DrawText(text, x + 2, y + r.Height + 21, font, paint);
            images[i].Dispose();
        }
        using var img = surface.Snapshot();
        using var data = img.Encode(path.EndsWith(".jpg") ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 90);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }
}
