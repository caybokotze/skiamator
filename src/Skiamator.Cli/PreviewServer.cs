using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Skiamator.Ai;
using Skiamator.Components;
using Skiamator.Document;
using Skiamator.Rendering;
using Skiamator.Timing;
using SkiaSharp;

namespace Skiamator.Cli;

/// <summary>
/// Local preview: renders frames on demand for a scrubbable player, hot-reloads when the YAML or
/// theme changes, lets you edit the document in the browser, and routes AI edit requests.
/// </summary>
public static class PreviewServer
{
    private sealed class State
    {
        public required string Path { get; init; }
        public LoadedDocument? Doc;
        public Timeline? Timeline;
        public int Version;
        public string? Error;
        public readonly ConcurrentDictionary<(int, int, int), byte[]> Cache = new();
        public readonly object Gate = new();
        /// <summary>The mixed sound of this version, made on the first request. Null when the video has no sound.</summary>
        public Lazy<Task<byte[]?>> Audio = new(() => Task.FromResult<byte[]?>(null));

        public void Reload()
        {
            lock (Gate)
            {
                try
                {
                    var doc = LoadedDocument.Load(Path);
                    var tl = Timeline.Build(doc);
                    Doc = doc; Timeline = tl; Error = null;
                    Audio = new(() => MixAsync(tl));
                }
                catch (Exception ex) { Error = ex.Message; }
                Version++;
                Cache.Clear();
            }
        }
    }

    private static async Task<byte[]?> MixAsync(Timeline tl)
    {
        var file = Path.Combine(Path.GetTempPath(), $"skiamator-{Guid.NewGuid():N}.m4a");
        try { return await VideoExporter.ExportAudioAsync(tl, file) ? await File.ReadAllBytesAsync(file) : null; }
        finally { File.Delete(file); }
    }

    public static async Task RunAsync(string path, int port)
    {
        var state = new State { Path = path };
        state.Reload();

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls($"http://localhost:{port}");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var app = builder.Build();

        using var watcher = Watch(state);

        app.MapGet("/", () => Results.Content(LoadHtml(), "text/html; charset=utf-8"));

        app.MapGet("/api/info", () =>
        {
            lock (state.Gate)
            {
                var tl = state.Timeline;
                var info = new JsonObject
                {
                    ["version"] = state.Version,
                    ["file"] = state.Path,
                    ["error"] = state.Error,
                };
                if (tl != null)
                {
                    info["fps"] = tl.Fps; info["frames"] = tl.TotalFrames; info["width"] = tl.Width; info["height"] = tl.Height;
                    info["audio"] = state.Doc!.Doc.Audio != null;
                    info["title"] = state.Doc!.Doc.Title ?? state.Doc.Doc.Video;
                    info["scenes"] = new JsonArray(tl.Entries.Select(e => (JsonNode)new JsonObject
                    {
                        ["id"] = e.Id, ["use"] = e.Spec.Use, ["start"] = e.Start, ["frames"] = e.Frames,
                        ["intent"] = e.Spec.Intent, ["locked"] = e.Spec.Locked,
                        ["transition"] = e.Out?.Type, ["overlap"] = e.OutOverlap,
                    }).ToArray());
                    info["diagnostics"] = new JsonArray(tl.Diagnostics.Select(d => (JsonNode)new JsonObject
                    {
                        ["severity"] = d.Severity.ToString().ToLowerInvariant(), ["path"] = d.Path, ["message"] = d.Message,
                    }).ToArray());
                }
                return Results.Content(info.ToJsonString(), "application/json");
            }
        });

        app.MapGet("/api/frame/{n:int}", (int n, double? scale) =>
        {
            Timeline? tl; int version;
            lock (state.Gate) { tl = state.Timeline; version = state.Version; }
            if (tl == null) return Results.NotFound();
            var s = Math.Clamp(scale ?? 0.5, 0.1, 1);
            var key = (version, n, (int)(s * 100));
            var bytes = state.Cache.GetOrAdd(key, _ =>
            {
                var r = new FrameRenderer(tl, s);
                using var data = r.Encode(Math.Clamp(n, 0, tl.TotalFrames - 1), SKEncodedImageFormat.Jpeg, 85);
                return data.ToArray();
            });
            if (state.Cache.Count > 1500) state.Cache.Clear();
            return Results.Bytes(bytes, "image/jpeg");
        });

        app.MapGet("/api/audio", async () =>
        {
            Lazy<Task<byte[]?>> audio;
            lock (state.Gate) audio = state.Audio;
            try { return await audio.Value is { } bytes ? Results.Bytes(bytes, "audio/mp4", enableRangeProcessing: true) : Results.NoContent(); }
            catch (Exception ex) { return Results.Problem(ex.Message); }
        });

        app.MapGet("/api/doc", () => Results.Text(File.ReadAllText(state.Path), "text/plain; charset=utf-8"));

        app.MapPut("/api/doc", async (HttpRequest req) =>
        {
            using var reader = new StreamReader(req.Body);
            var text = await reader.ReadToEndAsync();
            try
            {
                var doc = LoadedDocument.FromYaml(text, state.Path);
                var tl = Timeline.Build(doc);
                if (tl.Diagnostics.HasErrors)
                    return Results.Json(new { ok = false, problems = tl.Diagnostics.Select(d => d.ToString()) });
                await File.WriteAllTextAsync(state.Path, text);
                state.Reload();
                return Results.Json(new { ok = true, problems = tl.Diagnostics.Select(d => d.ToString()) });
            }
            catch (SceneDocumentException ex) { return Results.Json(new { ok = false, problems = new[] { ex.Message } }); }
        });

        app.MapPost("/api/edit", async (HttpRequest req) =>
        {
            var body = await JsonNode.ParseAsync(req.Body);
            var instruction = (string?)body?["instruction"] ?? "";
            LoadedDocument? doc;
            lock (state.Gate) doc = state.Doc;
            if (doc == null) return Results.Json(new { ok = false, message = "The document does not load; fix it first." });
            var llm = AnthropicClient.FromEnvironment();
            var router = new EditRouter(JevClient.FromEnvironment(), llm != null ? new Director(llm, ComponentRegistry.Default) : null, ComponentRegistry.Default);
            try
            {
                var plan = await router.PlanAsync(doc, instruction);
                if (plan.Ops.Count == 0) return Results.Json(new { ok = false, message = $"{plan.Route}: {plan.Explanation}" });
                var problems = EditGuard.Check(doc.Tree, plan.Ops);
                if (problems.Count > 0) return Results.Json(new { ok = false, message = string.Join("\n", problems) });
                var patched = JsonPatch.Apply(doc.Tree, plan.Ops);
                await File.WriteAllTextAsync(state.Path, YamlJson.ToYaml(patched));
                state.Reload();
                return Results.Json(new { ok = true, message = $"{plan.Route}: {plan.Explanation}", ops = plan.Ops.Select(o => o.ToString()) });
            }
            catch (Exception ex) { return Results.Json(new { ok = false, message = ex.Message }); }
        });

        Console.WriteLine($"Skiamator preview for {path}");
        Console.WriteLine($"Open http://localhost:{port}  (Ctrl+C to stop). Edits to the YAML or theme reload automatically.");
        await app.RunAsync();
    }

    private static FileSystemWatcher Watch(State state)
    {
        var project = Project.Find(state.Path);
        var watcher = new FileSystemWatcher(project.Root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        var pending = 0;
        void OnChange(object _, FileSystemEventArgs e)
        {
            if (!(e.FullPath.EndsWith(".yaml") || e.FullPath.EndsWith(".yml") || e.FullPath.EndsWith(".svg") || e.FullPath.EndsWith(".wav") || e.FullPath.EndsWith(".mp3"))) return;
            if (Interlocked.Exchange(ref pending, 1) == 1) return;
            _ = Task.Run(async () =>
            {
                await Task.Delay(250);
                Interlocked.Exchange(ref pending, 0);
                state.Reload();
                Console.WriteLine($"Reloaded (v{state.Version}){(state.Error != null ? ": " + state.Error : "")}");
            });
        }
        watcher.Changed += OnChange;
        watcher.Created += OnChange;
        watcher.Renamed += (s, e) => OnChange(s, e);
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private static string LoadHtml()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("preview.html");
        if (stream == null) return "<h1>preview.html missing</h1>";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
