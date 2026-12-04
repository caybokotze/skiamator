using Skiamator.Document;
using Skiamator.Rendering;
using SkiaSharp;

namespace Skiamator.Components;

/// <summary>
/// Base class for everything that can appear in a scene document: scenes, backgrounds and overlays.
///
/// Rules for component authors:
///  * Public properties marked [Prop] are the component's editable surface. They are filled from the
///    document's props and described to the LLM and Jev, so give them clear descriptions.
///  * Render must be a pure function of (props, ctx.T). Frames render in parallel and out of order.
///  * Use ctx.Random(...) and ctx.Noise for anything random. Never System.Random or DateTime.
///  * Work in the virtual canvas (ctx.W × ctx.H, the short side is 1080) and let the renderer scale.
/// </summary>
public abstract class Component
{
    /// <summary>Length used when the document gives no duration.</summary>
    public virtual double DefaultDuration => 5;

    /// <summary>Shortest length that still reads well.</summary>
    public virtual double MinDuration => 1.5;

    /// <summary>Called once after props are bound, before any frame renders. Precompute layouts here.</summary>
    public virtual void Prepare(PrepareContext ctx) { }

    public abstract void Render(SceneContext ctx);
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SceneComponentAttribute(string name, string description) : Attribute
{
    public string Name { get; } = name;
    public string Description { get; } = description;
    /// <summary>scene, background or overlay.</summary>
    public string Kind { get; init; } = "scene";
    /// <summary>Grouping for docs and pickers, e.g. "brand", "text", "background".</summary>
    public string Category { get; init; } = "general";
    /// <summary>Extra words that help routing (heuristic fallback when Jev is not configured).</summary>
    public string Keywords { get; init; } = "";
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class PropAttribute(string description) : Attribute
{
    public string Description { get; } = description;
    /// <summary>Optional example value shown to the LLM.</summary>
    public string? Example { get; init; }
}

public sealed class PrepareContext
{
    public required string Id { get; init; }
    public required ulong Seed { get; init; }
    public required double Duration { get; init; }
    public required float W { get; init; }
    public required float H { get; init; }
    public required Theme Theme { get; init; }
    public required FontBook Fonts { get; init; }
    public required Project Project { get; init; }
    public Rng Random(string salt = "") => new(Seeds.Mix(Seed, salt));
}

/// <summary>Everything a component needs to draw one frame.</summary>
public sealed class SceneContext
{
    public required SKCanvas Canvas { get; init; }
    public required Gfx G { get; init; }
    /// <summary>Virtual canvas width (the short side of the frame is always 1080 units).</summary>
    public required float W { get; init; }
    public required float H { get; init; }
    /// <summary>Local time in seconds since the scene started.</summary>
    public required double T { get; init; }
    /// <summary>Scene length in seconds (excluding the overlap of the outgoing transition).</summary>
    public required double Duration { get; init; }
    public required int Frame { get; init; }
    public required double Fps { get; init; }
    public required ulong Seed { get; init; }
    public required string Id { get; init; }
    public required Theme Theme { get; init; }
    public required Project Project { get; init; }

    public bool Portrait => H > W;
    public float Progress => (float)M.Clamp01(T / Math.Max(0.0001, Duration));

    public Rng Random(string salt = "") => new(Seeds.Mix(Seed, salt));

    /// <summary>The same frame with a different local time, for scenes that run a part of themselves on its own clock.</summary>
    public SceneContext WithTime(double t) => new()
    {
        Canvas = Canvas, G = G, W = W, H = H, T = t, Duration = Duration, Frame = Frame, Fps = Fps,
        Seed = Seed, Id = Id, Theme = Theme, Project = Project,
    };

    private Noise? _noise;
    /// <summary>Seeded simplex noise for this node.</summary>
    public Noise Noise => _noise ??= NoiseCache.Get(Seed);

    public SKColor C(string token, float alpha = 1) => G.C(token, alpha);

    /// <summary>Eased progress of an animation that starts at <paramref name="start"/> and lasts <paramref name="duration"/> seconds.</summary>
    public float In(double start, double duration = 0.6, EaseFn? ease = null) => M.Progress(T, start, duration, ease ?? Ease.OutCubic);

    /// <summary>Eased progress (0 → 1) of an exit animation that ends <paramref name="endPad"/> seconds before the scene ends.</summary>
    public float Exit(double duration = 0.5, EaseFn? ease = null, double endPad = 0)
        => M.Progress(T, Duration - endPad - duration, duration, ease ?? Ease.InCubic);

    /// <summary>Progress of item <paramref name="index"/> in a staggered sequence.</summary>
    public float Stagger(int index, double start, double step, double duration = 0.5, EaseFn? ease = null)
        => In(start + index * step, duration, ease);

    /// <summary>Animates a number from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public double Count(double from, double to, double start, double duration = 1, EaseFn? ease = null)
        => M.Lerp(from, to, In(start, duration, ease ?? Ease.OutCubic));
}

internal static class NoiseCache
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, Noise> Cache = new();
    public static Noise Get(ulong seed) => Cache.GetOrAdd(seed, s => new Noise(s));
}
