using System.Collections.Concurrent;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Skiamator.Rendering;

public enum FontRole { Sans, Mono }

/// <summary>Typefaces by role and weight, loaded from the theme's font files.</summary>
public sealed class FontBook : IDisposable
{
    private readonly Dictionary<(FontRole, int), SKTypeface> _faces = new();
    private readonly SKTypeface _fallback;

    public FontBook(Theme theme)
    {
        foreach (var (roleName, spec) in theme.Fonts)
        {
            if (!Enum.TryParse<FontRole>(roleName, ignoreCase: true, out var role)) continue;
            foreach (var (weight, file) in spec.Files)
            {
                if (!File.Exists(file)) continue;
                var tf = SKTypeface.FromFile(file);
                if (tf != null) _faces[(role, weight)] = tf;
            }
        }
        _fallback = _faces.Values.FirstOrDefault()
            ?? SKFontManager.Default.MatchFamily("sans-serif")
            ?? SKTypeface.Default;
    }

    public SKTypeface Get(FontRole role, int weight)
    {
        if (_faces.TryGetValue((role, weight), out var exact)) return exact;
        var candidates = _faces.Where(kv => kv.Key.Item1 == role).ToList();
        if (candidates.Count == 0) candidates = _faces.Where(kv => kv.Key.Item1 == FontRole.Sans).ToList();
        if (candidates.Count == 0) return _fallback;
        return candidates.OrderBy(kv => Math.Abs(kv.Key.Item2 - weight)).First().Value;
    }

    public void Dispose()
    {
        foreach (var tf in _faces.Values) tf.Dispose();
    }
}

/// <summary>Shaped text: glyph ids with x positions, ready to draw or animate per character.</summary>
public sealed class ShapedText
{
    public required ushort[] Glyphs { get; init; }
    public required float[] X { get; init; }
    /// <summary>Index of the source character each glyph came from.</summary>
    public required int[] Clusters { get; init; }
    public required float Width { get; init; }
    public required string Text { get; init; }
}

/// <summary>
/// HarfBuzz shaping with a cache. Shaping gives proper kerning and ligatures; the cached result
/// is plain data, so it is safe to share across render threads.
/// </summary>
public static class TextShaper
{
    private static readonly ConcurrentDictionary<(string, SKTypeface, float), ShapedText> Cache = new();

    [ThreadStatic] private static Dictionary<SKTypeface, SKShaper>? _shapers;

    public static ShapedText Shape(string text, SKTypeface typeface, float size)
    {
        return Cache.GetOrAdd((text, typeface, size), key =>
        {
            _shapers ??= new Dictionary<SKTypeface, SKShaper>();
            if (!_shapers.TryGetValue(key.Item2, out var shaper))
            {
                shaper = new SKShaper(key.Item2);
                _shapers[key.Item2] = shaper;
            }
            using var font = new SKFont(key.Item2, key.Item3) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
            if (key.Item1.Length == 0)
                return new ShapedText { Glyphs = [], X = [], Clusters = [], Width = 0, Text = "" };

            var result = shaper.Shape(key.Item1, font);
            var n = result.Codepoints.Length;
            var glyphs = new ushort[n];
            var xs = new float[n];
            var clusters = new int[n];
            for (int i = 0; i < n; i++)
            {
                glyphs[i] = (ushort)result.Codepoints[i];
                xs[i] = result.Points[i].X;
                clusters[i] = (int)result.Clusters[i];
            }
            return new ShapedText { Glyphs = glyphs, X = xs, Clusters = clusters, Width = result.Width, Text = key.Item1 };
        });
    }
}
