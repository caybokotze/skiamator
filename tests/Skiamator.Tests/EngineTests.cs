using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Skiamator.Ai;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Rendering;
using Skiamator.Timing;
using Xunit;

namespace Skiamator.Tests;

internal static class Repo
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "skiamator.json"))) return d.FullName;
        throw new InvalidOperationException("skiamator.json not found above the test output folder.");
    }

    public static LoadedDocument FromYaml(string yaml) =>
        LoadedDocument.FromYaml(yaml, Path.Combine(Root, "videos", "test.yaml"));

    /// <summary>A small complete video with every kind of layer.</summary>
    public static LoadedDocument Sample(int width = 1920, int height = 1080) => FromYaml($$"""
        video: sample
        title: "Sample: one video with every kind of layer"
        format: { width: {{width}}, height: {{height}}, fps: 30 }
        theme: default
        seed: 11
        background: { use: SoftBackground }
        overlays: [{ use: Watermark }]
        defaults:
          transition: { type: dissolve, length: 0.6s }
        scenes:
          - id: intro
            use: LogoReveal
            background: { use: AuroraBackground }
            locked: true
          - id: hook
            use: Statement
            intent: Name the problem.
          - id: points
            use: BulletReveal
            intent: List the benefits.
            background: { use: FlowField }
          - id: outro
            use: CallToAction
        """);
}

public class TimelineTests
{
    private const string Yaml = """
        video: t
        format: { width: 640, height: 360, fps: 30 }
        theme: default
        defaults:
          transition: { type: crossfade, length: 0.5s }
        scenes:
          - id: a
            use: TitleCard
            duration: 2s
          - id: b
            use: TitleCard
            duration: 3s
            transition: { type: cut }
          - id: c
            use: TitleCard
            duration: 1s
        """;

    [Fact]
    public void TransitionsOverlapAndCutsDoNot()
    {
        var tl = Timeline.Build(Repo.FromYaml(Yaml));
        Assert.False(tl.Diagnostics.HasErrors, string.Join("\n", tl.Diagnostics));
        Assert.Equal(0, tl.Entries[0].Start);
        Assert.Equal(15, tl.Entries[0].OutOverlap);
        Assert.Equal(45, tl.Entries[1].Start);           // 60 frames - 15 overlap
        Assert.Equal(0, tl.Entries[1].OutOverlap);       // cut
        Assert.Equal(135, tl.Entries[2].Start);
        Assert.Equal(165, tl.TotalFrames);
    }

    [Fact]
    public void LengtheningOneSceneShiftsTheRest()
    {
        var doc = Repo.FromYaml(Yaml);
        var patched = doc.WithTree(JsonPatch.Apply(doc.Tree, [PatchOp.Replace("/scenes/a/duration", "4s")]));
        var tl = Timeline.Build(patched);
        Assert.Equal(105, tl.Entries[1].Start);
    }

    [Fact]
    public void AtReturnsBothScenesDuringATransition()
    {
        var tl = Timeline.Build(Repo.FromYaml(Yaml));
        var (a, b, p) = tl.At(50);
        Assert.Equal("a", a!.Id);
        Assert.Equal("b", b!.Id);
        Assert.InRange(p, 0, 1);
        Assert.Null(tl.At(70).B);
    }

    [Fact]
    public void AutoDurationFollowsNarration()
    {
        var doc = Repo.FromYaml("""
            video: t
            scenes:
              - id: a
                use: TitleCard
                duration: auto
                narration: one two three four five six seven eight nine ten eleven twelve thirteen
            """);
        var tl = Timeline.Build(doc);
        Assert.InRange(tl.Entries[0].Frames / tl.Fps, 5.5, 6.5);
    }

    [Fact]
    public void ReportsUnknownComponentsAndProps()
    {
        var tl = Timeline.Build(Repo.FromYaml("""
            video: t
            scenes:
              - id: a
                use: Statment
              - id: b
                use: Statement
                props: { colour: red }
            """));
        Assert.Contains(tl.Diagnostics, d => d.Severity == Severity.Error && d.Message.Contains("Did you mean 'Statement'"));
        Assert.Contains(tl.Diagnostics, d => d.Severity == Severity.Warning && d.Path.EndsWith("colour"));
    }
}

public class ComponentTests
{
    public static IEnumerable<object[]> AllComponents() => ComponentRegistry.Default.All.Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(AllComponents))]
    public void RendersAcrossItsDurationWithoutErrors(string name)
    {
        var kind = ComponentRegistry.Default.TryGet(name, out var info) ? info.Kind : "scene";
        var yaml = kind == "scene"
            ? $"video: t\nformat: {{ width: 480, height: 270, fps: 10 }}\nscenes:\n  - id: s\n    use: {name}\n"
            : $"video: t\nformat: {{ width: 480, height: 270, fps: 10 }}\nbackground: {{ use: {name} }}\nscenes:\n  - id: s\n    use: TitleCard\n";
        var tl = Timeline.Build(Repo.FromYaml(yaml));
        Assert.False(tl.Diagnostics.HasErrors, string.Join("\n", tl.Diagnostics));
        var errors = new List<string>();
        void OnWarn(string m) => errors.Add(m);
        FrameRenderer.Warning += OnWarn;
        try
        {
            var r = new FrameRenderer(tl);
            foreach (var f in new[] { 0, tl.TotalFrames / 4, tl.TotalFrames / 2, tl.TotalFrames * 3 / 4, tl.TotalFrames - 1 })
                r.RenderToBgra(f);
        }
        finally { FrameRenderer.Warning -= OnWarn; }
        Assert.Empty(errors);
    }

    [Fact]
    public void PortraitLayoutsRender()
    {
        var tl = Timeline.Build(Repo.Sample(1080, 1920));
        Assert.False(tl.Diagnostics.HasErrors, string.Join("\n", tl.Diagnostics));
        Assert.Equal(1080f, tl.VirtualW);
        new FrameRenderer(tl, 0.25).RenderToBgra(tl.TotalFrames / 2);
    }

    [Fact]
    public void FramesAreDeterministic()
    {
        var tl = Timeline.Build(Repo.Sample());
        var r = new FrameRenderer(tl, 0.25);
        foreach (var f in new[] { 40, 130, 300 })
        {
            var a = SHA256.HashData(r.RenderToBgra(f));
            var b = SHA256.HashData(r.RenderToBgra(f));
            Assert.Equal(a, b);
        }
    }

    [Fact]
    public void PropsBindFromTheDocument()
    {
        var diags = new Diagnostics();
        var c = ComponentRegistry.Default.Create("Statement", (JsonObject)JsonNode.Parse("""{ "lines": ["x", "y"], "size": 80, "align": "left" }""")!, "/s", diags);
        var s = Assert.IsType<Skiamator.Components.Library.Statement>(c);
        Assert.Equal(new[] { "x", "y" }, s.Lines);
        Assert.Equal(80, s.Size);
        Assert.Equal(Skiamator.Components.Library.Align.Left, s.Align);
        Assert.Empty(diags);
    }

    [Fact]
    public void EverySceneComponentHasASchema()
    {
        foreach (var c in ComponentRegistry.Default.All)
            Assert.NotNull(ComponentRegistry.Default.PropsSchema(c)["properties"]);
    }

    [Fact]
    public void ThemePropsAreDefaultsThatTheDocumentOverrides()
    {
        var theme = new Theme();
        theme.Components["CallToAction"] = (JsonObject)JsonNode.Parse("""{ "url": "brand.example", "button": "Brand" }""")!;
        var merged = theme.PropsFor("CallToAction", (JsonObject)JsonNode.Parse("""{ "Url": null }""")!)!;
        Assert.Equal("Brand", (string?)merged["button"]);
        Assert.True(merged.ContainsKey("Url"));
        Assert.Null(merged["Url"]);
        Assert.False(merged.ContainsKey("url"));
    }
}

public class OutputFolderTests
{
    [Theory]
    [InlineData("Acme Inventory: every channel's stock", "acme-inventory-every-channels-stock")]
    [InlineData("  Café · 24/7  ", "café-24-7")]
    [InlineData("../..", "")]
    [InlineData(null, "")]
    public void SlugIsSafeForAFolderName(string? title, string expected) => Assert.Equal(expected, OutputFolder.Slug(title));

    [Fact]
    public void LongTitlesStopAtAWholeWord()
    {
        var slug = OutputFolder.Slug(string.Join(' ', Enumerable.Repeat("forecast", 20)));
        Assert.True(slug.Length <= 70);
        Assert.EndsWith("-forecast", slug);
    }

    [Theory]
    [InlineData(1920, 1080, "16x9")]
    [InlineData(1080, 1920, "9x16")]
    [InlineData(1080, 1080, "1x1")]
    [InlineData(1366, 768, "1366x768")]
    public void AspectIsReadable(int w, int h, string expected) => Assert.Equal(expected, OutputFolder.Aspect(w, h));
}

public class OutputLayoutTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("skiamator-out").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("videos/a.yaml", "out")]
    [InlineData("videos/shared/a.yaml", "out/shared")]
    [InlineData("elsewhere/a.yaml", "out")]
    public void FolderFollowsTheDocument(string file, string expected)
    {
        File.WriteAllText(Path.Combine(_root, "skiamator.json"), "{}");
        var doc = LoadedDocument.FromYaml("video: a\ntitle: Clip\nscenes: []", Path.Combine(_root, file));
        Assert.Equal(Path.GetFullPath(Path.Combine(_root, expected)), Path.GetDirectoryName(Path.GetFullPath(OutputFolder.For(doc).Path)));
    }

    [Fact]
    public void FolderIsNamedByTheVideoId()
    {
        File.WriteAllText(Path.Combine(_root, "skiamator.json"), "{}");
        var doc = LoadedDocument.FromYaml("video: acme-inventory\ntitle: Acme inventory, one stock record\nscenes: []", Path.Combine(_root, "videos", "a.yaml"));
        Assert.Equal("acme-inventory", OutputFolder.For(doc).Name);
    }

    [Fact]
    public void IndexListsFinishedVideosFirstAndSkipsDrafts()
    {
        foreach (var file in new[] { "archive/old/old.mp4", "shared/clip/clip.mp4", "main/main.mp4", "main/drafts/main-50pct.mp4" })
        {
            var path = Path.Combine(_root, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
        File.WriteAllText(Path.Combine(_root, "main", "info.json"),
            """{ "title": "Main", "file": "main.mp4", "source": "videos/main.yaml", "seconds": 75, "width": 1920, "height": 1080, "renderedAt": "2026-12-04T09:19:21+01:00" }""");

        var text = File.ReadAllText(OutputIndex.Write(_root));

        Assert.Contains("| [Main (16x9)](main/main.mp4) | 1:15 | 2026-12-04 09:19 | `videos/main.yaml` |", text);
        Assert.DoesNotContain("50pct", text);
        var order = new[] { "## Finished videos", "## Shared", "(shared/clip/clip.mp4)", "## Archive", "(archive/old/old.mp4)" }.Select(s => text.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }
}

public class VoiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("skiamator-voice").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private void Wav(string id, double seconds)
    {
        const int rate = 8000;
        var data = (int)(seconds * rate) * 2;
        using var w = new BinaryWriter(File.Create(Path.Combine(_folder, id + ".wav")));
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data); w.Write(new byte[data]);
    }

    private Timeline Build() => Timeline.Build(Repo.FromYaml($$"""
        video: t
        format: { width: 640, height: 360, fps: 30 }
        theme: default
        audio: { voice: '{{_folder}}', voiceDelay: 0.5s, voiceTail: 1s }
        defaults:
          transition: { type: crossfade, length: 0.5s }
        scenes:
          - { id: a, use: TitleCard, narration: A long line. }
          - { id: b, use: TitleCard, narration: A short line. }
          - { id: c, use: TitleCard, duration: 2s, narration: No room. }
        """));

    [Fact]
    public void ScenesGrowToFitTheirVoiceLine()
    {
        Wav("a", 12); Wav("b", 0.5); Wav("c", 4);
        var tl = Build();
        var native = tl.Entries[1].Component.DefaultDuration;
        Assert.Equal(13.5, tl.Entries[0].Frames / tl.Fps, 2);
        Assert.Equal(native, tl.Entries[1].Frames / tl.Fps, 2);
        Assert.Equal(13.5 - 0.5 + 0.5, tl.Entries[1].Voice!.Start, 2);
        Assert.Contains(tl.Diagnostics, d => d.Message.Contains("voice line needs"));
    }

    [Fact]
    public void AMissingRecordingIsReported()
    {
        Wav("a", 1); Wav("b", 1);
        var tl = Build();
        Assert.Null(tl.Entries[2].Voice);
        Assert.Contains(tl.Diagnostics, d => d.Message.Contains("No recording for 'c'"));
    }

    [Fact]
    public void SubtitlesFollowTheVoiceLines()
    {
        Wav("a", 3); Wav("b", 1);
        var tl = Build();
        var srt = Subtitles.Build(tl)!;
        Assert.StartsWith("1\n00:00:00,500 --> 00:00:03,500\nA long line.\n\n2\n", srt);
        Assert.DoesNotContain("No room.", srt); // no recording
    }

    [Fact]
    public void LongSentencesBecomeSeveralCaptions()
    {
        const string text = "Short one. Your accounting, your online store, your point of sale and your couriers all hold a part of the truth, and nobody has time to compare them.";
        var captions = Subtitles.Split(text);
        Assert.Equal("Short one.", captions[0]);
        Assert.All(captions, c => Assert.InRange(c.Length, 1, 80));
        Assert.Equal(text, string.Join(' ', captions));
    }

    [Fact]
    public void MusicDucksOnlyWhenAsked()
    {
        Assert.Equal("0.8", VideoExporter.MusicVolume(0.8, 1, [(1, 2)]));
        Assert.Equal("0.8", VideoExporter.MusicVolume(0.8, 0.4, []));
        Assert.Equal("'0.8*(1-0.6*min(1,clip(min(t-(0.65),2.35-t)/0.35,0,1)))':eval=frame", VideoExporter.MusicVolume(0.8, 0.4, [(1, 2)]));
    }

    [Fact]
    public void AShortSoundAfterTheLastPauseIsCut()
    {
        Assert.Equal(5.15, VoiceMaker.CutAt(5.8, [(2.35, 2.67), (5.05, 5.68)])!.Value, 2);
        Assert.Null(VoiceMaker.CutAt(8.06, [(2.16, 2.48), (5.63, 6.19)]));
        Assert.Null(VoiceMaker.CutAt(3, []));
    }
}

public class AuthoringTests
{
    [Fact]
    public void HeuristicDeciderPicksAFittingComponent()
    {
        var scene = (JsonObject)JsonNode.Parse("""{ "id": "x", "intent": "End with a call to action button and the website" }""")!;
        var comps = ComponentRegistry.Default.All.Where(c => c.Kind == "scene").ToList();
        Assert.Equal("CallToAction", SceneDecider.Heuristic(scene, comps).Value);
    }

    [Fact]
    public void HeuristicRouterUnderstandsTimingEdits()
    {
        var doc = Repo.Sample();
        var (kind, target, longer, amount) = EditRouter.Heuristic("make the hook a bit slower", doc.Doc.Scenes);
        Assert.Equal("timing", kind);
        Assert.Equal("hook", target);
        Assert.True(longer);
        Assert.Equal(0, amount);
    }

    [Fact]
    public async Task TimingEditsNeedNoModel()
    {
        var doc = Repo.Sample();
        var plan = await new EditRouter(null, null, ComponentRegistry.Default).PlanAsync(doc, "make the points scene much faster");
        var op = Assert.Single(plan.Ops);
        Assert.Equal("/scenes/points/duration", op.Path);
        var patched = JsonPatch.Apply(doc.Tree, plan.Ops);
        Assert.False(Timeline.Build(doc.WithTree(patched)).Diagnostics.HasErrors);
    }

    [Fact]
    public async Task LockedScenesAreRefused()
    {
        var doc = Repo.Sample();
        var plan = await new EditRouter(null, null, ComponentRegistry.Default).PlanAsync(doc, "make the intro slower");
        Assert.Equal("refused", plan.Route);
    }
}
