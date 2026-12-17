using System.Globalization;
using System.Numerics;
using Tecton.Model;

namespace Tecton.Operations;

/// <summary>
/// One editable property of a node kind, read and written as text. The same table drives the desktop app's
/// property panel and the CLI's <c>tecton set</c> and <c>tecton properties</c> (T6), so both can always edit the
/// same things in the same way. Empty text or "null" unsets an optional value (the generator decides again).
/// </summary>
public sealed record PropertyDef(
    string Key,
    string Type,
    string Description,
    IReadOnlyList<string> Kinds,
    Func<Node, string?> Get,
    Action<Node, string?> Set)
{
    public bool AppliesTo(Node n) => Kinds.Count == 0 || Kinds.Contains(n.Kind);
}

/// <summary>The table of properties (see <see cref="PropertyDef"/>).</summary>
public static class Properties
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] Any = [];
    private static readonly string[] Building = ["building"];
    private static readonly string[] Reference = ["reference"];
    private static readonly string[] Fence = ["fence"];
    private static readonly string[] BuildingOrFence = ["building", "fence"];

    public static readonly IReadOnlyList<PropertyDef> All =
    [
        new("name", "text", "Display name", Any, n => n.Name, (n, v) => n.Name = v ?? ""),
        new("visible", "bool", "Shown in views and included in exports", Any, n => Bool(n.Visible), (n, v) => n.Visible = ParseBool(v) ?? true),
        new("locked", "bool", "Protected from every change until unlocked", Any, n => Bool(n.Locked), (n, v) => n.Locked = ParseBool(v) ?? false),
        new("position", "x,y,z", "Position relative to the parent, metres (+X east, +Y up, +Z south); x,z keeps y",
            Any, n => V3(n.Transform.Position), (n, v) => n.Transform.Position = ParsePosition(v, n.Transform.Position)),
        new("rotation", "degrees", "Turn about +Y, counter-clockwise seen from above", Any,
            n => F(n.Transform.Rotation), (n, v) => n.Transform.Rotation = ParseFloat(v) ?? 0),
        new("origin", "handcrafted|procedural|osm|imported", "Where the node came from", Any,
            n => n.Source.Origin.ToString().ToLowerInvariant(), (n, v) => n.Source.Origin = ParseEnum<Origin>(v ?? "handcrafted")),

        new("footprint", "x,z x,z ...", "Outer ring in the building's own space, metres; at least 3 points", Building,
            n => Ring(B(n).Footprint.Outer), (n, v) => B(n).Footprint.Outer = ParseRing(v ?? throw new FormatException("a footprint is required"))),
        new("holes", "x,z x,z ...; x,z ...", "Courtyards and light wells, rings separated by ';'; empty for none", Building,
            n => string.Join("; ", B(n).Footprint.Holes.Select(Ring)),
            (n, v) => B(n).Footprint.Holes = string.IsNullOrWhiteSpace(v) || v == "null" ? [] : v.Split(';').Select(ParseRing).ToList()),
        new("seed", "integer", "Generation seed: the same facts and seed give the same building", BuildingOrFence,
            n => n is FenceNode f ? f.Seed.ToString(Inv) : B(n).Generator.Seed.ToString(Inv),
            (n, v) => { var s = ulong.Parse(v ?? "0", Inv); if (n is FenceNode f) f.Seed = s; else B(n).Generator.Seed = s; }),
        new("style", "style name", "A building's style (tecton styles; empty lets the generator choose), or a fence's: wooden_picket, wooden_boards, chain_link, metal_railing, concrete_panel, brick_wall, plaster_wall", BuildingOrFence,
            n => n is FenceNode f ? f.Style : B(n).Generator.Style,
            (n, v) => { if (n is FenceNode f) f.Style = FenceStyle(v); else B(n).Generator.Style = Text(v); }),
        new("preset", "text", "Regional or alternate-world preset, e.g. brutalist", Building,
            n => B(n).Generator.Preset, (n, v) => B(n).Generator.Preset = Text(v)),
        new("type", "osm building=*", "house, apartments, retail, industrial, garage, church…", Building,
            n => B(n).Facts.Type, (n, v) => B(n).Facts.Type = Text(v)),
        new("levels", "integer", "Storeys above ground", Building,
            n => B(n).Facts.Levels?.ToString(Inv), (n, v) => B(n).Facts.Levels = ParseInt(v, min: 1)),
        new("height", "metres", "A building's total height including the roof; a fence's (empty: its style's)", BuildingOrFence,
            n => F(n is FenceNode f ? f.Height : B(n).Facts.Height),
            (n, v) => { if (n is FenceNode f) f.Height = ParseFloat(v, min: 0.4f, max: 4f); else B(n).Facts.Height = ParseFloat(v, min: 0.5f); }),
        new("min_height", "metres", "Walls start this far above the ground", Building,
            n => F(B(n).Facts.MinHeight), (n, v) => B(n).Facts.MinHeight = ParseFloat(v, min: 0)),
        new("roof", "osm roof:shape", "flat, gabled, hipped, pyramidal, skillion…", Building,
            n => B(n).Facts.Roof, (n, v) => B(n).Facts.Roof = Text(v)),
        new("roof_height", "metres", "Eaves to ridge", Building,
            n => F(B(n).Facts.RoofHeight), (n, v) => B(n).Facts.RoofHeight = ParseFloat(v, min: 0)),
        new("start_year", "year", "Year built: evidence for a style's age", Building,
            n => B(n).Facts.StartYear?.ToString(Inv), (n, v) => B(n).Facts.StartYear = ParseInt(v)),
        new("heritage", "bool", "Listed or historic", Building,
            n => B(n).Facts.Heritage is { } h ? Bool(h) : null, (n, v) => B(n).Facts.Heritage = ParseBool(v)),
        new("architecture", "osm building:architecture", "e.g. modernism, socialist_realism", Building,
            n => B(n).Facts.Architecture, (n, v) => B(n).Facts.Architecture = Text(v)),
        new("material", "text", "Wall material: brick, sandstone, concrete, wood, glass…", Building,
            n => B(n).Facts.Material, (n, v) => B(n).Facts.Material = Text(v)),
        new("house_number", "text", "Address number", Building,
            n => B(n).Facts.HouseNumber, (n, v) => B(n).Facts.HouseNumber = Text(v)),
        new("decay", "0..1", "0 kept, 1 a ruin", BuildingOrFence,
            n => F(n is FenceNode f ? f.Decay : B(n).Facts.Decay),
            (n, v) => { if (n is FenceNode f) f.Decay = ParseFloat(v, min: 0, max: 1) ?? 0; else B(n).Facts.Decay = ParseFloat(v, min: 0, max: 1); }),
        new("path", "x,z x,z ...", "A fence's line in its own space, metres; at least 2 points", Fence,
            n => Ring(((FenceNode)n).Points), (n, v) => ((FenceNode)n).Points = ParsePath(v ?? throw new FormatException("a fence needs a path"))),
        new("closed", "bool", "The fence goes round: its last point joins its first", Fence,
            n => Bool(((FenceNode)n).Closed), (n, v) => ((FenceNode)n).Closed = ParseBool(v) ?? false),
        new("gates", "at:width:kind; ...", "Gates along a fence: metres along it to the middle, width, gate|wicket|opening; empty for none", Fence,
            n => string.Join("; ", ((FenceNode)n).Gates.Select(g => $"{F(g.At)}:{F(g.Width)}:{g.Kind}")),
            (n, v) => ((FenceNode)n).Gates = ParseGates(v)),

        new("interior", "none|generated|authored", "What's inside: nothing (an exterior), rooms, doors and furniture planned by the generator, or a plan the author drew (walls moved, rooms split or merged, doorways added)", Building,
            n => B(n).Interior == null ? "none" : B(n).Interior!.Mode.ToString().ToLowerInvariant(),
            (n, v) =>
            {
                if (Text(v) is null or "none") { B(n).Interior = null; return; }
                var settings = B(n).Interior?.Clone() ?? new InteriorSettings();   // keeps the seed and the author's edits
                settings.Mode = ParseEnum<InteriorMode>(v!);
                if (settings.Mode == InteriorMode.Generated) settings.Plan = null;   // back to the generator's rooms
                B(n).Interior = settings;
            }),
        new("interior_seed", "integer", "Another layout for the same building (empty: the building's seed)", Building,
            n => B(n).Interior?.Seed?.ToString(Inv),
            (n, v) => { if (B(n).Interior is { } i) i.Seed = Text(v) is { } t ? ulong.Parse(t, Inv) : null; else if (Text(v) != null) throw new FormatException("set interior=generated first"); }),
        new("furnished", "bool", "Furniture in the rooms, or empty rooms", Building,
            n => B(n).Interior is { } i ? Bool(i.Furnished) : null,
            (n, v) => { if (B(n).Interior is { } i) i.Furnished = ParseBool(v) ?? true; else if (Text(v) != null) throw new FormatException("set interior=generated first"); }),
        new("half_width", "metres", "Half the street's width: buildings within reach of it face the street", ["street"],
            n => F(((StreetNode)n).HalfWidth), (n, v) => ((StreetNode)n).HalfWidth = ParseFloat(v, min: 0.5f) ?? 4),
        new("image", "path", "The picture: relative to the project file's folder, or absolute", Reference,
            n => R(n).Image, (n, v) => R(n).Image = Text(v) ?? throw new FormatException("a reference needs an image")),
        new("width", "metres", "How wide the picture is on the ground", Reference,
            n => F(R(n).Width), (n, v) => R(n).Width = ParseFloat(v, min: 0.01f) ?? throw new FormatException("a width is required")),
        new("opacity", "0..1", "0 invisible, 1 opaque", Reference,
            n => F(R(n).Opacity), (n, v) => R(n).Opacity = ParseFloat(v, min: 0, max: 1) ?? 0.6f),
    ];

    /// <summary>The fence styles (BadBuilding's D70).</summary>
    public static readonly IReadOnlyList<string> FenceStyles = ["wooden_picket", "wooden_boards", "chain_link", "metal_railing", "concrete_panel", "brick_wall", "plaster_wall"];

    private static string FenceStyle(string? v) => Text(v) is { } s && FenceStyles.Contains(s) ? s
        : throw new FormatException($"'{v}' is not a fence style ({string.Join(", ", FenceStyles)})");

    /// <summary>"x,z x,z…", two points or more.</summary>
    public static List<Vector2> ParsePath(string v)
    {
        var pts = v.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(p =>
        {
            var a = Numbers(p);
            return a.Length == 2 ? new Vector2(a[0], a[1]) : throw new FormatException($"'{p}' is not a point x,z");
        }).ToList();
        if (pts.Count < 2) throw new FormatException($"a path needs at least 2 points, got {pts.Count}");
        return pts;
    }

    /// <summary>"at:width:kind; …" (kind gate, wicket or opening; gate when left out).</summary>
    public static List<GateDef> ParseGates(string? v) => IsNull(v) ? [] : v!.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(g =>
    {
        var parts = g.Trim().Split(':');
        if (parts.Length is < 2 or > 3) throw new FormatException($"'{g.Trim()}' is not at:width or at:width:kind");
        var kind = parts.Length == 3 ? parts[2].Trim().ToLowerInvariant() : "gate";
        if (kind is not ("gate" or "wicket" or "opening")) throw new FormatException($"'{kind}' is not gate, wicket or opening");
        return new GateDef { At = ParseFloat(parts[0], min: 0) ?? 0, Width = ParseFloat(parts[1], min: 0.6f, max: 12f) ?? 1, Kind = kind };
    }).ToList();

    public static PropertyDef? Find(string key) => All.FirstOrDefault(p => p.Key == key.Trim().ToLowerInvariant().Replace('-', '_'));

    public static IEnumerable<PropertyDef> For(Node n) => All.Where(p => p.AppliesTo(n));

    // ----- text formats -----

    private static BuildingNode B(Node n) => n as BuildingNode ?? throw new FormatException($"'{n.Id}' is a {n.Kind}, not a building");
    private static ReferenceNode R(Node n) => n as ReferenceNode ?? throw new FormatException($"'{n.Id}' is a {n.Kind}, not a reference image");
    private static string Bool(bool b) => b ? "true" : "false";
    private static string? F(float? f) => f?.ToString("R", Inv);
    private static string V3(Vector3 v) => $"{F(v.X)},{F(v.Y)},{F(v.Z)}";
    public static string Ring(IEnumerable<Vector2> ring) => string.Join(" ", ring.Select(p => $"{F(p.X)},{F(p.Y)}"));
    private static bool IsNull(string? v) => string.IsNullOrWhiteSpace(v) || v.Trim() == "null";
    private static string? Text(string? v) => IsNull(v) ? null : v!.Trim();

    public static bool? ParseBool(string? v) => IsNull(v) ? null : v!.Trim().ToLowerInvariant() switch
    {
        "true" or "yes" or "1" or "on" => true,
        "false" or "no" or "0" or "off" => false,
        _ => throw new FormatException($"'{v}' is not true or false"),
    };

    public static int? ParseInt(string? v, int? min = null)
    {
        if (IsNull(v)) return null;
        if (!int.TryParse(v, NumberStyles.Integer, Inv, out var i)) throw new FormatException($"'{v}' is not a whole number");
        if (i < min) throw new FormatException($"{i} is below the minimum {min}");
        return i;
    }

    public static float? ParseFloat(string? v, float? min = null, float? max = null)
    {
        if (IsNull(v)) return null;
        if (!float.TryParse(v, NumberStyles.Float, Inv, out var f) || !float.IsFinite(f)) throw new FormatException($"'{v}' is not a number (use a dot for decimals)");
        if (f < min) throw new FormatException($"{f} is below the minimum {min}");
        if (f > max) throw new FormatException($"{f} is above the maximum {max}");
        return f;
    }

    public static T ParseEnum<T>(string v) where T : struct, Enum =>
        Enum.TryParse<T>(v.Trim(), ignoreCase: true, out var e) && Enum.IsDefined(e)
            ? e : throw new FormatException($"'{v}' is not one of {string.Join(", ", Enum.GetNames<T>().Select(s => s.ToLowerInvariant()))}");

    /// <summary>"x,z" or "x,y,z"; "x,z" keeps the current height.</summary>
    public static Vector3 ParsePosition(string? v, Vector3 current)
    {
        if (IsNull(v)) return Vector3.Zero;
        var a = Numbers(v!);
        return a.Length switch
        {
            2 => new Vector3(a[0], current.Y, a[1]),
            3 => new Vector3(a[0], a[1], a[2]),
            _ => throw new FormatException($"'{v}' is not x,z or x,y,z"),
        };
    }

    /// <summary>"x,z x,z x,z…" (spaces between points; a repeated first point at the end is dropped).</summary>
    public static List<Vector2> ParseRing(string v)
    {
        var pts = v.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(p =>
        {
            var a = Numbers(p);
            return a.Length == 2 ? new Vector2(a[0], a[1]) : throw new FormatException($"'{p}' is not a point x,z");
        }).ToList();
        if (pts.Count > 1 && pts[0] == pts[^1]) pts.RemoveAt(pts.Count - 1);
        if (pts.Count < 3) throw new FormatException($"a ring needs at least 3 points, got {pts.Count}");
        return pts;
    }

    private static float[] Numbers(string s) => s.Split(',').Select(x =>
        float.TryParse(x.Trim(), NumberStyles.Float, Inv, out var f) && float.IsFinite(f) ? f : throw new FormatException($"'{x}' is not a number")).ToArray();
}
