using System.Text.Json;
using System.Text.Json.Nodes;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Timing;

namespace Skiamator.Ai;

/// <summary>
/// The LLM side of authoring. It turns a brief into a scene document and turns edit requests into
/// JSON patches. It never writes rendering code: it fills in the document using the registered components.
/// </summary>
public sealed class Director(AnthropicClient llm, ComponentRegistry registry)
{
    public sealed record CreateOptions
    {
        public string Name { get; init; } = "video";
        public int Width { get; init; } = 1920;
        public int Height { get; init; } = 1080;
        public double Fps { get; init; } = 30;
        public string Theme { get; init; } = "default";
        /// <summary>Extra product or brand knowledge (the file from --context).</summary>
        public string? Context { get; init; }
        /// <summary>Target length in seconds (a guide, not a hard rule).</summary>
        public double? TargetSeconds { get; init; }
    }

    public async Task<JsonObject> CreateAsync(string brief, CreateOptions options, Project project, CancellationToken ct = default)
    {
        var system = SystemPrompt(options.Context);
        var user = $"""
            Write a new scene document for this brief.

            Brief: {brief}

            Use video name "{options.Name}", format {options.Width}x{options.Height} at {options.Fps} fps, theme "{options.Theme}".
            {(options.TargetSeconds is { } s ? $"Aim for about {s:0} seconds in total." : "Choose a length that suits the brief (usually 30 to 90 seconds).")}
            """;
        var messages = new List<(string, string)> { ("user", user) };
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var tree = await llm.CallToolAsync(system, messages, "write_video", "Write the complete scene document.", DocumentSchema(), 16000, ct);
            var diags = Validate(tree, project);
            if (!diags.HasErrors) return tree;
            messages.Add(("assistant", "Here is the document:\n" + tree.ToJsonString()));
            messages.Add(("user", "The document has problems. Fix them and call write_video again with the full corrected document:\n" +
                string.Join('\n', diags.Where(d => d.Severity != Severity.Info).Select(d => "- " + d))));
        }
        throw new InvalidOperationException("The model could not produce a valid document after three attempts.");
    }

    public async Task<List<PatchOp>> ProposeEditAsync(LoadedDocument doc, string instruction, CancellationToken ct = default)
    {
        var system = SystemPrompt(null) + """

            You are editing an existing document. Return the smallest JSON Patch (RFC 6902) that does what the user asks.
            Paths may use scene ids, e.g. /scenes/intro/duration or /scenes/hook/props/lines/0.
            Never touch a scene whose "locked" is true, and never change "locked" itself.
            Keep everything the user did not ask about exactly as it is.
            """;
        var user = $"Current document (YAML):\n```yaml\n{doc.ToYaml()}```\n\nRequest: {instruction}";
        var messages = new List<(string, string)> { ("user", user) };
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var result = await llm.CallToolAsync(system, messages, "patch_video", "Apply a minimal JSON Patch to the document.", PatchSchema(), 8000, ct);
            var ops = JsonPatch.Parse(result["ops"]);
            var problems = EditGuard.Check(doc.Tree, ops);
            JsonObject? patched = null;
            if (problems.Count == 0)
            {
                try { patched = JsonPatch.Apply(doc.Tree, ops); }
                catch (JsonException ex) { problems.Add(ex.Message); }
            }
            if (patched != null)
            {
                var diags = Validate(patched, doc.Project);
                problems.AddRange(diags.Where(d => d.Severity == Severity.Error).Select(d => d.ToString()));
            }
            if (problems.Count == 0) return ops;
            messages.Add(("assistant", "Patch: " + result.ToJsonString()));
            messages.Add(("user", "That patch cannot be applied:\n" + string.Join('\n', problems.Select(p => "- " + p)) + "\nCall patch_video again with a corrected patch."));
        }
        throw new InvalidOperationException("The model could not produce a valid patch after three attempts.");
    }

    public Diagnostics Validate(JsonObject tree, Project project)
    {
        try
        {
            var loaded = LoadedDocument.FromTree(tree, null, project);
            return Timeline.Build(loaded, registry).Diagnostics;
        }
        catch (SceneDocumentException ex)
        {
            var d = new Diagnostics();
            d.AddRange(ex.Diagnostics.Count > 0 ? ex.Diagnostics : [new Diagnostic(Severity.Error, "/", ex.Message)]);
            return d;
        }
    }

    private string SystemPrompt(string? context) => $$"""
        You are the director of Skiamator, a motion graphics engine where videos are YAML scene documents.
        You write and edit documents; components (C# code) do the drawing. You can only use the components listed below.

        Document rules:
        - Top level: video, title, format {width, height, fps}, theme, seed, background, defaults {transition}, scenes.
        - title names the output folder. Say what the video is about in 4 to 9 plain words, e.g. "Acme Inventory: every channel sells from one stock record".
        - Each scene: id (unique, kebab-case), use (component name), intent (one sentence: what the scene must communicate),
          optional narration (voice-over line), optional duration (e.g. 6s; omit to use the component default; "auto" fits the narration),
          props (only props the component lists; omit props to keep good defaults), optional transition into the next scene
          {type: crossfade|fadeThrough|slide|push|wipe|iris|zoom|dissolve|blur|cut, length: 0.6s}.
        - Colours are theme tokens such as $primary, $navy, $ink, $green, $amber, optionally with opacity like $primary/30.
        - Keep on-screen text short. Headlines read best under 8 words. Wrap accent words in *asterisks* where a prop says so.
        - Only state facts that the brief or the product context supports. Demo data must look clearly illustrative.
        - A strong structure: brand opener, hook (the problem), promise (statement), 3 to 6 feature scenes, proof or integrations, call to action.

        Components:
        {{registry.Describe("scene")}}
        Backgrounds (for the top-level background or a scene background):
        {{registry.Describe("background")}}
        {{(context != null ? "Product and brand context:\n" + context : "")}}
        """;

    private JsonObject DocumentSchema()
    {
        var sceneNames = registry.All.Where(c => c.Kind == "scene" && c.Name != "Placeholder").Select(c => (JsonNode)c.Name).ToArray();
        var bgNames = registry.All.Where(c => c.Kind == "background").Select(c => (JsonNode)c.Name).ToArray();
        var transition = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["type"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Timeline.TransitionTypes.Select(t => (JsonNode)t).ToArray()) },
                ["length"] = new JsonObject { ["type"] = "string" },
                ["direction"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("left", "right", "up", "down") },
            },
            ["required"] = new JsonArray("type"),
        };
        var layer = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["use"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(bgNames) },
                ["props"] = new JsonObject { ["type"] = "object" },
            },
            ["required"] = new JsonArray("use"),
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["video"] = new JsonObject { ["type"] = "string" },
                ["title"] = new JsonObject { ["type"] = "string" },
                ["format"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["width"] = new JsonObject { ["type"] = "integer" }, ["height"] = new JsonObject { ["type"] = "integer" }, ["fps"] = new JsonObject { ["type"] = "number" },
                    },
                },
                ["theme"] = new JsonObject { ["type"] = "string" },
                ["seed"] = new JsonObject { ["type"] = "integer" },
                ["background"] = layer.DeepClone(),
                ["defaults"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["transition"] = transition.DeepClone() } },
                ["scenes"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["id"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[a-z0-9][a-z0-9-]*$" },
                            ["use"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(sceneNames) },
                            ["intent"] = new JsonObject { ["type"] = "string" },
                            ["narration"] = new JsonObject { ["type"] = "string" },
                            ["duration"] = new JsonObject { ["type"] = "string" },
                            ["props"] = new JsonObject { ["type"] = "object" },
                            ["transition"] = transition.DeepClone(),
                            ["background"] = layer.DeepClone(),
                        },
                        ["required"] = new JsonArray("id", "use", "intent"),
                    },
                },
            },
            ["required"] = new JsonArray("video", "format", "theme", "scenes"),
        };
    }

    private static JsonObject PatchSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["summary"] = new JsonObject { ["type"] = "string", ["description"] = "One sentence describing the change." },
            ["ops"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("add", "remove", "replace", "move", "copy") },
                        ["path"] = new JsonObject { ["type"] = "string" },
                        ["from"] = new JsonObject { ["type"] = "string" },
                        ["value"] = new JsonObject(),
                    },
                    ["required"] = new JsonArray("op", "path"),
                },
            },
        },
        ["required"] = new JsonArray("ops"),
    };
}

/// <summary>Refuses automated patches that would modify locked scenes.</summary>
public static class EditGuard
{
    public static List<string> Check(JsonObject tree, IEnumerable<PatchOp> ops)
    {
        var problems = new List<string>();
        var scenes = tree["scenes"] as JsonArray ?? [];
        foreach (var op in ops)
        {
            foreach (var path in new[] { op.Path, op.From }.Where(p => p != null))
            {
                string normalized;
                try { normalized = JsonPatch.Normalize(tree, path!); }
                catch (JsonException ex) { problems.Add(ex.Message); continue; }
                var parts = normalized.TrimStart('/').Split('/');
                if (parts.Length >= 2 && parts[0] == "scenes" && int.TryParse(parts[1], out var i) && i < scenes.Count)
                {
                    var scene = scenes[i];
                    if (scene?["locked"] is JsonValue v && v.TryGetValue<bool>(out var locked) && locked)
                        problems.Add($"Scene '{(string?)scene["id"]}' is locked; '{op.Op} {op.Path}' is not allowed.");
                    if (parts.Length >= 3 && parts[2] == "locked")
                        problems.Add($"Automated edits may not change the locked flag ({op.Path}).");
                }
            }
        }
        return problems;
    }
}
