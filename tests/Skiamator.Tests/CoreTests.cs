using System.Text.Json.Nodes;
using Skiamator.Ai;
using Skiamator.Document;
using Xunit;

namespace Skiamator.Tests;

public class TimeTests
{
    [Theory]
    [InlineData("3s", 3.0)]
    [InlineData("450ms", 0.45)]
    [InlineData("1.5", 1.5)]
    [InlineData("2m", 120.0)]
    public void ParsesSeconds(string text, double seconds) => Assert.Equal(seconds, Time.Parse(text).ToSeconds(30), 6);

    [Fact]
    public void FramesStayExact()
    {
        var t = Time.Parse("45f");
        Assert.Equal(45, t.ToFrames(60));
        Assert.Equal(1.5, t.ToSeconds(30), 6);
        Assert.Equal("45f", t.ToString());
    }

    [Fact]
    public void AutoIsSpecial() => Assert.True(Time.Parse("auto").IsAuto);

    [Theory]
    [InlineData("")]
    [InlineData("-1s")]
    [InlineData("fast")]
    public void RejectsBadInput(string text) => Assert.False(Time.TryParse(text, out _));

    [Fact]
    public void FormatsReadably()
    {
        Assert.Equal("3s", Time.FromSeconds(3).ToString());
        Assert.Equal("2.5s", Time.FromSeconds(2.5).ToString());
        Assert.Equal("400ms", Time.FromSeconds(0.4).ToString());
    }
}

public class SeedTests
{
    [Fact]
    public void RngIsDeterministic()
    {
        var a = new Rng(42); var b = new Rng(42);
        for (int i = 0; i < 100; i++) Assert.Equal(a.NextULong(), b.NextULong());
    }

    [Fact]
    public void NodeSeedsAreIndependent()
    {
        Assert.Equal(Seeds.For(7, "intro"), Seeds.For(7, "intro"));
        Assert.NotEqual(Seeds.For(7, "intro"), Seeds.For(7, "hook"));
        Assert.NotEqual(Seeds.For(7, "intro"), Seeds.For(8, "intro"));
    }

    [Fact]
    public void NoiseIsSeededAndBounded()
    {
        var n1 = new Noise(3); var n2 = new Noise(3);
        for (float x = 0; x < 5; x += 0.37f)
        {
            var v = n1.Sample(x, x * 0.5f, 1);
            Assert.Equal(v, n2.Sample(x, x * 0.5f, 1));
            Assert.InRange(v, -1.2f, 1.2f);
        }
    }
}

public class YamlJsonTests
{
    [Fact]
    public void InfersPlainScalarsAndKeepsQuotedStrings()
    {
        var node = (JsonObject)YamlJson.Parse("""
            a: 3
            b: 2.5
            c: true
            d: "3"
            e: 3s
            f: null
            g: $primary
            """)!;
        Assert.Equal(3, node["a"]!.GetValue<long>());
        Assert.Equal(2.5, node["b"]!.GetValue<double>());
        Assert.True(node["c"]!.GetValue<bool>());
        Assert.Equal("3", node["d"]!.GetValue<string>());
        Assert.Equal("3s", node["e"]!.GetValue<string>());
        Assert.Null(node["f"]);
        Assert.Equal("$primary", node["g"]!.GetValue<string>());
    }

    [Fact]
    public void RoundTripsWithoutChangingMeaning()
    {
        var yaml = """
            video: demo
            format: { width: 1920, height: 1080, fps: 30 }
            scenes:
              - id: intro
                use: Statement
                props:
                  lines: [One, "Two: three", "#hash"]
                  highlight: [1]
                  body: "yes"
              - id: outro
                use: CallToAction
            """;
        var first = (JsonObject)YamlJson.Parse(yaml)!;
        var written = YamlJson.ToYaml(first);
        var second = (JsonObject)YamlJson.Parse(written)!;
        Assert.True(JsonNode.DeepEquals(first, second), written);
    }
}

public class JsonPatchTests
{
    private static JsonObject Doc() => (JsonObject)YamlJson.Parse("""
        video: demo
        scenes:
          - id: intro
            use: LogoReveal
            locked: true
          - id: hook
            use: Statement
            duration: 3s
            props: { lines: [a, b] }
        """)!;

    [Fact]
    public void PathsMayUseSceneIds()
    {
        var patched = JsonPatch.Apply(Doc(), [PatchOp.Replace("/scenes/hook/duration", "4.5s")]);
        Assert.Equal("4.5s", (string?)patched["scenes"]![1]!["duration"]);
    }

    [Fact]
    public void AddsIntoArraysAndCreatesMissingObjects()
    {
        var patched = JsonPatch.Apply(Doc(), [
            PatchOp.Add("/scenes/hook/props/lines/-", "c"),
            PatchOp.Add("/scenes/hook/transition/type", "wipe"),
        ]);
        Assert.Equal(3, patched["scenes"]![1]!["props"]!["lines"]!.AsArray().Count);
        Assert.Equal("wipe", (string?)patched["scenes"]![1]!["transition"]!["type"]);
    }

    [Fact]
    public void DoesNotMutateTheInput()
    {
        var doc = Doc();
        JsonPatch.Apply(doc, [PatchOp.Remove("/scenes/hook")]);
        Assert.Equal(2, doc["scenes"]!.AsArray().Count);
    }

    [Fact]
    public void GuardRefusesLockedScenes()
    {
        var problems = EditGuard.Check(Doc(), [PatchOp.Replace("/scenes/intro/duration", "9s")]);
        Assert.Single(problems);
        Assert.Empty(EditGuard.Check(Doc(), [PatchOp.Replace("/scenes/hook/duration", "9s")]));
        Assert.NotEmpty(EditGuard.Check(Doc(), [PatchOp.Replace("/scenes/hook/locked", true)]));
    }
}

public class JevParsingTests
{
    [Fact]
    public void ParsesChoice()
    {
        var a = JevClient.Parse(JsonNode.Parse("""{ "choice": "timing", "confidence": 0.91, "probabilities": { "timing": 0.91, "content": 0.09 } }"""));
        Assert.Equal("timing", a.Choice);
        Assert.Equal(0.91, a.Confidence, 3);
    }

    [Fact]
    public void ParsesNoul()
    {
        var a = JevClient.Parse(JsonNode.Parse("""{ "noul": 0.2 }"""));
        Assert.Equal(0.2, a.Yes!.Value, 3);
        Assert.Equal(0.8, a.Confidence, 3);
    }

    [Fact]
    public void ParsesScore()
    {
        var a = JevClient.Parse(JsonNode.Parse("""{ "score": 1.4, "confidence": 0.7 }"""));
        Assert.Equal(1.4, a.Score!.Value, 3);
    }
}
