using System.Collections.Concurrent;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Timing;
using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// Draws any frame of a timeline. Stateless apart from per-thread scratch surfaces, so frames can be
/// rendered in parallel and in any order (scrubbing, parallel export).
/// </summary>
public sealed class FrameRenderer
{
    private readonly Timeline _tl;
    public int Width { get; }
    public int Height { get; }
    /// <summary>Output pixels per virtual unit.</summary>
    public float Scale { get; }

    private static readonly ConcurrentDictionary<string, bool> ReportedErrors = new();
    public static event Action<string>? Warning;

    public FrameRenderer(Timeline timeline, double outputScale = 1)
    {
        _tl = timeline;
        Width = Even((int)Math.Round(timeline.Width * outputScale));
        Height = Even((int)Math.Round(timeline.Height * outputScale));
        Scale = Width / timeline.VirtualW;
    }

    private static int Even(int v) => Math.Max(2, v + (v % 2));

    public SKImageInfo Info => new(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);

    public void RenderFrame(int frame, SKCanvas canvas)
    {
        frame = Math.Clamp(frame, 0, Math.Max(0, _tl.TotalFrames - 1));
        canvas.Clear(_tl.Theme.Color("$bg", SKColors.White));
        var (a, b, p) = _tl.At(frame);
        if (a != null)
        {
            if (b == null) DrawSceneLayer(canvas, a, frame);
            else DrawTransition(canvas, a, b, p, frame);
        }
        foreach (var o in _tl.Overlays) DrawComponent(canvas, o.Component, o.Id, o.Seed, frame / _tl.Fps, _tl.DurationSeconds, frame);
    }

    public byte[] RenderToBgra(int frame)
    {
        var info = Info;
        var bytes = new byte[info.BytesSize];
        unsafe
        {
            fixed (byte* ptr = bytes)
            {
                using var surface = SKSurface.Create(info, (IntPtr)ptr, info.RowBytes);
                RenderFrame(frame, surface.Canvas);
                surface.Canvas.Flush();
            }
        }
        return bytes;
    }

    public SKData Encode(int frame, SKEncodedImageFormat format = SKEncodedImageFormat.Png, int quality = 92)
    {
        using var surface = SKSurface.Create(Info);
        RenderFrame(frame, surface.Canvas);
        using var image = surface.Snapshot();
        return image.Encode(format, quality);
    }

    // ------------------------------------------------------------------ scenes

    private void DrawSceneLayer(SKCanvas canvas, TimelineEntry e, int frame)
    {
        var localT = (frame - e.Start) / _tl.Fps;
        if (e.Background != null)
            DrawComponent(canvas, e.Background, e.Id + "/background", e.BackgroundSeed, localT, e.Frames / _tl.Fps, frame);
        else if (_tl.Background != null)
            DrawComponent(canvas, _tl.Background.Component, _tl.Background.Id, _tl.Background.Seed, frame / _tl.Fps, _tl.DurationSeconds, frame);

        var (t, duration) = SceneTime(e, localT);
        DrawComponent(canvas, e.Component, e.Id, e.Seed, t, duration, frame);
    }

    /// <summary>
    /// Pacing: "stretch" (default) plays the component's choreography slower or faster to fill the scene,
    /// "hold" keeps the native speed and holds the final state (used for narration-driven scenes).
    /// </summary>
    private (double T, double Duration) SceneTime(TimelineEntry e, double localT)
    {
        var actual = Math.Max(1e-3, (e.Frames - e.OutOverlap * 0.5) / _tl.Fps);
        var native = e.Component.DefaultDuration;
        var pacing = e.Spec.Pacing ?? (e.Spec.Duration is { IsAuto: true } ? "hold" : "stretch");
        if (pacing.Equals("hold", StringComparison.OrdinalIgnoreCase) || native <= 0)
            return (localT, actual);
        var k = native / actual;
        return (localT * k, native);
    }

    private void DrawComponent(SKCanvas canvas, Component c, string id, ulong seed, double t, double duration, int frame)
    {
        var save = canvas.Save();
        try
        {
            canvas.Scale(Scale);
            var g = new Gfx(canvas, _tl.Theme, _tl.Fonts, _tl.Logo, _tl.Brands);
            var ctx = new SceneContext
            {
                Canvas = canvas, G = g, W = _tl.VirtualW, H = _tl.VirtualH, T = t, Duration = duration,
                Frame = frame, Fps = _tl.Fps, Seed = seed, Id = id, Theme = _tl.Theme, Project = _tl.Source.Project,
            };
            c.Render(ctx);
        }
        catch (Exception ex)
        {
            canvas.RestoreToCount(save);
            save = canvas.Save();
            canvas.Scale(Scale);
            var key = $"{id}:{ex.GetType().Name}:{ex.Message}";
            if (ReportedErrors.TryAdd(key, true)) Warning?.Invoke($"{id} ({c.GetType().Name}) failed at frame {frame}: {ex.Message}");
            using var p = new SKPaint { Color = new SKColor(217, 71, 59, 40) };
            canvas.DrawRect(0, 0, _tl.VirtualW, _tl.VirtualH, p);
        }
        finally
        {
            canvas.RestoreToCount(save);
        }
    }

    // ------------------------------------------------------------------ transitions

    [ThreadStatic] private static SKSurface? _layerA, _layerB;
    [ThreadStatic] private static int _layerW, _layerH;

    private (SKSurface A, SKSurface B) Layers()
    {
        if (_layerA == null || _layerW != Width || _layerH != Height)
        {
            _layerA?.Dispose(); _layerB?.Dispose();
            _layerA = SKSurface.Create(Info);
            _layerB = SKSurface.Create(Info);
            _layerW = Width; _layerH = Height;
        }
        return (_layerA!, _layerB!);
    }

    private void DrawTransition(SKCanvas canvas, TimelineEntry a, TimelineEntry b, float rawP, int frame)
    {
        var tr = a.Out ?? new TransitionSpec();
        var type = tr.Type.ToLowerInvariant();
        var p = Ease.Parse(tr.Ease, Ease.InOutCubic)(rawP);
        if (type == "cut") { DrawSceneLayer(canvas, rawP < 0.5f ? a : b, frame); return; }

        var (sa, sb) = Layers();
        sa.Canvas.Clear(_tl.Theme.Color("$bg", SKColors.White));
        DrawSceneLayer(sa.Canvas, a, frame);
        sb.Canvas.Clear(_tl.Theme.Color("$bg", SKColors.White));
        DrawSceneLayer(sb.Canvas, b, frame);
        using var ia = sa.Snapshot();
        using var ib = sb.Snapshot();
        float w = Width, h = Height;
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        var dir = (tr.Direction ?? "left").ToLowerInvariant();
        (float dx, float dy) = dir switch { "right" => (-1f, 0f), "up" => (0f, 1f), "down" => (0f, -1f), _ => (1f, 0f) };

        using var paint = new SKPaint { IsAntialias = true };
        switch (type)
        {
            case "fadethrough":
            {
                var color = _tl.Theme.Color(tr.Color ?? "$navy");
                if (p < 0.5f) { canvas.DrawImage(ia, 0, 0); paint.Color = color.WithAlpha((byte)(255 * Ease.InOutSine(p * 2))); }
                else { canvas.DrawImage(ib, 0, 0); paint.Color = color.WithAlpha((byte)(255 * Ease.InOutSine((1 - p) * 2))); }
                canvas.DrawRect(0, 0, w, h, paint);
                break;
            }
            case "slide":
            {
                canvas.Save();
                canvas.Translate(-dx * w * 0.22f * p, -dy * h * 0.22f * p);
                paint.Color = SKColors.White.WithAlpha((byte)(255 * (1 - 0.5f * p)));
                canvas.DrawImage(ia, 0, 0, sampling, paint);
                canvas.Restore();
                canvas.Save();
                canvas.Translate(dx * w * (1 - p), dy * h * (1 - p));
                using (var sh = new SKPaint { Color = new SKColor(0, 4, 87, (byte)(60 * (1 - p))), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 30) })
                    canvas.DrawRect(dx != 0 ? new SKRect(dx > 0 ? -30 : w, 0, dx > 0 ? 0 : w + 30, h) : new SKRect(0, dy > 0 ? -30 : h, w, dy > 0 ? 0 : h + 30), sh);
                canvas.DrawImage(ib, 0, 0, sampling, null);
                canvas.Restore();
                break;
            }
            case "push":
                canvas.DrawImage(ia, -dx * w * p, -dy * h * p, sampling, null);
                canvas.DrawImage(ib, dx * w * (1 - p), dy * h * (1 - p), sampling, null);
                break;
            case "wipe":
            {
                canvas.DrawImage(ia, 0, 0);
                SKRect clip = dir switch
                {
                    "right" => new SKRect(w * (1 - p), 0, w, h),
                    "up" => new SKRect(0, h * (1 - p), w, h),
                    "down" => new SKRect(0, 0, w, h * p),
                    _ => new SKRect(0, 0, w * p, h),
                };
                canvas.Save();
                canvas.ClipRect(clip, antialias: true);
                canvas.DrawImage(ib, 0, 0);
                canvas.Restore();
                var edge = M.Pulse(rawP, 0, 1);
                paint.Color = _tl.Theme.Color("$primary").WithAlpha((byte)(220 * edge));
                var bar = 6 * Scale;
                var r = dir switch
                {
                    "right" => new SKRect(clip.Left - bar / 2, 0, clip.Left + bar / 2, h),
                    "up" => new SKRect(0, clip.Top - bar / 2, w, clip.Top + bar / 2),
                    "down" => new SKRect(0, clip.Bottom - bar / 2, w, clip.Bottom + bar / 2),
                    _ => new SKRect(clip.Right - bar / 2, 0, clip.Right + bar / 2, h),
                };
                canvas.DrawRect(r, paint);
                break;
            }
            case "iris":
            {
                canvas.DrawImage(ia, 0, 0);
                using var clipPath = new SKPath();
                var radius = MathF.Sqrt(w * w + h * h) / 2 * p;
                clipPath.AddCircle(w / 2, h / 2, Math.Max(0.1f, radius));
                canvas.Save();
                canvas.ClipPath(clipPath, antialias: true);
                canvas.DrawImage(ib, 0, 0);
                canvas.Restore();
                break;
            }
            case "zoom":
            {
                canvas.Save();
                var s1 = 1 + 0.12f * p;
                canvas.Translate(w / 2, h / 2); canvas.Scale(s1); canvas.Translate(-w / 2, -h / 2);
                canvas.DrawImage(ia, 0, 0, sampling, null);
                canvas.Restore();
                canvas.Save();
                var s2 = 0.94f + 0.06f * p;
                canvas.Translate(w / 2, h / 2); canvas.Scale(s2); canvas.Translate(-w / 2, -h / 2);
                paint.Color = SKColors.White.WithAlpha((byte)(255 * p));
                canvas.DrawImage(ib, 0, 0, sampling, paint);
                canvas.Restore();
                break;
            }
            case "blur":
            {
                var sigma = 22 * Scale;
                using (var pa = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma * p + 0.01f, sigma * p + 0.01f) })
                    canvas.DrawImage(ia, 0, 0, sampling, pa);
                using (var pb = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma * (1 - p) + 0.01f, sigma * (1 - p) + 0.01f), Color = SKColors.White.WithAlpha((byte)(255 * p)) })
                    canvas.DrawImage(ib, 0, 0, sampling, pb);
                break;
            }
            case "dissolve":
            {
                using var sa2 = ia.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
                using var sb2 = ib.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp);
                var seed = (float)(a.Seed % 1000) / 97f;
                using var shader = Shaders.Dissolve(sa2, sb2, p, w, h, seed, _tl.Theme.Color("$primary"));
                if (shader != null)
                {
                    paint.Shader = shader;
                    canvas.DrawRect(0, 0, w, h, paint);
                    break;
                }
                goto default;
            }
            default: // crossfade
                canvas.DrawImage(ia, 0, 0);
                paint.Color = SKColors.White.WithAlpha((byte)(255 * p));
                canvas.DrawImage(ib, 0, 0, sampling, paint);
                break;
        }
    }
}
