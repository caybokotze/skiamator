using System.Text.Json;
using System.Text.Json.Nodes;

namespace Skiamator.Document;

/// <summary>A scene document as loaded from disk: the canonical JSON tree plus its typed view.</summary>
public sealed class LoadedDocument
{
    public string? FilePath { get; init; }
    public required Project Project { get; init; }
    public required JsonObject Tree { get; init; }
    public required VideoDocument Doc { get; init; }

    public static LoadedDocument Load(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException($"Scene document not found: {full}");
        return FromYaml(File.ReadAllText(full), full);
    }

    public static LoadedDocument FromYaml(string yaml, string? filePath = null, Project? project = null)
    {
        JsonNode? node;
        try { node = YamlJson.Parse(yaml); }
        catch (YamlDotNet.Core.YamlException ex)
        {
            throw new SceneDocumentException("The document is not valid YAML.",
                [new Diagnostic(Severity.Error, $"line {ex.Start.Line}", ex.InnerException?.Message ?? ex.Message)]);
        }
        if (node is not JsonObject tree) throw new SceneDocumentException("The document must be a YAML mapping.", []);
        return FromTree(tree, filePath, project);
    }

    public static LoadedDocument FromTree(JsonObject tree, string? filePath = null, Project? project = null)
    {
        project ??= Project.Find(filePath ?? Directory.GetCurrentDirectory());
        VideoDocument doc;
        try { doc = VideoDocument.FromJson(tree); }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            var where = ex is JsonException je && je.Path != null ? je.Path.TrimStart('$') : "";
            throw new SceneDocumentException("The document does not match the scene format.",
                [new Diagnostic(Severity.Error, where.Replace('.', '/'), ex.Message.Split(". Path:")[0])]);
        }
        return new LoadedDocument { FilePath = filePath, Project = project, Tree = tree, Doc = doc };
    }

    public LoadedDocument WithTree(JsonObject tree) => FromTree(tree, FilePath, Project);

    public string ToYaml() => YamlJson.ToYaml(Tree);

    public void Save(string? path = null)
    {
        var target = path ?? FilePath ?? throw new InvalidOperationException("No file path to save to.");
        File.WriteAllText(target, ToYaml());
    }
}
