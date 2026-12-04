using Skiamator.Rendering;
using SkiaSharp;

namespace Skiamator.Components.Library;

[SceneComponent("SoftBackground", "Light brand background: soft drifting colour glows and a gently pulsing dot grid.",
    Kind = "background", Category = "background", Keywords = "light background canvas")]
public sealed class SoftBackground : Component
{
    [Prop("Base fill colour.")] public string Base { get; set; } = "$bg";
    [Prop("First glow colour.")] public string Glow1 { get; set; } = "$primarySoft";
    [Prop("Second glow colour.")] public string Glow2 { get; set; } = "$purpleSoft";
    [Prop("Draw the dot grid.")] public bool Dots { get; set; } = true;
    [Prop("Dot colour (use an alpha suffix such as /10).")] public string DotColor { get; set; } = "$primary/14";
    [Prop("Spacing of the dot grid.")] public float DotSpacing { get; set; } = 38;
    [Prop("How fast the glows drift (1 = default).")] public float Drift { get; set; } = 1;

    public override double DefaultDuration => 10;

    public override void Render(SceneContext ctx)
    {
        var g = ctx.G;
        var c = ctx.Canvas;
        c.DrawColor(ctx.C(Base));
        var t = (float)ctx.T * 0.12f * Drift;
        var n = ctx.Noise;
        DrawGlow(c, ctx, Glow1, ctx.W * (0.22f + 0.08f * n.Sample(t, 0.3f, 1)), ctx.H * (0.25f + 0.1f * n.Sample(0.7f, t, 2)), ctx.W * 0.55f, 0.85f);
        DrawGlow(c, ctx, Glow2, ctx.W * (0.82f + 0.07f * n.Sample(t, 4.1f, 3)), ctx.H * (0.78f + 0.08f * n.Sample(5.2f, t, 4)), ctx.W * 0.5f, 0.55f);
        DrawGlow(c, ctx, Glow1, ctx.W * (0.7f + 0.1f * n.Sample(t, 8.2f, 5)), ctx.H * (0.1f + 0.06f * n.Sample(9.1f, t, 6)), ctx.W * 0.35f, 0.5f);

        if (Dots)
        {
            var baseColor = ctx.C(DotColor);
            const int buckets = 6;
            var lists = new List<SKPoint>[buckets];
            for (int i = 0; i < buckets; i++) lists[i] = [];
            var time = (float)ctx.T;
            for (float y = DotSpacing / 2; y < ctx.H; y += DotSpacing)
            for (float x = DotSpacing / 2; x < ctx.W; x += DotSpacing)
            {
                var wave = 0.5f + 0.5f * MathF.Sin(x * 0.0042f + y * 0.0031f - time * 0.7f);
                var b = Math.Min(buckets - 1, (int)(wave * buckets));
                lists[b].Add(new SKPoint(x, y));
            }
            using var p = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeWidth = 3.4f };
            for (int i = 0; i < buckets; i++)
            {
                var a = 0.35f + 0.65f * (i / (float)(buckets - 1));
                p.Color = baseColor.WithAlpha((byte)(baseColor.Alpha * a));
                c.DrawPoints(SKPointMode.Points, lists[i].ToArray(), p);
            }
        }
    }

    private static void DrawGlow(SKCanvas c, SceneContext ctx, string color, float x, float y, float r, float strength)
    {
        var col = ctx.C(color);
        using var shader = SKShader.CreateRadialGradient(new SKPoint(x, y), r,
            [col.WithAlpha((byte)(col.Alpha * strength)), col.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
        // Dither hides the rings that 8-bit colour leaves in a soft gradient.
        using var p = new SKPaint { Shader = shader, IsDither = true };
        c.DrawRect(0, 0, ctx.W, ctx.H, p);
    }
}

[SceneComponent("AuroraBackground", "Dark navy background with a slow shader-driven aurora (SkSL). Good for intros, outros and statements.",
    Kind = "background", Category = "background", Keywords = "dark navy aurora gradient intro outro")]
public sealed class AuroraBackground : Component
{
    [Prop("Base colour.")] public string Base { get; set; } = "$navyDeep";
    [Prop("Main aurora colour.")] public string Tint1 { get; set; } = "$primary";
    [Prop("Secondary aurora colour.")] public string Tint2 { get; set; } = "$purple";
    [Prop("Aurora strength from 0 to 1.")] public float Intensity { get; set; } = 0.75f;
    [Prop("Animation speed (1 = default).")] public float Speed { get; set; } = 1;
    [Prop("Overlay the brand dot grid.")] public bool Dots { get; set; } = true;

    public override double DefaultDuration => 10;

    [ThreadStatic] private static SKSurface? _low;
    [ThreadStatic] private static (int W, int H) _lowSize;

    public override void Render(SceneContext ctx)
    {
        var c = ctx.Canvas;
        var baseC = ctx.C(Base);
        int lw = (int)(ctx.W / 6), lh = (int)(ctx.H / 6);
        var seed = (float)(ctx.Seed % 997) / 61f;
        using var shader = Shaders.Aurora(lw, lh, (float)ctx.T * Speed, seed, baseC, ctx.C(Tint1), ctx.C(Tint2), Intensity);
        if (shader != null)
        {
            if (_low == null || _lowSize != (lw, lh))
            {
                _low?.Dispose();
                _low = SKSurface.Create(new SKImageInfo(lw, lh, SKColorType.Bgra8888, SKAlphaType.Premul));
                _lowSize = (lw, lh);
            }
            using (var p = new SKPaint { Shader = shader }) _low!.Canvas.DrawRect(0, 0, lw, lh, p);
            using var img = _low.Snapshot();
            c.DrawImage(img, new SKRect(0, 0, ctx.W, ctx.H), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
        else
        {
            c.DrawColor(baseC);
            var col = ctx.C(Tint1);
            var x = ctx.W * (0.3f + 0.15f * MathF.Sin((float)ctx.T * 0.2f));
            using var rg = SKShader.CreateRadialGradient(new SKPoint(x, ctx.H * 0.35f), ctx.W * 0.6f, [col.WithAlpha(110), col.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
            using var p = new SKPaint { Shader = rg };
            c.DrawRect(0, 0, ctx.W, ctx.H, p);
        }

        if (Dots)
        {
            var pts = new List<SKPoint>();
            for (float y = 19; y < ctx.H; y += 38) for (float x = 19; x < ctx.W; x += 38) pts.Add(new SKPoint(x, y));
            using var dp = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeWidth = 3, Color = SKColors.White.WithAlpha(14) };
            c.DrawPoints(SKPointMode.Points, pts.ToArray(), dp);
        }
    }
}

[SceneComponent("FlowField", "Procedural flow-field lines: particles drift along a curl-noise field leaving soft trails. Fully deterministic.",
    Kind = "background", Category = "background", Keywords = "particles flow lines generative procedural")]
public sealed class FlowField : Component
{
    [Prop("Number of particles.")] public int Count { get; set; } = 650;
    [Prop("Line colour.")] public string Color { get; set; } = "$primary/55";
    [Prop("Second line colour, mixed in randomly.")] public string Color2 { get; set; } = "$purple/40";
    [Prop("Line width.")] public float Width { get; set; } = 1.6f;
    [Prop("Flow speed in units per second.")] public float Speed { get; set; } = 70;
    [Prop("Noise scale: smaller values give broader, calmer swirls.")] public float Scale { get; set; } = 0.0016f;
    [Prop("Particle lifetime in seconds.")] public float Life { get; set; } = 4.5f;
    [Prop("Trail length in steps.")] public int Trail { get; set; } = 26;
    [Prop("Overall opacity from 0 to 1.")] public float Opacity { get; set; } = 1;
    [Prop("Fill the frame with a background colour first (empty for transparent).")] public string? Fill { get; set; }

    public override double DefaultDuration => 10;

    public override void Render(SceneContext ctx)
    {
        if (!string.IsNullOrEmpty(Fill)) ctx.Canvas.DrawColor(ctx.C(Fill));
        var noise = ctx.Noise;
        const float dt = 1 / 30f;
        var c1 = ctx.C(Color); var c2 = ctx.C(Color2);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        var trail = new SKPoint[Math.Max(2, Trail)];
        var t = (float)ctx.T;
        var fadeIn = ctx.In(0, 1.2, Ease.OutCubic);
        using var path = new SKPath();
        for (int i = 0; i < Count; i++)
        {
            var r0 = ctx.Random($"p{i}");
            var phase = r0.NextFloat() * Life;
            var lifeT = t + phase;
            var cycle = (int)MathF.Floor(lifeT / Life);
            var age = lifeT - cycle * Life;
            var spawn = t - age;
            var r = new Rng(Seeds.Mix(ctx.Seed, i * 7919 + cycle * 104729));
            float x = r.Range(-40, ctx.W + 40), y = r.Range(-40, ctx.H + 40);
            var steps = (int)(age / dt);
            int filled = 0;
            for (int s = 0; s <= steps; s++)
            {
                trail[filled % trail.Length] = new SKPoint(x, y);
                filled++;
                var (vx, vy) = noise.Curl(x * Scale, y * Scale, (spawn + s * dt) * 0.05f);
                x += vx * Speed * dt * 0.35f;
                y += vy * Speed * dt * 0.35f;
            }
            var n = Math.Min(filled, trail.Length);
            if (n < 2) continue;
            path.Reset();
            var start = filled - n;
            path.MoveTo(trail[start % trail.Length]);
            for (int k = start + 1; k < filled; k++) path.LineTo(trail[k % trail.Length]);
            var life = MathF.Sin(MathF.PI * Math.Clamp(age / Life, 0, 1));
            var col = r0.NextFloat() < 0.7f ? c1 : c2;
            paint.Color = col.WithAlpha((byte)(col.Alpha * life * Opacity * fadeIn));
            ctx.Canvas.DrawPath(path, paint);
        }
    }
}

[SceneComponent("SolidBackground", "A flat colour or two-colour vertical gradient.", Kind = "background", Category = "background")]
public sealed class SolidBackground : Component
{
    [Prop("Top colour.")] public string Color { get; set; } = "$bg";
    [Prop("Optional bottom colour for a gradient.")] public string? Color2 { get; set; }

    public override void Render(SceneContext ctx)
    {
        if (Color2 == null) { ctx.Canvas.DrawColor(ctx.C(Color)); return; }
        using var sh = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, ctx.H), [ctx.C(Color), ctx.C(Color2)], null, SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = sh };
        ctx.Canvas.DrawRect(0, 0, ctx.W, ctx.H, p);
    }
}

[SceneComponent("Placeholder", "Shown when a scene has no valid component yet.", Kind = "scene", Category = "general")]
public sealed class Placeholder : Component
{
    [Prop("Message to show.")] public string Message { get; set; } = "Placeholder";

    public override void Render(SceneContext ctx)
    {
        var r = new SKRect(ctx.W * 0.2f, ctx.H * 0.35f, ctx.W * 0.8f, ctx.H * 0.65f);
        using var p = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = ctx.C("$red"), PathEffect = SKPathEffect.CreateDash([14, 10], 0) };
        ctx.Canvas.DrawRoundRect(r, 18, 18, p);
        ctx.G.Text(Message, r.MidX, r.MidY, TextStyle.Sans(34, 600, "$red") with { Align = TextAlign.Center, Anchor = TextAnchor.Middle });
    }
}
