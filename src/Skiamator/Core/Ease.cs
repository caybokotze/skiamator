namespace Skiamator;

public delegate float EaseFn(float t);

/// <summary>Easing curves. All take and return values in [0, 1] (Back/Elastic may overshoot).</summary>
public static class Ease
{
    public static readonly EaseFn Linear = t => t;
    public static readonly EaseFn InQuad = t => t * t;
    public static readonly EaseFn OutQuad = t => 1 - (1 - t) * (1 - t);
    public static readonly EaseFn InOutQuad = t => t < 0.5f ? 2 * t * t : 1 - MathF.Pow(-2 * t + 2, 2) / 2;
    public static readonly EaseFn InCubic = t => t * t * t;
    public static readonly EaseFn OutCubic = t => 1 - MathF.Pow(1 - t, 3);
    public static readonly EaseFn InOutCubic = t => t < 0.5f ? 4 * t * t * t : 1 - MathF.Pow(-2 * t + 2, 3) / 2;
    public static readonly EaseFn OutQuart = t => 1 - MathF.Pow(1 - t, 4);
    public static readonly EaseFn InOutQuart = t => t < 0.5f ? 8 * t * t * t * t : 1 - MathF.Pow(-2 * t + 2, 4) / 2;
    public static readonly EaseFn OutQuint = t => 1 - MathF.Pow(1 - t, 5);
    public static readonly EaseFn OutExpo = t => t >= 1 ? 1 : 1 - MathF.Pow(2, -10 * t);
    public static readonly EaseFn InExpo = t => t <= 0 ? 0 : MathF.Pow(2, 10 * t - 10);
    public static readonly EaseFn InOutExpo = t => t <= 0 ? 0 : t >= 1 ? 1 : t < 0.5f ? MathF.Pow(2, 20 * t - 10) / 2 : (2 - MathF.Pow(2, -20 * t + 10)) / 2;
    public static readonly EaseFn InOutSine = t => -(MathF.Cos(MathF.PI * t) - 1) / 2;
    public static readonly EaseFn OutSine = t => MathF.Sin(t * MathF.PI / 2);

    public static readonly EaseFn OutBack = t =>
    {
        const float c1 = 1.70158f, c3 = c1 + 1;
        return 1 + c3 * MathF.Pow(t - 1, 3) + c1 * MathF.Pow(t - 1, 2);
    };

    public static readonly EaseFn OutBackSoft = t =>
    {
        const float c1 = 0.9f, c3 = c1 + 1;
        return 1 + c3 * MathF.Pow(t - 1, 3) + c1 * MathF.Pow(t - 1, 2);
    };

    public static readonly EaseFn OutElastic = t =>
    {
        const float c4 = 2 * MathF.PI / 3;
        return t <= 0 ? 0 : t >= 1 ? 1 : MathF.Pow(2, -10 * t) * MathF.Sin((t * 10 - 0.75f) * c4) + 1;
    };

    /// <summary>Critically damped spring feel: fast start, gentle settle.</summary>
    public static readonly EaseFn Spring = t => t >= 1 ? 1 : 1 - MathF.Exp(-6.5f * t) * MathF.Cos(t * 5.2f);

    private static readonly Dictionary<string, EaseFn> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["linear"] = Linear, ["inQuad"] = InQuad, ["outQuad"] = OutQuad, ["inOutQuad"] = InOutQuad,
        ["inCubic"] = InCubic, ["outCubic"] = OutCubic, ["inOutCubic"] = InOutCubic,
        ["outQuart"] = OutQuart, ["inOutQuart"] = InOutQuart, ["outQuint"] = OutQuint,
        ["outExpo"] = OutExpo, ["inExpo"] = InExpo, ["inOutExpo"] = InOutExpo,
        ["inOutSine"] = InOutSine, ["outSine"] = OutSine,
        ["outBack"] = OutBack, ["outBackSoft"] = OutBackSoft, ["outElastic"] = OutElastic, ["spring"] = Spring,
    };

    public static IEnumerable<string> Names => ByName.Keys;

    public static EaseFn Parse(string? name, EaseFn? fallback = null)
        => name != null && ByName.TryGetValue(name, out var fn) ? fn : fallback ?? OutCubic;
}

/// <summary>Small math helpers used everywhere in animation code.</summary>
public static class M
{
    public static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
    public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>Progress of <paramref name="t"/> through [start, start + duration], clamped and eased.</summary>
    public static float Progress(double t, double start, double duration, EaseFn? ease = null)
    {
        var p = duration <= 0 ? (t >= start ? 1f : 0f) : Clamp01((float)((t - start) / duration));
        return (ease ?? Ease.OutCubic)(p);
    }

    public static float Remap(float v, float inMin, float inMax, float outMin, float outMax)
        => outMin + (outMax - outMin) * Clamp01((v - inMin) / (inMax - inMin));

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3 - 2 * t);
    }

    /// <summary>0 → 1 → 0 bump centred in [start, start + duration].</summary>
    public static float Pulse(double t, double start, double duration)
    {
        var p = Clamp01((float)((t - start) / duration));
        return MathF.Sin(p * MathF.PI);
    }

    public static float Fract(float v) => v - MathF.Floor(v);
}
