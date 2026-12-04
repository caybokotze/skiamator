# Skiamator

Skiamator is a document-first motion graphics engine in C#. A video is a readable YAML document. Components are C# classes that draw scenes with Skia, and the renderer turns the document into an MP4 through FFmpeg.

```
brief ──► LLM director ──┐
                         ├──► scene document (YAML, source of truth) ──► components ──► timeline ──► Skia frames ──► FFmpeg ──► MP4
you / preview editor ────┘          ▲
                                    └── Jev decisions and edit routing write small patches back
```

The rules that keep videos editable:

- **The document is the source of truth.** Prose `intent` is kept for context and is never rendered directly. Rendering is deterministic: the same document always produces the same frames.
- **Components are code, videos are data.** You edit props, not keyframes. Component expansion happens at render time.
- **Timing is relative.** Scenes have durations, and transitions overlap neighbouring scenes. Make one scene longer and everything after it moves.
- **Edits are patches.** LLM and Jev edits are JSON Patch operations against stable scene ids. `locked: true` scenes are never changed by automation.
- **Randomness is seeded per node.** Each scene derives its seed from the video seed plus its id, so editing one scene never reshuffles another.

## Quick start

Requirements: .NET 10 SDK and FFmpeg on your PATH (or set `SKIAMATOR_FFMPEG`).

Save this as `videos/hello.yaml`:

```yaml
video: hello
title: "Hello: my first Skiamator video"
format: { width: 1920, height: 1080, fps: 30 }
theme: default
background: { use: SoftBackground }
defaults:
  transition: { type: crossfade, length: 0.6s }
scenes:
  - id: opener
    use: LogoReveal
    background: { use: AuroraBackground }
  - id: promise
    use: Statement
    props:
      lines: [Videos are documents., Components are code.]
  - id: outro
    use: CallToAction
```

```bash
dotnet build
./skiamator preview videos/hello.yaml         # http://localhost:5178, scrub and hot reload
./skiamator sheet videos/hello.yaml           # contact sheet PNG of the whole video
./skiamator render videos/hello.yaml          # writes a folder in out/, see Output
```

On Windows use `skiamator.cmd` in place of `./skiamator`. Both scripts run `dotnet run --project src/Skiamator.Cli`.

This repository holds the tool and the library only. Git ignores `videos/`, `voice/`, `audio/`, `assets/logos/` and `out/`, so your videos stay out of it. To keep videos and your own scenes in git, use a separate project: see [Your own scenes](#your-own-scenes).

### Claude Code skill

`.claude/skills/skiamator/` teaches Claude Code to write, review and render videos. It works when you open this repository. To use it in another project, copy that folder to the `.claude/skills/` folder of the project.

## Commands

| Command | What it does |
|---|---|
| `render <video or folder>... [-o out.mp4] [--scale 0.5] [--step 2] [--from 10s --to 20s] [--crf 18] [--preset veryfast]` | Renders frames in parallel and encodes H.264. Give several files or a folder to render many videos, e.g. `render videos/shared`. `--step 2` renders every second frame, for a fast draft. |
| `index` | Lists every rendered video in `out/INDEX.md`. A full render does this too. |
| `subtitles <video> [-o x.srt]` | Writes the narration as subtitles. A full render does this too. | 12.5s [-o frame.png]` | Writes one frame. |
| `sheet <video> [--scene id] [--cols 4 --rows 4]` | Writes a grid of frames with timecodes. This is the fastest way to review a video. |
| `preview <video> [--port 5178]` | Opens a local player with a scrubber, scene list, YAML editor and an edit box. It reloads when files change. |
| `validate <video>` | Checks the document against component schemas and lists problems. |
| `timeline <video>` | Prints the resolved start time and length of every scene. |
| `components [--json]` / `schema` | Lists components and their props. |
| `new "<brief>" -o videos/x.yaml [--theme default] [--context facts.md]` | The LLM director writes a document. Needs `ANTHROPIC_API_KEY`. |
| `decide <video> [--write]` | Fills in `use: auto` and `transition: { type: auto }` using Jev, or keyword heuristics without a key. |
| `edit <video> "<request>" [--write]` | Applies a plain-language edit. Timing and transition changes are made locally, content changes go to the LLM. |
| `patch <video> <patch.json> [--write]` | Applies a JSON Patch by hand. |

## Output

Every video gets its own folder in `out/`. The folder name is the document's `title` plus the aspect ratio, so write a title that says what the video is about.

```
out/
  INDEX.md           every video with its length, date and source document
  hello-my-first-skiamator-video-16x9/
    hello-my-first-skiamator-video-16x9.mp4   the finished video
    hello-my-first-skiamator-video-16x9.srt   subtitles, when the video has a voiceover
    poster.png       a still for thumbnails
    video.yaml       copy of the document that made this video
    info.json        title, source document, length, size, scenes and render time
    drafts/          renders with --scale, --step, --from or --to; they never replace the finished video
    review/          stills and contact sheets
  shared/            component clips, from the documents in videos/shared/
  archive/           old versions and tests, moved here by hand
```

- The output follows the document: `videos/x.yaml` writes to `out/`, and `videos/shared/x.yaml` writes to `out/shared/`. Keep finished videos at the top level and component clips in `shared/`.
- Run `./skiamator index` after you move or delete a folder in `out/`.
- Rendering a document again replaces its finished video. If you change the title, the next render makes a new folder and the old one stays.
- Two documents cannot share a folder. `render` stops before it starts and names both documents.
- `-o` writes to the path you give and skips the folder.

## A scene document

```yaml
video: product-tour
title: "Product tour: three reasons to switch"    # names the output folder
format: { width: 1920, height: 1080, fps: 30 }   # 1080x1920 works too; components re-layout
theme: default                                    # themes/default.yaml: colours, fonts, logo
seed: 11
background: { use: SoftBackground }
defaults:
  transition: { type: crossfade, length: 0.6s }

scenes:
  - id: opener                      # stable id: patches, seeds and edits key off it
    use: LogoReveal                 # a component
    intent: Quick brand opener.     # what the scene must communicate (never rendered)
    duration: 3s                    # omit for the component default; "auto" fits the narration
    background: { use: AuroraBackground }
    transition: { type: fadeThrough, length: 0.7s, color: "#FFFFFF" }
    locked: true                    # automation may not change this scene

  - id: reasons
    use: BulletReveal
    intent: Three reasons to switch.
    props:
      title: Why teams switch
      items: [One file per video, Small diffs, Same frames every time]
```

- **Times** can be written as `3s`, `450ms`, `90f` (frames), `1.5` (seconds) or `auto`.
- **Colours** can be theme tokens (`$primary`, `$navy`, `$green`), hex (`#2D6BD4`), or either with opacity (`$primary/30`).
- **Transitions** are `cut`, `crossfade`, `fadeThrough`, `slide`, `push`, `wipe`, `iris`, `zoom`, `dissolve` (an SkSL shader) and `blur`. `slide`, `push` and `wipe` also take `direction`.
- **Pacing.** By default, changing a scene's duration plays its animation slower or faster (`pacing: stretch`). Set `pacing: hold` to keep native speed and hold the final state. Scenes with `duration: auto` hold by default.

## Voiceover

Write a `narration` line on each scene, and name a folder for the recordings:

```yaml
audio:
  voice: voice/product-tour            # one WAV per scene: voice/product-tour/SCENE-ID.wav
  voiceProfile: voices/default.json    # your ElevenLabs voice, model and clean-up filter (this is the default)
```

Make `voices/default.json` with a voice of your own ElevenLabs account:

```json
{
  "voice_id": "YOUR_VOICE_ID",
  "model_id": "eleven_v4",
  "output_format": "mp3_44100_128",
  "voice_settings": { "stability": 0.45, "similarity_boost": 0.8, "style": 0.35, "use_speaker_boost": true },
  "ffmpeg_filter": "apad=pad_dur=0.05"
}
```

```bash
./skiamator voice videos/product-tour.yaml                # record the lines that have no file (ELEVENLABS_API_KEY)
./skiamator voice videos/product-tour.yaml --scene hook   # replace one line after you change its text
./skiamator voice videos/product-tour.yaml --list         # length and pauses of each recording
```

- You can also record the WAV files yourself. A render needs no key.
- A scene without a `duration` uses its component default, or longer when its voice line needs it. `voiceDelay` and `voiceTail` set the space before and after the line.
- Each request costs credits and gives a different take, so keep the recordings.
- The recorder cuts a very short sound after the last pause, because the model sometimes starts the next word there.
- Use the pauses from `--list` to time an animation to a phrase.
- `audio.music` mixes with the voice. Set `duck: 0.4` to make the music quieter during each voice line: 0.4 is its share of `volume`. The default is 1, which changes nothing.
- The preview plays the same sound as the render.
- The time of each subtitle is an estimate from the length of its text. Check the subtitles before you publish them.

## Themes

A theme in `themes/` holds the colours, the fonts and the logo of a brand. Copy `themes/default.yaml`, change the values, and keep the colour names, because the components use them. The logo is an SVG with one path: the mark first, then the letters.

`components:` in a theme sets default props for a brand, such as the website of `CallToAction`. The props of a document win.

`assets/logos/NAME.png` holds logos of other companies for components that draw them with `g.Brand(name, box)`: "Acme Parcels" reads `acme-parcels.png`. The repository has no logos. Use a trimmed PNG with a transparent background, and check that you may use the logo.

## Components

`docs/COMPONENTS.md` documents every prop. `./skiamator components` prints the same list.

- **Text**: `Statement`, `TitleCard`, `BulletReveal`.
- **Brand**: `LogoReveal`, `CallToAction`.
- **Backgrounds**: `SoftBackground`, `AuroraBackground` (SkSL), `FlowField` (curl-noise particles), `SolidBackground`.
- **Overlays**: `Watermark`, `ProgressLine`.

### Your own scenes

A component is a class. Mark editable properties with `[Prop("description")]`, draw in `Render(SceneContext ctx)`, and register the class with `[SceneComponent("Name", "description")]`. The CLI, schema, LLM prompt and Jev choices pick it up automatically. `CLAUDE.md` has the rules.

```csharp
[SceneComponent("BigNumber", "A number counts up to its value, with a label below.", Category = "data", Keywords = "number count metric")]
public sealed class BigNumber : Component
{
    [Prop("Final value.")] public double Value { get; set; } = 100;
    [Prop("Label below the number.")] public string Label { get; set; } = "Label";

    public override void Render(SceneContext ctx)
    {
        var n = ctx.Count(0, Value, 0.2, 1.4);
        ctx.G.Text(n.ToString("0"), ctx.W / 2, ctx.H / 2, TextStyle.Sans(220, 800, "$primary") with { Align = TextAlign.Center });
        ctx.G.Text(Label, ctx.W / 2, ctx.H / 2 + 80, TextStyle.Sans(40, 500, "$body") with { Align = TextAlign.Center }, ctx.In(0.8, 0.6));
    }
}
```

Generic components belong in `src/Skiamator/Components/Library`. Scenes of one brand or product belong in their own console project, which references `src/Skiamator.Cli/Skiamator.Cli.csproj` and has one line of code:

```csharp
return await Skiamator.Cli.CliApp.RunAsync(args, typeof(BigNumber).Assembly);
```

That program is the full command line with your scenes added. Put a `skiamator.json` file at the root of the project (`{}` is enough), and copy `themes/` and `assets/` next to it.

## AI (optional)

| Variable | Used for |
|---|---|
| `ANTHROPIC_API_KEY`, `SKIAMATOR_MODEL` (default `claude-sonnet-5-5`) | `new` and content edits. The director writes documents and patches with forced tool use and a validation and repair loop. |
| `ELEVENLABS_API_KEY` | `voice`. Records narration lines. |
| `JEV_API_KEY` or `OPENROUTER_API_KEY`, `JEV_BASE_URL` (default `https://openrouter.ai/api/alpha`), `JEV_MODEL` (default `typesafe/jev-1.13`) | Typed decisions: choosing components and transitions, and routing edits by target scene, kind of change and size. |

Without keys, everything still works except LLM content edits: decisions and edit routing fall back to keyword heuristics. Every automated decision is recorded under the scene's `decided:` key, so you can see which model chose what and with what confidence.

## Project layout

```
src/Skiamator/             engine: Document/ (YAML↔JSON, model, patches), Timing/, Rendering/, Components/, Ai/
src/Skiamator.Cli/         CLI and the preview server (Preview/preview.html)
tests/Skiamator.Tests/     xUnit tests: timing, patches, prop binding, every component renders, determinism
themes/default.yaml        colours, fonts and logo
assets/                    fonts and the Skiamator logo
docs/COMPONENTS.md         every component and its props
.claude/skills/skiamator/  the Claude Code skill
```

## Licences

The fonts Plus Jakarta Sans and JetBrains Mono are under the SIL Open Font License (see `assets/fonts/OFL-*.txt`).
