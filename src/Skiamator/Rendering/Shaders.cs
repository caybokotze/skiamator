using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// GPU-style effects written in SkSL (Skia's shading language). They also run on the CPU raster
/// backend, so renders are identical with or without a GPU. Compiled once, shared by all threads.
/// </summary>
public static class Shaders
{
    private const string NoiseLib = """
        float hash21(float2 p) {
            p = fract(p * float2(234.34, 435.345));
            p += dot(p, p + 34.23);
            return fract(p.x * p.y);
        }
        float vnoise(float2 p) {
            float2 i = floor(p);
            float2 f = fract(p);
            float a = hash21(i);
            float b = hash21(i + float2(1, 0));
            float c = hash21(i + float2(0, 1));
            float d = hash21(i + float2(1, 1));
            float2 u = f * f * (3 - 2 * f);
            return mix(mix(a, b, u.x), mix(c, d, u.x), u.y);
        }
        float fbm(float2 p) {
            float s = 0;
            float amp = 0.5;
            for (int i = 0; i < 4; i++) {
                s += amp * vnoise(p);
                p = p * 2.03 + float2(17.1, 9.2);
                amp *= 0.5;
            }
            return s;
        }
        """;

    /// <summary>Noise-edged dissolve between two images with a brand-coloured glow on the edge.</summary>
    public const string DissolveSksl = """
        uniform shader a;
        uniform shader b;
        uniform float progress;
        uniform float2 resolution;
        uniform float seed;
        uniform half4 glow;
        """ + NoiseLib + """
        half4 main(float2 xy) {
            float2 uv = xy / resolution.y + float2(seed, seed * 0.37);
            float n = fbm(uv * 2.4);
            float edge = 0.09;
            float t = progress * (1 + 2 * edge) - edge;
            float m = smoothstep(t - edge, t + edge, n);
            half4 ca = a.eval(xy);
            half4 cb = b.eval(xy);
            half4 col = mix(cb, ca, m);
            float rim = 1 - abs(m - 0.5) * 2;
            float strength = 1 - abs(progress * 2 - 1);
            // Blend, do not add: added light turns white on a light background.
            col.rgb = mix(col.rgb, glow.rgb * col.a, rim * 0.38 * strength);
            return col;
        }
        """;

    /// <summary>Slow, layered aurora for dark backgrounds. Rendered at low resolution and scaled up.</summary>
    public const string AuroraSksl = """
        uniform float2 resolution;
        uniform float time;
        uniform float seed;
        uniform half4 base;
        uniform half4 tint1;
        uniform half4 tint2;
        uniform float intensity;
        """ + NoiseLib + """
        half4 main(float2 xy) {
            float2 uv = xy / resolution;
            float2 p = xy / resolution.y + float2(seed, seed * 1.7);
            float n1 = fbm(p * 1.4 + float2(time * 0.045, -time * 0.03));
            float n2 = fbm(p * 2.2 + float2(-time * 0.035, time * 0.05) + n1 * 1.3);
            half3 col = base.rgb;
            col = mix(col, tint1.rgb, smoothstep(0.38, 0.78, n2) * 0.85 * intensity);
            col = mix(col, tint2.rgb, smoothstep(0.55, 0.9, n1) * 0.45 * intensity * (1.1 - uv.y * 0.6));
            float v = smoothstep(1.25, 0.15, length((uv - float2(0.5, 0.42)) * float2(1.2, 1.0)));
            col *= 0.72 + 0.28 * v;
            return half4(col, 1);
        }
        """;

    private static readonly Lazy<SKRuntimeEffect?> DissolveEffect = new(() => Compile(DissolveSksl));
    private static readonly Lazy<SKRuntimeEffect?> AuroraEffect = new(() => Compile(AuroraSksl));

    public static string? LastError { get; private set; }

    private static SKRuntimeEffect? Compile(string sksl)
    {
        var effect = SKRuntimeEffect.CreateShader(sksl, out var errors);
        if (effect == null) LastError = errors;
        return effect;
    }

    public static bool Available => DissolveEffect.Value != null && AuroraEffect.Value != null;

    public static float[] Color(SKColor c) => [c.Red / 255f, c.Green / 255f, c.Blue / 255f, c.Alpha / 255f];

    public static SKShader? Dissolve(SKShader a, SKShader b, float progress, float width, float height, float seed, SKColor glow)
    {
        var effect = DissolveEffect.Value;
        if (effect == null) return null;
        var uniforms = new SKRuntimeEffectUniforms(effect)
        {
            ["progress"] = progress,
            ["resolution"] = new[] { width, height },
            ["seed"] = seed,
            ["glow"] = Color(glow),
        };
        var children = new SKRuntimeEffectChildren(effect) { ["a"] = a, ["b"] = b };
        return effect.ToShader(uniforms, children);
    }

    public static SKShader? Aurora(float width, float height, float time, float seed, SKColor baseColor, SKColor tint1, SKColor tint2, float intensity)
    {
        var effect = AuroraEffect.Value;
        if (effect == null) return null;
        var uniforms = new SKRuntimeEffectUniforms(effect)
        {
            ["resolution"] = new[] { width, height },
            ["time"] = time,
            ["seed"] = seed,
            ["base"] = Color(baseColor),
            ["tint1"] = Color(tint1),
            ["tint2"] = Color(tint2),
            ["intensity"] = intensity,
        };
        return effect.ToShader(uniforms);
    }
}
