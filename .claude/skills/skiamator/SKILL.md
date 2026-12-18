---
name: skiamator
description: Make, edit, review and render motion graphics videos with Skiamator, where a video is a YAML scene document and scenes are C# components. Use it to write a new video, change the text, timing, voice or music of a video, add a scene component, make a brand theme, or render an MP4.
---

# Skiamator

A video is one YAML file. Scenes name components, and components are C# classes that draw with Skia. The same document always gives the same frames.

Run every command from the folder that has `skiamator.json`. Use `./skiamator` in a POSIX shell and `skiamator.cmd` on Windows. You need the .NET 10 SDK and FFmpeg.

## The work loop

1. **Read the components.** Run `./skiamator components` to see each component with its props. Never guess a component or a prop name.
2. **Write the document** in `videos/NAME.yaml`. Put a clip that only shows one component in `videos/shared/`.
3. **Validate.** `./skiamator validate FILE` must give 0 errors. Correct the warnings too.
4. **Look at it.** `./skiamator sheet FILE --cols 5 --rows 6`, then open the PNG. Check for clipped text, overlaps, empty frames, and steps in the wrong order. For one scene use `--scene ID`, and for one frame `./skiamator still FILE --at 4.2s`.
5. **Correct and repeat** steps 3 and 4 until each scene is right.
6. **Render.** `./skiamator render FILE`. Add `--scale 0.5 --step 2` for a fast draft, or `--from 10s --to 20s` for a part.
7. **Report the path** that the command prints. `out/INDEX.md` lists every finished video.

Do not say that a video is finished before you open a contact sheet of it. A document that validates can still look wrong.

## A document

```yaml
video: product-tour                               # names the output folder: short, and says what the video is
title: "Product tour: three reasons to switch"    # the title of the video
format: { width: 1920, height: 1080, fps: 30 }    # 1080x1920 for vertical
theme: default                                    # themes/NAME.yaml
seed: 11
background: { use: SoftBackground }
overlays: [{ use: Watermark }]                    # optional
defaults:
  transition: { type: crossfade, length: 0.6s }
scenes:
  - id: opener                # kebab-case and stable
    use: LogoReveal
    intent: Quick brand opener.
    background: { use: AuroraBackground }
    transition: { type: fadeThrough, length: 0.7s, color: "#FFFFFF" }
  - id: reasons
    use: BulletReveal
    intent: Three reasons to switch.
    duration: 6s              # omit it for the component default
    props:
      title: Why teams switch
      items: [One file per video, Small diffs, Same frames every time]
  - id: outro
    use: CallToAction
```

- **Times:** `3s`, `450ms`, `90f` (frames), or `auto` (fits the narration).
- **Colours:** a theme token (`$primary`), hex, or either with opacity (`$primary/30`).
- **Transitions:** `cut`, `crossfade`, `fadeThrough`, `slide`, `push`, `wipe`, `iris`, `zoom`, `dissolve`, `blur`. A transition overlaps the two scenes, so it makes the video shorter.
- **Pacing:** a longer or shorter `duration` plays the animation slower or faster. Set `pacing: hold` to keep the speed and hold the last state.
- **Locked:** never change a scene with `locked: true` unless the user names that scene.

## Good videos

- Use this order: opener, the problem, the promise, 3 to 6 scenes of proof, call to action.
- Give one idea to each scene. Keep a headline below 8 words.
- State only facts that the user gave. Make demo data look like demo data.
- Let the viewer read: about 0.3 s for each word on screen, plus 1 s.
- For a vertical video, write a separate document with 1080x1920. Check it on its own sheet, because the layout changes.

## Voice and music

```yaml
audio:
  music: audio/track.mp3
  volume: 0.5
  duck: 0.4                          # music level during a voice line, as a share of volume
  fadeOut: 2s
  voice: voice/product-tour          # folder with one SCENE-ID.wav per scene
  voiceProfile: voices/default.json  # ElevenLabs voice settings
```

1. Write a `narration` line on each scene that speaks.
2. Run `./skiamator voice FILE`. It records only the missing lines and needs `ELEVENLABS_API_KEY`. It costs credits, so ask the user first.
3. If you change a narration line, record it again with `--scene ID`. A render does not notice an old recording.
4. Time each step to its phrase. `./skiamator voice FILE --list` prints the pauses. Scene time is clip time plus `voiceDelay` (0.45 s).

A full render writes subtitles (`.srt`) beside the video. Their times are estimates, so check them before the user publishes the video. `./skiamator preview FILE` plays the picture with the sound.

Check the licence of each music file, and keep the credit next to the file.

## Edits

- For a small change, edit the YAML and go back to step 3 of the work loop.
- `./skiamator edit FILE "make the hook a bit slower"` plans a change and prints it. Add `--write` to save it. It removes the comments of the YAML file, so tell the user.
- Never rename a scene id to change its wording. The id sets the seed and the name of the voice file.

## A new component

Make one only when no component fits. Read the rules for components in the `CLAUDE.md` file of the Skiamator repository first, and read an existing component in `src/Skiamator/Components/Library`. The most important rules:

- `Render` is pure and thread-safe, because frames render in parallel and out of order. Put setup work in `Prepare`.
- Do not use `System.Random` or the clock. Use `ctx.Random("salt")`, `ctx.Noise` and `ctx.T`.
- The short side of the canvas is 1080 units. Lay out for landscape and for `ctx.Portrait`.
- Use theme tokens for colours.

Scenes of one brand belong in the project of that brand, not in the Skiamator repository.

## Problems

| Symptom | Cause |
|---|---|
| `Unknown component` | A wrong name, or the scene is in another project. Use the `skiamator` script of that project. |
| Magenta colour | The theme does not have that colour token. |
| The logo is missing | The theme has no `brand.logo`, or the SVG has no `<path d="...">`. |
| `No recording for 'x'` | The scene has narration but no WAV file. Run `voice`. |
| `render` says that two documents write to one folder | They have the same `video` id. Change one id. |
| `ffmpeg` does not start | FFmpeg is not on the PATH. Set `SKIAMATOR_FFMPEG`. |
