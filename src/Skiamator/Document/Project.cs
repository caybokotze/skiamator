using System.Text.Json.Nodes;

namespace Skiamator.Document;

/// <summary>
/// The Skiamator project folder: the nearest ancestor that contains skiamator.json.
/// Themes, fonts and other assets resolve relative to it.
/// </summary>
public sealed class Project
{
    public string Root { get; }
    public string ThemesDir { get; }
    public string AssetsDir { get; }
    public string OutputDir { get; }
    public string Ffmpeg { get; }

    private Project(string root, JsonObject? config)
    {
        Root = root;
        ThemesDir = Path.Combine(root, (string?)config?["themes"] ?? "themes");
        AssetsDir = Path.Combine(root, (string?)config?["assets"] ?? "assets");
        OutputDir = Path.Combine(root, (string?)config?["output"] ?? "out");
        Ffmpeg = Environment.GetEnvironmentVariable("SKIAMATOR_FFMPEG") ?? (string?)config?["ffmpeg"] ?? "ffmpeg";
    }

    public string Resolve(string relativeOrAbsolute) =>
        Path.IsPathRooted(relativeOrAbsolute) ? relativeOrAbsolute : Path.GetFullPath(Path.Combine(Root, relativeOrAbsolute));

    public static Project Find(string startPath)
    {
        var dir = Directory.Exists(startPath) ? new DirectoryInfo(startPath) : new FileInfo(startPath).Directory;
        for (var d = dir; d != null; d = d.Parent)
        {
            var marker = Path.Combine(d.FullName, "skiamator.json");
            if (File.Exists(marker))
            {
                JsonObject? config = null;
                try { config = JsonNode.Parse(File.ReadAllText(marker), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip }) as JsonObject; }
                catch { /* an unreadable config falls back to defaults */ }
                return new Project(d.FullName, config);
            }
        }
        // No marker: treat the parent of the file's folder (or the folder itself) as the root.
        var fallback = dir?.Parent?.FullName ?? dir?.FullName ?? Directory.GetCurrentDirectory();
        return new Project(fallback, null);
    }
}
