using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// A scripted camera: move to a point and zoom level by a given time. Zoom 1 shows the whole view.
/// <see cref="To"/> keeps the picture inside the view. <see cref="Center"/> puts the point exactly in the middle.
/// </summary>
public sealed class CameraTrack
{
    private readonly List<(double Arrive, double Travel, SKPoint Point, float Zoom, bool Keep)> _shots = [];

    /// <summary>Arrive at (x, y) with <paramref name="zoom"/> at time <paramref name="arrive"/>, after moving for <paramref name="travel"/> seconds.</summary>
    public CameraTrack To(double arrive, float x, float y, float zoom, double travel = 0.9)
    {
        _shots.Add((arrive, travel, new SKPoint(x, y), zoom, true));
        return this;
    }

    /// <summary>Like <see cref="To"/>, but the point is always in the middle, even when that shows space outside the view.</summary>
    public CameraTrack Center(double arrive, float x, float y, float zoom, double travel = 0.9)
    {
        _shots.Add((arrive, travel, new SKPoint(x, y), zoom, false));
        return this;
    }

    /// <summary>Return to the whole view.</summary>
    public CameraTrack Wide(double arrive, double travel = 0.9) => To(arrive, float.NaN, float.NaN, 1, travel);

    /// <summary>The part of <paramref name="view"/> that is visible at time <paramref name="t"/>.</summary>
    public SKRect Visible(double t, SKRect view)
    {
        var current = view;
        foreach (var s in _shots)
        {
            var p = M.Progress(t, s.Arrive - s.Travel, s.Travel, Ease.InOutCubic);
            if (p <= 0) break;
            var target = Frame(s.Point, s.Zoom, view, s.Keep);
            current = new SKRect(
                M.Lerp(current.Left, target.Left, p), M.Lerp(current.Top, target.Top, p),
                M.Lerp(current.Right, target.Right, p), M.Lerp(current.Bottom, target.Bottom, p));
        }
        return current;
    }

    private static SKRect Frame(SKPoint c, float zoom, SKRect view, bool keep)
    {
        if (float.IsNaN(c.X)) return view;
        zoom = Math.Max(1, zoom);
        float w = view.Width / zoom, h = view.Height / zoom;
        float x = c.X - w / 2, y = c.Y - h / 2;
        if (keep)
        {
            x = Math.Clamp(x, view.Left, Math.Max(view.Left, view.Right - w));
            y = Math.Clamp(y, view.Top, Math.Max(view.Top, view.Bottom - h));
        }
        return new SKRect(x, y, x + w, y + h);
    }
}
