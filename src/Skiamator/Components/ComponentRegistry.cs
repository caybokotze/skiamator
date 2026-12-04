using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Skiamator.Document;

namespace Skiamator.Components;

public sealed record ComponentInfo(string Name, Type Type, SceneComponentAttribute Meta, IReadOnlyList<PropInfo> Props)
{
    public string Description => Meta.Description;
    public string Kind => Meta.Kind;
}

public sealed record PropInfo(string Name, Type Type, string Description, string? Example, JsonNode? Default);

/// <summary>
/// Finds components by reflection, binds document props to them, and describes them as JSON Schema
/// for the LLM and as choices for Jev.
/// </summary>
public sealed class ComponentRegistry
{
    private readonly Dictionary<string, ComponentInfo> _byName = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<ComponentInfo> All => _byName.Values;

    public static ComponentRegistry Default { get; } = FromAssemblies(typeof(ComponentRegistry).Assembly);

    public static ComponentRegistry FromAssemblies(params Assembly[] assemblies)
    {
        var reg = new ComponentRegistry();
        foreach (var asm in assemblies) reg.Add(asm);
        return reg;
    }

    /// <summary>Registers every component of an assembly. Call it at startup, before a document loads.</summary>
    public void Add(Assembly assembly)
    {
        foreach (var type in assembly.GetTypes())
            if (!type.IsAbstract && typeof(Component).IsAssignableFrom(type) && type.GetCustomAttribute<SceneComponentAttribute>() is { } meta)
                Register(type, meta);
    }

    public void Register(Type type, SceneComponentAttribute meta)
    {
        var instance = (Component)Activator.CreateInstance(type)!;
        var props = new List<PropInfo>();
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetCustomAttribute<PropAttribute>() is not { } attr || !p.CanWrite) continue;
            JsonNode? def = null;
            try { def = JsonSerializer.SerializeToNode(p.GetValue(instance), p.PropertyType, PropOptions); } catch { }
            props.Add(new PropInfo(JsonNamingPolicy.CamelCase.ConvertName(p.Name), p.PropertyType, attr.Description, attr.Example, def));
        }
        _byName[meta.Name] = new ComponentInfo(meta.Name, type, meta, props);
    }

    public bool TryGet(string name, out ComponentInfo info) => _byName.TryGetValue(name, out info!);

    internal static readonly JsonSerializerOptions PropOptions = VideoDocument.CreateOptions();

    /// <summary>JSON output without \uXXXX escapes, for prompts and docs.</summary>
    public static readonly JsonSerializerOptions Readable = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Creates a component and binds its props. Problems are reported, not thrown, so one bad prop does not sink a render.</summary>
    public Component? Create(string name, JsonObject? props, string path, Diagnostics diags)
    {
        if (!TryGet(name, out var info))
        {
            var suggestion = _byName.Keys.OrderBy(k => Levenshtein(k.ToLowerInvariant(), name.ToLowerInvariant())).FirstOrDefault();
            diags.Error(path + "/use", $"Unknown component '{name}'." + (suggestion != null ? $" Did you mean '{suggestion}'?" : ""));
            return null;
        }

        if (props != null)
        {
            var known = info.Props.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in props.Select(kv => kv.Key))
                if (!known.Contains(key))
                    diags.Warn($"{path}/props/{key}", $"{info.Name} has no prop '{key}'. Known props: {string.Join(", ", known)}.");
        }

        try
        {
            if (props == null || props.Count == 0) return (Component)Activator.CreateInstance(info.Type)!;
            return (Component?)props.Deserialize(info.Type, PropOptions) ?? (Component)Activator.CreateInstance(info.Type)!;
        }
        catch (JsonException ex)
        {
            diags.Error(path + "/props" + (ex.Path is { Length: > 1 } p ? "/" + p.TrimStart('$', '.').Replace('.', '/') : ""), $"Invalid prop value: {ex.Message.Split(". Path:")[0]}");
            return (Component)Activator.CreateInstance(info.Type)!;
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or NotSupportedException)
        {
            diags.Error(path + "/props", $"Invalid prop value: {ex.Message}");
            return (Component)Activator.CreateInstance(info.Type)!;
        }
    }

    // ------------------------------------------------------------------ schema

    public JsonObject PropsSchema(ComponentInfo info)
    {
        var props = new JsonObject();
        foreach (var p in info.Props)
        {
            var s = TypeSchema(p.Type, 0);
            s["description"] = p.Description;
            if (p.Default is not null && p.Default is not JsonArray { Count: 0 }) s["default"] = p.Default.DeepClone();
            if (p.Example != null) s["examples"] = new JsonArray(p.Example);
            props[p.Name] = s;
        }
        return new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = props };
    }

    private JsonObject TypeSchema(Type t, int depth)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        if (u == typeof(string)) return new JsonObject { ["type"] = "string" };
        if (u == typeof(bool)) return new JsonObject { ["type"] = "boolean" };
        if (u == typeof(int) || u == typeof(long)) return new JsonObject { ["type"] = "integer" };
        if (u == typeof(float) || u == typeof(double) || u == typeof(decimal)) return new JsonObject { ["type"] = "number" };
        if (u == typeof(Time)) return new JsonObject { ["type"] = "string", ["pattern"] = "^(auto|[0-9.]+(ms|s|f)?)$", ["description"] = "Time such as 1.5s, 400ms or 45f" };
        if (u.IsEnum) return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Enum.GetNames(u).Select(n => (JsonNode)JsonNamingPolicy.CamelCase.ConvertName(n)).ToArray()) };
        if (u.IsGenericType && u.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            return new JsonObject { ["type"] = "object", ["additionalProperties"] = TypeSchema(u.GetGenericArguments()[1], depth + 1) };
        if (u != typeof(string) && typeof(IEnumerable).IsAssignableFrom(u))
        {
            var elem = u.IsArray ? u.GetElementType()! : u.GetGenericArguments().FirstOrDefault() ?? typeof(object);
            return new JsonObject { ["type"] = "array", ["items"] = TypeSchema(elem, depth + 1) };
        }
        if (u.IsClass && depth < 4)
        {
            var props = new JsonObject();
            object? inst = null;
            try { inst = Activator.CreateInstance(u); } catch { }
            foreach (var p in u.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
            {
                var s = TypeSchema(p.PropertyType, depth + 1);
                if (p.GetCustomAttribute<PropAttribute>() is { } a) s["description"] = a.Description;
                props[JsonNamingPolicy.CamelCase.ConvertName(p.Name)] = s;
            }
            return new JsonObject { ["type"] = "object", ["properties"] = props };
        }
        return new JsonObject();
    }

    /// <summary>Compact, human-readable catalogue of components and props (used in prompts and the CLI).</summary>
    public string Describe(string? kind = null)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in All.Where(c => kind == null || c.Kind == kind).OrderBy(c => c.Meta.Category).ThenBy(c => c.Name))
        {
            sb.AppendLine($"## {c.Name}  ({c.Kind}, {c.Meta.Category}, default {((Component)Activator.CreateInstance(c.Type)!).DefaultDuration:0.#}s)");
            sb.AppendLine(c.Description);
            foreach (var p in c.Props)
            {
                var def = p.Default is null or JsonArray { Count: 0 } ? "" : $" = {p.Default.ToJsonString(Readable)}";
                if (def.Length > 90) def = def[..87] + "...";
                sb.AppendLine($"  - {p.Name} ({FriendlyType(p.Type)}){def}: {p.Description}");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string FriendlyType(Type t)
    {
        var u = Nullable.GetUnderlyingType(t) ?? t;
        if (u == typeof(string)) return "text";
        if (u == typeof(bool)) return "bool";
        if (u == typeof(int) || u == typeof(long)) return "int";
        if (u == typeof(float) || u == typeof(double)) return "number";
        if (u == typeof(Time)) return "time";
        if (u.IsEnum) return string.Join("|", Enum.GetNames(u).Select(n => JsonNamingPolicy.CamelCase.ConvertName(n)));
        if (u.IsGenericType && typeof(IEnumerable).IsAssignableFrom(u)) return $"list of {FriendlyType(u.GetGenericArguments()[0])}";
        return u.Name;
    }

    private static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
