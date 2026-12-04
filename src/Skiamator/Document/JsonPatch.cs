using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Skiamator.Document;

/// <summary>One RFC 6902 operation. Edits to a scene document are expressed as a list of these.</summary>
public sealed class PatchOp
{
    [JsonPropertyName("op")] public string Op { get; set; } = "replace";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("from")] public string? From { get; set; }
    [JsonPropertyName("value")] public JsonNode? Value { get; set; }

    public override string ToString() => JsonSerializer.Serialize(this, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

    public static PatchOp Replace(string path, JsonNode? value) => new() { Op = "replace", Path = path, Value = value };
    public static PatchOp Add(string path, JsonNode? value) => new() { Op = "add", Path = path, Value = value };
    public static PatchOp Remove(string path) => new() { Op = "remove", Path = path };
}

/// <summary>
/// Minimal JSON Patch (add, remove, replace, move, copy, test) over System.Text.Json.Nodes.
/// Paths may use a scene id instead of an index: /scenes/intro/duration is the same as /scenes/0/duration.
/// </summary>
public static class JsonPatch
{
    public static JsonObject Apply(JsonObject document, IEnumerable<PatchOp> ops)
    {
        var doc = (JsonObject)document.DeepClone();
        foreach (var op in ops) ApplyOne(doc, op);
        return doc;
    }

    public static List<PatchOp> Parse(JsonNode? node)
    {
        var arr = node as JsonArray ?? (node?["ops"] as JsonArray) ?? throw new JsonException("A patch must be an array of operations.");
        return arr.Deserialize<List<PatchOp>>() ?? [];
    }

    /// <summary>Rewrites /scenes/{id}/... to /scenes/{index}/... so ids work in paths.</summary>
    public static string Normalize(JsonObject doc, string path)
    {
        var parts = Split(path);
        if (parts.Count >= 2 && parts[0] == "scenes" && !int.TryParse(parts[1], out _) && parts[1] != "-")
        {
            if (doc["scenes"] is JsonArray scenes)
            {
                for (int i = 0; i < scenes.Count; i++)
                {
                    if ((string?)scenes[i]?["id"] == parts[1])
                    {
                        parts[1] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        return Join(parts);
                    }
                }
            }
            throw new JsonException($"No scene with id '{parts[1]}' (path {path}).");
        }
        return path;
    }

    private static void ApplyOne(JsonObject doc, PatchOp op)
    {
        var path = Normalize(doc, op.Path);
        switch (op.Op)
        {
            case "add": Add(doc, path, op.Value?.DeepClone()); break;
            case "remove": Remove(doc, path); break;
            case "replace": Remove(doc, path, mustExist: false); Add(doc, path, op.Value?.DeepClone()); break;
            case "move":
            {
                var from = Normalize(doc, op.From ?? throw new JsonException("move needs 'from'"));
                var value = Get(doc, from)?.DeepClone();
                Remove(doc, from);
                Add(doc, path, value);
                break;
            }
            case "copy":
            {
                var from = Normalize(doc, op.From ?? throw new JsonException("copy needs 'from'"));
                Add(doc, path, Get(doc, from)?.DeepClone());
                break;
            }
            case "test":
            {
                var actual = Get(doc, path);
                if (!JsonNode.DeepEquals(actual, op.Value)) throw new JsonException($"test failed at {op.Path}");
                break;
            }
            default: throw new JsonException($"Unknown patch op '{op.Op}'.");
        }
    }

    public static JsonNode? Get(JsonNode root, string path)
    {
        JsonNode? cur = root;
        foreach (var part in Split(path))
        {
            cur = cur switch
            {
                JsonObject o => o[part],
                JsonArray a when int.TryParse(part, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null,
            };
            if (cur is null) return null;
        }
        return cur;
    }

    private static void Add(JsonObject root, string path, JsonNode? value)
    {
        var parts = Split(path);
        if (parts.Count == 0) throw new JsonException("Cannot replace the document root.");
        var parent = EnsureParent(root, parts);
        var last = parts[^1];
        switch (parent)
        {
            case JsonObject o: o[last] = value; break;
            case JsonArray a:
                if (last == "-") a.Add(value);
                else if (int.TryParse(last, out var i) && i >= 0 && i <= a.Count) a.Insert(i, value);
                else throw new JsonException($"Bad array index '{last}' in {path}.");
                break;
            default: throw new JsonException($"Cannot add at {path}.");
        }
    }

    private static void Remove(JsonObject root, string path, bool mustExist = true)
    {
        var parts = Split(path);
        var parent = parts.Count == 1 ? root : Get(root, Join(parts.Take(parts.Count - 1)));
        var last = parts[^1];
        switch (parent)
        {
            case JsonObject o when o.ContainsKey(last): o.Remove(last); return;
            case JsonArray a when int.TryParse(last, out var i) && i >= 0 && i < a.Count: a.RemoveAt(i); return;
        }
        if (mustExist) throw new JsonException($"Nothing to remove at {path}.");
    }

    private static JsonNode EnsureParent(JsonObject root, List<string> parts)
    {
        JsonNode cur = root;
        for (int i = 0; i < parts.Count - 1; i++)
        {
            var part = parts[i];
            JsonNode? next = cur switch
            {
                JsonObject o => o[part],
                JsonArray a when int.TryParse(part, out var idx) && idx >= 0 && idx < a.Count => a[idx],
                _ => throw new JsonException($"Cannot descend into '{part}'."),
            };
            if (next is null)
            {
                if (cur is not JsonObject o2) throw new JsonException($"Missing array element '{part}'.");
                next = new JsonObject();
                o2[part] = next;
            }
            cur = next;
        }
        return cur;
    }

    private static List<string> Split(string path)
    {
        if (string.IsNullOrEmpty(path) || path == "/") return [];
        if (!path.StartsWith('/')) path = "/" + path;
        return path[1..].Split('/').Select(p => p.Replace("~1", "/").Replace("~0", "~")).ToList();
    }

    private static string Join(IEnumerable<string> parts) => "/" + string.Join('/', parts.Select(p => p.Replace("~", "~0").Replace("/", "~1")));
}
