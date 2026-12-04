using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Skiamator.Ai;

/// <summary>A typed Jev question: noul (yes/no), choice (pick a key) or score (ordered levels).</summary>
public abstract record JevQuestion(string Instructions)
{
    public abstract JsonObject ToJson();
}

public sealed record JevNoul(string Instructions) : JevQuestion(Instructions)
{
    public override JsonObject ToJson() => new() { ["type"] = "noul", ["instructions"] = Instructions };
}

public sealed record JevChoice(string Instructions, IReadOnlyDictionary<string, string> Criteria) : JevQuestion(Instructions)
{
    public override JsonObject ToJson()
    {
        var c = new JsonObject();
        foreach (var (k, v) in Criteria) c[k] = v;
        return new JsonObject { ["type"] = "choice", ["instructions"] = Instructions, ["criteria"] = c };
    }
}

public sealed record JevScore(string Instructions, IReadOnlyList<string> Levels) : JevQuestion(Instructions)
{
    public override JsonObject ToJson() => new()
    {
        ["type"] = "score", ["instructions"] = Instructions,
        ["criteria"] = new JsonArray(Levels.Select(l => (JsonNode)l).ToArray()),
    };
}

/// <summary>Jev's answer to one question. Unused fields stay null.</summary>
public sealed record JevAnswer(double? Yes, string? Choice, double? Score, double Confidence, JsonNode? Raw);

/// <summary>
/// Client for TypeSafe's Jev decision model through a Decisions API. Defaults to OpenRouter
/// (POST https://openrouter.ai/api/alpha/decisions). Configure with:
///   JEV_API_KEY (or OPENROUTER_API_KEY), JEV_BASE_URL, JEV_MODEL (default typesafe/jev-1.13).
/// Jev returns typed answers with probabilities, never prose; Skiamator's code decides what to do with them.
/// </summary>
public sealed class JevClient(HttpClient http, string apiKey, string endpoint, string model)
{
    public string Model { get; } = model;

    public static JevClient? FromEnvironment(HttpClient? http = null)
    {
        var key = Environment.GetEnvironmentVariable("JEV_API_KEY") ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) return null;
        var baseUrl = (Environment.GetEnvironmentVariable("JEV_BASE_URL") ?? "https://openrouter.ai/api/alpha").TrimEnd('/');
        var endpoint = baseUrl.EndsWith("/decisions") ? baseUrl : baseUrl + "/decisions";
        var model = Environment.GetEnvironmentVariable("JEV_MODEL") ?? "typesafe/jev-1.13";
        return new JevClient(http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, key, endpoint, model);
    }

    public async Task<IReadOnlyDictionary<string, JevAnswer>> DecideAsync(JsonNode state, IReadOnlyDictionary<string, JevQuestion> questions, CancellationToken ct = default)
    {
        var qs = new JsonObject();
        foreach (var (k, q) in questions) qs[k] = q.ToJson();
        var body = new JsonObject { ["model"] = Model, ["state"] = state.DeepClone(), ["questions"] = qs };

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var res = await http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Jev error {(int)res.StatusCode}: {text}");

        var json = JsonNode.Parse(text);
        var answers = json?["answers"] as JsonObject ?? json?["data"]?["answers"] as JsonObject
            ?? throw new InvalidOperationException("Jev response had no answers: " + text[..Math.Min(400, text.Length)]);
        var result = new Dictionary<string, JevAnswer>();
        foreach (var (key, node) in answers) result[key] = Parse(node);
        return result;
    }

    /// <summary>Lenient parsing: field names differ slightly between providers.</summary>
    public static JevAnswer Parse(JsonNode? node)
    {
        double? Num(params string[] names)
        {
            foreach (var n in names)
                if (node?[n] is JsonValue v && v.TryGetValue<double>(out var d)) return d;
            return null;
        }
        string? Str(params string[] names)
        {
            foreach (var n in names)
                if (node?[n] is JsonValue v && v.TryGetValue<string>(out var s)) return s;
            return null;
        }
        if (node is JsonValue raw && raw.TryGetValue<double>(out var only)) return new JevAnswer(only, null, null, Math.Max(only, 1 - only), node);

        var yes = Num("noul", "yes", "probability", "p");
        var choice = Str("choice", "answer", "selected");
        var score = Num("score", "level", "expected", "value");
        var confidence = Num("confidence") ?? (yes is { } y ? Math.Max(y, 1 - y) : null);
        if (confidence == null && choice != null && node?["probabilities"]?[choice] is JsonValue pv && pv.TryGetValue<double>(out var pc)) confidence = pc;
        return new JevAnswer(yes, choice, score, confidence ?? 0, node);
    }
}
