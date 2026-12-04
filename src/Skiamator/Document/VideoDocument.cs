using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Skiamator.Document;

/// <summary>
/// Typed view of a scene document. The source of truth is the YAML file (held in memory as a JsonObject);
/// this model is read from it after every load or patch.
/// </summary>
public sealed class VideoDocument
{
    /// <summary>Short machine name of the video, used for output file names.</summary>
    public string Video { get; set; } = "untitled";
    public string? Title { get; set; }
    public string? Description { get; set; }
    public FormatSpec Format { get; set; } = new();
    /// <summary>Theme name (themes/NAME.yaml) or a path to a theme file.</summary>
    public string Theme { get; set; } = "default";
    /// <summary>Colour overrides on top of the theme, e.g. { primary: "#FF5500" }.</summary>
    public Dictionary<string, string>? Palette { get; set; }
    /// <summary>Root seed. Every node derives its own seed from this plus its id.</summary>
    public ulong Seed { get; set; } = 1;
    /// <summary>Layer drawn behind every scene that has no background of its own.</summary>
    public LayerSpec? Background { get; set; }
    /// <summary>Layers drawn on top of everything for the whole video (watermarks, progress bars).</summary>
    public List<LayerSpec> Overlays { get; set; } = [];
    public AudioSpec? Audio { get; set; }
    public DefaultsSpec Defaults { get; set; } = new();
    public List<SceneSpec> Scenes { get; set; } = [];

    internal static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    public static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: true));
        o.Converters.Add(new TimeJsonConverter());
        return o;
    }

    public static VideoDocument FromJson(JsonObject tree) =>
        tree.Deserialize<VideoDocument>(JsonOptions) ?? new VideoDocument();
}

public sealed class FormatSpec
{
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public double Fps { get; set; } = 30;
}

public sealed class SceneSpec
{
    /// <summary>Stable id (kebab-case). Patches, seeds and edit routing all key off it.</summary>
    public string Id { get; set; } = "";
    /// <summary>Component name, e.g. InventorySync. "auto" lets the decider pick one.</summary>
    public string Use { get; set; } = "";
    /// <summary>What the scene should communicate, in plain language. Kept as intent, never rendered directly.</summary>
    public string? Intent { get; set; }
    /// <summary>Voice-over line. With duration: auto the scene lasts as long as the narration needs.</summary>
    public string? Narration { get; set; }
    /// <summary>Length of the scene. Omit for the component default, or longer when a recorded voice line needs it; "auto" fits the narration.</summary>
    public Time? Duration { get; set; }
    /// <summary>
    /// How the component fills its duration: "stretch" plays the animation slower or faster to fit (default),
    /// "hold" keeps the native speed and holds the last state (default when duration is auto).
    /// </summary>
    public string? Pacing { get; set; }
    public JsonObject? Props { get; set; }
    /// <summary>Transition into the next scene.</summary>
    public TransitionSpec? Transition { get; set; }
    /// <summary>Scene-specific background, replacing the video background for this scene.</summary>
    public LayerSpec? Background { get; set; }
    /// <summary>Locked scenes are never modified by automated edits (LLM or Jev).</summary>
    public bool Locked { get; set; }
    /// <summary>Provenance of automated decisions, e.g. { use: { by: jev-1.13, p: 0.91 } }.</summary>
    public JsonObject? Decided { get; set; }
}

public sealed class LayerSpec
{
    public string? Id { get; set; }
    public string Use { get; set; } = "";
    public JsonObject? Props { get; set; }
}

public sealed class TransitionSpec
{
    /// <summary>cut, crossfade, fadeThrough, slide, push, wipe, iris, zoom, dissolve.</summary>
    public string Type { get; set; } = "crossfade";
    public Time Length { get; set; } = Time.FromSeconds(0.6);
    public string? Ease { get; set; }
    /// <summary>Direction for slide/push/wipe: left, right, up, down.</summary>
    public string? Direction { get; set; }
    /// <summary>Colour for fadeThrough.</summary>
    public string? Color { get; set; }
}

public sealed class AudioSpec
{
    /// <summary>Music file, relative to the project root.</summary>
    public string? Music { get; set; }
    public double Volume { get; set; } = 0.8;
    /// <summary>Music level during a voice line, as a share of <see cref="Volume"/>. 1 keeps it the same; 0.4 makes it clearly quieter.</summary>
    public double Duck { get; set; } = 1;
    public Time? FadeIn { get; set; }
    public Time? FadeOut { get; set; }
    /// <summary>Skip this much of the music file before it starts.</summary>
    public Time? Offset { get; set; }
    /// <summary>Folder with the recorded voiceover, relative to the project root: one WAV per scene, named SCENE-ID.wav. 'skiamator voice' makes the files from the narration lines.</summary>
    public string? Voice { get; set; }
    /// <summary>Voice settings file (ElevenLabs voice, model and clean-up filter), relative to the project root.</summary>
    public string VoiceProfile { get; set; } = "voices/default.json";
    public double VoiceVolume { get; set; } = 1;
    /// <summary>Time between the start of a scene and its voice line.</summary>
    public Time VoiceDelay { get; set; } = Time.FromSeconds(0.45);
    /// <summary>Time between the end of a voice line and the end of its scene. It covers the transition.</summary>
    public Time VoiceTail { get; set; } = Time.FromSeconds(1);
}

public sealed class DefaultsSpec
{
    public TransitionSpec? Transition { get; set; }
}
