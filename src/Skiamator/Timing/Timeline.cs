using System.Text.RegularExpressions;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Rendering;

namespace Skiamator.Timing;

/// <summary>A component placed on the timeline.</summary>
public sealed class TimelineEntry
{
    public required int Index { get; init; }
    public required string Id { get; init; }
    public required SceneSpec Spec { get; init; }
    public required Component Component { get; init; }
    public required ulong Seed { get; init; }
    public required int Start { get; init; }
    public required int Frames { get; init; }
    /// <summary>Frames this scene overlaps with the next one (the outgoing transition).</summary>
    public int OutOverlap { get; set; }
    public TransitionSpec? Out { get; set; }
    public Component? Background { get; init; }
    public ulong BackgroundSeed { get; init; }
    /// <summary>Recorded narration of this scene.</summary>
    public VoiceClip? Voice { get; init; }
    public int End => Start + Frames;
}

public sealed class LayerEntry
{
    public required string Id { get; init; }
    public required Component Component { get; init; }
    public required ulong Seed { get; init; }
}

/// <summary>
/// Resolves a document into frame-exact placements. Scenes play in sequence; a transition makes the
/// next scene start before the current one ends, so lengthening one scene shifts the rest automatically.
/// </summary>
public sealed class Timeline
{
    public required LoadedDocument Source { get; init; }
    public required Theme Theme { get; init; }
    public required FontBook Fonts { get; init; }
    public required LogoArt? Logo { get; init; }
    public required BrandLogos Brands { get; init; }
    public required double Fps { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    /// <summary>Virtual canvas size: the short side is 1080 units.</summary>
    public required float VirtualW { get; init; }
    public required float VirtualH { get; init; }
    public required IReadOnlyList<TimelineEntry> Entries { get; init; }
    public required LayerEntry? Background { get; init; }
    public required IReadOnlyList<LayerEntry> Overlays { get; init; }
    public required Diagnostics Diagnostics { get; init; }
    public int TotalFrames => Entries.Count == 0 ? 1 : Entries[^1].End;
    public double DurationSeconds => TotalFrames / Fps;

    public static readonly HashSet<string> TransitionTypes = new(StringComparer.OrdinalIgnoreCase)
    { "cut", "crossfade", "fadeThrough", "slide", "push", "wipe", "iris", "zoom", "dissolve", "blur" };

    public static Timeline Build(LoadedDocument source, ComponentRegistry? registry = null, Theme? theme = null)
    {
        registry ??= ComponentRegistry.Default;
        var doc = source.Doc;
        var diags = new Diagnostics();
        var fps = doc.Format.Fps > 0 ? doc.Format.Fps : 30;
        if (doc.Format.Width < 16 || doc.Format.Height < 16) diags.Error("/format", "Width and height must be at least 16 pixels.");
        if (doc.Format.Width % 2 != 0 || doc.Format.Height % 2 != 0) diags.Warn("/format", "H.264 needs even dimensions; the encoder will pad by one pixel.");

        theme ??= LoadTheme(source, diags);
        var fonts = new FontBook(theme);
        LogoArt? logo = null;
        if (theme.Brand.TryGetValue("logo", out var logoPath)) logo = LogoArt.Load(source.Project.Resolve(logoPath));

        var shortSide = Math.Min(doc.Format.Width, doc.Format.Height);
        var vw = doc.Format.Width * 1080f / shortSide;
        var vh = doc.Format.Height * 1080f / shortSide;

        // ---- validate ids
        var seen = new HashSet<string>();
        for (int i = 0; i < doc.Scenes.Count; i++)
        {
            var s = doc.Scenes[i];
            if (string.IsNullOrWhiteSpace(s.Id)) { s.Id = $"scene-{i + 1}"; diags.Warn($"/scenes/{i}/id", $"Missing id; using '{s.Id}'."); }
            else if (!Regex.IsMatch(s.Id, "^[a-z0-9][a-z0-9-]*$")) diags.Warn($"/scenes/{i}/id", $"Ids should be kebab-case (got '{s.Id}').");
            if (!seen.Add(s.Id)) diags.Error($"/scenes/{i}/id", $"Duplicate scene id '{s.Id}'.");
            if (string.IsNullOrWhiteSpace(s.Use) || s.Use.Equals("auto", StringComparison.OrdinalIgnoreCase))
                diags.Error($"/scenes/{i}/use", "No component chosen. Run 'skiamator decide' or set 'use'.");
        }
        if (doc.Scenes.Count == 0) diags.Error("/scenes", "The video has no scenes.");

        // ---- create components and durations
        var comps = new List<(SceneSpec Spec, Component Comp, int Frames, Component? Bg, ulong Seed, string? Voice, double VoiceSeconds)>();
        for (int i = 0; i < doc.Scenes.Count; i++)
        {
            var s = doc.Scenes[i];
            var path = $"/scenes/{i}";
            var comp = string.IsNullOrWhiteSpace(s.Use) || s.Use.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? new Components.Library.Placeholder { Message = $"Scene '{s.Id}' has no component yet" }
                : registry.Create(s.Use, theme.PropsFor(s.Use, s.Props), path, diags) ?? (Component)new Components.Library.Placeholder { Message = $"Unknown component '{s.Use}'" };
            double seconds = ResolveDuration(s, comp, fps, path, diags);
            var voice = VoiceFile(source, s);
            double voiceSeconds = 0;
            if (voice != null)
            {
                try { voiceSeconds = VoiceClip.WavSeconds(voice); }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { diags.Error(path + "/narration", ex.Message); voice = null; }
            }
            if (voice != null)
            {
                var need = doc.Audio!.VoiceDelay.ToSeconds(fps) + voiceSeconds + doc.Audio.VoiceTail.ToSeconds(fps);
                if (s.Duration is null or { IsAuto: true }) seconds = Math.Max(s.Duration is null ? seconds : comp.MinDuration, need);
                else if (seconds < need - 0.05) diags.Warn(path + "/duration", $"The voice line needs {need:0.0}s, but the scene is {seconds:0.0}s long.");
            }
            else if (doc.Audio?.Voice != null && !string.IsNullOrWhiteSpace(s.Narration))
                diags.Warn(path + "/narration", $"No recording for '{s.Id}'. Run 'skiamator voice'.");
            var frames = Math.Max(1, (int)Math.Round(seconds * fps));
            Component? bg = null;
            if (s.Background is { } bgSpec) bg = registry.Create(bgSpec.Use, theme.PropsFor(bgSpec.Use, bgSpec.Props), path + "/background", diags);
            comps.Add((s, comp, frames, bg, Seeds.For(doc.Seed, s.Id), voice, voiceSeconds));
        }

        // ---- place on the timeline
        var entries = new List<TimelineEntry>();
        int cursor = 0;
        for (int i = 0; i < comps.Count; i++)
        {
            var (spec, comp, frames, bg, seed, voice, voiceSeconds) = comps[i];
            var entry = new TimelineEntry
            {
                Index = i, Id = spec.Id, Spec = spec, Component = comp, Seed = seed, Start = cursor, Frames = frames,
                Background = bg, BackgroundSeed = Seeds.Mix(seed, "background"),
                Voice = voice == null ? null : new VoiceClip(voice, cursor / fps + doc.Audio!.VoiceDelay.ToSeconds(fps), voiceSeconds),
            };
            if (i < comps.Count - 1)
            {
                var tr = spec.Transition ?? doc.Defaults.Transition;
                if (tr != null)
                {
                    if (!TransitionTypes.Contains(tr.Type)) diags.Warn($"/scenes/{i}/transition/type", $"Unknown transition '{tr.Type}'. Known: {string.Join(", ", TransitionTypes)}.");
                    var want = tr.Type.Equals("cut", StringComparison.OrdinalIgnoreCase) ? 0 : tr.Length.ToFrames(fps);
                    var max = Math.Min(frames, comps[i + 1].Frames) / 2;
                    entry.OutOverlap = Math.Clamp(want, 0, max);
                    if (want > max) diags.Info($"/scenes/{i}/transition/length", $"Transition shortened to {entry.OutOverlap} frames to fit the neighbouring scenes.");
                    entry.Out = tr;
                }
            }
            entries.Add(entry);
            cursor = entry.Start + entry.Frames - entry.OutOverlap;
        }

        LayerEntry? background = null;
        if (doc.Background is { } bgs && registry.Create(bgs.Use, theme.PropsFor(bgs.Use, bgs.Props), "/background", diags) is { } bgc)
            background = new LayerEntry { Id = bgs.Id ?? "background", Component = bgc, Seed = Seeds.For(doc.Seed, bgs.Id ?? "background") };

        var overlays = new List<LayerEntry>();
        for (int i = 0; i < doc.Overlays.Count; i++)
        {
            var o = doc.Overlays[i];
            if (registry.Create(o.Use, theme.PropsFor(o.Use, o.Props), $"/overlays/{i}", diags) is { } oc)
                overlays.Add(new LayerEntry { Id = o.Id ?? $"overlay-{i + 1}", Component = oc, Seed = Seeds.For(doc.Seed, o.Id ?? $"overlay-{i + 1}") });
        }

        var tl = new Timeline
        {
            Source = source, Theme = theme, Fonts = fonts, Logo = logo, Brands = new BrandLogos(Path.Combine(source.Project.AssetsDir, "logos")), Fps = fps,
            Width = doc.Format.Width, Height = doc.Format.Height, VirtualW = vw, VirtualH = vh,
            Entries = entries, Background = background, Overlays = overlays, Diagnostics = diags,
        };

        // ---- let components precompute
        foreach (var e in entries)
        {
            Prepare(tl, e.Component, e.Id, e.Seed, e.Frames / fps, diags, $"/scenes/{e.Index}");
            if (e.Background != null) Prepare(tl, e.Background, e.Id + "/background", e.BackgroundSeed, e.Frames / fps, diags, $"/scenes/{e.Index}/background");
        }
        if (background != null) Prepare(tl, background.Component, background.Id, background.Seed, tl.DurationSeconds, diags, "/background");
        foreach (var o in overlays) Prepare(tl, o.Component, o.Id, o.Seed, tl.DurationSeconds, diags, "/overlays");
        return tl;
    }

    private static void Prepare(Timeline tl, Component c, string id, ulong seed, double duration, Diagnostics diags, string path)
    {
        try
        {
            c.Prepare(new PrepareContext
            {
                Id = id, Seed = seed, Duration = duration, W = tl.VirtualW, H = tl.VirtualH,
                Theme = tl.Theme, Fonts = tl.Fonts, Project = tl.Source.Project,
            });
        }
        catch (Exception ex) { diags.Error(path, $"{c.GetType().Name}.Prepare failed: {ex.Message}"); }
    }

    private static Theme LoadTheme(LoadedDocument source, Diagnostics diags)
    {
        try { return Theme.Load(source.Project, source.Doc.Theme, source.Doc.Palette); }
        catch (Exception ex)
        {
            diags.Error("/theme", ex.Message);
            return new Theme { Name = "fallback" };
        }
    }

    public static double ResolveDuration(SceneSpec s, Component comp, double fps, string path, Diagnostics diags)
    {
        if (s.Duration is not { } d) return comp.DefaultDuration;
        if (d.IsAuto)
        {
            if (string.IsNullOrWhiteSpace(s.Narration)) return comp.DefaultDuration;
            return Math.Max(comp.MinDuration, NarrationSeconds(s.Narration) + 0.9);
        }
        var secs = d.ToSeconds(fps);
        if (secs < comp.MinDuration * 0.6)
            diags.Warn(path + "/duration", $"{secs:0.##}s is short for {comp.GetType().Name}; it reads best at {comp.MinDuration:0.#}s or more.");
        return Math.Max(1 / fps, secs);
    }

    /// <summary>The recording of a scene's narration, or null when there is none.</summary>
    private static string? VoiceFile(LoadedDocument source, SceneSpec s)
    {
        if (source.Doc.Audio?.Voice is not { Length: > 0 } folder || string.IsNullOrWhiteSpace(s.Narration)) return null;
        var file = Path.Combine(source.Project.Resolve(folder), s.Id + ".wav");
        return File.Exists(file) ? file : null;
    }

    /// <summary>Rough voice-over length at a natural 2.6 words per second.</summary>
    public static double NarrationSeconds(string text)
    {
        var words = text.Split((char[])[' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Length;
        return words / 2.6;
    }

    /// <summary>The scene(s) visible at a frame. During a transition both are returned with the blend progress.</summary>
    public (TimelineEntry? A, TimelineEntry? B, float Progress) At(int frame)
    {
        TimelineEntry? a = null, b = null;
        foreach (var e in Entries)
        {
            if (frame < e.Start) break;
            if (frame < e.End)
            {
                if (a == null) a = e; else { b = e; break; }
            }
        }
        if (a != null && b != null && a.OutOverlap > 0)
            return (a, b, M.Clamp01((frame - b.Start + 0.5f) / a.OutOverlap));
        return (a ?? (Entries.Count > 0 ? Entries[^1] : null), null, 0);
    }

    public TimelineEntry? Find(string id) => Entries.FirstOrDefault(e => e.Id == id);
}
