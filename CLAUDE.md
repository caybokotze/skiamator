# CLAUDE.md: working in the Skiamator repo

Skiamator renders motion graphics videos from YAML scene documents. Start with `README.md` for the overview. To make a video, use the skill `skiamator` in `.claude/skills/`.

## What belongs in this repository

This is a public repository for the tool and the library only.

- Never commit a video, a scene document, a voice recording, music, a voice profile, a company logo, or scenes and copy of one brand. `.gitignore` covers the usual folders and file types. Do not add a file with `git add -f`.
- Put local test videos in `videos/` (ignored). Put plans in `scratch/plans/`, and other temporary work in `scratch/` (ignored). Record work in progress in `scratch/_wip.txt`, and read it first in a new session.
- Tests use inline documents, not files in `videos/`.

## Commands you will use

```bash
dotnet build
dotnet test
./skiamator validate videos/hello.yaml
./skiamator timeline videos/hello.yaml
./skiamator sheet videos/hello.yaml --cols 5 --rows 6   # review the whole video
./skiamator sheet videos/hello.yaml --scene promise     # review one scene in detail
./skiamator still videos/hello.yaml --at 4.2s           # one frame at full size
./skiamator render videos/hello.yaml --scale 0.5 --step 2   # fast draft render
./skiamator render videos/shared                        # every video in a folder
./skiamator index                                       # rebuild out/INDEX.md
```

Each video writes to its own folder, `out/VIDEO/` (see Output in `README.md`). The folder name comes from the `video` id, so every document needs a short id that says what the video is about. A vertical cut of a video needs its own id, for example `promo-vertical`. Do not put loose files in `out/`.

**Always look at your output.** After changing a component, render a sheet for the affected scene and open the PNG. Check for clipped or overlapping text and steps that happen in the wrong order. A green build only means the code compiles.

## Architecture in one paragraph

`LoadedDocument` parses YAML into a `JsonObject` tree, which is the canonical form, and a typed `VideoDocument`. `Timeline.Build` creates components from the registry, merges the theme's default props with the document's props, binds them with System.Text.Json, resolves durations and transition overlaps into frames, and calls `Prepare` once per component. `FrameRenderer.RenderFrame(frame)` is a pure function of (document, frame). It draws the background, the scene (or two scenes and a transition), then overlays. `VideoExporter` renders batches in parallel and pipes BGRA frames to FFmpeg. AI lives in `src/Skiamator/Ai`. `Director` (LLM) writes documents and patches, `JevClient` makes typed decisions, `SceneDecider` and `EditRouter` use Jev or heuristics, and `EditGuard` blocks changes to locked scenes. `CliApp.RunAsync(args, assemblies)` is the command line; another project passes the assembly with its own scenes.

## Rules for components

1. A component is a class with `[SceneComponent("Name", "description", Category = ..., Keywords = ...)]`. Editable properties are public `{ get; set; }` with `[Prop("description")]` and a sensible default. Descriptions go to the LLM and Jev, so make them specific.
2. `Render(SceneContext ctx)` must be **pure and thread-safe**. Frames render in parallel and out of order. Keep no mutable state on the instance. Precompute in `Prepare` (called once, single-threaded) and treat the results as read-only.
3. **No `System.Random`, `DateTime` or `Stopwatch`** in rendering. Use `ctx.Random("salt")` (seeded per node) and `ctx.Noise`.
4. Draw in the **virtual canvas**: the short side is 1080 units, so landscape is 1920×1080 and portrait is 1080×1920. Check `ctx.Portrait` and lay out for both.
5. Animate with time helpers, not frame counts: `ctx.In(start, duration, ease)`, `ctx.Stagger(i, start, step)`, `ctx.Count(from, to, start, duration)`, `M.Pulse`, `M.Progress`. Choreograph against `DefaultDuration`. The renderer stretches time when a document changes the duration (`pacing: stretch`).
6. Use `Gfx` (`ctx.G`) for brand-consistent drawing: `Text`, `Reveal` (word-by-word), `Typewriter`, `Card`, `Pill`, `Icon`, `CheckBadge`, `DrawLogo`, `Stroke` (with trim for draw-on lines). Colours are theme tokens (`"$primary"`, `"$navy/40"`). Do not hard-code brand hex values in components.
7. `CursorTrack` scripts a mouse cursor. Use `cursor.Press(t)` and `cursor.ClickedBy(t)` so buttons react exactly when they are clicked. `CameraTrack` scripts a camera.
8. Draw another company with `g.Brand(name, box)`, which reads `assets/logos`. It returns false when there is no file, so draw the name as text then.
9. Keep the library generic. Default props must not name a real brand. A brand sets its defaults under `components:` in its theme.
10. After adding or changing a component: `dotnet test` (every component renders across its duration without throwing), then render a sheet and look at it, then update `docs/COMPONENTS.md` if props changed.

## Rules for documents and automation

- Scene ids are kebab-case and stable. Never rename an id just to change wording.
- Automated edits go through `JsonPatch` and `EditGuard`. Never bypass the locked check.
- Record automated decisions under `decided:` with `by` and `p` (confidence).
- `YamlJson.ToYaml` writes documents. It keeps key order but drops comments. Mention this when an automated edit rewrites a hand-written file.

## Style

C# 12+, file-scoped namespaces, nullable enabled, no new dependencies without a reason. User-facing text uses sentence case, short sentences and no em dashes.
