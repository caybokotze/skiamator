using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Skiamator;

public enum TimeUnit { Seconds, Frames, Auto }

/// <summary>
/// A duration or offset as written in a scene document: "3s", "450ms", "90f", 2.5 (seconds) or "auto".
/// Frames are kept as frames until the frame rate is known, so "90f" stays exact.
/// </summary>
[JsonConverter(typeof(TimeJsonConverter))]
public readonly record struct Time(double Value, TimeUnit Unit = TimeUnit.Seconds)
{
    public static readonly Time Zero = new(0);
    public static readonly Time Auto = new(0, TimeUnit.Auto);

    public bool IsAuto => Unit == TimeUnit.Auto;

    public static Time FromSeconds(double seconds) => new(seconds);
    public static Time FromFrames(int frames) => new(frames, TimeUnit.Frames);

    public double ToSeconds(double fps) => Unit switch
    {
        TimeUnit.Frames => Value / fps,
        TimeUnit.Auto => 0,
        _ => Value,
    };

    public int ToFrames(double fps) => Unit switch
    {
        TimeUnit.Frames => (int)Math.Round(Value),
        TimeUnit.Auto => 0,
        _ => (int)Math.Round(Value * fps),
    };

    /// <summary>Seconds, assuming 30 fps for frame-based values. Use inside components where fps rarely matters.</summary>
    public double Seconds => ToSeconds(30);

    public static Time Parse(string text)
    {
        if (TryParse(text, out var t)) return t;
        throw new FormatException($"'{text}' is not a valid time. Use forms like 3s, 450ms, 90f, 1.5 or auto.");
    }

    public static bool TryParse(string? text, out Time time)
    {
        time = Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().ToLowerInvariant();
        if (s == "auto") { time = Auto; return true; }

        double scale = 1;
        var unit = TimeUnit.Seconds;
        if (s.EndsWith("ms")) { scale = 0.001; s = s[..^2]; }
        else if (s.EndsWith("s")) { s = s[..^1]; }
        else if (s.EndsWith("f")) { unit = TimeUnit.Frames; s = s[..^1]; }
        else if (s.EndsWith("m") && double.TryParse(s[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes))
        { time = new Time(minutes * 60); return true; }

        if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return false;
        if (v < 0 || double.IsNaN(v) || double.IsInfinity(v)) return false;
        time = new Time(v * scale, unit);
        return true;
    }

    public Time Scale(double factor) => Unit == TimeUnit.Auto ? this : new Time(Unit == TimeUnit.Frames ? Math.Round(Value * factor) : Math.Round(Value * factor, 3), Unit);

    public override string ToString() => Unit switch
    {
        TimeUnit.Auto => "auto",
        TimeUnit.Frames => $"{Value.ToString("0", CultureInfo.InvariantCulture)}f",
        _ => Value >= 1 || Value == 0
            ? $"{Value.ToString("0.###", CultureInfo.InvariantCulture)}s"
            : $"{(Value * 1000).ToString("0.#", CultureInfo.InvariantCulture)}ms",
    };

    public static implicit operator Time(double seconds) => new(seconds);
}

public static class TimeExtensions
{
    public static Time Seconds(this double v) => Time.FromSeconds(v);
    public static Time Seconds(this int v) => Time.FromSeconds(v);
    public static Time Frames(this int v) => Time.FromFrames(v);
}

public sealed class TimeJsonConverter : JsonConverter<Time>
{
    public override Time Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => Time.FromSeconds(reader.GetDouble()),
            JsonTokenType.String => Time.Parse(reader.GetString()!),
            _ => throw new JsonException("Expected a time such as 3s, 450ms, 90f or auto."),
        };
    }

    public override void Write(Utf8JsonWriter writer, Time value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString());
}
