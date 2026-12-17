using System.Numerics;
using System.Text.Json.Serialization;

namespace Tecton.Model;

/// <summary>
/// Where a node came from (T4). Kept for the node's whole life: an OSM building stays one after it is edited, so an
/// export can still say which real feature it replaces.
/// </summary>
public enum Origin { Handcrafted, Procedural, Osm, Imported }

/// <summary>The OSM feature a node was made from: enough to find it again on a refresh and for a game to replace it.</summary>
public sealed class OsmRef
{
    /// <summary>"way" or "relation" (buildings are never nodes).</summary>
    public required string Type { get; set; }
    public required long Id { get; set; }
    /// <summary>The tags as imported, untouched: the evidence behind the building's facts.</summary>
    public SortedDictionary<string, string> Tags { get; set; } = new(StringComparer.Ordinal);
    /// <summary>The feature's OSM version when imported, if the data said.</summary>
    public int? Version { get; set; }
    /// <summary>A fingerprint of the outline as imported (project space, to the centimetre). When the node's outline
    /// still has it, nobody has edited the shape, and a refresh may replace it (see OsmRefresh).</summary>
    public string? Geometry { get; set; }
    public override string ToString() => $"{Type}/{Id}";
}

public sealed class Provenance
{
    public Origin Origin { get; set; } = Origin.Handcrafted;
    public OsmRef? Osm { get; set; }
    /// <summary>Free text: where an imported thing came from, a licence or attribution line.</summary>
    public string? Note { get; set; }
}

/// <summary>Placement relative to the parent node: metres, +X east, +Y up, +Z south (T5), and a turn about +Y.</summary>
public sealed class Transform
{
    public Vector3 Position { get; set; }
    /// <summary>Degrees about +Y; positive turns +X towards −Z (counter-clockwise seen from above, as in glTF).</summary>
    public float Rotation { get; set; }
}

/// <summary>
/// One thing in a project. Every node has an id that never changes (T4): the GUI, the CLI, AI agents and exports all
/// refer to it by that id, so renaming or moving a node never breaks a reference.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SiteNode), "site")]
[JsonDerivedType(typeof(GroupNode), "group")]
[JsonDerivedType(typeof(BuildingNode), "building")]
[JsonDerivedType(typeof(ReferenceNode), "reference")]
[JsonDerivedType(typeof(StreetNode), "street")]
[JsonDerivedType(typeof(TerrainNode), "terrain")]
[JsonDerivedType(typeof(FenceNode), "fence")]
public abstract class Node
{
    [JsonPropertyOrder(-10)] public required string Id { get; set; }
    [JsonPropertyOrder(-9)] public string Name { get; set; } = "";
    [JsonPropertyOrder(-8)] public Transform Transform { get; set; } = new();
    [JsonPropertyOrder(-7)] public bool Visible { get; set; } = true;
    /// <summary>A locked node is never changed by an operation or a regeneration until it is unlocked.</summary>
    [JsonPropertyOrder(-6)] public bool Locked { get; set; }
    [JsonPropertyOrder(-5)] public Provenance Source { get; set; } = new();
    /// <summary>User metadata, for the author's own tools and for consumers; Tecton never interprets it.</summary>
    [JsonPropertyOrder(-4)] public SortedDictionary<string, string> Tags { get; set; } = new(StringComparer.Ordinal);
    [JsonPropertyOrder(100)] public List<Node> Children { get; set; } = [];

    [JsonIgnore] public string Kind => this switch { SiteNode => "site", GroupNode => "group", BuildingNode => "building", ReferenceNode => "reference", StreetNode => "street", TerrainNode => "terrain", FenceNode => "fence", _ => "node" };
    /// <summary>Whether this kind may hold children (a building's parts are not nodes yet).</summary>
    [JsonIgnore] public bool IsContainer => this is SiteNode or GroupNode;
}

/// <summary>A place: a property, a compound, a street. Holds buildings, structures and groups.</summary>
public sealed class SiteNode : Node;

/// <summary>Organisation only: no meaning beyond grouping and a shared transform.</summary>
public sealed class GroupNode : Node;

/// <summary>A footprint: outer ring and holes, plan points (x, z) in metres in the node's own space, no repeated last point.</summary>
public sealed class Footprint
{
    public List<Vector2> Outer { get; set; } = [];
    public List<List<Vector2>> Holes { get; set; } = [];
}

/// <summary>A door the author or OSM placed on the outline.</summary>
public sealed class EntranceDef
{
    public Vector2 Position { get; set; }
    /// <summary>"main", "service", "garage"…: passed on to the generator.</summary>
    public string Kind { get; set; } = "main";
}

/// <summary>
/// What is known about a building. Null means "not given": the generator infers it and says so. A value set here is
/// a decision of the author (or OSM's, see <see cref="Provenance"/>) and wins over anything the generator would choose.
/// </summary>
public sealed class BuildingFacts
{
    /// <summary>OSM building=* vocabulary: house, apartments, retail, industrial, garage, church, yes…</summary>
    public string? Type { get; set; }
    public int? Levels { get; set; }
    public float? Height { get; set; }
    /// <summary>Walls start this far above the ground (a part in the air).</summary>
    public float? MinHeight { get; set; }
    /// <summary>OSM roof:shape vocabulary: flat, gabled, hipped, pyramidal, skillion…</summary>
    public string? Roof { get; set; }
    public float? RoofHeight { get; set; }
    public int? StartYear { get; set; }
    public bool? Heritage { get; set; }
    public string? Architecture { get; set; }
    public string? Material { get; set; }
    public string? HouseNumber { get; set; }
    /// <summary>0 kept .. 1 a ruin.</summary>
    public float? Decay { get; set; }
}

/// <summary>How a building is generated. The engine is BadBuilding for now (T2); the field leaves room for others.</summary>
public sealed class GeneratorSettings
{
    public string Engine { get; set; } = "badbuilding";
    public ulong Seed { get; set; }
    /// <summary>Force a style (see <c>tecton styles</c>); null lets the generator choose from the facts.</summary>
    public string? Style { get; set; }
    /// <summary>A regional or alternate-world preset (e.g. "brutalist").</summary>
    public string? Preset { get; set; }
    /// <summary>Reroll one stage ("plan", "look", "facade", "detail") and keep the rest.</summary>
    public SortedDictionary<string, ulong> StageSeeds { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// A building: a footprint, what is known about it and how to generate it. Its geometry is never stored, only
/// derived, so any change of fact, style or seed regenerates it and nothing the author decided is lost (T4).
/// </summary>
public sealed class BuildingNode : Node
{
    public Footprint Footprint { get; set; } = new();
    public BuildingFacts Facts { get; set; } = new();
    public GeneratorSettings Generator { get; set; } = new();
    public List<EntranceDef> Entrances { get; set; } = [];
    /// <summary>Shops mapped in or at the building (plan points in its own space). Null: not known, the generator
    /// guesses; empty: known to have none.</summary>
    public List<System.Numerics.Vector2>? Shops { get; set; }
    /// <summary>What's inside (concept §4). Null: nothing, an exterior only (the default: interiors are big, and a
    /// street seen from a car doesn't need them).</summary>
    public InteriorSettings? Interior { get; set; }
}

/// <summary>How a building's inside is made: <c>generated</c>, BadBuilding plans the rooms, doors and furniture (its
/// D33, D38, D45); <c>authored</c>, the rooms and doors follow a plan the author drew (<see cref="InteriorSettings.Plan"/>,
/// DECISIONS T29), and BadBuilding builds it.</summary>
public enum InteriorMode { Generated, Authored }

public sealed class InteriorSettings
{
    public InteriorMode Mode { get; set; } = InteriorMode.Generated;
    /// <summary>Rolls the layout without touching the facade. Null: the building's own seed.</summary>
    public ulong? Seed { get; set; }
    /// <summary>Furniture in the flats (BadBuilding's NoorFengShui), or empty rooms.</summary>
    public bool Furnished { get; set; } = true;
    /// <summary>The author's changes to rooms, by room id (DECISIONS T26).</summary>
    public List<RoomEdit> Rooms { get; set; } = [];
    /// <summary>The author's changes to furniture, by piece id.</summary>
    public List<FurnitureEdit> Furniture { get; set; } = [];
    /// <summary>Pieces the author added from the catalogue (DECISIONS T27).</summary>
    public List<AddedPiece> Added { get; set; } = [];
    /// <summary>The drawn floor plan (<c>authored</c> mode, DECISIONS T29): BadBuilding's own plan format
    /// (<c>AuthoredPlan</c>, its D48, camelCase), kept as it is so a newer BadBuilding reads it. Null: the generator's
    /// plan (the author hasn't moved a wall yet).</summary>
    public System.Text.Json.Nodes.JsonObject? Plan { get; set; }

    public InteriorSettings Clone() => new()
    {
        Mode = Mode, Seed = Seed, Furnished = Furnished,
        Plan = (System.Text.Json.Nodes.JsonObject?)Plan?.DeepClone(),
        Rooms = Rooms.Select(r => new RoomEdit { Id = r.Id, Kind = r.Kind, Name = r.Name }).ToList(),
        Furniture = Furniture.Select(f => new FurnitureEdit { Id = f.Id, Offset = f.Offset, Turns = f.Turns, Removed = f.Removed }).ToList(),
        Added = Added.Select(a => new AddedPiece { Id = a.Id, Item = a.Item, Storey = a.Storey, Position = a.Position, Angle = a.Angle }).ToList(),
    };
}

/// <summary>A room made different from the generated plan: another kind (it is furnished as that kind) and/or a name.</summary>
public sealed class RoomEdit
{
    public required string Id { get; set; }
    /// <summary>bedroom, living, kitchen, bathroom, hall, storage… (others are left empty). Null: as generated.</summary>
    public string? Kind { get; set; }
    /// <summary>The author's name for the room ("Babcia's room"). Null: none.</summary>
    public string? Name { get; set; }
}

/// <summary>A piece added from the catalogue: where its centre stands in the building's own plan, on which storey, and
/// which way it faces (degrees, counter-clockwise from above; 0 = its front towards +Z, south in the building's plan).</summary>
public sealed class AddedPiece
{
    /// <summary>Its own id within the building ("a1", "a2"…); as furniture it is known as "added/&lt;id&gt;".</summary>
    public required string Id { get; set; }
    /// <summary>The catalogue item, "&lt;library&gt;/&lt;item&gt;", e.g. "tecton/wardrobe".</summary>
    public required string Item { get; set; }
    public int Storey { get; set; }
    public System.Numerics.Vector2 Position { get; set; }
    public float Angle { get; set; }
}

/// <summary>A piece of furniture moved, turned or taken away. The offset is in the building's own plan (x, z, metres),
/// so it stays right when the building moves or turns.</summary>
public sealed class FurnitureEdit
{
    public required string Id { get; set; }
    public System.Numerics.Vector2 Offset { get; set; }
    /// <summary>Quarter turns about the piece's centre, counter-clockwise seen from above.</summary>
    public int Turns { get; set; }
    public bool Removed { get; set; }
}

/// <summary>
/// A picture laid flat on the ground at real scale, to trace over: a map screenshot, a site plan, a scanned floor
/// plan (concept §10, §11). Seen only while authoring: never exported, never anyone's neighbour. The picture's centre
/// sits on the node's origin; its top edge faces north (−Z) before the node's rotation.
/// </summary>
public sealed class ReferenceNode : Node
{
    /// <summary>The image file: relative to the project file's folder, or absolute.</summary>
    public string Image { get; set; } = "";
    /// <summary>How wide the picture is on the ground, metres; the height follows the picture's proportions.</summary>
    public float Width { get; set; } = 50;
    /// <summary>0 invisible .. 1 opaque.</summary>
    public float Opacity { get; set; } = 0.6f;
}

/// <summary>
/// A street's centre line, as context: buildings turn their best face towards it (BadBuilding's facade exposure: a
/// kamienica's dressed front, shop fronts, the main door). Streets aren't exported (roads are the game's business,
/// concept §16); they only inform the buildings beside them.
/// </summary>
public sealed class StreetNode : Node
{
    /// <summary>The centre line, plan points in the node's own space.</summary>
    public List<System.Numerics.Vector2> Points { get; set; } = [];
    /// <summary>Half the width of the carriageway, metres.</summary>
    public float HalfWidth { get; set; } = 4;
}

/// <summary>
/// A fence or a wall along a line (concept §6, T57): wooden pickets or boards, chain link, a metal railing, PRL concrete
/// panels, a brick or a plastered wall; with gates and wickets in it. Generated like a building (BadBuilding's D70)
/// from what is stored here, never stored as a mesh; it follows the ground, and it is exported for games.
/// </summary>
public sealed class FenceNode : Node
{
    /// <summary>The line, plan points in the node's own space.</summary>
    public List<System.Numerics.Vector2> Points { get; set; } = [];
    /// <summary>The line goes round: its last point joins its first.</summary>
    public bool Closed { get; set; }
    /// <summary>wooden_picket, wooden_boards, chain_link, metal_railing, concrete_panel, brick_wall, plaster_wall.</summary>
    public string Style { get; set; } = "chain_link";
    /// <summary>Metres; null: the style's own.</summary>
    public float? Height { get; set; }
    public ulong Seed { get; set; }
    /// <summary>0 kept .. 1 falling down.</summary>
    public float Decay { get; set; }
    public List<GateDef> Gates { get; set; } = [];
}

/// <summary>A gap in a fence: its middle <see cref="At"/> metres along the line, how wide, and what fills it (gate,
/// wicket, opening).</summary>
public sealed class GateDef
{
    public float At { get; set; }
    public float Width { get; set; } = 3.5f;
    public string Kind { get; set; } = "gate";
}

/// <summary>
/// The ground's shape: a regular grid of heights (concept §5, §7: the studio authors on the ground, it doesn't
/// sculpt it). Buildings stand on it (their outline corners are sampled), streets and outlines follow it. Heights are
/// metres relative to the project's datum (<see cref="GeoReference.Elevation"/>). The grid is in the node's own space:
/// <see cref="Corner"/> is the north-west (lowest x, lowest z) sample, rows run south (+z), columns east (+x).
/// Not exported: terrain belongs to the game or another tool; it only informs the buildings.
/// </summary>
public sealed class TerrainNode : Node
{
    public System.Numerics.Vector2 Corner { get; set; }
    /// <summary>Metres between samples.</summary>
    public float Spacing { get; set; } = 20;
    public int Columns { get; set; }
    public int Rows { get; set; }
    /// <summary>Row by row from the north, <see cref="Columns"/> × <see cref="Rows"/> values, centimetres precision.</summary>
    [JsonConverter(typeof(Serialization.HeightsConverter))]
    public float[] Heights { get; set; } = [];
    /// <summary>Where the heights came from (dataset, date): shown to people, never interpreted.</summary>
    public string? Dataset { get; set; }

    /// <summary>The height at a point in the node's space: bilinear between samples, the edge value outside.</summary>
    public float HeightAt(System.Numerics.Vector2 p)
    {
        if (Columns < 1 || Rows < 1 || Heights.Length < Columns * Rows) return 0;
        var fx = Math.Clamp((p.X - Corner.X) / Spacing, 0, Columns - 1);
        var fz = Math.Clamp((p.Y - Corner.Y) / Spacing, 0, Rows - 1);
        int x0 = (int)MathF.Floor(fx), z0 = (int)MathF.Floor(fz);
        int x1 = Math.Min(x0 + 1, Columns - 1), z1 = Math.Min(z0 + 1, Rows - 1);
        float tx = fx - x0, tz = fz - z0;
        float H(int x, int z) => Heights[z * Columns + x];
        return (H(x0, z0) * (1 - tx) + H(x1, z0) * tx) * (1 - tz) + (H(x0, z1) * (1 - tx) + H(x1, z1) * tx) * tz;
    }
}
