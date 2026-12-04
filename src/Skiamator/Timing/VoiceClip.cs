using System.Text;

namespace Skiamator.Timing;

/// <summary>One recorded narration line on the timeline.</summary>
/// <param name="File">WAV file.</param>
/// <param name="Start">Start in seconds from the beginning of the video.</param>
/// <param name="Seconds">Length of the recording.</param>
public sealed record VoiceClip(string File, double Start, double Seconds)
{
    /// <summary>Length of a PCM WAV file, read from its header.</summary>
    public static double WavSeconds(string path)
    {
        using var r = new BinaryReader(System.IO.File.OpenRead(path), Encoding.ASCII);
        if (r.BaseStream.Length < 12 || new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException($"{path} is not a WAV file.");
        r.BaseStream.Position = 12;
        int bytesPerSecond = 0;
        while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
        {
            var id = new string(r.ReadChars(4));
            long size = r.ReadUInt32();
            var next = r.BaseStream.Position + size + (size & 1);
            if (id == "fmt ") { r.BaseStream.Position += 8; bytesPerSecond = r.ReadInt32(); }
            else if (id == "data" && bytesPerSecond > 0)
                return Math.Min(size, r.BaseStream.Length - r.BaseStream.Position) / (double)bytesPerSecond;
            r.BaseStream.Position = next;
        }
        throw new InvalidDataException($"{path} has no audio data.");
    }
}
