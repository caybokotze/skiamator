using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Timing;

namespace Skiamator.Ai;

/// <summary>
/// Fills in decisions the document leaves open, such as "use: auto" or "transition: { type: auto }".
/// Uses Jev when configured (typed choice with calibrated confidence), otherwise keyword heuristics.
/// Every decision is recorded under the scene's "decided" key so people can see and override it.
/// </summary>
public sealed class SceneDecider(JevClient? jev, ComponentRegistry registry, double threshold = 0.55)
{
    public sealed record Decision(string SceneId, string Field, string Value, string By, double Confidence);

    public async Task<(JsonObject Tree, List<Decision> Decisions)> DecideAsync(JsonObject tree, CancellationToken ct = default)
    {
        var doc = (JsonObject)tree.DeepClone();
        var decisions = new List<Decision>();
        var scenes = doc["scenes"] as JsonArray ?? [];
        var components = registry.All.Where(c => c.Kind == "scene" && c.Name != "Placeholder").ToList();
        var criteria = components.ToDictionary(c => c.Name, c => c.Description);
        var transitions = new Dictionary<string, string>
        {
            ["crossfade"] = "Soft blend. Calm, works almost everywhere.",
            ["dissolve"] = "Noise-edged dissolve with a glowing edge. Good between related feature scenes.",
            ["wipe"] = "A bar sweeps across. Energetic, good for a change of topic.",
            ["slide"] = "The next scene slides over. Feels like turning a page.",
            ["push"] = "The next scene pushes the old one out. Strong forward motion.",
            ["zoom"] = "Scale and fade. Good into or out of a big statement.",
            ["fadeThrough"] = "Dip through a colour. Use between big sections, intro or outro.",
            ["iris"] = "Circle opens from the centre. Playful, use sparingly.",
            ["blur"] = "Blur out, blur in. Dreamy and soft.",
            ["cut"] = "Hard cut. Punchy, rhythmic.",
        };

        for (int i = 0; i < scenes.Count; i++)
        {
            if (scenes[i] is not JsonObject scene) continue;
            if (scene["locked"] is JsonValue lv && lv.TryGetValue<bool>(out var locked) && locked) continue;
            var id = (string?)scene["id"] ?? $"scene-{i + 1}";
            var use = (string?)scene["use"];
            var state = new JsonObject
            {
                ["intent"] = (string?)scene["intent"],
                ["narration"] = (string?)scene["narration"],
                ["position"] = $"scene {i + 1} of {scenes.Count}",
                ["previous"] = i > 0 ? (string?)scenes[i - 1]?["use"] : null,
                ["next"] = i < scenes.Count - 1 ? (string?)scenes[i + 1]?["use"] : null,
            };

            if (string.IsNullOrWhiteSpace(use) || use.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                var (value, by, conf) = await ChooseAsync(state, "Which scene component presents this scene best?", criteria, Heuristic(scene, components), ct);
                scene["use"] = value;
                Record(scene, "use", by, conf);
                decisions.Add(new(id, "use", value, by, conf));
            }

            if (i < scenes.Count - 1 && scene["transition"] is JsonObject tr && ((string?)tr["type"])?.Equals("auto", StringComparison.OrdinalIgnoreCase) == true)
            {
                var (value, by, conf) = await ChooseAsync(state, "Which transition should lead from this scene into the next?", transitions, ("crossfade", 0.5), ct);
                tr["type"] = value;
                Record(scene, "transition", by, conf);
                decisions.Add(new(id, "transition", value, by, conf));
            }
        }
        return (doc, decisions);
    }

    private async Task<(string Value, string By, double Confidence)> ChooseAsync(JsonObject state, string instructions,
        IReadOnlyDictionary<string, string> criteria, (string Value, double Score) fallback, CancellationToken ct)
    {
        if (jev != null)
        {
            var answers = await jev.DecideAsync(state, new Dictionary<string, JevQuestion> { ["pick"] = new JevChoice(instructions, criteria) }, ct);
            var a = answers["pick"];
            if (a.Choice != null && criteria.ContainsKey(a.Choice) && a.Confidence >= threshold)
                return (a.Choice, ModelTag(jev.Model), Math.Round(a.Confidence, 2));
            // Not confident enough: fall through to the heuristic, but keep Jev's confidence visible.
            return (fallback.Value, $"heuristic (jev {a.Confidence:0.00})", Math.Round(fallback.Score, 2));
        }
        return (fallback.Value, "heuristic", Math.Round(fallback.Score, 2));
    }

    private static string ModelTag(string model) => model.Contains('/') ? model[(model.IndexOf('/') + 1)..] : model;

    private static void Record(JsonObject scene, string field, string by, double confidence)
    {
        var decided = scene["decided"] as JsonObject ?? new JsonObject();
        decided[field] = new JsonObject { ["by"] = by, ["p"] = confidence };
        scene["decided"] = decided;
    }

    /// <summary>Keyword overlap between the scene's intent/narration and each component's description and keywords.</summary>
    public static (string Value, double Score) Heuristic(JsonObject scene, IReadOnlyList<ComponentInfo> components)
    {
        var text = $"{scene["intent"]} {scene["narration"]} {scene["id"]}".ToLowerInvariant();
        var words = Tokens(text);
        (string, double) best = ("Statement", 0.2);
        foreach (var c in components)
        {
            var vocab = Tokens($"{c.Name} {c.Meta.Keywords} {c.Meta.Keywords} {c.Description}".ToLowerInvariant());
            if (vocab.Count == 0) continue;
            var hits = words.Count(w => vocab.Contains(w));
            var score = hits / Math.Sqrt(words.Count + 1);
            if (score > best.Item2) best = (c.Name, score);
        }
        return (best.Item1, Math.Min(0.95, best.Item2));
    }

    private static HashSet<string> Tokens(string s) =>
        Regex.Matches(s, "[a-z][a-z0-9-]{2,}").Select(m => m.Value).Where(w => !Stop.Contains(w)).ToHashSet();

    private static readonly HashSet<string> Stop = ["the", "and", "for", "with", "that", "this", "from", "into", "then", "are", "its", "our", "your", "one", "each", "all", "how", "what", "scene", "show", "shows"];
}

/// <summary>
/// Routes an edit request. Timing changes ("make the intro slower") become deterministic patches
/// without calling an LLM; transition names are applied directly; everything else goes to the Director.
/// </summary>
public sealed class EditRouter(JevClient? jev, Director? director, ComponentRegistry registry, double threshold = 0.55)
{
    public sealed record EditPlan(List<PatchOp> Ops, string Route, string Explanation);

    private static readonly double[] Factors = [1.15, 1.35, 1.7];

    public async Task<EditPlan> PlanAsync(LoadedDocument doc, string instruction, CancellationToken ct = default)
    {
        var scenes = doc.Doc.Scenes;
        string kind; string target; bool longer; int amount; string by;

        if (jev != null)
        {
            var targets = new Dictionary<string, string> { ["all"] = "The whole video or every scene" };
            foreach (var s in scenes) targets[s.Id] = $"{s.Use}: {s.Intent ?? s.Id}";
            var answers = await jev.DecideAsync(new JsonObject { ["request"] = instruction }, new Dictionary<string, JevQuestion>
            {
                ["target"] = new JevChoice("Which scene does this request refer to?", targets),
                ["kind"] = new JevChoice("What kind of change is requested?", new Dictionary<string, string>
                {
                    ["timing"] = "Make something longer, shorter, faster or slower",
                    ["transition"] = "Change how one scene moves into the next",
                    ["content"] = "Change words, data, colours or what a scene shows",
                    ["structure"] = "Add, remove or reorder scenes",
                }),
                ["longer"] = new JevNoul("Does the request ask for more time (slower or longer)?"),
                ["amount"] = new JevScore("How big is the requested change?", ["slightly", "noticeably", "a lot"]),
            }, ct);
            var k = answers["kind"]; var tg = answers["target"];
            if (k.Confidence < threshold || tg.Confidence < threshold) return await ToDirector(doc, instruction, $"jev unsure (kind {k.Confidence:0.00}, target {tg.Confidence:0.00})", ct);
            kind = k.Choice ?? "content"; target = tg.Choice ?? "all";
            longer = (answers["longer"].Yes ?? 0.5) >= 0.5;
            amount = (int)Math.Clamp(Math.Round(answers["amount"].Score ?? 1), 0, 2);
            by = jev.Model;
        }
        else
        {
            (kind, target, longer, amount) = Heuristic(instruction, scenes);
            by = "heuristic";
        }

        var targetScenes = target == "all" ? scenes.Where(s => !s.Locked).ToList() : scenes.Where(s => s.Id == target).ToList();
        if (targetScenes.Count == 1 && targetScenes[0].Locked)
            return new EditPlan([], "refused", $"Scene '{target}' is locked. Unlock it in the document to edit it.");

        if (kind == "timing" && targetScenes.Count > 0)
        {
            var factor = longer ? Factors[amount] : 1 / Factors[amount];
            var ops = new List<PatchOp>();
            foreach (var s in targetScenes)
            {
                var comp = registry.Create(s.Use, s.Props, "", new Diagnostics());
                if (comp == null) continue;
                var current = Timeline.ResolveDuration(s, comp, doc.Doc.Format.Fps, "", new Diagnostics());
                var next = Math.Round(Math.Max(comp.MinDuration * 0.6, current * factor), 2);
                ops.Add(PatchOp.Replace($"/scenes/{s.Id}/duration", JsonValue.Create(next.ToString("0.##", CultureInfo.InvariantCulture) + "s")));
            }
            return new EditPlan(ops, $"timing ({by})", $"{(longer ? "Lengthened" : "Shortened")} {string.Join(", ", targetScenes.Select(s => s.Id))} by ×{factor:0.##}. Animations stretch to fit.");
        }

        if (kind == "transition")
        {
            var type = Timeline.TransitionTypes.FirstOrDefault(t => Regex.IsMatch(instruction, $"\\b{Regex.Escape(t)}\\b", RegexOptions.IgnoreCase));
            if (type != null)
            {
                var ops = target == "all"
                    ? new List<PatchOp> { PatchOp.Replace("/defaults/transition", new JsonObject { ["type"] = type, ["length"] = "0.7s" }) }
                    : targetScenes.Select(s => PatchOp.Replace($"/scenes/{s.Id}/transition", new JsonObject { ["type"] = type, ["length"] = "0.7s" })).ToList();
                return new EditPlan(ops, $"transition ({by})", $"Set the transition to {type}.");
            }
        }

        return await ToDirector(doc, instruction, $"{kind} ({by})", ct);
    }

    private async Task<EditPlan> ToDirector(LoadedDocument doc, string instruction, string why, CancellationToken ct)
    {
        if (director == null)
            return new EditPlan([], "unavailable", $"This edit needs the LLM director ({why}). Set ANTHROPIC_API_KEY, or edit the YAML directly.");
        var ops = await director.ProposeEditAsync(doc, instruction, ct);
        return new EditPlan(ops, $"llm ({why})", "Patch proposed by the director.");
    }

    public static (string Kind, string Target, bool Longer, int Amount) Heuristic(string instruction, IReadOnlyList<SceneSpec> scenes)
    {
        var s = instruction.ToLowerInvariant();
        var longer = Regex.IsMatch(s, "\\b(slower|longer|more time|linger|stretch|hold)\\b");
        var shorter = Regex.IsMatch(s, "\\b(faster|shorter|quicker|snappier|speed up|tighter|less time)\\b");
        var amount = Regex.IsMatch(s, "\\b(a bit|slightly|a little|tad)\\b") ? 0 : Regex.IsMatch(s, "\\b(much|a lot|way|twice|double)\\b") ? 2 : 1;
        var kind = longer || shorter ? "timing"
            : Timeline.TransitionTypes.Any(t => s.Contains(t.ToLowerInvariant())) || s.Contains("transition") ? "transition"
            : Regex.IsMatch(s, "\\b(add|remove|delete|reorder|move|swap|insert)\\b.*\\bscene") ? "structure" : "content";

        string target = "all";
        foreach (var sc in scenes)
        {
            if (Regex.IsMatch(s, $"\\b{Regex.Escape(sc.Id.ToLowerInvariant())}\\b") || s.Contains(sc.Use.ToLowerInvariant())) { target = sc.Id; break; }
        }
        if (target == "all" && scenes.Count > 0)
        {
            if (Regex.IsMatch(s, "\\b(intro|opening|first scene|opener|start)\\b")) target = scenes[0].Id;
            else if (Regex.IsMatch(s, "\\b(outro|ending|last scene|closing|end)\\b")) target = scenes[^1].Id;
        }
        return (kind, target, longer || !shorter, amount);
    }
}
