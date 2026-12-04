using SkiaSharp;

namespace Skiamator.Rendering;

public enum TextAlign { Left, Center, Right }

/// <summary>Where the y coordinate sits: Top = cap height top, Middle = centre of cap height, Baseline.</summary>
public enum TextAnchor { Top, Middle, Baseline }

public enum RevealUnit { Words, Chars, Lines }

public sealed record TextStyle
{
    public FontRole Role { get; init; } = FontRole.Sans;
    public int Weight { get; init; } = 400;
    public float Size { get; init; } = 24;
    public string Color { get; init; } = "$ink";
    public TextAlign Align { get; init; } = TextAlign.Left;
    public TextAnchor Anchor { get; init; } = TextAnchor.Top;
    /// <summary>Letter spacing in em.</summary>
    public float Tracking { get; init; }
    public float LineHeight { get; init; } = 1.2f;
    /// <summary>Wrap width in pixels; 0 means a single line.</summary>
    public float MaxWidth { get; init; }
    public bool Upper { get; init; }

    public static TextStyle Sans(float size, int weight = 400, string color = "$ink") => new() { Size = size, Weight = weight, Color = color };
    public static TextStyle Mono(float size, int weight = 500, string color = "$muted") => new() { Role = FontRole.Mono, Size = size, Weight = weight, Color = color };
}

/// <summary>Restores the canvas when disposed.</summary>
public readonly struct CanvasScope(SKCanvas canvas, int count) : IDisposable
{
    public void Dispose() => canvas.RestoreToCount(count);
}

/// <summary>
/// Drawing helpers shared by all components: brand-aware text, cards, pills, icons, checks, logo and cursor.
/// One instance per scene render; it is not thread-safe and does not need to be.
/// </summary>
public sealed class Gfx(SKCanvas canvas, Theme theme, FontBook fonts, LogoArt? logo, BrandLogos? brands = null)
{
    public SKCanvas Canvas { get; } = canvas;
    public Theme Theme { get; } = theme;
    public FontBook Fonts { get; } = fonts;
    public LogoArt? Logo { get; } = logo;

    // ------------------------------------------------------------------ colour & state

    public SKColor C(string token, float alpha = 1)
    {
        var c = Theme.Color(token);
        return alpha >= 1 ? c : c.WithAlpha((byte)Math.Round(c.Alpha * M.Clamp01(alpha)));
    }

    public static SKColor Mix(SKColor a, SKColor b, float t)
    {
        t = M.Clamp01(t);
        return new SKColor(
            (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t),
            (byte)(a.Blue + (b.Blue - a.Blue) * t), (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));
    }

    public CanvasScope Save() => new(Canvas, Canvas.Save());

    /// <summary>Group opacity. Cheap no-op when alpha is 1.</summary>
    public CanvasScope Layer(float alpha, SKRect? bounds = null)
    {
        if (alpha >= 0.999f) return new(Canvas, Canvas.Save());
        using var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * M.Clamp01(alpha))) };
        var count = bounds is { } b ? Canvas.SaveLayer(b, p) : Canvas.SaveLayer(p);
        return new(Canvas, count);
    }

    public CanvasScope Transform(float tx, float ty, float scale = 1, float rotateDeg = 0, float pivotX = 0, float pivotY = 0)
    {
        var count = Canvas.Save();
        Canvas.Translate(tx, ty);
        if (scale != 1 || rotateDeg != 0)
        {
            Canvas.Translate(pivotX, pivotY);
            if (rotateDeg != 0) Canvas.RotateDegrees(rotateDeg);
            if (scale != 1) Canvas.Scale(scale);
            Canvas.Translate(-pivotX, -pivotY);
        }
        return new(Canvas, count);
    }

    // ------------------------------------------------------------------ text

    private SKFont MakeFont(SKTypeface tf, float size) => new(tf, size)
    {
        Subpixel = true,
        Edging = SKFontEdging.Antialias,
        Hinting = SKFontHinting.None,
        LinearMetrics = true,
    };

    public float Measure(string text, TextStyle s)
    {
        if (s.Upper) text = text.ToUpperInvariant();
        var tf = Fonts.Get(s.Role, s.Weight);
        var shaped = TextShaper.Shape(text, tf, s.Size);
        return shaped.Width + s.Tracking * s.Size * Math.Max(0, shaped.Glyphs.Length - 1);
    }

    public float CapHeight(TextStyle s)
    {
        using var font = MakeFont(Fonts.Get(s.Role, s.Weight), s.Size);
        var cap = font.Metrics.CapHeight;
        return cap > 0 ? cap : s.Size * 0.7f;
    }

    public List<string> Wrap(string text, TextStyle s, float maxWidth)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var line = "";
            foreach (var w in words)
            {
                var candidate = line.Length == 0 ? w : line + " " + w;
                if (line.Length > 0 && Measure(candidate, s) > maxWidth)
                {
                    lines.Add(line);
                    line = w;
                }
                else line = candidate;
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>Wraps into the same number of lines as <see cref="Wrap"/>, but with even line lengths, so no word is left alone on the last line.</summary>
    public List<string> WrapBalanced(string text, TextStyle s, float maxWidth)
    {
        var best = Wrap(text, s, maxWidth);
        if (best.Count < 2) return best;
        float lo = maxWidth * 0.4f, hi = maxWidth;
        for (int i = 0; i < 8; i++)
        {
            var mid = (lo + hi) / 2;
            var lines = Wrap(text, s, mid);
            if (lines.Count <= best.Count && lines.All(l => Measure(l, s) <= maxWidth)) { best = lines; hi = mid; }
            else lo = mid;
        }
        return best;
    }

    /// <summary>Draws text and returns its bounds. Wraps when the style has a MaxWidth.</summary>
    public SKRect Text(string text, float x, float y, TextStyle s, float alpha = 1)
    {
        if (s.MaxWidth > 0)
        {
            var lines = Wrap(s.Upper ? text.ToUpperInvariant() : text, s, s.MaxWidth);
            return Lines(lines, x, y, s with { MaxWidth = 0 }, alpha);
        }
        return DrawLine(text, x, y, s, alpha, null);
    }

    public SKRect Lines(IReadOnlyList<string> lines, float x, float y, TextStyle s, float alpha = 1)
    {
        var bounds = SKRect.Empty;
        for (int i = 0; i < lines.Count; i++)
        {
            var r = DrawLine(lines[i], x, y + i * s.Size * s.LineHeight, s, alpha, null);
            bounds = i == 0 ? r : SKRect.Union(bounds, r);
        }
        return bounds;
    }

    private (ShapedText Shaped, SKFont Font, float Left, float Baseline, float Tracking, float Width, float Cap) Prepare(string text, float x, float y, TextStyle s)
    {
        if (s.Upper) text = text.ToUpperInvariant();
        var tf = Fonts.Get(s.Role, s.Weight);
        var shaped = TextShaper.Shape(text, tf, s.Size);
        var tracking = s.Tracking * s.Size;
        var width = shaped.Width + tracking * Math.Max(0, shaped.Glyphs.Length - 1);
        var font = MakeFont(tf, s.Size);
        var cap = font.Metrics.CapHeight > 0 ? font.Metrics.CapHeight : s.Size * 0.7f;
        var left = s.Align switch { TextAlign.Center => x - width / 2, TextAlign.Right => x - width, _ => x };
        var baseline = s.Anchor switch { TextAnchor.Top => y + cap, TextAnchor.Middle => y + cap / 2, _ => y };
        return (shaped, font, left, baseline, tracking, width, cap);
    }

    private SKRect DrawLine(string text, float x, float y, TextStyle s, float alpha, SKColor? color)
    {
        var (shaped, font, left, baseline, tracking, width, cap) = Prepare(text, x, y, s);
        using (font)
        {
            if (shaped.Glyphs.Length > 0 && alpha > 0.002f)
            {
                using var paint = new SKPaint { IsAntialias = true, Color = color ?? C(s.Color, alpha) };
                if (color != null) paint.Color = color.Value.WithAlpha((byte)(color.Value.Alpha * M.Clamp01(alpha)));
                DrawGlyphRange(shaped, 0, shaped.Glyphs.Length, font, left, baseline, tracking, paint);
            }
            return new SKRect(left, baseline - cap, left + width, baseline + font.Metrics.Descent);
        }
    }

    private void DrawGlyphRange(ShapedText shaped, int from, int to, SKFont font, float left, float baseline, float tracking, SKPaint paint)
    {
        int count = to - from;
        if (count <= 0) return;
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(font, count);
        var glyphs = run.Glyphs;
        var positions = run.Positions;
        for (int k = 0; k < count; k++)
        {
            int i = from + k;
            glyphs[k] = shaped.Glyphs[i];
            positions[k] = new SKPoint(shaped.X[i] + tracking * i, 0);
        }
        using var blob = builder.Build();
        if (blob != null) Canvas.DrawText(blob, left, baseline, paint);
    }

    /// <summary>
    /// Animated text: words (or characters) rise and fade in one after another.
    /// <paramref name="highlight"/> lists unit indexes drawn in <paramref name="highlightColor"/>.
    /// </summary>
    public SKRect Reveal(string text, float x, float y, TextStyle s, double t, double start,
        double stagger = 0.06, double unitDuration = 0.55, RevealUnit unit = RevealUnit.Words,
        float rise = 0.35f, float alpha = 1, Func<int, bool>? highlight = null, string highlightColor = "$primary", EaseFn? ease = null)
    {
        ease ??= Ease.OutCubic;
        if (s.MaxWidth > 0)
        {
            var lines = Wrap(s.Upper ? text.ToUpperInvariant() : text, s, s.MaxWidth);
            var bounds = SKRect.Empty;
            int offset = 0;
            for (int li = 0; li < lines.Count; li++)
            {
                int capturedOffset = offset;
                var r = RevealLine(lines[li], x, y + li * s.Size * s.LineHeight, s with { MaxWidth = 0 }, t,
                    start + (unit == RevealUnit.Lines ? li * stagger : 0), stagger, unitDuration, unit, rise, alpha,
                    highlight == null ? null : i => highlight(i + capturedOffset), highlightColor, ease, offset, out var used);
                offset += unit == RevealUnit.Lines ? 0 : used;
                bounds = li == 0 ? r : SKRect.Union(bounds, r);
            }
            return bounds;
        }
        return RevealLine(text, x, y, s, t, start, stagger, unitDuration, unit, rise, alpha, highlight, highlightColor, ease, 0, out _);
    }

    private SKRect RevealLine(string text, float x, float y, TextStyle s, double t, double start, double stagger,
        double unitDuration, RevealUnit unit, float rise, float alpha, Func<int, bool>? highlight, string highlightColor,
        EaseFn ease, int unitOffset, out int unitsUsed)
    {
        var (shaped, font, left, baseline, tracking, width, cap) = Prepare(text, x, y, s);
        using (font)
        {
            var text2 = shaped.Text;
            // Map each glyph to a unit index.
            var unitOfChar = new int[text2.Length + 1];
            int u = 0;
            for (int i = 0; i < text2.Length; i++)
            {
                if (unit == RevealUnit.Chars) unitOfChar[i] = i;
                else if (unit == RevealUnit.Lines) unitOfChar[i] = 0;
                else
                {
                    if (i > 0 && text2[i] != ' ' && text2[i - 1] == ' ') u++;
                    unitOfChar[i] = u;
                }
            }
            unitsUsed = unit switch { RevealUnit.Chars => text2.Length, RevealUnit.Lines => 1, _ => u + 1 };

            int n = shaped.Glyphs.Length;
            int g0 = 0;
            while (g0 < n)
            {
                int unitIndex = unitOfChar[Math.Min(shaped.Clusters[g0], text2.Length - 1)];
                int g1 = g0 + 1;
                while (g1 < n && unitOfChar[Math.Min(shaped.Clusters[g1], text2.Length - 1)] == unitIndex) g1++;

                bool isSpace = text2.Substring(Math.Min(shaped.Clusters[g0], text2.Length - 1), 1) == " " && g1 - g0 == 1;
                if (!isSpace)
                {
                    var localStart = start + (unit == RevealUnit.Lines ? 0 : (unitIndex) * stagger);
                    var p = M.Progress(t, localStart, unitDuration, ease);
                    if (p > 0.001f)
                    {
                        var hl = highlight?.Invoke(unitIndex + unitOffset) ?? false;
                        using var paint = new SKPaint { IsAntialias = true, Color = C(hl ? highlightColor : s.Color, alpha * M.Clamp01(p * 1.3f)) };
                        var dy = (1 - p) * rise * s.Size;
                        DrawGlyphRange(shaped, g0, g1, font, left, baseline + dy, tracking, paint);
                    }
                }
                g0 = g1;
            }
            return new SKRect(left, baseline - cap, left + width, baseline + font.Metrics.Descent);
        }
    }

    /// <summary>Typewriter text: shows the first <paramref name="progress"/> fraction of characters, with an optional caret.</summary>
    public SKRect Typewriter(string text, float x, float y, TextStyle s, float progress, double t, bool caret = true, float alpha = 1, string caretColor = "$primary")
    {
        int visible = (int)Math.Floor(M.Clamp01(progress) * text.Length + 0.0001);
        var shown = text[..visible];
        var r = DrawLine(shown, x, y, s, alpha, null);
        if (caret)
        {
            bool typing = progress > 0 && progress < 1;
            float blink = typing ? 1 : (MathF.Sin((float)t * MathF.PI * 2.2f) > 0 ? 1 : 0);
            if (blink > 0)
            {
                var cap = CapHeight(s);
                var cx = (shown.Length == 0 ? (s.Align == TextAlign.Left ? x : r.Left) : r.Right) + 2;
                var top = s.Anchor switch { TextAnchor.Top => y, TextAnchor.Middle => y - cap / 2, _ => y - cap };
                RoundRect(new SKRect(cx, top - cap * 0.18f, cx + Math.Max(2, s.Size * 0.07f), top + cap * 1.22f), 1, caretColor, alpha: alpha);
            }
        }
        return r;
    }

    /// <summary>Formats a number the way UIs show counters, e.g. 48250 → "48,250".</summary>
    public static string Number(double v, int decimals = 0, string prefix = "", string suffix = "")
        => prefix + v.ToString(decimals == 0 ? "#,0" : "#,0." + new string('0', decimals), System.Globalization.CultureInfo.InvariantCulture) + suffix;

    // ------------------------------------------------------------------ shapes

    public void RoundRect(SKRect r, float radius, string fill, string? stroke = null, float strokeWidth = 1, float alpha = 1)
    {
        if (alpha <= 0.002f) return;
        using var p = new SKPaint { IsAntialias = true, Color = C(fill, alpha) };
        if (p.Color.Alpha > 0) Canvas.DrawRoundRect(r, radius, radius, p);
        if (stroke != null)
        {
            p.Style = SKPaintStyle.Stroke;
            p.StrokeWidth = strokeWidth;
            p.Color = C(stroke, alpha);
            var inset = strokeWidth / 2;
            Canvas.DrawRoundRect(new SKRect(r.Left + inset, r.Top + inset, r.Right - inset, r.Bottom - inset), Math.Max(0, radius - inset), Math.Max(0, radius - inset), p);
        }
    }

    public void RoundRect(SKRect r, float radius, SKColor fill)
    {
        using var p = new SKPaint { IsAntialias = true, Color = fill };
        Canvas.DrawRoundRect(r, radius, radius, p);
    }

    public void Shadow(SKRect r, float radius, float blur, float dy, SKColor color)
    {
        if (color.Alpha == 0) return;
        using var p = new SKPaint { IsAntialias = true, Color = color, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur / 2) };
        var rr = r; rr.Offset(0, dy);
        Canvas.DrawRoundRect(rr, radius, radius, p);
    }

    /// <summary>White card with a hairline border and a soft two-layer shadow.</summary>
    public void Card(SKRect r, float radius = 14, float alpha = 1, string fill = "$surface", string border = "$border", float elevation = 1)
    {
        if (alpha <= 0.002f) return;
        if (elevation > 0)
        {
            Shadow(r, radius, 36 * elevation, 14 * elevation, C("$navy", 0.07f * alpha * Math.Min(1, elevation)));
            Shadow(r, radius, 6, 2, C("$navy", 0.05f * alpha));
        }
        RoundRect(r, radius, fill, border, 1.2f, alpha);
    }

    /// <summary>A pill (chip) with optional icon. Returns its rectangle. x,y is the left (or centre) and vertical middle.</summary>
    public SKRect Pill(string text, float x, float y, TextStyle s, string bg, string? border = null, float padX = 12, float padY = 6,
        IconKind? icon = null, string? iconColor = null, TextAlign anchor = TextAlign.Left, float alpha = 1, float? radius = null)
    {
        var tw = Measure(text, s);
        var cap = CapHeight(s);
        var iconSize = icon != null ? s.Size * 1.05f : 0;
        var gap = icon != null ? s.Size * 0.4f : 0;
        var w = padX * 2 + tw + iconSize + gap;
        var h = cap + padY * 2 + s.Size * 0.25f;
        var left = anchor switch { TextAlign.Center => x - w / 2, TextAlign.Right => x - w, _ => x };
        var rect = new SKRect(left, y - h / 2, left + w, y + h / 2);
        RoundRect(rect, radius ?? h / 2, bg, border, 1, alpha);
        var tx = left + padX;
        if (icon != null)
        {
            Icon(icon.Value, tx + iconSize / 2, y, iconSize, iconColor ?? s.Color, alpha: alpha);
            tx += iconSize + gap;
        }
        Text(text, tx, y, s with { Align = TextAlign.Left, Anchor = TextAnchor.Middle }, alpha);
        return rect;
    }

    public void Circle(float cx, float cy, float r, string fill, string? stroke = null, float strokeWidth = 1, float alpha = 1)
    {
        if (alpha <= 0.002f) return;
        using var p = new SKPaint { IsAntialias = true, Color = C(fill, alpha) };
        if (p.Color.Alpha > 0) Canvas.DrawCircle(cx, cy, r, p);
        if (stroke != null)
        {
            p.Style = SKPaintStyle.Stroke; p.StrokeWidth = strokeWidth; p.Color = C(stroke, alpha);
            Canvas.DrawCircle(cx, cy, r, p);
        }
    }

    public void Line(float x1, float y1, float x2, float y2, string color, float width = 1.5f, float alpha = 1, float[]? dash = null, float dashPhase = 0)
    {
        if (alpha <= 0.002f) return;
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = C(color, alpha), StrokeCap = SKStrokeCap.Round };
        if (dash != null) p.PathEffect = SKPathEffect.CreateDash(dash, dashPhase);
        Canvas.DrawLine(x1, y1, x2, y2, p);
    }

    /// <summary>Strokes a path, drawing only the first <paramref name="trimEnd"/> fraction of its length (draw-on effect).</summary>
    public void Stroke(SKPath path, string color, float width = 2, float trimEnd = 1, float alpha = 1, float[]? dash = null,
        float trimStart = 0, SKStrokeCap cap = SKStrokeCap.Round, float dashPhase = 0)
    {
        if (alpha <= 0.002f || trimEnd <= trimStart) return;
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Color = C(color, alpha), StrokeCap = cap, StrokeJoin = SKStrokeJoin.Round };
        if (dash != null) p.PathEffect = SKPathEffect.CreateDash(dash, dashPhase);
        if (trimEnd >= 0.999f && trimStart <= 0.001f) { Canvas.DrawPath(path, p); return; }
        using var trimmed = Trim(path, trimStart, trimEnd);
        Canvas.DrawPath(trimmed, p);
    }

    public static SKPath Trim(SKPath path, float start, float end)
    {
        var result = new SKPath();
        using var measure = new SKPathMeasure(path, false);
        float total = 0;
        var lengths = new List<float>();
        do { lengths.Add(measure.Length); total += measure.Length; } while (measure.NextContour());
        using var m2 = new SKPathMeasure(path, false);
        float s = start * total, e = end * total, acc = 0;
        int ci = 0;
        do
        {
            var len = lengths[ci++];
            var cs = Math.Max(s - acc, 0); var ce = Math.Min(e - acc, len);
            if (ce > cs) m2.GetSegment(cs, ce, result, true);
            acc += len;
        } while (m2.NextContour() && acc < e);
        return result;
    }

    /// <summary>Point and tangent angle at fraction <paramref name="t"/> along a path.</summary>
    public static (SKPoint Point, float AngleDeg) PointAt(SKPath path, float t)
    {
        using var measure = new SKPathMeasure(path, false);
        var len = measure.Length;
        if (measure.GetPositionAndTangent(M.Clamp01(t) * len, out var pos, out var tan))
            return (pos, MathF.Atan2(tan.Y, tan.X) * 180 / MathF.PI);
        return (SKPoint.Empty, 0);
    }

    public void Fill(SKPath path, string color, float alpha = 1)
    {
        if (alpha <= 0.002f) return;
        using var p = new SKPaint { IsAntialias = true, Color = C(color, alpha) };
        Canvas.DrawPath(path, p);
    }

    public void Fill(SKPath path, SKShader shader, float alpha = 1)
    {
        using var p = new SKPaint { IsAntialias = true, Shader = shader, Color = SKColors.White.WithAlpha((byte)(255 * M.Clamp01(alpha))) };
        Canvas.DrawPath(path, p);
    }

    public static SKPath Bezier(SKPoint a, SKPoint b, float bend = 0.5f, bool horizontal = true)
    {
        var path = new SKPath();
        path.MoveTo(a);
        if (horizontal)
        {
            var dx = (b.X - a.X) * bend;
            path.CubicTo(a.X + dx, a.Y, b.X - dx, b.Y, b.X, b.Y);
        }
        else
        {
            var dy = (b.Y - a.Y) * bend;
            path.CubicTo(a.X, a.Y + dy, b.X, b.Y - dy, b.X, b.Y);
        }
        return path;
    }

    public static SKPath Arc(SKPoint a, SKPoint b, float lift)
    {
        var path = new SKPath();
        path.MoveTo(a);
        var mid = new SKPoint((a.X + b.X) / 2, (a.Y + b.Y) / 2 - lift);
        path.QuadTo(mid, b);
        return path;
    }

    public void ProgressBar(SKRect r, float value, string fill, string track = "$line", float alpha = 1)
    {
        RoundRect(r, r.Height / 2, track, alpha: alpha);
        var v = M.Clamp01(value);
        if (v > 0.001f)
            RoundRect(new SKRect(r.Left, r.Top, r.Left + Math.Max(r.Height, r.Width * v), r.Bottom), r.Height / 2, fill, alpha: alpha);
    }

    // ------------------------------------------------------------------ icons, checks, logo

    public void Icon(IconKind kind, float cx, float cy, float size, string color, float stroke = 1.9f, float alpha = 1)
    {
        if (alpha <= 0.002f) return;
        var (path, filled) = Icons.Get(kind);
        using var scope = Save();
        var s = size / 24f;
        Canvas.Translate(cx - size / 2, cy - size / 2);
        Canvas.Scale(s);
        using var p = new SKPaint
        {
            IsAntialias = true, Color = C(color, alpha),
            Style = filled ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
            StrokeWidth = stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        };
        Canvas.DrawPath(path, p);
    }

    /// <summary>A round status badge whose check mark draws itself as <paramref name="progress"/> goes 0 → 1.</summary>
    public void CheckBadge(float cx, float cy, float r, float progress, string fill = "$green", string mark = "#FFFFFF", float alpha = 1)
    {
        if (progress <= 0.001f || alpha <= 0.002f) return;
        var pop = Ease.OutBack(M.Clamp01(progress * 1.6f));
        Circle(cx, cy, r * pop, fill, alpha: alpha);
        var drawP = M.Clamp01((progress - 0.35f) / 0.65f);
        if (drawP > 0)
        {
            using var path = new SKPath();
            path.MoveTo(cx - r * 0.42f, cy + r * 0.02f);
            path.LineTo(cx - r * 0.1f, cy + r * 0.34f);
            path.LineTo(cx + r * 0.45f, cy - r * 0.3f);
            Stroke(path, mark, Math.Max(1.6f, r * 0.2f), Ease.OutCubic(drawP), alpha);
        }
    }

    /// <summary>Spinner arc for loading states.</summary>
    public void Spinner(float cx, float cy, float r, double t, string color = "$primary", float alpha = 1)
    {
        using var path = new SKPath();
        var start = (float)(t * 360 % 360);
        path.AddArc(new SKRect(cx - r, cy - r, cx + r, cy + r), start, 260);
        Stroke(path, color, Math.Max(2, r * 0.22f), 1, alpha);
    }

    /// <summary>True when assets/logos has a logo for this company.</summary>
    public bool HasBrand(string? name) => brands?.Get(name) != null;

    /// <summary>
    /// Draws the logo of another company as large as fits in <paramref name="box"/>. Returns false when there is no logo file.
    /// </summary>
    public bool Brand(string? name, SKRect box, float alpha = 1, TextAlign align = TextAlign.Center)
    {
        if (brands?.Get(name) is not { } image) return false;
        if (alpha <= 0.002f) return true;
        var scale = Math.Min(box.Width / image.Width, box.Height / image.Height);
        float w = image.Width * scale, h = image.Height * scale;
        var x = align switch { TextAlign.Left => box.Left, TextAlign.Right => box.Right - w, _ => box.MidX - w / 2 };
        using var p = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * M.Clamp01(alpha))) };
        Canvas.DrawImage(image, new SKRect(x, box.MidY - h / 2, x + w, box.MidY + h / 2), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), p);
        return true;
    }

    public enum LogoPart { Full, Mark, Wordmark }

    /// <summary>
    /// Draws the brand logo with its top-left at (x, y) and the given height.
    /// <paramref name="letters"/> is a per-letter progress callback for staggered reveals (null = all visible).
    /// Returns the drawn width.
    /// </summary>
    public float DrawLogo(float x, float y, float height, string color, LogoPart part = LogoPart.Full, float alpha = 1,
        Func<int, float>? letters = null, float markProgress = 1)
    {
        if (Logo == null) return 0;
        var bounds = part == LogoPart.Mark ? Logo.MarkBounds : Logo.Bounds;
        var scale = height / bounds.Height;
        using var scope = Save();
        Canvas.Translate(x - bounds.Left * scale, y - bounds.Top * scale);
        Canvas.Scale(scale);
        if (part != LogoPart.Wordmark && markProgress > 0)
        {
            var mb = Logo.MarkBounds;
            using var s2 = Save();
            var ms = 0.6f + 0.4f * Ease.OutBack(markProgress);
            Canvas.Translate(mb.MidX, mb.MidY);
            Canvas.Scale(ms);
            Canvas.Translate(-mb.MidX, -mb.MidY);
            Fill(Logo.Mark, color, alpha * M.Clamp01(markProgress * 2));
        }
        if (part != LogoPart.Mark)
        {
            for (int i = 0; i < Logo.Letters.Count; i++)
            {
                var p = letters?.Invoke(i) ?? 1;
                if (p <= 0.001f) continue;
                using var s3 = Save();
                Canvas.Translate(0, (1 - p) * 60);
                Fill(Logo.Letters[i], color, alpha * M.Clamp01(p * 1.4f));
            }
        }
        return bounds.Width * scale;
    }

    public float LogoWidth(float height, LogoPart part = LogoPart.Full)
    {
        if (Logo == null) return 0;
        var b = part == LogoPart.Mark ? Logo.MarkBounds : Logo.Bounds;
        return b.Width * height / b.Height;
    }
}
