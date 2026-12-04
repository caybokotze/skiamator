using System.Globalization;
using System.Text.Json.Nodes;
using Skiamator.Document;
using SkiaSharp;

namespace Skiamator.Rendering;

/// <summary>
/// Brand tokens: colours, fonts and brand facts. Components reference colours as "$primary",
/// "primary", "#2D6BD4", or with an alpha suffix such as "$primary/30" (30% opacity).
/// </summary>
public sealed class Theme
{
    public string Name { get; init; } = "default";
    public Dictionary<string, SKColor> Colors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, FontFamilySpec> Fonts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Brand { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Default props per component for this brand, e.g. { CallToAction: { url: example.com } }. The document's own props win.</summary>
    public Dictionary<string, JsonObject> Components { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The document's props on top of the theme's defaults for a component.</summary>
    public JsonObject? PropsFor(string component, JsonObject? props)
    {
        if (!Components.TryGetValue(component, out var defaults)) return props;
        var merged = (JsonObject)defaults.DeepClone();
        foreach (var (k, v) in props ?? [])
        {
            if (merged.FirstOrDefault(p => p.Key.Equals(k, StringComparison.OrdinalIgnoreCase)).Key is { } same) merged.Remove(same);
            merged[k] = v?.DeepClone();
        }
        return merged;
    }

    public SKColor this[string token] => Color(token);

    public SKColor Color(string? token, SKColor? fallback = null)
    {
        if (TryColor(token, out var c)) return c;
        return fallback ?? SKColors.Magenta; // loud on purpose: unknown tokens should be noticed
    }

    public bool TryColor(string? token, out SKColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var t = token.Trim();
        float alpha = 1;
        var slash = t.LastIndexOf('/');
        if (slash > 0 && float.TryParse(t[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            alpha = Math.Clamp(pct / 100f, 0, 1);
            t = t[..slash];
        }

        if (t.StartsWith('$')) t = t[1..];
        if (Colors.TryGetValue(t, out var named)) color = named;
        else if (!TryParseHex(t, out color))
        {
            if (!SKColor.TryParse(t, out color)) return false;
        }
        if (alpha < 1) color = color.WithAlpha((byte)Math.Round(color.Alpha * alpha));
        return true;
    }

    /// <summary>Parses #RGB, #RRGGBB and CSS-order #RRGGBBAA.</summary>
    public static bool TryParseHex(string s, out SKColor color)
    {
        color = default;
        if (!s.StartsWith('#')) return false;
        var h = s[1..];
        if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
        if (h.Length is not (6 or 8)) return false;
        if (!uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        color = h.Length == 6
            ? new SKColor((byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : new SKColor((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Theme Load(Project project, string nameOrPath, IDictionary<string, string>? palette = null)
    {
        var path = nameOrPath.EndsWith(".yaml") || nameOrPath.EndsWith(".yml")
            ? project.Resolve(nameOrPath)
            : Path.Combine(project.ThemesDir, nameOrPath + ".yaml");
        if (!File.Exists(path)) throw new FileNotFoundException($"Theme '{nameOrPath}' not found at {path}.");

        var tree = YamlJson.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject();
        var theme = new Theme { Name = (string?)tree["name"] ?? Path.GetFileNameWithoutExtension(path) };

        if (tree["colors"] is JsonObject colors)
        {
            foreach (var (k, v) in colors)
            {
                var s = v?.ToString();
                if (s != null && (TryParseHex(s, out var c) || SKColor.TryParse(s, out c))) theme.Colors[k] = c;
            }
        }
        if (palette != null)
        {
            foreach (var (k, v) in palette)
                if (theme.TryColor(v, out var c)) theme.Colors[k] = c;
        }

        if (tree["fonts"] is JsonObject fonts)
        {
            foreach (var (role, spec) in fonts)
            {
                if (spec is not JsonObject so) continue;
                var fam = new FontFamilySpec { Family = (string?)so["family"] ?? role };
                if (so["files"] is JsonObject files)
                    foreach (var (w, f) in files)
                        if (int.TryParse(w, out var weight) && f != null) fam.Files[weight] = project.Resolve(f.ToString());
                theme.Fonts[role] = fam;
            }
        }

        if (tree["brand"] is JsonObject brand)
            foreach (var (k, v) in brand)
                if (v != null) theme.Brand[k] = v.ToString();

        if (tree["components"] is JsonObject components)
            foreach (var (k, v) in components)
                if (v is JsonObject props) theme.Components[k] = props;

        return theme;
    }
}

public sealed class FontFamilySpec
{
    public string Family { get; set; } = "";
    public SortedDictionary<int, string> Files { get; } = new();
}
