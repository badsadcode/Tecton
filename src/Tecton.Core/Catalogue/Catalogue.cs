using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Tecton.Serialization;

namespace Tecton.Catalogue;

/// <summary>
/// One box of a catalogue piece, in the piece's own frame (DECISIONS T27): <c>a</c> across its width from the left
/// (seen from the front), <c>d</c> from its back (0) to its front, <c>y</c> up from the floor. Metres.
/// </summary>
public sealed class Part
{
    /// <summary>A material role: BadBuilding's furniture roles (f_wood, f_wood_dark, f_fabric, f_fabric2, f_white,
    /// f_metal, f_black, f_kitchen, f_top) match the furniture around them; any other role uses <see cref="Color"/>.</summary>
    public string Role { get; set; } = "f_wood";
    /// <summary>"#rrggbb" for a role the interior doesn't have.</summary>
    public string? Color { get; set; }
    /// <summary>[a0, a1, d0, d1, y0, y1].</summary>
    public float[] Box { get; set; } = [];
}

/// <summary>A piece of furniture or a fixture that can be added to a room.</summary>
public sealed class Item
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The name in Polish, when the catalogue has one (shown beside the English one).</summary>
    public string? NamePl { get; set; }
    /// <summary>bedroom, living, dining, kitchen, bathroom, hall, office, children, decor…: for grouping only.</summary>
    public string Category { get; set; } = "misc";
    /// <summary>[width, depth, height]: the footprint and height, metres.</summary>
    public float[] Size { get; set; } = [1, 1, 1];
    /// <summary>Stands with its back to a wall (a wardrobe), or free (a table).</summary>
    public bool AgainstWall { get; set; } = true;
    public List<Part> Parts { get; set; } = [];

    public float Width => Size.Length > 0 ? Size[0] : 1;
    public float Depth => Size.Length > 1 ? Size[1] : 1;
    public float Height => Size.Length > 2 ? Size[2] : 1;
}

/// <summary>A catalogue file: <c>{"format": "tecton.catalogue", "format_version": 1, "name", "items": [...]}</c>.</summary>
public sealed class Library
{
    public const string FormatName = "tecton.catalogue";
    public string Format { get; set; } = FormatName;
    public int FormatVersion { get; set; } = 1;
    /// <summary>Short and unique: items are known as "&lt;name&gt;/&lt;item id&gt;".</summary>
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public List<Item> Items { get; set; } = [];
}

/// <summary>
/// Every piece Tecton can add (DECISIONS T27): the built-in library, then the user's (Tecton's data folder,
/// <c>catalogues/*.json</c>), then the project's own (<c>catalogues/*.json</c> beside the .tct file). Plain JSON
/// libraries, read at run time: a new library needs no new Tecton. A later library may replace an item of an
/// earlier one by using the same library name and item id.
/// </summary>
public sealed class Catalogue
{
    private readonly Dictionary<string, (Item Item, string Library)> _items = new(StringComparer.Ordinal);
    public List<Library> Libraries { get; } = [];
    /// <summary>Libraries that couldn't be read: file and reason. Shown, never fatal.</summary>
    public List<string> Problems { get; } = [];

    public IEnumerable<(string Id, Item Item)> Items => _items.Select(kv => (kv.Key, kv.Value.Item));
    public Item? Find(string id) => _items.TryGetValue(id, out var x) ? x.Item : null;

    public static string UserFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tecton", "catalogues");

    private static readonly JsonSerializerOptions Json = new(ProjectFile.Options) { UnmappedMemberHandling = default };
    private static readonly object CacheGate = new();
    private static readonly Dictionary<string, (string Stamp, Catalogue Value)> Cache = [];

    /// <summary>The catalogue for a project (its folder may be null: not saved yet). Cached until a library file changes.</summary>
    public static Catalogue For(string? projectFolder)
    {
        var folders = new[] { UserFolder, projectFolder == null ? null : Path.Combine(projectFolder, "catalogues") }.OfType<string>().ToList();
        var files = folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.json").Order(StringComparer.Ordinal)).ToList();
        var stamp = string.Join("|", files.Select(f => $"{f}@{File.GetLastWriteTimeUtc(f).Ticks}"));
        var key = projectFolder ?? "";
        lock (CacheGate)
        {
            if (Cache.TryGetValue(key, out var hit) && hit.Stamp == stamp) return hit.Value;
            var c = new Catalogue();
            c.Add(BuiltIn(), "built in");
            foreach (var f in files)
            {
                try { c.Add(Read(File.ReadAllText(f)), f); }
                catch (Exception e) when (e is JsonException or FormatException or IOException) { c.Problems.Add($"{f}: {e.Message.Split(" Path:")[0]}"); }
            }
            Cache[key] = (stamp, c);
            return c;
        }
    }

    public static Library Read(string json)
    {
        var lib = JsonSerializer.Deserialize<Library>(json, Json) ?? throw new FormatException("empty catalogue");
        if (lib.Format != Library.FormatName) throw new FormatException($"format is '{lib.Format}', expected '{Library.FormatName}'");
        if (string.IsNullOrWhiteSpace(lib.Name)) throw new FormatException("a catalogue needs a name");
        foreach (var i in lib.Items)
        {
            if (string.IsNullOrWhiteSpace(i.Id)) throw new FormatException($"an item in '{lib.Name}' has no id");
            if (i.Size.Length != 3 || i.Size.Any(v => v <= 0)) throw new FormatException($"{lib.Name}/{i.Id}: size must be [width, depth, height], all above 0");
            foreach (var part in i.Parts)
                if (part.Box.Length != 6) throw new FormatException($"{lib.Name}/{i.Id}: every part's box is [a0, a1, d0, d1, y0, y1]");
        }
        return lib;
    }

    private void Add(Library lib, string source)
    {
        Libraries.Add(lib);
        foreach (var i in lib.Items) _items[$"{lib.Name}/{i.Id}"] = (i, source);
    }

    private static Library? _builtIn;
    public static Library BuiltIn()
    {
        if (_builtIn != null) return _builtIn;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tecton.Catalogue.tecton.json")
            ?? throw new InvalidOperationException("the built-in catalogue is missing from Tecton.Core");
        using var r = new StreamReader(s);
        return _builtIn = Read(r.ReadToEnd());
    }

    /// <summary>The colour of a part: its own, else the usual look of BadBuilding's furniture role, else a plain wood.
    /// (Inside a building, BadBuilding's roles take that building's own look instead; see CATALOGUE.md.)</summary>
    public static string ColorOf(Part part) => part.Color ?? RoleColors.GetValueOrDefault(part.Role, "#8a7a68");

    public static readonly IReadOnlyDictionary<string, string> RoleColors = new Dictionary<string, string>
    {
        ["f_wood"] = "#a07850", ["f_wood_dark"] = "#5a3c28", ["f_fabric"] = "#4f6a5a", ["f_fabric2"] = "#a8b0b8", ["f_white"] = "#e8e6e0",
        ["f_metal"] = "#9aa0a4", ["f_black"] = "#1c1c1e", ["f_kitchen"] = "#e8e4d8", ["f_top"] = "#4a4a48",
    };

    /// <summary>"#rrggbb" → linear colour (as BadBuilding's materials are).</summary>
    public static Vector3 Linear(string hex)
    {
        hex = hex.TrimStart('#');
        float C(int i) { var v = int.Parse(hex.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f; return MathF.Pow(v, 2.2f); }
        return hex.Length == 6 ? new Vector3(C(0), C(2), C(4)) : new Vector3(0.5f);
    }
}
