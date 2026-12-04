using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Skiamator.Document;

/// <summary>
/// Writes <c>out/INDEX.md</c>, a list of every video in the output folder. Finished videos come first,
/// then one section per subfolder, such as <c>shared</c>. It reads the files on disk, so it is correct
/// after someone moves or deletes a folder.
/// </summary>
public static class OutputIndex
{
    private sealed record Row(string Group, string Title, double? Seconds, DateTimeOffset Date, string? Source, string Link);

    /// <summary>Writes the index and returns its path.</summary>
    public static string Write(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var rows = Directory.GetFiles(outputDir, "*.mp4", SearchOption.AllDirectories)
            .Select(f => Read(outputDir, f)).OfType<Row>().ToList();
        var sb = new StringBuilder("# Videos\n\nSkiamator writes this file after each full render. Run `skiamator index` after you move or delete a folder.\n");
        foreach (var group in rows.GroupBy(r => r.Group).OrderBy(g => g.Key switch { "" => 0, "shared" => 1, _ => 2 }).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append($"\n## {(group.Key == "" ? "Finished videos" : char.ToUpperInvariant(group.Key[0]) + group.Key[1..])}\n\n");
            sb.Append("| Video | Length | Rendered | Source |\n|---|---|---|---|\n");
            foreach (var r in group.OrderByDescending(r => r.Date).ThenBy(r => r.Link, StringComparer.Ordinal))
            {
                var length = r.Seconds is { } s ? TimeSpan.FromSeconds(Math.Round(s)).ToString(@"m\:ss", CultureInfo.InvariantCulture) : "-";
                var date = r.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                sb.Append($"| [{r.Title.Replace("|", "\\|")}]({r.Link}) | {length} | {date} | {(r.Source == null ? "-" : $"`{r.Source}`")} |\n");
            }
        }
        var path = Path.Combine(outputDir, "INDEX.md");
        File.WriteAllText(path, sb.ToString());
        return path;
    }

    private static Row? Read(string outputDir, string file)
    {
        var parts = Path.GetRelativePath(outputDir, file).Split(Path.DirectorySeparatorChar);
        // Loose files have no folder of their own, and drafts and review files are not finished.
        if (parts.Length < 2 || parts[..^1].Any(p => p is "drafts" or "review")) return null;
        var group = string.Join('/', parts[..^2]);
        var link = string.Join('/', parts.Select(Uri.EscapeDataString));
        var info = ReadInfo(Path.Combine(Path.GetDirectoryName(file)!, "info.json"));
        try
        {
            if (info != null && (string?)info["file"] == parts[^1])
            {
                var aspect = OutputFolder.Aspect((int?)info["width"] ?? 0, (int?)info["height"] ?? 0);
                var date = DateTimeOffset.Parse((string?)info["renderedAt"] ?? "", CultureInfo.InvariantCulture);
                return new Row(group, $"{(string?)info["title"]} ({aspect})", (double?)info["seconds"], date, (string?)info["source"], link);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException) { /* list it by file name */ }
        // Another cut that someone put beside the finished video, or a file that Skiamator did not render.
        return new Row(group, Path.GetFileNameWithoutExtension(file), null, File.GetLastWriteTime(file), null, link);
    }

    private static JsonObject? ReadInfo(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (JsonException) { return null; }
    }
}
