using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tecton.Model;

namespace Tecton.Serialization;

/// <summary>A .tct file could not be read: what and where, for people and agents alike.</summary>
public sealed class ProjectFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads and writes .tct files (T3): UTF-8 JSON, snake_case, indented, nulls left out, points as [x, z] arrays.
/// The same project always writes the same bytes, so files diff cleanly in git and agents can compare them.
/// </summary>
public static class ProjectFile
{
    public const string Extension = ".tct";

    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = true,
            IndentSize = 2,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // "+X east", "©", "ł" as typed: people read these files
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DictionaryKeyPolicy = null,                                 // tag keys stay exactly as given (building:levels)
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            RespectNullableAnnotations = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // a typo in a hand-written file is an error, not silence
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        o.Converters.Add(new Vector2Converter());
        o.Converters.Add(new Vector3Converter());
        o.Converters.Add(new RingConverter());
        o.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver { Modifiers = { SkipEmptyCollections } };
        o.MakeReadOnly();
        return o;
    }

    public static string ToJson(Project p) => JsonSerializer.Serialize(p, Options) + "\n";

    public static Project FromJson(string json)
    {
        Project? p;
        try { p = JsonSerializer.Deserialize<Project>(json, Options); }
        catch (JsonException e)
        {
            var where = e.LineNumber is { } l ? $" (line {l + 1}{(e.Path is { } path ? $", at {path}" : "")})" : "";
            throw new ProjectFormatException($"not a valid Tecton project{where}: {e.Message.Split(" Path:")[0]}", e);
        }
        if (p == null) throw new ProjectFormatException("the file is empty or null");
        if (p.Format != Project.FormatName) throw new ProjectFormatException($"format is '{p.Format}', expected '{Project.FormatName}'");
        if (p.FormatVersion > Project.CurrentFormatVersion)
            throw new ProjectFormatException($"format version {p.FormatVersion} is newer than this Tecton understands ({Project.CurrentFormatVersion}): update Tecton");
        return p;
    }

    public static Project Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"no project at '{path}'", path);
        return FromJson(File.ReadAllText(path, Encoding.UTF8));
    }

    /// <summary>Writes through a temporary file and a rename, so a crash mid-write never leaves half a project.</summary>
    public static void Save(Project p, string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, ToJson(p), new UTF8Encoding(false));
        File.Move(tmp, full, overwrite: true);
    }

    /// <summary>Leaves out empty lists and maps (no "tags": {}), except the project's node list.</summary>
    private static void SkipEmptyCollections(System.Text.Json.Serialization.Metadata.JsonTypeInfo info)
    {
        foreach (var prop in info.Properties)
        {
            if (prop.Name == "nodes" || !typeof(System.Collections.ICollection).IsAssignableFrom(prop.PropertyType)) continue;
            prop.ShouldSerialize = (_, v) => v is System.Collections.ICollection { Count: > 0 };
        }
    }

    internal static string Num(float f) => f.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>[x, z]: a plan point, on one line.</summary>
    private sealed class Vector2Converter : JsonConverter<Vector2>
    {
        public override Vector2 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            var a = ReadArray(ref r, 2, "a plan point [x, z]");
            return new Vector2(a[0], a[1]);
        }
        public override void Write(Utf8JsonWriter w, Vector2 v, JsonSerializerOptions o) =>
            w.WriteRawValue($"[{Num(v.X)}, {Num(v.Y)}]", skipInputValidation: true);
    }

    /// <summary>[x, y, z] on one line.</summary>
    private sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public override Vector3 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            var a = ReadArray(ref r, 3, "a point [x, y, z]");
            return new Vector3(a[0], a[1], a[2]);
        }
        public override void Write(Utf8JsonWriter w, Vector3 v, JsonSerializerOptions o) =>
            w.WriteRawValue($"[{Num(v.X)}, {Num(v.Y)}, {Num(v.Z)}]", skipInputValidation: true);
    }

    /// <summary>A ring of plan points on one line: [[x, z], [x, z], ...].</summary>
    private sealed class RingConverter : JsonConverter<List<Vector2>>
    {
        public override List<Vector2> Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("expected a ring [[x, z], ...]");
            var list = new List<Vector2>();
            while (r.Read() && r.TokenType != JsonTokenType.EndArray)
            {
                var a = ReadArray(ref r, 2, "a plan point [x, z]");
                list.Add(new Vector2(a[0], a[1]));
            }
            return list;
        }
        public override void Write(Utf8JsonWriter w, List<Vector2> v, JsonSerializerOptions o) =>
            w.WriteRawValue("[" + string.Join(", ", v.Select(p => $"[{Num(p.X)}, {Num(p.Y)}]")) + "]", skipInputValidation: true);
    }

    private static float[] ReadArray(ref Utf8JsonReader r, int n, string what)
    {
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException($"expected {what}");
        var a = new float[n];
        for (var i = 0; i < n; i++)
        {
            if (!r.Read() || r.TokenType != JsonTokenType.Number) throw new JsonException($"expected {what}");
            a[i] = r.GetSingle();
        }
        if (!r.Read() || r.TokenType != JsonTokenType.EndArray) throw new JsonException($"expected {what}: too many numbers");
        return a;
    }
}

/// <summary>Terrain heights on one line, to the centimetre: a 50 × 50 grid stays one readable line, not 2,500.</summary>
public sealed class HeightsConverter : JsonConverter<float[]>
{
    public override float[] Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("expected an array of heights");
        var list = new List<float>();
        while (r.Read() && r.TokenType != JsonTokenType.EndArray)
        {
            if (r.TokenType != JsonTokenType.Number) throw new JsonException("expected a number");
            list.Add(r.GetSingle());
        }
        return [.. list];
    }

    public override void Write(Utf8JsonWriter w, float[] v, JsonSerializerOptions o) =>
        w.WriteRawValue("[" + string.Join(", ", v.Select(h => MathF.Round(h, 2).ToString("0.##", CultureInfo.InvariantCulture))) + "]", skipInputValidation: true);
}
