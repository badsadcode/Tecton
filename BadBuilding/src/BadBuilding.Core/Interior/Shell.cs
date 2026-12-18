using System.Numerics;
using BadBuilding.Model;

namespace BadBuilding.Interior;

/// <summary>An opening in the facade as the exterior built it (D33): its two ends in plan (on the wall line), its
/// height range, and what fills it ("glass", "door", "glass_block", "shopfront", "roller").</summary>
public sealed record Opening(Vector2 A, Vector2 B, float Y0, float Y1, string Kind);

/// <summary>A way through the ground floor into a courtyard (D7, D52): its street end and yard end (the middle, at the
/// floor), its width, and the height of its ceiling.</summary>
public sealed record PassageWay(Vector3 Street, Vector3 Yard, float Width, float Ceiling);

/// <summary>A ground floor set back behind columns (D59: socialist realism's arcade, brutalism's pilotis): along the
/// facade line from <see cref="A"/> to <see cref="B"/>, facing <see cref="Out"/>, the ground floor's wall stands
/// <see cref="Depth"/> behind it, under a ceiling at <see cref="Top"/>; the floors above run out to the facade.</summary>
public sealed record SetBack(Vector2 A, Vector2 B, Vector2 Out, float Depth, float Top);

/// <summary>An entrance door of the exterior: where it stands (on the wall, at the floor) and which way is out.</summary>
public sealed record EntranceDoor(string Id, Vector3 Position, Vector3 Out);

/// <summary>A balcony of the exterior (D35): the middle of its door on the facade line at the floor, which way is out,
/// its width along the wall and how far it stands out (0: a door out to the garden on the ground floor).</summary>
public sealed record BalconySite(Vector3 Position, Vector3 Out, float Width, float Depth)
{
    /// <summary>A loggia (D36): cut into the building instead of standing out; <see cref="Depth"/> is how far in.</summary>
    public bool Loggia { get; init; }
}

/// <summary>
/// What an interior needs to know about a building (D33), kept small so a game can hold one for every building near
/// the player and plan the rooms only when somebody walks in: the outline, the storeys, the entrance doors and every
/// window and door opening the facade made (the interior follows the facade: the window handshake runs this way round
/// because the exteriors are generated first and far more often). Building space: plan x, z, height y.
/// </summary>
public sealed record Shell
{
    public required string Id { get; init; }
    public required ulong Seed { get; init; }
    public required string Style { get; init; }
    public string? Type { get; init; }
    /// <summary>The space under a church's roof (D69), for its vault; null for others, and for a modern church's.</summary>
    public RoofSpace? Roof { get; init; }
    /// <summary>What a farm building or a garage is kept for (D67): "barn", "livestock", "garagerow"…; empty for others.</summary>
    public string Use { get; init; } = "";
    public required IReadOnlyList<Vector2> Outer { get; init; }
    public required float Datum { get; init; }
    public required float GroundLow { get; init; }
    public required float StoreyHeight { get; init; }
    public required int Levels { get; init; }
    public required IReadOnlyList<EntranceDoor> Entrances { get; init; }
    public required IReadOnlyList<Opening> Openings { get; init; }
    public IReadOnlyList<BalconySite> Balconies { get; init; } = [];
    /// <summary>The shops' doors (D49): a kamienica's shop fronts, each a way into its shop when a plan uses it.</summary>
    public IReadOnlyList<EntranceDoor> ShopDoors { get; init; } = [];
    /// <summary>How abandoned the building is (D46), and where its roof has fallen in (centre on the roof, radius).</summary>
    public float Decay { get; init; }
    public IReadOnlyList<(Vector3 Centre, float Radius)> RoofHoles { get; init; } = [];
    /// <summary>The courtyards and light wells (D52): the footprint's holes, as rings.</summary>
    public IReadOnlyList<IReadOnlyList<Vector2>> Yards { get; init; } = [];
    /// <summary>The ways through the ground floor into the courtyards (D7, D52).</summary>
    public IReadOnlyList<PassageWay> Passages { get; init; } = [];
    /// <summary>Where the ground floor stands back behind columns (D59).</summary>
    public IReadOnlyList<SetBack> SetBacks { get; init; } = [];
    /// <summary>What stands inside the footprint from the ground up through every storey (D61: a fire station's
    /// hose-drying tower), as boxes in plan (min and max x, z): the rooms keep out of them.</summary>
    public IReadOnlyList<(Vector2 Min, Vector2 Max)> Shafts { get; init; } = [];

    /// <summary>The styles whose buildings get interiors so far (D33: blocks of flats with staircases; D45: houses; D49: street-front tenements; D52: a courtyard tenement's front house; D60: offices; D61: schools, kindergartens, fire stations; D64: free-standing shops; D65: works and warehouses; D66: places of worship; D67: farm buildings, garages and whatever is plain, which makes every style).</summary>
    public static readonly HashSet<string> Styles = ["prl_block", "apartments", "house", "kamienica", "socrealism", "brutalism", "office", "civic", "shop", "industrial", "church", "orthodox_church", "mosque", "farm", "garages", "plain"];

    /// <summary>Styles whose buildings round a courtyard get interiors (D52, D57, D68): the street front, and the wings.</summary>
    public static readonly HashSet<string> CourtyardStyles = ["kamienica", "socrealism", "prl_block", "apartments", "brutalism", "plain", "office", "civic"];

    /// <summary>The shell of a generated building, or null when it can't have an interior yet (style, holes, a part
    /// in the air, no entrance, a single storey).</summary>
    public static Shell? Of(Building b)
    {
        var plan = b.Plan;
        // courtyards: a tenement's front house gets its interior (D52); other styles with holes don't yet
        if (plan == null || !Styles.Contains(plan.Style) || b.Request.Holes.Count > 0 && !CourtyardStyles.Contains(plan.Style) || b.Request.Raised) return null;
        // a church is one room however many storeys the map counts in it (D66)
        bool worship = plan.Style is "church" or "orthodox_church" or "mosque";
        // a house may have one storey (D45), and so may a kindergarten or a village fire station (D61)
        if (plan.Levels.Value < 2 && plan.Style is not ("house" or "civic" or "shop" or "industrial" or "farm" or "garages" or "plain") && !worship) return null;
        var doors = b.Markers.Where(m => m.Kind == "entrance").Select(m => new EntranceDoor(m.Id, m.Position, m.Direction)).ToList();
        // (a shop's way in may be its shop door alone, D64)
        if (doors.Count == 0 && !(plan.Style == "shop" && b.Markers.Any(m => m.Kind == "shop_entrance"))) return null;
        var setBacks = SetBacksOf(b);
        return new Shell
        {
            Id = b.Request.Id,
            Seed = b.Request.Seed,
            Style = plan.Style,
            Type = b.Request.Type,
            // what a farm building or a garage is (D27, D28): its palette begins with it
            Use = plan.Style is "farm" or "garages" ? plan.Palette.Split(',')[0] : "",
            Outer = plan.Edges.Where(e => e.Ring == 0).Select(e => e.A).ToList(),
            Datum = plan.Datum,
            GroundLow = plan.GroundLow,
            StoreyHeight = worship ? plan.StoreyHeight * plan.Levels.Value : plan.StoreyHeight,
            Levels = worship ? 1 : plan.Levels.Value,
            Entrances = doors,
            ShopDoors = b.Markers.Where(m => m.Kind == "shop_entrance").Select(m => new EntranceDoor(m.Id, m.Position, m.Direction)).ToList(),
            Openings = OpeningsOf(b, setBacks),
            SetBacks = setBacks,
            Decay = b.Request.Decay,
            RoofHoles = b.Markers.Where(m => m.Kind == "roof_hole").Select(m => (m.Position, m.Size.X)).ToList(),
            Balconies = b.Markers.Where(m => m.Kind is "balcony" or "loggia")
                                 .Select(m => new BalconySite(m.Position, m.Direction, m.Size.X, m.Size.Y) { Loggia = m.Kind == "loggia" }).ToList(),
            Yards = plan.Edges.Where(e => e.Ring > 0).GroupBy(e => e.Ring).OrderBy(g => g.Key).Select(g => (IReadOnlyList<Vector2>)g.OrderBy(e => e.Index).Select(e => e.A).ToList()).ToList(),
            Passages = PassagesOf(b),
            Shafts = plan.Style == "civic" ? ShaftsOf(b) : [],
            Roof = plan.Style == "church" ? BadBuilding.Styles.Church.Space(plan, b.Request.Outer.Points) : null,
        };
    }

    /// <summary>The ground floors set back behind columns (D59), read back from the ceilings (an arcade's) and soffits
    /// (pilotis) the facade drew into its walls: per wall, their span along it, how deep they reach, and how high.</summary>
    public static List<SetBack> SetBacksOf(Building b)
    {
        var res = new List<SetBack>();
        if (b.Plan == null) return res;
        foreach (var m in b.Modules)
        {
            if (m.Type != "wall") continue;
            // the module's wall: its id ends wall.e{ring}.{index}
            var tail = m.Id[(m.Id.LastIndexOf("wall.e", StringComparison.Ordinal) + 6)..].Split('.');
            if (tail.Length != 2 || !int.TryParse(tail[0], out int ring) || !int.TryParse(tail[1], out int index)) continue;
            var e = b.Plan.Edges.FirstOrDefault(x => x.Ring == ring && x.Index == index);
            if (e == null) continue;
            float t0 = float.MaxValue, t1 = float.MinValue, deep = 0, top = 0;
            foreach (var (role, idx) in m.Mesh.Groups)
            {
                if (role is not ("ceiling" or "soffit")) continue;
                foreach (int i in idx)
                {
                    var p = m.Mesh.Positions[i];
                    if (MathF.Abs(m.Mesh.Normals[i].Y) < 0.9f) continue;
                    var q = new Vector2(p.X, p.Z) - e.A;
                    t0 = MathF.Min(t0, Vector2.Dot(q, e.Dir)); t1 = MathF.Max(t1, Vector2.Dot(q, e.Dir));
                    deep = MathF.Max(deep, -Vector2.Dot(q, e.Out));
                    top = p.Y;
                }
            }
            if (t1 - t0 < 1f || deep < 1f) continue;
            res.Add(new SetBack(e.A + e.Dir * MathF.Max(0, t0), e.A + e.Dir * MathF.Min(e.Length, t1), e.Out, deep, top));
        }
        return res;
    }

    /// <summary>The towers standing inside the footprint (D61: the fire station's hose tower, a box drawn square to
    /// the world's axes): their walls' extent in plan.</summary>
    private static List<(Vector2 Min, Vector2 Max)> ShaftsOf(Building b)
    {
        var res = new List<(Vector2, Vector2)>();
        foreach (var m in b.Modules.Where(x => x.Type == "tower"))
        {
            if (!m.Mesh.Groups.TryGetValue("wall", out var idx) || idx.Count == 0) continue;
            var lo = new Vector2(float.MaxValue); var hi = new Vector2(float.MinValue);
            foreach (int i in idx) { var p = m.Mesh.Positions[i]; lo = Vector2.Min(lo, new Vector2(p.X, p.Z)); hi = Vector2.Max(hi, new Vector2(p.X, p.Z)); }
            res.Add((lo, hi));
        }
        return res;
    }

    /// <summary>A wall with a ceiling or soffit drawn into it: its ground floor is set back behind columns (D57).</summary>
    public static bool SetBack(Building b) =>
        b.Modules.Any(m => m.Type == "wall" && (m.Mesh.Groups.ContainsKey("ceiling") || m.Mesh.Groups.ContainsKey("soffit")));

    /// <summary>The ground floor's passages (D7), read back from their modules and the markers at their two ends.</summary>
    private static List<PassageWay> PassagesOf(Building b)
    {
        var res = new List<PassageWay>();
        foreach (var m in b.Modules.Where(x => x.Type == "passage"))
        {
            var street = b.Markers.FirstOrDefault(k => k.Id == m.Id + ".street");
            var yard = b.Markers.FirstOrDefault(k => k.Id == m.Id + ".courtyard");
            if (street == null || yard == null || m.Extras is not { } x) continue;
            float width = Convert.ToSingle(x["width"]), clear = Convert.ToSingle(x["clear_height"]);
            res.Add(new PassageWay(street.Position, yard.Position, width, street.Position.Y + clear));
        }
        return res;
    }

    // (a curtain wall, D60, is one pane of glass from the first floor to the roof: every storey's whole wall a window)
    private static readonly HashSet<string> Fills = ["glass", "door", "glass_block", "shopfront", "balcony_door", "void", "curtain", "roller"];

    /// <summary>Every opening in the walls, read back from the infill quads the facade drew (Kit.WallWithOpening puts
    /// one quad of glass or door at the back of each hole): its corners give the hole's extent.</summary>
    public static List<Opening> OpeningsOf(Building b) => OpeningsOf(b, SetBacksOf(b));

    /// <summary>As <see cref="OpeningsOf(Building)"/>; the openings in a set-back ground floor's wall (D59) are put on
    /// that wall's line, behind the facade.</summary>
    public static List<Opening> OpeningsOf(Building b, IReadOnlyList<SetBack> setBacks)
    {
        var res = new List<Opening>();
        var edges = b.Plan?.Edges ?? [];
        foreach (var m in b.Modules)
        {
            if (m.Type != "wall") continue;
            var mesh = m.Mesh;
            foreach (var (role, idx) in mesh.Groups)
            {
                // a garage row's doors each have a colour of their own, a barn's are boards (as its walls may be: told apart by
                // standing back in their reveal), a farm hall's are rollers (D67)
                string farm = b.Plan?.Style == "farm" && role is "boards" or "roller" ? "door" : b.Plan?.Style == "garages" && role.StartsWith("door", StringComparison.Ordinal) ? "door" : "";
                bool boards = farm != "" && role == "boards";
                if (!Fills.Contains(role) && farm == "") continue;
                // a roller door (D61): the fire station's vehicle doors; a house's garage door isn't read (yet)
                if (role == "roller" && b.Plan?.Style is not ("civic" or "shop" or "industrial" or "farm")) continue;
                // a quad is a fan from its first vertex: its two triangles share their smallest index
                var quads = new Dictionary<int, (Vector3 Min, Vector3 Max, Vector3 N)>();
                for (int t = 0; t + 2 < idx.Count; t += 3)
                {
                    int k = Math.Min(idx[t], Math.Min(idx[t + 1], idx[t + 2]));
                    var q = quads.TryGetValue(k, out var e) ? e : (new Vector3(float.MaxValue), new Vector3(float.MinValue), mesh.Normals[idx[t]]);
                    for (int c = 0; c < 3; c++) { var p = mesh.Positions[idx[t + c]]; q.Item1 = Vector3.Min(q.Item1, p); q.Item2 = Vector3.Max(q.Item2, p); }
                    quads[k] = q;
                }
                foreach (var (min, max, n) in quads.Values)
                {
                    if (MathF.Abs(n.Y) > 0.3f || max.Y - min.Y < 0.3f) continue;
                    var n2 = Vector2.Normalize(new Vector2(n.X, n.Z));
                    var mid = new Vector2((min.X + max.X) * 0.5f, (min.Z + max.Z) * 0.5f);
                    // the wall it belongs to: facing the same way, within a deep reveal of its line
                    WallEdge? best = null; float bestD = 0.7f;
                    foreach (var e in edges)
                    {
                        if (Vector2.Dot(e.Out, n2) < 0.9f) continue;
                        float d = Geometry.Polygon.DistanceToSegment(mid, e.A, e.B);
                        if (d < bestD) { bestD = d; best = e; }
                    }
                    // not on a wall's line: in a ground floor set back behind columns (D59), on its own line
                    Vector2 back = Vector2.Zero;
                    if (best == null)
                        foreach (var sb in setBacks)
                        {
                            if (Vector2.Dot(sb.Out, n2) < 0.9f || min.Y > sb.Top) continue;
                            var q = mid - sb.A;
                            float along = Vector2.Dot(q, Vector2.Normalize(sb.B - sb.A)), behind = -Vector2.Dot(q, sb.Out);
                            if (along < -0.1f || along > Vector2.Distance(sb.A, sb.B) + 0.1f || MathF.Abs(behind - sb.Depth) > 0.7f) continue;
                            best = edges.Where(x => Vector2.Dot(x.Out, sb.Out) > 0.99f).OrderBy(x => Geometry.Polygon.DistanceToSegment(sb.A, x.A, x.B) + Geometry.Polygon.DistanceToSegment(sb.B, x.A, x.B)).FirstOrDefault();
                            back = -sb.Out * sb.Depth;
                            break;
                        }
                    if (best == null) continue;
                    if (boards && Vector2.Dot(best.A - mid, best.Out) < 0.08f) continue;
                    // its ends along the wall, put back on the wall line (or the set-back wall's)
                    // (the quad's ends are two opposite corners of its box: which two depends on whether z grows or falls with x along the wall, D71)
                    bool falling = best.Dir.X * best.Dir.Y < 0;
                    float ta = Vector2.Dot(new Vector2(min.X, falling ? max.Z : min.Z) - best.A, best.Dir), tb = Vector2.Dot(new Vector2(max.X, falling ? min.Z : max.Z) - best.A, best.Dir);
                    float t0 = Math.Clamp(MathF.Min(ta, tb), 0, best.Length), t1 = Math.Clamp(MathF.Max(ta, tb), 0, best.Length);
                    if (t1 - t0 < 0.2f) continue;
                    // decay (D46): a void where a pane broke is an opening with no glass; where a door went, a doorway
                    string kind = farm != "" ? farm : role != "void" ? role : max.Y - min.Y > 1.8f && b.Plan is { } pl && MathF.Abs((min.Y - pl.Datum) % pl.StoreyHeight) < 0.3f ? "door" : "broken";
                    res.Add(new Opening(best.A + best.Dir * t0 + back, best.A + best.Dir * t1 + back, min.Y, max.Y, kind));
                }
            }
        }
        // a broken pane leaves shards (small glass triangles) inside its opening: an opening inside another is not one
        return res.Where(o => !res.Any(p => !ReferenceEquals(p, o) && Contains(p, o))).ToList();
    }

    private static bool Contains(Opening outer, Opening inner)
    {
        const float e = 0.03f;
        var dir = outer.B - outer.A;
        float len = dir.Length();
        if (len < 1e-4f) return false;
        dir /= len;
        float Along(Vector2 p) => Vector2.Dot(p - outer.A, dir);
        float Off(Vector2 p) => MathF.Abs(dir.X * (p.Y - outer.A.Y) - dir.Y * (p.X - outer.A.X));
        bool bigger = (outer.B - outer.A).Length() * (outer.Y1 - outer.Y0) > (inner.B - inner.A).Length() * (inner.Y1 - inner.Y0) + 1e-4f;
        return bigger && Off(inner.A) < 0.05f && Off(inner.B) < 0.05f
               && MathF.Min(Along(inner.A), Along(inner.B)) >= -e && MathF.Max(Along(inner.A), Along(inner.B)) <= len + e
               && inner.Y0 >= outer.Y0 - e && inner.Y1 <= outer.Y1 + e;
    }
}
