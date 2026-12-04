using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Skiamator;
using Skiamator.Ai;
using Skiamator.Cli;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Rendering;
using Skiamator.Timing;

return await CliApp.RunAsync(args);

namespace Skiamator.Cli
{
    /// <summary>
    /// The command line. A project with its own scenes is a console app with one line:
    /// <c>return await CliApp.RunAsync(args, typeof(MyScene).Assembly);</c>
    /// </summary>
    public static class CliApp
    {
        public static async Task<int> RunAsync(string[] args, params Assembly[] components)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            FrameRenderer.Warning += msg => Console.Error.WriteLine($"warning: {msg}");
            foreach (var assembly in components) ComponentRegistry.Default.Add(assembly);

            var cli = new Args(args);
            try
            {
                return cli.Command switch
                {
                    "render" => await Commands.Render(cli),
                    "index" => Commands.Index(),
                    "subtitles" => Commands.Subtitles(cli),
                    "still" => Commands.Still(cli),
                    "sheet" => Commands.Sheet(cli),
                    "preview" => await Commands.Preview(cli),
                    "validate" => Commands.Validate(cli),
                    "timeline" => Commands.ShowTimeline(cli),
                    "components" => Commands.Components(cli),
                    "schema" => Commands.Schema(cli),
                    "new" => await Commands.New(cli),
                    "decide" => await Commands.Decide(cli),
                    "edit" => await Commands.Edit(cli),
                    "patch" => Commands.Patch(cli),
                    "voice" => await Commands.Voice(cli),
                    _ => Commands.Help(),
                };
            }
            catch (SceneDocumentException ex)
            {
                Console.Error.WriteLine($"error: {ex.Message}");
                return 2;
            }
            catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException or JsonException or ArgumentException)
            {
                Console.Error.WriteLine($"error: {ex.Message}");
                return 1;
            }
        }
    }

    /// <summary>Tiny argument parser: positional values plus --flag value / --switch.</summary>
    public sealed class Args
    {
        public string Command { get; }
        public List<string> Positional { get; } = [];
        private readonly Dictionary<string, string?> _flags = new(StringComparer.OrdinalIgnoreCase);

        public Args(string[] args)
        {
            Command = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
            for (int i = 1; i < args.Length; i++)
            {
                if (args[i].StartsWith("--"))
                {
                    var name = args[i][2..];
                    string? value = null;
                    var eq = name.IndexOf('=');
                    if (eq > 0) { value = name[(eq + 1)..]; name = name[..eq]; }
                    else if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) value = args[++i];
                    _flags[name] = value;
                }
                else if (args[i].StartsWith('-') && args[i].Length == 2 && i + 1 < args.Length)
                {
                    _flags[args[i][1..]] = args[++i];
                }
                else Positional.Add(args[i]);
            }
        }

        public string? Get(string name, string? alias = null) =>
            _flags.TryGetValue(name, out var v) ? v : alias != null && _flags.TryGetValue(alias, out var a) ? a : null;

        public bool Has(string name) => _flags.ContainsKey(name);

        public double GetDouble(string name, double fallback) =>
            double.TryParse(Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        public string Require(int index, string what) =>
            index < Positional.Count ? Positional[index] : throw new ArgumentException($"Missing {what}. Run 'skiamator help' for usage.");
    }

    public static class Commands
    {
        public static int Help()
        {
            Console.WriteLine("""
                Skiamator: document-first motion graphics.

                Usage: skiamator <command> [arguments]

                Rendering
                  render <video.yaml | folder>... [-o out.mp4] [--scale 0.5] [--step 2] [--from 10s] [--to 20s] [--crf 18] [--preset veryfast]
                                                 each video gets its own folder: out/TITLE-ASPECT/
                                                 videos/shared/ writes to out/shared/
                                                 --step 2 renders every second frame, for a fast draft
                  index                          list every rendered video in out/INDEX.md
                  subtitles <video.yaml> [-o x.srt]   write the narration as subtitles; a full render does this too
                  still <video.yaml> --at 12.5s [-o frame.png] [--scale 1]
                  sheet <video.yaml> [-o sheet.png] [--cols 4] [--rows 4] [--scene id]   contact sheet for review
                  preview <video.yaml> [--port 5178]                                      scrubbable live preview with hot reload

                Inspecting
                  validate <video.yaml>          check the document, list problems
                  timeline <video.yaml>          print resolved scene timings
                  components [--json]            list components and their props
                  schema                         JSON Schema of every component's props

                Authoring (optional AI)
                  new "<brief>" -o videos/x.yaml [--theme default] [--context facts.md] [--seconds 60] [--portrait]
                                                 LLM writes a document (ANTHROPIC_API_KEY)
                  decide <video.yaml> [--write]  fill in use: auto / transition: auto (Jev or heuristics)
                  edit <video.yaml> "<request>" [--write]
                                                 timing and transition edits locally or via Jev; content edits via LLM
                  patch <video.yaml> <patch.json> [--write]   apply a JSON Patch by hand

                  voice <video.yaml> [--scene a,b | --all | --list]
                                                 record missing narration lines with ElevenLabs (ELEVENLABS_API_KEY);
                                                 --scene and --all replace recordings that exist

                Environment
                  ANTHROPIC_API_KEY, SKIAMATOR_MODEL           LLM director (default model claude-sonnet-5-5)
                  JEV_API_KEY or OPENROUTER_API_KEY         Jev decisions (JEV_BASE_URL, JEV_MODEL optional)
                  SKIAMATOR_FFMPEG                             path to ffmpeg if it is not on PATH
                """);
            return 0;
        }

        public static async Task<int> Voice(Args cli)
        {
            var doc = LoadedDocument.Load(cli.Require(0, "video file"));
            var maker = new VoiceMaker(doc);
            var spoken = maker.Spoken();
            var missing = maker.Missing();
            void Print(VoiceTake t) => Console.WriteLine($"{t.SceneId,-16} {t.Seconds,6:0.00}s  pauses {(t.Pauses.Count == 0 ? "none" : string.Join(' ', t.Pauses.Select(p => $"{p.From:0.00}-{p.To:0.00}")))}");
            if (cli.Has("list"))
            {
                foreach (var s in spoken)
                    if (missing.Contains(s)) Console.WriteLine($"{s.Id,-16} not recorded");
                    else Print(await maker.Inspect(s.Id));
                return 0;
            }
            var todo = missing;
            if (cli.Has("all")) todo = spoken;
            else if (cli.Get("scene") is { } ids)
                todo = [.. ids.Split(',').Select(id => spoken.Find(s => s.Id == id) ?? throw new ArgumentException($"Scene '{id}' has no narration."))];
            foreach (var s in todo) Print(await maker.MakeAsync(s));
            Console.WriteLine(todo.Count == 0 ? "Every line is recorded. Use --scene ID to replace one." : $"Recorded {todo.Count} line(s) in {maker.Folder}");
            return 0;
        }

        private static (LoadedDocument Doc, Timeline Timeline) Load(string path, bool printDiagnostics = true)
        {
            var doc = LoadedDocument.Load(path);
            var tl = Timeline.Build(doc);
            if (printDiagnostics)
                foreach (var d in tl.Diagnostics.Where(d => d.Severity != Severity.Info)) Console.Error.WriteLine(d);
            if (!Shaders.Available && Shaders.LastError != null) Console.Error.WriteLine($"warning: shader effects unavailable, using fallbacks: {Shaders.LastError}");
            return (doc, tl);
        }

        private static int ParseFrame(Timeline tl, string? text, int fallback)
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            var t = Time.Parse(text);
            return Math.Clamp(t.ToFrames(tl.Fps), 0, tl.TotalFrames);
        }

        /// <summary>Expands folders to the documents in them, so one command can render many videos.</summary>
        private static List<string> VideoFiles(Args a)
        {
            if (a.Positional.Count == 0) a.Require(0, "video file or folder");
            return a.Positional
                .SelectMany(p => Directory.Exists(p)
                    ? Directory.GetFiles(p, "*.yaml", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase)
                    : Enumerable.Repeat(p, 1))
                .DistinctBy(Path.GetFullPath, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static async Task<int> Render(Args a)
        {
            var files = VideoFiles(a);
            if (files.Count == 0) throw new ArgumentException("No .yaml documents found there.");
            var custom = a.Get("o", "output");
            if (custom != null && files.Count > 1) throw new ArgumentException("-o works with one video. Leave it out to give each video its own folder.");

            // Check every document first, so a long batch does not stop halfway.
            var jobs = new List<(string File, LoadedDocument Doc, Timeline Timeline, OutputFolder Folder)>();
            foreach (var file in files)
            {
                var (doc, tl) = Load(file);
                if (tl.Diagnostics.HasErrors) { Console.Error.WriteLine($"{file}: fix the errors above first (or run 'skiamator validate')."); return 2; }
                jobs.Add((file, doc, tl, OutputFolder.For(doc)));
            }
            if (custom == null)
                foreach (var (file, doc, _, folder) in jobs)
                {
                    var other = jobs.FirstOrDefault(j => j.File != file && j.Folder.Path.Equals(folder.Path, StringComparison.OrdinalIgnoreCase)).File
                        ?? folder.OtherOwner(OutputFolder.SourceOf(doc, file));
                    if (other != null)
                        throw new InvalidOperationException($"{file} and {other} both write to {folder.Name}. Give one of them a different title, or delete the folder if the document moved.");
                }

            for (int i = 0; i < jobs.Count; i++)
            {
                if (jobs.Count > 1) Console.WriteLine($"[{i + 1}/{jobs.Count}] {jobs[i].Folder.Name}");
                await RenderOne(a, jobs[i].File, jobs[i].Doc, jobs[i].Timeline, jobs[i].Folder, custom);
            }
            return 0;
        }

        public static int Index()
        {
            Console.WriteLine($"Wrote {OutputIndex.Write(Project.Find(Directory.GetCurrentDirectory()).OutputDir)}");
            return 0;
        }

        public static int Subtitles(Args a)
        {
            var (doc, tl) = Load(a.Require(0, "video file"));
            var srt = Timing.Subtitles.Build(tl) ?? throw new InvalidOperationException("No scene has a recorded voice line. Write narration and run 'skiamator voice'.");
            var output = Path.GetFullPath(a.Get("o", "output") ?? OutputFolder.For(doc).Subtitles);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.WriteAllText(output, srt);
            Console.WriteLine($"Wrote {output}");
            return 0;
        }

        private static async Task RenderOne(Args a, string file, LoadedDocument doc, Timeline tl, OutputFolder folder, string? custom)
        {
            var opts = new ExportOptions
            {
                Scale = a.GetDouble("scale", 1),
                Crf = (int)a.GetDouble("crf", 18),
                Preset = a.Get("preset") ?? "veryfast",
                Step = Math.Max(1, (int)a.GetDouble("step", 1)),
                FromFrame = a.Has("from") ? ParseFrame(tl, a.Get("from"), 0) : null,
                ToFrame = a.Has("to") ? ParseFrame(tl, a.Get("to"), tl.TotalFrames) : null,
            };
            var draft = DraftLabel(tl, opts);
            var output = custom ?? (draft != null ? folder.Draft(draft) : folder.Video);
            var sourceText = File.ReadAllText(file);
            Console.WriteLine($"Rendering {doc.Doc.Title ?? doc.Doc.Video}: {tl.Entries.Count} scenes, {tl.DurationSeconds:0.0}s, {tl.Width * opts.Scale:0}x{tl.Height * opts.Scale:0} @ {tl.Fps} fps");
            var sw = Stopwatch.StartNew();
            var last = -1;
            var progress = new Progress<ExportProgress>(p =>
            {
                var pct = p.Done * 100 / p.Total;
                if (pct / 5 != last / 5 || p.Done == p.Total)
                {
                    last = pct;
                    Console.Write($"\r  {pct,3}%  {p.Done}/{p.Total} frames  {p.FramesPerSecond:0.0} fps   ");
                }
            });
            await VideoExporter.ExportAsync(tl, output, opts, progress);
            if (custom == null && draft == null)
            {
                VideoExporter.Still(tl, PosterFrame(tl), folder.Poster);
                if (Timing.Subtitles.Build(tl) is { } srt) File.WriteAllText(folder.Subtitles, srt);
                folder.WriteRecord(file, sourceText, tl.DurationSeconds, DateTimeOffset.Now);
                OutputIndex.Write(doc.Project.OutputDir);
            }
            Console.WriteLine($"\nWrote {Path.GetFullPath(output)} in {sw.Elapsed.TotalSeconds:0.0}s");
        }

        /// <summary>Label of a partial or scaled render, or null for a finished video.</summary>
        private static string? DraftLabel(Timeline tl, ExportOptions o)
        {
            var parts = new List<string>();
            int from = o.FromFrame ?? 0, to = o.ToFrame ?? tl.TotalFrames;
            if (from > 0 || to < tl.TotalFrames) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{from / tl.Fps:0.##}s-to-{to / tl.Fps:0.##}s"));
            if (Math.Abs(o.Scale - 1) > 1e-6) parts.Add(string.Create(CultureInfo.InvariantCulture, $"{o.Scale * 100:0.#}pct"));
            if (o.Step > 1) parts.Add($"step{o.Step}");
            return parts.Count > 0 ? string.Join('-', parts) : null;
        }

        /// <summary>Late in the first scene after the brand opener, when its content is complete and no transition runs.</summary>
        private static int PosterFrame(Timeline tl)
        {
            var e = tl.Entries[Math.Min(1, tl.Entries.Count - 1)];
            return Math.Clamp(e.Start + e.Frames - e.OutOverlap - (int)(0.3 * tl.Fps), e.Start, tl.TotalFrames - 1);
        }

        public static int Still(Args a)
        {
            var path = a.Require(0, "video file");
            var (doc, tl) = Load(path);
            var at = a.Get("at") ?? "0s";
            var frame = Math.Min(ParseFrame(tl, at, 0), tl.TotalFrames - 1);
            var output = a.Get("o", "output") ?? OutputFolder.For(doc).Review(string.Create(CultureInfo.InvariantCulture, $"still-{frame / tl.Fps:000.00}s.png"));
            VideoExporter.Still(tl, frame, output, a.GetDouble("scale", 1));
            Console.WriteLine($"Wrote {Path.GetFullPath(output)} (frame {frame}, {frame / tl.Fps:0.00}s)");
            return 0;
        }

        public static int Sheet(Args a)
        {
            var path = a.Require(0, "video file");
            var (doc, tl) = Load(path);
            var cols = (int)a.GetDouble("cols", 4);
            var rows = (int)a.GetDouble("rows", 4);
            List<int>? frames = null;
            if (a.Get("scene") is { } sceneId)
            {
                var e = tl.Find(sceneId) ?? throw new ArgumentException($"No scene '{sceneId}'.");
                var n = cols * rows;
                frames = Enumerable.Range(0, n).Select(i => e.Start + (int)Math.Round(i * (e.Frames - 1) / (double)Math.Max(1, n - 1))).ToList();
            }
            var output = a.Get("o", "output") ?? OutputFolder.For(doc).Review(a.Get("scene") is { } id ? $"sheet-{id}.png" : "sheet.png");
            VideoExporter.ContactSheet(tl, output, cols, rows, (int)a.GetDouble("width", 480), frames);
            Console.WriteLine($"Wrote {Path.GetFullPath(output)}");
            return 0;
        }

        public static async Task<int> Preview(Args a)
        {
            var path = Path.GetFullPath(a.Require(0, "video file"));
            var port = (int)a.GetDouble("port", 5178);
            await PreviewServer.RunAsync(path, port);
            return 0;
        }

        public static int Validate(Args a)
        {
            var path = a.Require(0, "video file");
            var (_, tl) = Load(path, printDiagnostics: false);
            foreach (var d in tl.Diagnostics) Console.WriteLine(d);
            var errors = tl.Diagnostics.Count(d => d.Severity == Severity.Error);
            var warnings = tl.Diagnostics.Count(d => d.Severity == Severity.Warning);
            Console.WriteLine($"{(errors == 0 ? "OK" : "Problems found")}: {errors} error(s), {warnings} warning(s). {tl.Entries.Count} scenes, {tl.DurationSeconds:0.0}s.");
            return errors == 0 ? 0 : 2;
        }

        public static int ShowTimeline(Args a)
        {
            var (_, tl) = Load(a.Require(0, "video file"));
            Console.WriteLine($"{"id",-18} {"component",-18} {"start",8} {"length",8} {"out",14}");
            foreach (var e in tl.Entries)
                Console.WriteLine($"{e.Id,-18} {e.Component.GetType().Name,-18} {e.Start / tl.Fps,7:0.00}s {e.Frames / tl.Fps,7:0.00}s {(e.Out != null ? $"{e.Out.Type} {e.OutOverlap / tl.Fps:0.0}s" : "-"),14}");
            Console.WriteLine($"Total {tl.DurationSeconds:0.00}s ({tl.TotalFrames} frames at {tl.Fps} fps)");
            return 0;
        }

        public static int Components(Args a)
        {
            if (a.Has("json"))
            {
                var arr = new JsonArray(ComponentRegistry.Default.All.OrderBy(c => c.Name).Select(c => (JsonNode)new JsonObject
                {
                    ["name"] = c.Name, ["kind"] = c.Kind, ["category"] = c.Meta.Category, ["description"] = c.Description,
                    ["props"] = ComponentRegistry.Default.PropsSchema(c),
                }).ToArray());
                Console.WriteLine(arr.ToJsonString(new JsonSerializerOptions(ComponentRegistry.Readable) { WriteIndented = true }));
            }
            else Console.WriteLine(ComponentRegistry.Default.Describe());
            return 0;
        }

        public static int Schema(Args a)
        {
            var obj = new JsonObject();
            foreach (var c in ComponentRegistry.Default.All.OrderBy(c => c.Name)) obj[c.Name] = ComponentRegistry.Default.PropsSchema(c);
            Console.WriteLine(obj.ToJsonString(new JsonSerializerOptions(ComponentRegistry.Readable) { WriteIndented = true }));
            return 0;
        }

        public static async Task<int> New(Args a)
        {
            var brief = a.Require(0, "brief");
            var llm = AnthropicClient.FromEnvironment() ?? throw new InvalidOperationException("Set ANTHROPIC_API_KEY to generate documents.");
            var output = a.Get("o", "output") ?? throw new ArgumentException("Give an output path with -o videos/name.yaml.");
            var project = Project.Find(Path.GetDirectoryName(Path.GetFullPath(output))!);
            string? context = a.Get("context") is { } c ? File.ReadAllText(project.Resolve(c)) : null;
            var portrait = a.Has("portrait");
            var director = new Director(llm, ComponentRegistry.Default);
            Console.WriteLine($"Asking {llm.Model} for a document…");
            var tree = await director.CreateAsync(brief, new Director.CreateOptions
            {
                Name = Path.GetFileNameWithoutExtension(output),
                Width = portrait ? 1080 : 1920, Height = portrait ? 1920 : 1080,
                Context = context,
                Theme = a.Get("theme") ?? "default",
                TargetSeconds = a.Has("seconds") ? a.GetDouble("seconds", 60) : null,
            }, project);

            var decider = new SceneDecider(JevClient.FromEnvironment(), ComponentRegistry.Default);
            var (decided, decisions) = await decider.DecideAsync(tree);
            foreach (var d in decisions) Console.WriteLine($"  decided {d.SceneId}.{d.Field} = {d.Value} ({d.By}, p={d.Confidence:0.00})");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, YamlJson.ToYaml(decided));
            Console.WriteLine($"Wrote {output}. Preview it with: skiamator preview {output}");
            return 0;
        }

        public static async Task<int> Decide(Args a)
        {
            var path = a.Require(0, "video file");
            var doc = LoadedDocument.Load(path);
            var decider = new SceneDecider(JevClient.FromEnvironment(), ComponentRegistry.Default);
            var (tree, decisions) = await decider.DecideAsync(doc.Tree);
            if (decisions.Count == 0) { Console.WriteLine("Nothing to decide (no use: auto or transition: auto)."); return 0; }
            foreach (var d in decisions) Console.WriteLine($"{d.SceneId}.{d.Field} = {d.Value}  ({d.By}, p={d.Confidence:0.00})");
            if (a.Has("write")) { File.WriteAllText(path, YamlJson.ToYaml(tree)); Console.WriteLine($"Updated {path}."); }
            else Console.WriteLine("Dry run. Add --write to save.");
            return 0;
        }

        public static async Task<int> Edit(Args a)
        {
            var path = a.Require(0, "video file");
            var instruction = a.Require(1, "edit request");
            var doc = LoadedDocument.Load(path);
            var llm = AnthropicClient.FromEnvironment();
            var router = new EditRouter(JevClient.FromEnvironment(), llm != null ? new Director(llm, ComponentRegistry.Default) : null, ComponentRegistry.Default);
            var plan = await router.PlanAsync(doc, instruction);
            Console.WriteLine($"Route: {plan.Route}. {plan.Explanation}");
            if (plan.Ops.Count == 0) return plan.Route == "refused" ? 3 : 0;
            foreach (var op in plan.Ops) Console.WriteLine("  " + op);
            var problems = EditGuard.Check(doc.Tree, plan.Ops);
            if (problems.Count > 0) { foreach (var p in problems) Console.Error.WriteLine("refused: " + p); return 3; }
            var patched = JsonPatch.Apply(doc.Tree, plan.Ops);
            if (a.Has("write")) { File.WriteAllText(path, YamlJson.ToYaml(patched)); Console.WriteLine($"Updated {path}."); }
            else Console.WriteLine("Dry run. Add --write to save.");
            return 0;
        }

        public static int Patch(Args a)
        {
            var path = a.Require(0, "video file");
            var patchPath = a.Require(1, "patch file");
            var doc = LoadedDocument.Load(path);
            var ops = JsonPatch.Parse(JsonNode.Parse(File.ReadAllText(patchPath)));
            var patched = JsonPatch.Apply(doc.Tree, ops);
            var tl = Timeline.Build(doc.WithTree(patched));
            foreach (var d in tl.Diagnostics.Where(d => d.Severity != Severity.Info)) Console.Error.WriteLine(d);
            if (a.Has("write")) { File.WriteAllText(path, YamlJson.ToYaml(patched)); Console.WriteLine($"Applied {ops.Count} operation(s) to {path}."); }
            else Console.WriteLine(YamlJson.ToYaml(patched));
            return tl.Diagnostics.HasErrors ? 2 : 0;
        }
    }
}
