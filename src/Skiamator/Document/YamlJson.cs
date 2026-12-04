using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Skiamator.Document;

/// <summary>
/// Converts between YAML text and a JSON tree. The JSON tree (JsonNode) is the canonical in-memory
/// form of a scene document: patches apply to it, the typed model is read from it, and it is written
/// back as readable YAML.
/// </summary>
public static class YamlJson
{
    public static JsonNode? Parse(string yaml)
    {
        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        stream.Load(reader);
        if (stream.Documents.Count == 0) return null;
        return Convert(stream.Documents[0].RootNode);
    }

    private static JsonNode? Convert(YamlNode node) => node switch
    {
        YamlMappingNode map => ConvertMap(map),
        YamlSequenceNode seq => new JsonArray(seq.Children.Select(Convert).ToArray()),
        YamlScalarNode scalar => ConvertScalar(scalar),
        _ => null,
    };

    private static JsonObject ConvertMap(YamlMappingNode map)
    {
        var obj = new JsonObject();
        foreach (var (k, v) in map.Children)
        {
            var key = (k as YamlScalarNode)?.Value ?? k.ToString() ?? "";
            obj[key] = Convert(v);
        }
        return obj;
    }

    private static JsonNode? ConvertScalar(YamlScalarNode scalar)
    {
        var value = scalar.Value ?? "";
        if (scalar.Style != ScalarStyle.Plain) return JsonValue.Create(value);

        switch (value)
        {
            case "" or "~" or "null" or "Null" or "NULL": return null;
            case "true" or "True" or "TRUE": return JsonValue.Create(true);
            case "false" or "False" or "FALSE": return JsonValue.Create(false);
        }

        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) && !value.StartsWith('+'))
            return JsonValue.Create(l);
        if (LooksNumeric(value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            return JsonValue.Create(d);
        return JsonValue.Create(value);
    }

    private static bool LooksNumeric(string v)
    {
        if (v.Length == 0) return false;
        var c = v[0];
        if (!(char.IsDigit(c) || c == '-' || c == '.')) return false;
        foreach (var ch in v)
            if (!(char.IsDigit(ch) || ch is '.' or '-' or '+' or 'e' or 'E')) return false;
        return true;
    }

    // ------------------------------------------------------------------ writing

    public static string ToYaml(JsonNode? node)
    {
        var sb = new StringBuilder();
        if (node is JsonObject obj) WriteObjectBody(sb, obj, 0, topLevel: true);
        else sb.Append(Scalar(node)).Append('\n');
        return sb.ToString();
    }

    private const int FlowLimit = 78;

    private static void WriteObjectBody(StringBuilder sb, JsonObject obj, int indent, bool topLevel = false)
    {
        bool first = true;
        foreach (var (key, value) in obj)
        {
            // A blank line between top-level sections and between top-level list items keeps documents readable.
            if (topLevel && !first && (value is JsonObject { Count: > 0 } && !IsFlowable(value) || value is JsonArray { Count: > 0 } && !IsFlowable(value)))
                sb.Append('\n');
            first = false;
            sb.Append(' ', indent).Append(Key(key)).Append(':');
            WriteValueAfterKey(sb, value, indent, topLevel && key == "scenes");
        }
    }

    private static void WriteValueAfterKey(StringBuilder sb, JsonNode? value, int indent, bool spaceItems = false)
    {
        switch (value)
        {
            case JsonObject { Count: 0 }: sb.Append(" {}\n"); break;
            case JsonArray { Count: 0 }: sb.Append(" []\n"); break;
            case JsonObject o when IsFlowable(o): sb.Append(' ').Append(Flow(o)).Append('\n'); break;
            case JsonArray a when IsFlowable(a): sb.Append(' ').Append(Flow(a)).Append('\n'); break;
            case JsonObject o:
                sb.Append('\n');
                WriteObjectBody(sb, o, indent + 2);
                break;
            case JsonArray a:
                sb.Append('\n');
                WriteArrayBody(sb, a, indent + 2, spaceItems);
                break;
            default:
                sb.Append(' ').Append(Scalar(value)).Append('\n');
                break;
        }
    }

    private static void WriteArrayBody(StringBuilder sb, JsonArray arr, int indent, bool spaceItems)
    {
        for (int i = 0; i < arr.Count; i++)
        {
            var item = arr[i];
            if (spaceItems && i > 0) sb.Append('\n');
            sb.Append(' ', indent).Append("- ");
            if (item is JsonObject o && o.Count > 0 && !IsFlowable(o))
            {
                bool firstKey = true;
                foreach (var (key, value) in o)
                {
                    if (!firstKey) sb.Append(' ', indent + 2);
                    firstKey = false;
                    sb.Append(Key(key)).Append(':');
                    WriteValueAfterKey(sb, value, indent + 2);
                }
            }
            else if (item is JsonArray a && a.Count > 0 && !IsFlowable(a))
            {
                sb.Append('\n');
                WriteArrayBody(sb, a, indent + 2, false);
            }
            else
            {
                sb.Append(item switch
                {
                    JsonObject o2 => o2.Count == 0 ? "{}" : Flow(o2),
                    JsonArray a2 => a2.Count == 0 ? "[]" : Flow(a2),
                    _ => Scalar(item),
                }).Append('\n');
            }
        }
    }

    private static bool IsFlowable(JsonNode node)
    {
        if (node is JsonObject o)
        {
            if (o.Count > 5) return false;
            if (o.Any(kv => kv.Value is JsonObject or JsonArray)) return false;
            return Flow(o).Length <= FlowLimit;
        }
        if (node is JsonArray a)
        {
            if (a.Any(v => v is JsonObject or JsonArray)) return false;
            return Flow(a).Length <= FlowLimit;
        }
        return true;
    }

    private static string Flow(JsonObject o) =>
        "{ " + string.Join(", ", o.Select(kv => $"{Key(kv.Key)}: {Scalar(kv.Value, inFlow: true)}")) + " }";

    private static string Flow(JsonArray a) =>
        "[" + string.Join(", ", a.Select(v => Scalar(v, inFlow: true))) + "]";

    private static string Key(string key) => IsPlainSafe(key, false) ? key : Quote(key);

    private static string Scalar(JsonNode? node, bool inFlow = false)
    {
        if (node is null) return "null";
        if (node is JsonValue)
        {
            switch (node.GetValueKind())
            {
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                case JsonValueKind.Null: return "null";
                case JsonValueKind.Number: return node.ToJsonString();
                case JsonValueKind.String:
                    var s = node.GetValue<string>() ?? "";
                    return IsPlainSafe(s, inFlow) ? s : Quote(s);
            }
        }
        return Quote(node.ToJsonString());
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    { "true", "false", "null", "~", "yes", "no", "on", "off", "y", "n" };

    private static bool IsPlainSafe(string s, bool inFlow)
    {
        if (s.Length == 0 || s.Length > 200) return false;
        if (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1])) return false;
        if ("-?:,[]{}#&*!|>'\"%@`".Contains(s[0])) return false;
        if (s.Contains(": ") || s.Contains(" #") || s.EndsWith(':')) return false;
        if (s.Contains('\n') || s.Contains('\t') || s.Contains('\r')) return false;
        if (inFlow && (s.Contains(',') || s.Contains('[') || s.Contains(']') || s.Contains('{') || s.Contains('}') || s.Contains('?') || s.Contains(':'))) return false;
        if (Reserved.Contains(s)) return false;
        if (LooksNumeric(s)) return false;
        return true;
    }

    private static string Quote(string s) => JsonSerializer.Serialize(s, QuoteOptions);

    private static readonly JsonSerializerOptions QuoteOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
