using System.Text;

namespace Skiamator;

/// <summary>
/// Deterministic random numbers (SplitMix64). Never use System.Random in components:
/// every frame must be reproducible from the document seed alone.
/// </summary>
public struct Rng
{
    private ulong _state;

    public Rng(ulong seed) => _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;

    public ulong NextULong()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>Uniform in [0, 1).</summary>
    public double NextDouble() => (NextULong() >> 11) * (1.0 / (1UL << 53));

    public float NextFloat() => (float)NextDouble();

    public float Range(float min, float max) => min + (max - min) * NextFloat();

    public double Range(double min, double max) => min + (max - min) * NextDouble();

    public int Int(int maxExclusive) => maxExclusive <= 0 ? 0 : (int)(NextULong() % (ulong)maxExclusive);

    public int Int(int min, int maxExclusive) => min + Int(maxExclusive - min);

    public bool Chance(double p) => NextDouble() < p;

    public float Sign() => NextULong() % 2 == 0 ? -1f : 1f;

    public T Pick<T>(IReadOnlyList<T> items) => items[Int(items.Count)];

    public double Gaussian()
    {
        var u1 = 1.0 - NextDouble();
        var u2 = NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    public void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Int(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}

/// <summary>
/// Seed derivation. Each node gets its own seed from (video seed, node id), so editing or adding
/// one scene never reshuffles the randomness of another.
/// </summary>
public static class Seeds
{
    public static ulong For(ulong videoSeed, string nodeId) => Mix(videoSeed, nodeId);

    public static ulong Mix(ulong seed, string salt)
    {
        ulong h = 14695981039346656037UL ^ seed;
        foreach (var b in Encoding.UTF8.GetBytes(salt))
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        // Final avalanche so similar ids give unrelated seeds.
        h ^= h >> 33; h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33; h *= 0xC4CEB9FE1A85EC53UL;
        h ^= h >> 33;
        return h;
    }

    public static ulong Mix(ulong seed, int salt) => Mix(seed, salt.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
