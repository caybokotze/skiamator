using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Skiamator.Document;

/// <summary>
/// Where the files of one video go: <c>out/TITLE-ASPECT/</c>. The name comes from the document's title,
/// so a person can tell the videos apart without opening them. The MP4 has the same name as its folder,
/// so it still describes itself after someone copies or sends it. A document in a subfolder of <c>videos/</c>
/// writes to the same subfolder of <c>out/</c>, so shared clips stay apart from the finished videos.
/// </summary>
public sealed class OutputFolder
{
    private const int MaxTitle = 70;

    /// <summary>Folder name, e.g. <c>acme-inventory-one-stock-record-16x9</c>.</summary>
    public string Name { get; }
    public string Path { get; }
    private readonly LoadedDocument _doc;

    private OutputFolder(LoadedDocument doc, string name)
    {
        _doc = doc;
        Name = name;
        Path = System.IO.Path.Combine(doc.Project.OutputDir, Group(doc), name);
    }

    public static OutputFolder For(LoadedDocument doc)
    {
        var d = doc.Doc;
        var title = Slug(d.Title);
        if (title.Length == 0) title = Slug(d.Video);
        if (title.Length == 0) title = "untitled";
        return new OutputFolder(doc, $"{title}-{Aspect(d.Format.Width, d.Format.Height)}");
    }

    /// <summary>The document's subfolder of <c>videos/</c>, e.g. <c>shared</c>. Empty at the top level or outside <c>videos/</c>.</summary>
    private static string Group(LoadedDocument doc)
    {
        if (doc.FilePath == null) return "";
        var videos = System.IO.Path.Combine(doc.Project.Root, "videos");
        var group = System.IO.Path.GetRelativePath(videos, System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(doc.FilePath))!);
        var outside = group == ".." || group.StartsWith(".." + System.IO.Path.DirectorySeparatorChar) || System.IO.Path.IsPathRooted(group);
        return group == "." || outside ? "" : group;
    }

    /// <summary>The finished video.</summary>
    public string Video => In(Name + ".mp4");
    public string Poster => In("poster.png");
    /// <summary>Subtitles from the narration. It has the name of the video, so players find it.</summary>
    public string Subtitles => In(Name + ".srt");
    /// <summary>Copy of the document that made the finished video.</summary>
    public string Document => In("video.yaml");
    public string Info => In("info.json");
    /// <summary>Partial or scaled renders. They never replace the finished video.</summary>
    public string Draft(string label) => In("drafts", $"{Name}-{label}.mp4");
    /// <summary>Stills and contact sheets.</summary>
    public string Review(string file) => In("review", file);

    private string In(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>Path of the source document, relative to the project when possible, with forward slashes.</summary>
    public static string SourceOf(LoadedDocument doc, string file) =>
        System.IO.Path.GetRelativePath(doc.Project.Root, System.IO.Path.GetFullPath(file)).Replace('\\', '/');

    /// <summary>Returns the document that owns this folder when it is not <paramref name="source"/>, else null.</summary>
    public string? OtherOwner(string source)
    {
        if (!File.Exists(Info)) return null;
        try
        {
            var owner = (string?)JsonNode.Parse(File.ReadAllText(Info))?["source"];
            return owner == null || string.Equals(owner, source, StringComparison.OrdinalIgnoreCase) ? null : owner;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Writes the copy of the document and info.json beside a finished video.</summary>
    public void WriteRecord(string sourceFile, string sourceText, double seconds, DateTimeOffset renderedAt)
    {
        var d = _doc.Doc;
        Directory.CreateDirectory(Path);
        File.WriteAllText(Document, sourceText);
        var info = new JsonObject
        {
            ["title"] = d.Title ?? d.Video,
            ["description"] = d.Description,
            ["video"] = d.Video,
            ["source"] = SourceOf(_doc, sourceFile),
            ["file"] = Name + ".mp4",
            ["seconds"] = Math.Round(seconds, 2),
            ["width"] = d.Format.Width,
            ["height"] = d.Format.Height,
            ["fps"] = d.Format.Fps,
            ["scenes"] = new JsonArray([.. d.Scenes.Select(s => (JsonNode?)s.Id)]),
            ["renderedAt"] = renderedAt.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        };
        File.WriteAllText(Info, info.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }) + "\n");
    }

    /// <summary>Lower-case words joined by hyphens. Long text stops at a whole word.</summary>
    public static string Slug(string? text)
    {
        var sb = new StringBuilder();
        foreach (var c in text ?? "")
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (c is '\'' or '\u2019') continue;
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().TrimEnd('-');
        if (slug.Length <= MaxTitle) return slug;
        var cut = slug.LastIndexOf('-', MaxTitle);
        return slug[..(cut > 0 ? cut : MaxTitle)];
    }

    /// <summary>Aspect ratio for a file name, e.g. 16x9, 9x16 or 1x1. Unusual sizes give the size itself.</summary>
    public static string Aspect(int width, int height)
    {
        int a = width, b = height;
        while (b != 0) (a, b) = (b, a % b);
        if (a == 0) return $"{width}x{height}";
        int w = width / a, h = height / a;
        return w > 32 || h > 32 ? $"{width}x{height}" : $"{w}x{h}";
    }
}
