using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// A scripted mouse cursor for simulated UI interactions: move to points, click, hover.
/// Positions are in the coordinate space where the cursor is drawn (usually the app shell).
/// </summary>
public sealed class CursorTrack
{
    private readonly List<(double T, SKPoint P)> _moves = [];
    private readonly List<double> _clicks = [];
    private double _hideAt = double.MaxValue;

    public CursorTrack Start(double t, float x, float y) { _moves.Add((t, new SKPoint(x, y))); return this; }

    /// <summary>Arrive at (x, y) at time <paramref name="arrive"/>, leaving the previous point <paramref name="travel"/> seconds earlier.</summary>
    public CursorTrack MoveTo(double arrive, float x, float y, double travel = 0.55)
    {
        if (_moves.Count > 0)
        {
            var last = _moves[^1];
            var leave = Math.Max(last.T, arrive - travel);
            if (leave > last.T) _moves.Add((leave, last.P));
        }
        _moves.Add((arrive, new SKPoint(x, y)));
        return this;
    }

    public CursorTrack Click(double t) { _clicks.Add(t); return this; }

    /// <summary>Move to (x, y) and click shortly after arriving.</summary>
    public CursorTrack ClickAt(double t, float x, float y, double travel = 0.55)
    {
        MoveTo(t - 0.08, x, y, travel);
        return Click(t);
    }

    public CursorTrack Hide(double t) { _hideAt = t; return this; }

    public SKPoint Position(double t)
    {
        if (_moves.Count == 0) return SKPoint.Empty;
        if (t <= _moves[0].T) return _moves[0].P;
        for (int i = 0; i < _moves.Count - 1; i++)
        {
            var (t0, p0) = _moves[i];
            var (t1, p1) = _moves[i + 1];
            if (t <= t1)
            {
                if (t1 - t0 < 1e-6 || p0 == p1) return p1;
                var u = Ease.InOutCubic(M.Clamp01((float)((t - t0) / (t1 - t0))));
                var x = M.Lerp(p0.X, p1.X, u);
                var y = M.Lerp(p0.Y, p1.Y, u);
                // A slight arc makes the motion feel hand-made rather than robotic.
                var dx = p1.X - p0.X; var dy = p1.Y - p0.Y;
                var len = MathF.Sqrt(dx * dx + dy * dy);
                var bow = MathF.Sin(u * MathF.PI) * len * 0.08f;
                if (len > 1) { x += -dy / len * bow; y += dx / len * bow; }
                return new SKPoint(x, y);
            }
        }
        return _moves[^1].P;
    }

    /// <summary>0 = up, 1 = fully pressed.</summary>
    public float Press(double t)
    {
        float press = 0;
        foreach (var c in _clicks)
        {
            var d = t - c;
            if (d > -0.08 && d < 0.18) press = Math.Max(press, M.Pulse(t, c - 0.08, 0.26));
        }
        return press;
    }

    /// <summary>True when a click happened at or before <paramref name="t"/> (useful for toggling UI state).</summary>
    public bool ClickedBy(double t, int index = 0) => index < _clicks.Count && t >= _clicks[index];

    public double ClickTime(int index) => index < _clicks.Count ? _clicks[index] : double.MaxValue;

    public float Visibility(double t)
    {
        if (_moves.Count == 0) return 0;
        var appear = M.Progress(t, _moves[0].T - 0.35, 0.35, Ease.OutCubic);
        var hide = 1 - M.Progress(t, _hideAt, 0.3, Ease.InCubic);
        return appear * hide;
    }

    public void Draw(Gfx g, double t, float scale = 1)
    {
        var vis = Visibility(t);
        if (vis <= 0.01f) return;
        var pos = Position(t);

        // Click ripples
        foreach (var c in _clicks)
        {
            var rp = (float)((t - c) / 0.5);
            if (rp is > 0 and < 1)
            {
                var r = (10 + 34 * Ease.OutCubic(rp)) * scale;
                using var paint = new SKPaint
                {
                    IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f * scale,
                    Color = g.C("$primary", (1 - rp) * 0.75f * vis),
                };
                g.Canvas.DrawCircle(pos, r, paint);
                g.Circle(pos.X, pos.Y, r * 0.55f, "$primary", alpha: (1 - rp) * 0.18f * vis);
            }
        }

        var press = Press(t);
        var s = scale * (1 - 0.14f * press) * 1.15f;
        using var scope = g.Save();
        g.Canvas.Translate(pos.X, pos.Y);
        g.Canvas.Scale(s);
        using var arrow = SKPath.ParseSvgPathData("M0 0 L0 21.5 L5.1 16.6 L8.6 24.4 L12 22.9 L8.6 15.3 L15.6 15.3 Z");
        using (var shadow = new SKPaint { IsAntialias = true, Color = new SKColor(0, 4, 40, (byte)(70 * vis)), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.2f) })
        {
            g.Canvas.Save(); g.Canvas.Translate(1.2f, 2.4f); g.Canvas.DrawPath(arrow, shadow); g.Canvas.Restore();
        }
        using var fill = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * vis)) };
        g.Canvas.DrawPath(arrow, fill);
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, StrokeJoin = SKStrokeJoin.Round, Color = new SKColor(17, 24, 39, (byte)(255 * vis)) };
        g.Canvas.DrawPath(arrow, stroke);
    }
}
