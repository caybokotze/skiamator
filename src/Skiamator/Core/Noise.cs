namespace Skiamator;

/// <summary>
/// Seeded 3D simplex noise (after Stefan Gustavson). Deterministic for a given seed,
/// used for flow fields, jitter and organic motion.
/// </summary>
public sealed class Noise
{
    private static readonly int[][] Grad3 =
    [
        [1, 1, 0], [-1, 1, 0], [1, -1, 0], [-1, -1, 0],
        [1, 0, 1], [-1, 0, 1], [1, 0, -1], [-1, 0, -1],
        [0, 1, 1], [0, -1, 1], [0, 1, -1], [0, -1, -1],
    ];

    private readonly short[] _perm = new short[512];
    private readonly short[] _permMod12 = new short[512];

    public Noise(ulong seed)
    {
        var p = new short[256];
        for (short i = 0; i < 256; i++) p[i] = i;
        var rng = new Rng(seed);
        for (int i = 255; i > 0; i--)
        {
            int j = rng.Int(i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }
        for (int i = 0; i < 512; i++)
        {
            _perm[i] = p[i & 255];
            _permMod12[i] = (short)(_perm[i] % 12);
        }
    }

    private const float F3 = 1f / 3f;
    private const float G3 = 1f / 6f;

    private static int FastFloor(float x) => x > 0 ? (int)x : (int)x - 1;

    private static float Dot(int[] g, float x, float y, float z) => g[0] * x + g[1] * y + g[2] * z;

    /// <summary>Simplex noise in roughly [-1, 1].</summary>
    public float Sample(float xin, float yin, float zin)
    {
        float n0, n1, n2, n3;
        float s = (xin + yin + zin) * F3;
        int i = FastFloor(xin + s), j = FastFloor(yin + s), k = FastFloor(zin + s);
        float t = (i + j + k) * G3;
        float x0 = xin - (i - t), y0 = yin - (j - t), z0 = zin - (k - t);

        int i1, j1, k1, i2, j2, k2;
        if (x0 >= y0)
        {
            if (y0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
            else if (x0 >= z0) { i1 = 1; j1 = 0; k1 = 0; i2 = 1; j2 = 0; k2 = 1; }
            else { i1 = 0; j1 = 0; k1 = 1; i2 = 1; j2 = 0; k2 = 1; }
        }
        else
        {
            if (y0 < z0) { i1 = 0; j1 = 0; k1 = 1; i2 = 0; j2 = 1; k2 = 1; }
            else if (x0 < z0) { i1 = 0; j1 = 1; k1 = 0; i2 = 0; j2 = 1; k2 = 1; }
            else { i1 = 0; j1 = 1; k1 = 0; i2 = 1; j2 = 1; k2 = 0; }
        }

        float x1 = x0 - i1 + G3, y1 = y0 - j1 + G3, z1 = z0 - k1 + G3;
        float x2 = x0 - i2 + 2f * G3, y2 = y0 - j2 + 2f * G3, z2 = z0 - k2 + 2f * G3;
        float x3 = x0 - 1f + 3f * G3, y3 = y0 - 1f + 3f * G3, z3 = z0 - 1f + 3f * G3;

        int ii = i & 255, jj = j & 255, kk = k & 255;
        int gi0 = _permMod12[ii + _perm[jj + _perm[kk]]];
        int gi1 = _permMod12[ii + i1 + _perm[jj + j1 + _perm[kk + k1]]];
        int gi2 = _permMod12[ii + i2 + _perm[jj + j2 + _perm[kk + k2]]];
        int gi3 = _permMod12[ii + 1 + _perm[jj + 1 + _perm[kk + 1]]];

        float t0 = 0.6f - x0 * x0 - y0 * y0 - z0 * z0;
        if (t0 < 0) n0 = 0; else { t0 *= t0; n0 = t0 * t0 * Dot(Grad3[gi0], x0, y0, z0); }
        float t1 = 0.6f - x1 * x1 - y1 * y1 - z1 * z1;
        if (t1 < 0) n1 = 0; else { t1 *= t1; n1 = t1 * t1 * Dot(Grad3[gi1], x1, y1, z1); }
        float t2 = 0.6f - x2 * x2 - y2 * y2 - z2 * z2;
        if (t2 < 0) n2 = 0; else { t2 *= t2; n2 = t2 * t2 * Dot(Grad3[gi2], x2, y2, z2); }
        float t3 = 0.6f - x3 * x3 - y3 * y3 - z3 * z3;
        if (t3 < 0) n3 = 0; else { t3 *= t3; n3 = t3 * t3 * Dot(Grad3[gi3], x3, y3, z3); }

        return 32f * (n0 + n1 + n2 + n3);
    }

    /// <summary>Fractal (fBm) noise.</summary>
    public float Fbm(float x, float y, float z, int octaves = 3, float lacunarity = 2f, float gain = 0.5f)
    {
        float sum = 0, amp = 1, norm = 0;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * Sample(x, y, z);
            norm += amp;
            amp *= gain;
            x *= lacunarity; y *= lacunarity; z *= lacunarity;
        }
        return sum / norm;
    }

    /// <summary>Divergence-free 2D flow (curl of the noise field) at (x, y) and time z.</summary>
    public (float X, float Y) Curl(float x, float y, float z, int octaves = 1)
    {
        const float e = 0.01f;
        float n1 = Fbm(x, y + e, z, octaves), n2 = Fbm(x, y - e, z, octaves);
        float n3 = Fbm(x + e, y, z, octaves), n4 = Fbm(x - e, y, z, octaves);
        float dx = (n1 - n2) / (2 * e);
        float dy = (n3 - n4) / (2 * e);
        return (dx, -dy);
    }
}
