using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Skiamator.Ai;

/// <summary>
/// Minimal Anthropic Messages API client with forced tool use, so the model returns structured JSON
/// (a scene document or a patch) instead of prose. Configure with ANTHROPIC_API_KEY and optionally SKIAMATOR_MODEL.
/// </summary>
public sealed class AnthropicClient(HttpClient http, string apiKey, string model)
{
    public string Model { get; } = model;

    public static AnthropicClient? FromEnvironment(HttpClient? http = null)
    {
        var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key)) return null;
        var model = Environment.GetEnvironmentVariable("SKIAMATOR_MODEL") ?? "claude-sonnet-5-5";
        return new AnthropicClient(http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) }, key, model);
    }

    /// <summary>Sends one request and returns the input of the forced tool call.</summary>
    public async Task<JsonObject> CallToolAsync(string system, IEnumerable<(string Role, string Text)> messages, string toolName,
        string toolDescription, JsonObject inputSchema, int maxTokens = 16000, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["model"] = Model,
            ["max_tokens"] = maxTokens,
            ["system"] = system,
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Text }).ToArray()),
            ["tools"] = new JsonArray(new JsonObject
            {
                ["name"] = toolName,
                ["description"] = toolDescription,
                ["input_schema"] = inputSchema.DeepClone(),
            }),
            ["tool_choice"] = new JsonObject { ["type"] = "tool", ["name"] = toolName },
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var res = await http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"Anthropic API error {(int)res.StatusCode}: {text}");

        var json = JsonNode.Parse(text) as JsonObject ?? throw new InvalidOperationException("Empty response from the Anthropic API.");
        foreach (var block in json["content"] as JsonArray ?? [])
            if ((string?)block?["type"] == "tool_use" && (string?)block?["name"] == toolName && block?["input"] is JsonObject input)
                return input;
        throw new InvalidOperationException("The model did not return the expected tool call. Raw response: " + text[..Math.Min(text.Length, 600)]);
    }
}
