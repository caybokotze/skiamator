using System.Text.RegularExpressions;
using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// A brand logo loaded from a single-path SVG, split into the mark (first contour) and letters
/// (remaining contours grouped by horizontal position, so counters and i-dots stay with their letter).
/// This lets the logo animate letter by letter.
/// </summary>
public sealed class LogoArt
{
    public SKPath Mark { get; }
    public IReadOnlyList<SKPath> Letters { get; }
    public SKPath Full { get; }
    public SKRect Bounds { get; }
    public SKRect MarkBounds { get; }

    private LogoArt(SKPath mark, List<SKPath> letters)
    {
        Mark = mark;
        Letters = letters;
        Full = new SKPath { FillType = SKPathFillType.EvenOdd };
        Full.AddPath(mark);
        foreach (var l in letters) Full.AddPath(l);
        Bounds = Full.Bounds;
        MarkBounds = mark.Bounds;
        _ = Mark.Bounds; foreach (var l in letters) _ = l.Bounds; // pre-compute cached bounds before threads share the paths
    }

    private static readonly Dictionary<string, LogoArt> Loaded = new();

    public static LogoArt? Load(string svgPath)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue(svgPath, out var cached)) return cached;
            if (!File.Exists(svgPath)) return null;
            var svg = File.ReadAllText(svgPath);
            var ds = Regex.Matches(svg, "\\sd=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            if (ds.Count == 0) return null;

            var contours = new List<SKPath>();
            foreach (var d in ds)
            {
                foreach (var piece in Regex.Split(d.Trim(), "(?<=[Zz])\\s*(?=[Mm])"))
                {
                    if (string.IsNullOrWhiteSpace(piece)) continue;
                    var p = SKPath.ParseSvgPathData(piece);
                    if (p != null && !p.IsEmpty) contours.Add(p);
                }
            }
            if (contours.Count == 0) return null;

            var mark = contours[0];
            mark.FillType = SKPathFillType.EvenOdd;
            var rest = contours.Skip(1).OrderByDescending(c => c.Bounds.Width * c.Bounds.Height).ToList();
            var groups = new List<(SKRect Box, SKPath Path)>();
            foreach (var c in rest)
            {
                var cx = c.Bounds.MidX;
                var idx = groups.FindIndex(g => cx >= g.Box.Left - 3 && cx <= g.Box.Right + 3);
                if (idx >= 0)
                {
                    var g = groups[idx];
                    g.Path.AddPath(c);
                    groups[idx] = (SKRect.Union(g.Box, c.Bounds), g.Path);
                }
                else
                {
                    var np = new SKPath { FillType = SKPathFillType.EvenOdd };
                    np.AddPath(c);
                    groups.Add((c.Bounds, np));
                }
            }
            var letters = groups.OrderBy(g => g.Box.Left).Select(g => g.Path).ToList();
            var art = new LogoArt(mark, letters);
            Loaded[svgPath] = art;
            return art;
        }
    }
}
