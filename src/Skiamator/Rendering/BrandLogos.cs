using System.Collections.Concurrent;
using Skiamator.Document;
using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// Logos of other companies, from assets/logos. The file name is the company name as a slug, so
/// "The Courier Guy" reads the-courier-guy.png. Images are decoded once and shared between threads.
/// </summary>
public sealed class BrandLogos(string folder)
{
    private static readonly ConcurrentDictionary<string, Lazy<SKImage?>> Loaded = new(StringComparer.OrdinalIgnoreCase);

    public SKImage? Get(string? name)
    {
        var slug = OutputFolder.Slug(name);
        if (slug.Length == 0) return null;
        return Loaded.GetOrAdd(Path.Combine(folder, slug + ".png"), file => new Lazy<SKImage?>(() =>
        {
            if (!File.Exists(file)) return null;
            using var encoded = SKImage.FromEncodedData(file);
            return encoded?.ToRasterImage(true);
        })).Value;
    }
}
