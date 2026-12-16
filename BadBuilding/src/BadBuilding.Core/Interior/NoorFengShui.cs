using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Model;

namespace BadBuilding.Interior;

/// <summary>
/// NoorFengShui (Tom and Noor, 20 Nov 2026; D38): furniture for the flats, placed the way people place it. Every room
/// gets a programme by its kind (a bedroom: bed, bedside tables, wardrobe, desk; a kitchen: fridge, a counter with
/// sink and cooker, a table...), and every piece obeys a few rules:
/// <list type="bullet">
/// <item>it stands against a wall, its back to it (tables and the coffee table excepted);</item>
/// <item>never in a doorway or the swing in front of one, a balcony door or a loggia's glass;</item>
/// <item>tall pieces (wardrobes, fridges, shelves) never in front of a window; low ones only under a sill high enough;
/// the head of a bed never under a window;</item>
/// <item>the TV faces the sofa, the coffee table sits between them, the sink goes under the kitchen window if there is
/// one, the desk by a window;</item>
/// <item>and after each piece the floor is flooded at walking width: every door must still reach every other door and
/// the front of every piece you'd use. A piece that would cut the room off is not placed.</item>
/// </list>
/// The pieces are simple generated shapes in seeded colours, each one also a physics box and, where something could
/// be kept in it (drawers, wardrobes, the fridge, cupboards, shelves), a "loot" marker for a game.
/// </summary>
public static class NoorFengShui
{
    public const string Version = "0.1.0";

    private const float Grid = 0.1f, Body = 0.3f;          // the flood: cell size, half the walking width (with the wall gap)
    private const float WallGap = 0.08f;                   // pieces stand this far in from the walls' centre lines

    private enum Block { Door, Window }
    private sealed record EdgeBlock(float A0, float A1, Block Kind, float Sill);
    private sealed record Rect(float U0, float V0, float U1, float V1)
    {
        public bool Overlaps(Rect o, float gap = 0f) => U0 < o.U1 + gap && o.U0 < U1 + gap && V0 < o.V1 + gap && o.V0 < V1 + gap;
        public Rect Grow(float g) => new(U0 - g, V0 - g, U1 + g, V1 + g);
        public bool Contains(float u, float v) => u >= U0 && u <= U1 && v >= V0 && v <= V1;
        public Vector2 Centre => new((U0 + U1) * 0.5f, (V0 + V1) * 0.5f);
        public float W => U1 - U0;
        public float H => V1 - V0;
    }

    /// <summary>A piece placed in a room: its footprint, height, front direction, and whether its front must stay reachable.</summary>
    private sealed record Spot(string Kind, Rect R, float H, Vector2 Facing, int Edge, bool Access);

    private sealed class RoomWork
    {
        public required Room Room;
        public required Rect Raw, Area;
        public readonly List<EdgeBlock>[] Edges = [[], [], [], []];
        /// <summary>Which sides have a wall: a part of a hall (D65) is open to the next part on some.</summary>
        public readonly bool[] Walls = [true, true, true, true];
        public readonly List<Rect> Keep = [];
        public readonly List<Vector2> Doors = [];
        public readonly List<Spot> Placed = [];
        public required Rng Rng;
        public float Floor => Room.Floor;
        public float EdgeLine(int e) => e switch { 0 => Area.V0, 1 => Area.V1, 2 => Area.U0, _ => Area.U1 };
        public (float Lo, float Hi) EdgeSpan(int e) => e < 2 ? (Area.U0, Area.U1) : (Area.V0, Area.V1);
        public static Vector2 Facing(int e) => e switch { 0 => new(0, 1), 1 => new(0, -1), 2 => new(1, 0), _ => new(-1, 0) };
    }

    /// <summary>Furnishes every flat's rooms in the model (not the staircases).</summary>
    public static void Furnish(InteriorModel m)
    {
        Materials(m);
        int n = 0;
        foreach (var room in m.Rooms)
        {
            if (room.Kind == "stair") continue;
            if (InteriorGenerator.TallFloor(room.Kind))
            {
                // a hall (D65) is furnished part by part: either side of the staircase, behind the staff's rooms; so is a
                // church (D66): its nave, its chancel
                for (int k = 0; k < room.Rects.Count; k++)
                {
                    if (Prepare(m, room, k) is not { } part || part.Area.W * part.Area.H < 12f) continue;
                    if (InteriorGenerator.HallFloor(room.Kind)) HallFurniture(part, m.StoreyHeight);
                    else if (room.Kind == "prayer_hall") PrayerHall(m, part);
                    else Nave(m, part, k);
                    foreach (var p in part.Placed)
                        // (built in, not carried off: an altar, an icon screen, a prayer niche)
                        if (!(m.Decay > 0 && part.Rng.Chance(m.Decay * 0.4)) || p.Kind is "altar" or "iconostasis" or "mihrab" or "minbar") Build(m, part, p, n++);
                }
                continue;
            }
            var w = Prepare(m, room);
            if (w == null) continue;
            switch (room.Kind)
            {
                case "bedroom": Bedroom(w); break;
                case "living": Living(w); break;
                case "kitchen": Kitchen(w); break;
                case "bathroom": Bathroom(w); break;
                case "hall": Hall(w); break;
                case "storage": Storage(w, m.Plan?.Archetype == "outbuilding" ? Math.Clamp((int)(room.Area / 8f), 2, 12) : 3); break;
                case "shop" when m.Plan?.Archetype == "shop": ShopFloor(w); break;   // D64: a free-standing shop
                case "shop": Shop(w); break;          // D49: a tenement's shop and its back room
                case "backroom" when m.Plan?.Archetype == "shop": Storage(w, Math.Clamp((int)(room.Area / 6f), 3, 12)); break;
                case "backroom": Storage(w); break;
                case "office": Office(w); break;      // D60: offices and public buildings
                case "meeting": Meeting(w); break;
                case "toilet": Toilet(w); break;
                case "corridor": break;               // kept clear
                case "classroom": Classroom(w); break; // D61: schools, kindergartens, fire stations
                case "playroom": Playroom(w); break;
                case "garage" when m.Plan?.Archetype == "outbuilding": CarGarage(w); break;   // D67
                case "garage": Garage(w); break;
                case "barn": Barn(w); break;
                case "stable": Stable(w); break;
                case "greenhouse": Beds(w); break;
                case "hut": Hut(w); break;
                case "ward": Ward(w); break;
                case "changing": Changing(w); break;  // D65: works and warehouses
                case "porch": Porch(w, m); break;     // D66: places of worship
                case "sacristy": Sacristy(w); break;
                case "sanctuary": Sanctuary(w); break;
            }
            foreach (var p in w.Placed)
            {
                if (m.Decay > 0 && w.Rng.Chance(m.Decay * 0.4)) continue;   // looted, carried off (D46)
                Build(m, w, p, n++);
            }
        }
        m.Report.Metrics["furniture"] = m.Furniture.Count;
    }

    // ---- the room: its floor, walls, doors and windows ---------------------------------------------------------

    private static RoomWork? Prepare(InteriorModel m, Room room, int part = 0)
    {
        var q = room.Rects[part];
        var raw = new Rect(q.Min.X, q.Min.Y, q.Max.X, q.Max.Y);
        var area = raw.Grow(-WallGap);
        if (area.W < 1.0f || area.H < 1.0f) return null;
        var w = new RoomWork { Room = room, Raw = raw, Area = area, Rng = Rng.Stream(m.Seed ^ Rng.Fnv1a(room.Id) ^ (ulong)part, "fengshui") };
        float RawLine(int e) => e switch { 0 => raw.V0, 1 => raw.V1, 2 => raw.U0, _ => raw.U1 };
        if (InteriorGenerator.TallFloor(room.Kind) && room.Rects.Count > 1)
            for (int e = 0; e < 4; e++)
            {
                // open where another part of the hall lies just across the side
                float line = RawLine(e) + (e is 0 or 2 ? -0.05f : 0.05f), lo = e < 2 ? raw.U0 : raw.V0, hi = e < 2 ? raw.U1 : raw.V1;
                w.Walls[e] = !room.Rects.Where((_, k) => k != part).Any(o => e < 2 ? line > o.Min.Y && line < o.Max.Y && o.Min.X < hi - 0.01f && o.Max.X > lo + 0.01f
                                                                                  : line > o.Min.X && line < o.Max.X && o.Min.Y < hi - 0.01f && o.Max.Y > lo + 0.01f);
            }

        // doorways on this room's edges: the opening, the swing in front, a point to reach
        foreach (var d in m.Doors)
        {
            if (d.From != room.Id && d.To != room.Id) continue;
            var (u, v) = m.Frame.Local(new Vector2(d.Position.X, d.Position.Z));
            bool alongU = MathF.Abs(Vector3.Dot(d.Normal, m.Frame.AxisV)) > 0.5f;
            for (int e = 0; e < 4; e++)
            {
                if (alongU != e < 2) continue;
                float line = RawLine(e), across = alongU ? v : u, along = alongU ? u : v;
                var (lo, hi) = e < 2 ? (raw.U0, raw.U1) : (raw.V0, raw.V1);
                // a doorway through to the next section (D54) stands an outer wall's thickness (0.3 m) out
                if (MathF.Abs(across - line) > 0.35f || along < lo - 0.05f || along > hi + 0.05f) continue;
                AddOpening(w, e, along - d.Width * 0.5f, along + d.Width * 0.5f, d.Width + 0.15f);
            }
        }
        // what the plan keeps clear (D45: a house's flight and its well)
        foreach (var (st, min, max) in m.KeepOut)
            if (st == room.Storey) w.Keep.Add(new Rect(min.X, min.Y, max.X, max.Y));
        // the outer wall's openings: windows, balcony doors, a loggia's glass
        foreach (var ap in m.Apertures)
        {
            if (ap.Storey != room.Storey) continue;
            for (int e = 0; e < 4; e++)
            {
                if (ap.AlongU != e < 2 || MathF.Abs(ap.Line - RawLine(e)) > 0.06f) continue;
                var (lo, hi) = e < 2 ? (raw.U0, raw.U1) : (raw.V0, raw.V1);
                if (ap.A1 <= lo || ap.A0 >= hi) continue;
                // an opening mostly in the next room only blocks this room's bit of wall (D38: it counted as a door
                // whose front was outside the room, and nothing could be placed)
                float c0 = MathF.Max(ap.A0, lo), c1 = MathF.Min(ap.A1, hi);
                // a tall room's broken windows are still windows (D66): nobody climbs out over an altar
                if (ap.Kind == "broken" && InteriorGenerator.TallFloor(room.Kind) && ap.Y0 - room.Floor > 0.5f) { w.Edges[e].Add(new EdgeBlock(ap.A0, ap.A1, Block.Window, ap.Y0 - room.Floor)); continue; }
                if (ap.Kind is not ("glass" or "glass_block" or "shut" or "curtain") && c1 - c0 < 0.7f) { w.Edges[e].Add(new EdgeBlock(c0, c1, Block.Door, 0)); continue; }
                switch (ap.Kind)
                {
                    case "glass" or "glass_block" or "shut" or "curtain":   // (a curtain wall, D60: glass the whole wall)
                        w.Edges[e].Add(new EdgeBlock(ap.A0, ap.A1, Block.Window, ap.Y0 - room.Floor));
                        break;
                    case "loggia":
                    {
                        // the loggia cuts into the room up to its glass; keep that band and the space before the glass free
                        float deep = MathF.Abs(ap.Back - ap.Line) + 1.0f;
                        w.Keep.Add(Band(w, e, ap.A0 - 0.1f, ap.A1 + 0.1f, deep));
                        w.Edges[e].Add(new EdgeBlock(ap.A0, ap.A1, Block.Door, 0));
                        w.Doors.Add(Front(w, e, (c0 + c1) * 0.5f, MathF.Abs(ap.Back - ap.Line) + 0.45f));
                        break;
                    }
                    default:   // a door or a balcony door
                        AddOpening(w, e, ap.A0, ap.A1, 1.1f, (c0 + c1) * 0.5f);
                        break;
                }
            }
        }
        return w;
    }

    private static void AddOpening(RoomWork w, int e, float a0, float a1, float swing, float? mid = null)
    {
        w.Edges[e].Add(new EdgeBlock(a0, a1, Block.Door, 0));
        w.Keep.Add(Band(w, e, a0 - 0.1f, a1 + 0.1f, swing));
        w.Doors.Add(Front(w, e, mid ?? (a0 + a1) * 0.5f, 0.45f));
    }

    /// <summary>A strip along edge <paramref name="e"/> from <paramref name="a0"/> to <paramref name="a1"/>,
    /// <paramref name="deep"/> into the room.</summary>
    private static Rect Band(RoomWork w, int e, float a0, float a1, float deep) => e switch
    {
        0 => new Rect(a0, w.Raw.V0 - 0.1f, a1, w.Raw.V0 + deep),
        1 => new Rect(a0, w.Raw.V1 - deep, a1, w.Raw.V1 + 0.1f),
        2 => new Rect(w.Raw.U0 - 0.1f, a0, w.Raw.U0 + deep, a1),
        _ => new Rect(w.Raw.U1 - deep, a0, w.Raw.U1 + 0.1f, a1),
    };

    private static Vector2 Front(RoomWork w, int e, float along, float deep) => e switch
    {
        0 => new(along, w.Raw.V0 + deep),
        1 => new(along, w.Raw.V1 - deep),
        2 => new(w.Raw.U0 + deep, along),
        _ => new(w.Raw.U1 - deep, along),
    };

    // ---- placing ------------------------------------------------------------------------------------------------

    /// <summary>A piece of <paramref name="width"/> along the wall, <paramref name="depth"/> into the room: tall (keeps
    /// clear of windows), or not under a window at all (a bed's head); the best spot by <paramref name="score"/>.</summary>
    private static Spot? AgainstWall(RoomWork w, string kind, float width, float depth, float h, Func<int, Rect, float> score,
        bool tall = false, bool noWindow = false, bool access = true, int onlyEdge = -1)
    {
        var cands = new List<(float S, Spot P)>();
        for (int e = 0; e < 4; e++)
        {
            if (onlyEdge >= 0 && e != onlyEdge) continue;
            var (lo, hi) = w.EdgeSpan(e);
            float across = e < 2 ? w.Area.H : w.Area.W;
            if (hi - lo < width || across < depth + 0.6f) continue;
            for (float a = lo; a <= hi - width + 1e-3f; a += 0.1f)
            {
                float a0 = a, a1 = a + width;
                if (w.Edges[e].Any(b => b.A1 > a0 && b.A0 < a1 && (b.Kind == Block.Door || tall || noWindow || h > b.Sill + 0.02f))) continue;
                var r = e switch
                {
                    0 => new Rect(a0, w.Area.V0, a1, w.Area.V0 + depth),
                    1 => new Rect(a0, w.Area.V1 - depth, a1, w.Area.V1),
                    2 => new Rect(w.Area.U0, a0, w.Area.U0 + depth, a1),
                    _ => new Rect(w.Area.U1 - depth, a0, w.Area.U1, a1),
                };
                if (w.Keep.Any(k => k.Overlaps(r)) || w.Placed.Any(p => p.R.Overlaps(r, 0.02f))) continue;
                cands.Add((score(e, r) + (float)w.Rng.NextDouble() * 0.3f, new Spot(kind, r, h, RoomWork.Facing(e), e, access)));
            }
        }
        return Take(w, cands);
    }

    /// <summary>A free-standing piece (a table): its footprint centred anywhere it fits, best by <paramref name="score"/>.</summary>
    private static Spot? FreeStanding(RoomWork w, string kind, float width, float depth, float h, Func<Rect, float> score, Vector2? facing = null)
    {
        var cands = new List<(float S, Spot P)>();
        for (float u = w.Area.U0 + width * 0.5f; u <= w.Area.U1 - width * 0.5f + 1e-3f; u += 0.15f)
            for (float v = w.Area.V0 + depth * 0.5f; v <= w.Area.V1 - depth * 0.5f + 1e-3f; v += 0.15f)
            {
                var r = new Rect(u - width * 0.5f, v - depth * 0.5f, u + width * 0.5f, v + depth * 0.5f);
                if (w.Keep.Any(k => k.Overlaps(r)) || w.Placed.Any(p => p.R.Overlaps(r, 0.05f))) continue;
                cands.Add((score(r) + (float)w.Rng.NextDouble() * 0.2f, new Spot(kind, r, h, facing ?? new Vector2(0, 1), -1, false)));
            }
        return Take(w, cands);
    }

    /// <summary>The best candidate that keeps the room walkable (tries the best few).</summary>
    private static Spot? Take(RoomWork w, List<(float S, Spot P)> cands)
    {
        foreach (var (_, p) in cands.Where(c => c.S > -100f).OrderByDescending(c => c.S).Take(12))
        {
            w.Placed.Add(p);
            if (Walkable(w)) return p;
            w.Placed.RemoveAt(w.Placed.Count - 1);
        }
        return null;
    }

    /// <summary>The flood: free floor at walking width; every door, and the front of every piece that needs it, must
    /// be reachable from the first door.</summary>
    private static bool Walkable(RoomWork w)
    {
        var a = w.Area;
        int nx = Math.Max(1, (int)MathF.Ceiling(a.W / Grid)), ny = Math.Max(1, (int)MathF.Ceiling(a.H / Grid));
        var free = new bool[nx, ny];
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < ny; j++)
            {
                float u = a.U0 + (i + 0.5f) * Grid, v = a.V0 + (j + 0.5f) * Grid;
                free[i, j] = u > a.U0 + Body - 0.05f && u < a.U1 - Body + 0.05f && v > a.V0 + Body - 0.05f && v < a.V1 - Body + 0.05f;
            }
        // each piece, grown by half the walking width, rasterised (cells whose centre it covers)
        foreach (var p in w.Placed)
        {
            var g = p.R.Grow(Body);
            int i0 = Math.Max(0, (int)MathF.Ceiling((g.U0 - a.U0) / Grid - 0.5f)), i1 = Math.Min(nx - 1, (int)MathF.Floor((g.U1 - a.U0) / Grid - 0.5f));
            int j0 = Math.Max(0, (int)MathF.Ceiling((g.V0 - a.V0) / Grid - 0.5f)), j1 = Math.Min(ny - 1, (int)MathF.Floor((g.V1 - a.V0) / Grid - 0.5f));
            for (int i = i0; i <= i1; i++) for (int j = j0; j <= j1; j++) free[i, j] = false;
        }
        (int, int)? Cell(Vector2 p)
        {
            int i = Math.Clamp((int)((p.X - a.U0) / Grid), 0, nx - 1), j = Math.Clamp((int)((p.Y - a.V0) / Grid), 0, ny - 1);
            // the nearest free cell within 0.25 m (a point right at the edge of the walkable floor still counts)
            for (int r = 0; r <= 2; r++)
                for (int di = -r; di <= r; di++)
                    for (int dj = -r; dj <= r; dj++)
                    {
                        int x = i + di, y = j + dj;
                        if (x >= 0 && y >= 0 && x < nx && y < ny && free[x, y]) return (x, y);
                    }
            return null;
        }
        var targets = new List<Vector2>(w.Doors);
        foreach (var p in w.Placed.Where(p => p.Access))
            targets.Add(p.R.Centre + p.Facing * ((p.Edge < 2 ? p.R.H : p.R.W) * 0.5f + 0.4f));
        if (targets.Count == 0) return true;
        var cells = targets.Select(Cell).ToList();
        if (cells.Any(c => c == null)) return false;
        var seen = new bool[nx, ny];
        var q = new Queue<(int, int)>();
        q.Enqueue(cells[0]!.Value); seen[cells[0]!.Value.Item1, cells[0]!.Value.Item2] = true;
        while (q.Count > 0)
        {
            var (i, j) = q.Dequeue();
            foreach (var (x, y) in new[] { (i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1) })
                if (x >= 0 && y >= 0 && x < nx && y < ny && free[x, y] && !seen[x, y]) { seen[x, y] = true; q.Enqueue((x, y)); }
        }
        return cells.All(c => seen[c!.Value.Item1, c.Value.Item2]);
    }

    // ---- scoring helpers ------------------------------------------------------------------------------------------

    private static float NearestDoor(RoomWork w, Rect r) => w.Doors.Count == 0 ? 3f : w.Doors.Min(d => Vector2.Distance(d, r.Centre));
    private static bool EdgeHasDoor(RoomWork w, int e) => w.Edges[e].Any(b => b.Kind == Block.Door);
    private static bool EdgeHasWindow(RoomWork w, int e) => w.Edges[e].Any(b => b.Kind == Block.Window);
    private static float WindowNear(RoomWork w, int e, Rect r)
    {
        float mid = e < 2 ? (r.U0 + r.U1) * 0.5f : (r.V0 + r.V1) * 0.5f;
        var win = w.Edges[e].Where(b => b.Kind == Block.Window).Select(b => MathF.Abs((b.A0 + b.A1) * 0.5f - mid)).DefaultIfEmpty(99f).Min();
        return win;
    }
    private static float Corner(RoomWork w, int e, Rect r)
    {
        var (lo, hi) = w.EdgeSpan(e);
        float a0 = e < 2 ? r.U0 : r.V0, a1 = e < 2 ? r.U1 : r.V1;
        return MathF.Min(a0 - lo, hi - a1) < 0.06f ? 1f : 0f;
    }

    // ---- programmes -----------------------------------------------------------------------------------------------

    private static void Bedroom(RoomWork w)
    {
        bool wide = MathF.Min(w.Area.W, w.Area.H) >= 3.0f;
        float bw = wide ? 1.6f : 0.95f;
        // the bed: head against a wall without a window, best opposite the door, not right by it
        var bed = AgainstWall(w, wide ? "bed_double" : "bed_single", bw, 2.05f, 0.6f,
            (e, r) => NearestDoor(w, r) * 0.6f + (EdgeHasDoor(w, e) ? -1.5f : 0f) - Corner(w, e, r) * (wide ? 0.8f : -0.6f), noWindow: true);
        if (bed != null)
        {
            // a bedside table on each side it fits
            foreach (int sideSign in new[] { -1, 1 })
            {
                float a = sideSign < 0 ? (bed.Edge < 2 ? bed.R.U0 - 0.5f : bed.R.V0 - 0.5f) : (bed.Edge < 2 ? bed.R.U1 + 0.05f : bed.R.V1 + 0.05f);
                AgainstWall(w, "nightstand", 0.45f, 0.4f, 0.5f, (e, r) => MathF.Abs((e < 2 ? r.U0 : r.V0) - a) > 0.15f ? -1000f : 0f, onlyEdge: bed.Edge, access: false);
            }
        }
        AgainstWall(w, "wardrobe", w.Rng.Pick(new[] { 1.2f, 1.5f, 1.8f }), 0.6f, 2.1f, (e, r) => Corner(w, e, r) * 1.5f + NearestDoor(w, r) * 0.2f, tall: true);
        if (w.Room.Area > 10f)
            AgainstWall(w, "desk", 1.2f, 1.1f, 0.76f, (e, r) => -WindowNear(w, e, r) * 0.6f + (EdgeHasWindow(w, e) ? 1f : 0f));
        if (w.Room.Area > 14f)
            AgainstWall(w, "bookshelf", 0.9f, 0.35f, 1.9f, (e, r) => Corner(w, e, r), tall: true);
    }

    private static void Living(RoomWork w)
    {
        // the sofa against a wall without a door, with its back to it; the TV on the wall it faces
        var sofa = AgainstWall(w, "sofa", 2.0f, 0.9f, 0.85f,
            (e, r) => (EdgeHasDoor(w, e) ? -1f : 0f) + (EdgeHasWindow(w, e) ? -0.5f : 0f) + NearestDoor(w, r) * 0.3f);
        if (sofa != null)
        {
            int opp = sofa.Edge switch { 0 => 1, 1 => 0, 2 => 3, _ => 2 };
            float mid = sofa.Edge < 2 ? sofa.R.Centre.X : sofa.R.Centre.Y;
            AgainstWall(w, "tv_unit", 1.6f, 0.45f, 0.5f, (e, r) => -MathF.Abs((e < 2 ? r.Centre.X : r.Centre.Y) - mid) * 2f, onlyEdge: opp);
            // the coffee table in front of the sofa
            var front = sofa.R.Centre + sofa.Facing * ((sofa.Edge < 2 ? sofa.R.H : sofa.R.W) * 0.5f + 0.45f + 0.28f);
            bool along = sofa.Edge < 2;
            FreeStanding(w, "coffee_table", along ? 1.0f : 0.55f, along ? 0.55f : 1.0f, 0.42f, r => -Vector2.Distance(r.Centre, front) * 4f);
        }
        AgainstWall(w, "bookshelf", 0.9f, 0.35f, 1.9f, (e, r) => Corner(w, e, r) + NearestDoor(w, r) * 0.1f, tall: true);
        AgainstWall(w, "armchair", 0.85f, 0.85f, 0.8f, (e, r) => Corner(w, e, r) * 0.5f - WindowNear(w, e, r) * 0.1f);
        if (w.Room.Area >= 18f)
        {
            var centre = w.Area.Centre;
            FreeStanding(w, "dining_table", 1.4f, 0.8f + 1.0f, 0.76f, r => -Vector2.Distance(r.Centre, centre) * 0.5f);
        }
    }

    private static void Kitchen(RoomWork w)
    {
        // the counter along the longest free wall, the fridge at its end, the sink at a window
        var counter = AgainstWall(w, "counter", Math.Clamp(MathF.Max(w.Area.W, w.Area.H) - 1.4f, 1.2f, 3.0f), 0.6f, 0.9f,
            (e, r) => (e < 2 ? r.W : r.H) + (EdgeHasWindow(w, e) ? 0.8f : 0f) + Corner(w, e, r) * 0.5f);
        counter ??= AgainstWall(w, "counter", 1.2f, 0.6f, 0.9f, (e, r) => Corner(w, e, r));
        if (counter != null)
            AgainstWall(w, "fridge", 0.6f, 0.65f, 1.8f, (e, r) => -Vector2.Distance(r.Centre, counter.R.Centre) * 0.3f + Corner(w, e, r) + (e == counter.Edge ? 1f : 0f), tall: true);
        else AgainstWall(w, "fridge", 0.6f, 0.65f, 1.8f, (e, r) => Corner(w, e, r), tall: true);
        if (w.Room.Area >= 7f)
            FreeStanding(w, "kitchen_table", 0.8f, 0.8f + 1.0f, 0.76f, r => -NearestWall(w, r) * 0.5f);
    }

    private static float NearestWall(RoomWork w, Rect r) =>
        MathF.Min(MathF.Min(r.U0 - w.Area.U0, w.Area.U1 - r.U1), MathF.Min(r.V0 - w.Area.V0, w.Area.V1 - r.V1));

    private static void Bathroom(RoomWork w)
    {
        // a bath across the end if it's long enough, else a shower in a corner; the toilet, the basin, the washer
        if (AgainstWall(w, "bath", 1.6f, 0.72f, 0.55f, (e, r) => Corner(w, e, r) * 2f + NearestDoor(w, r) * 0.3f) == null)
            AgainstWall(w, "shower", 0.85f, 0.85f, 2.0f, (e, r) => Corner(w, e, r) * 2f + NearestDoor(w, r) * 0.3f, tall: true);
        AgainstWall(w, "toilet", 0.45f, 0.68f, 0.8f, (e, r) => Corner(w, e, r) * 0.5f + NearestDoor(w, r) * 0.2f);
        AgainstWall(w, "basin", 0.6f, 0.45f, 0.88f, (e, r) => -NearestDoor(w, r) * 0.1f);
        AgainstWall(w, "washer", 0.6f, 0.6f, 0.85f, (e, r) => Corner(w, e, r), access: false);
    }

    private static void Hall(RoomWork w)
    {
        AgainstWall(w, "shoe_cabinet", 0.9f, 0.35f, 0.9f, (e, r) => NearestDoor(w, r) < 1.6f ? 1f : 0f, access: false);
        AgainstWall(w, "coat_rack", 0.8f, 0.3f, 1.8f, (e, r) => NearestDoor(w, r) < 2f ? 1f : 0f, tall: true, access: false);
    }

    /// <summary>A shop (D49): a counter facing the way in from the street, shelves along the walls, a display
    /// stand in the middle of a big one.</summary>
    private static void Shop(RoomWork w)
    {
        AgainstWall(w, "shop_counter", MathF.Min(2.4f, MathF.Max(w.Area.W, w.Area.H) * 0.4f), 0.7f, 0.95f,
            (e, r) => NearestDoor(w, r) * 0.3f + (EdgeHasWindow(w, e) ? -2f : 0f) + Corner(w, e, r) * 0.3f);
        for (int k = 0; k < 4; k++) AgainstWall(w, "shelves", 1.2f, 0.45f, 2.0f, (e, r) => Corner(w, e, r) - (EdgeHasWindow(w, e) ? 1f : 0f), tall: true);
        if (w.Room.Area >= 20f)
        {
            var centre = w.Area.Centre;
            FreeStanding(w, "display_stand", 1.2f, 0.8f, 1.1f, r => -Vector2.Distance(r.Centre, centre));
        }
    }

    /// <summary>A free-standing shop's floor (D64): rows of shelving from the front to the back with aisles between,
    /// coolers along the back wall, shelves along the sides; a small shop is served at a counter, a supermarket has a
    /// line of checkouts inside its glass, beside the way in.</summary>
    private static void ShopFloor(RoomWork w)
    {
        bool super = w.Room.Area >= 200f;
        float wide = w.Area.W, deep = w.Area.H;
        // the way in: the door in the front wall (the other openings there are panes)
        float door = w.Edges[0].Where(b => b.Kind == Block.Door && b.A1 - b.A0 < 1.5f).Select(b => (b.A0 + b.A1) * 0.5f).DefaultIfEmpty(w.Area.Centre.X).First();
        if (super)
        {
            // checkouts on the side of the door with more room, their lanes running in from the glass
            bool right = w.Area.U1 - door >= door - w.Area.U0;
            int tills = Math.Clamp((int)(MathF.Max(w.Area.U1 - door, door - w.Area.U0) / 2.2f) - 1, 1, 6);
            for (int k = 0; k < tills; k++)
            {
                float u = door + (right ? 1 : -1) * (2.0f + k * 2.1f);
                Place(w, new Spot("checkout", new Rect(u - 0.5f, w.Area.V0 + 1.8f, u + 0.5f, w.Area.V0 + 4.0f), 0.95f, new Vector2(right ? -1 : 1, 0), -1, false));
            }
        }
        else
            AgainstWall(w, "shop_counter", Math.Clamp(wide * 0.3f, 1.6f, 3.0f), 0.7f, 0.95f, (e, r) => (e is 2 or 3 ? 2f : 0f) - r.V0 * 0.4f, onlyEdge: -1);

        // the rows: double-sided shelving along the depth, 1.5 m aisles (2 m in a supermarket)
        // (a wide, shallow supermarket keeps less room before and behind them)
        bool tight = super && deep < 11f;
        float front = tight ? 4.9f : super ? 5.6f : 2.2f, back = super && !tight ? 2.2f : 1.8f, aisle = super ? 2.0f : 1.5f, run = deep - front - back;
        const float row = 0.9f;
        float side = 0.5f + aisle;   // the wall's shelves and an aisle
        int rows = (int)((wide - 2 * side + aisle) / (row + aisle));
        if (run >= 1.2f && rows >= 1)
        {
            float gap = rows > 1 ? (wide - 2 * side - rows * row) / (rows - 1) : 0, u = rows > 1 ? w.Area.U0 + side : w.Area.Centre.X - row * 0.5f;
            // a cross aisle through long rows
            var runs = run > 12f ? new[] { (front, front + (run - aisle) * 0.5f), (front + (run + aisle) * 0.5f, front + run) } : new[] { (front, front + run) };
            int before = w.Placed.Count;
            for (int k = 0; k < rows; k++, u += row + gap)
                foreach (var (a, b) in runs)
                {
                    var r = new Rect(u, w.Area.V0 + a, u + row, w.Area.V0 + b);
                    if (w.Keep.Any(x => x.Overlaps(r)) || w.Placed.Any(x => x.R.Overlaps(r, 0.8f))) continue;
                    w.Placed.Add(new Spot("shop_shelf", r, 1.6f, new Vector2(1, 0), -1, false));
                }
            if (!Walkable(w)) w.Placed.RemoveRange(before, w.Placed.Count - before);   // (checked once for them all: a big floor)
        }
        // along the walls: coolers at the back, shelves at the sides
        int cool = Math.Clamp((int)(wide / (super ? 2.5f : 5f)), 1, 8), dry = Math.Clamp((int)(deep / (super ? 2.5f : 2f)), 1, 8);
        for (int k = 0; k < cool; k++) AgainstWall(w, "shop_cooler", 1.25f, 0.7f, 2.0f, (e, r) => -MathF.Abs(r.Centre.X - w.Area.Centre.X) * 0.2f, tall: true, onlyEdge: 1);
        foreach (int e0 in new[] { 2, 3 })
            for (int k = 0; k < dry; k++) AgainstWall(w, "shelves", 1.2f, 0.45f, 2.0f, (e, r) => r.V0 * 0.2f, tall: true, onlyEdge: e0);
    }

    /// <summary>An office (D60): desks along the windows, one for every 9 m² or so, and shelves on the solid walls.</summary>
    private static void Office(RoomWork w)
    {
        int desks = Math.Clamp((int)(w.Room.Area / 9f), 1, 4);
        for (int k = 0; k < desks; k++)
            AgainstWall(w, "desk", 1.4f, 1.1f, 0.76f, (e, r) => (EdgeHasWindow(w, e) ? 1.5f : 0f) - WindowNear(w, e, r) * 0.3f - NearestDoor(w, r) * -0.1f);
        for (int k = 0; k < (w.Room.Area > 16f ? 2 : 1); k++)
            AgainstWall(w, "bookshelf", 1.0f, 0.4f, 1.9f, (e, r) => Corner(w, e, r), tall: true);
    }

    /// <summary>A meeting room (D60): a long table in the middle, a shelf.</summary>
    private static void Meeting(RoomWork w)
    {
        var centre = w.Area.Centre;
        bool alongU = w.Area.W >= w.Area.H;
        float len = MathF.Min(3.6f, MathF.Max(w.Area.W, w.Area.H) - 2.0f), wide = 2.0f;
        if (len >= 1.4f)
            FreeStanding(w, "dining_table", alongU ? len : wide, alongU ? wide : len, 0.76f, r => -Vector2.Distance(r.Centre, centre));
        // a hall (D61: the fire station's, where the village meets): more tables, in a row with the first
        if (w.Room.Area > 60f && len >= 1.4f)
            for (int k = 0; k < 2; k++)
                FreeStanding(w, "dining_table", alongU ? len : wide, alongU ? wide : len, 0.76f, r => -MathF.Abs(alongU ? r.Centre.Y - centre.Y : r.Centre.X - centre.X) * 3f - Vector2.Distance(r.Centre, centre) * 0.2f);
        AgainstWall(w, "bookshelf", 1.0f, 0.4f, 1.9f, (e, r) => Corner(w, e, r), tall: true);
    }

    /// <summary>A building's toilets (D60): a WC or two and a basin.</summary>
    private static void Toilet(RoomWork w)
    {
        int n = w.Room.Area >= 6f ? 2 : 1;
        for (int k = 0; k < n; k++) AgainstWall(w, "toilet", 0.45f, 0.68f, 0.8f, (e, r) => Corner(w, e, r) * 0.5f - NearestDoor(w, r) * -0.2f);
        AgainstWall(w, "basin", 0.6f, 0.45f, 0.88f, (e, r) => -NearestDoor(w, r) * 0.1f);
    }

    /// <summary>A classroom (D61): the blackboard on a side wall, the teacher's desk in front of it facing the class,
    /// rows of pupils' desks (two to a desk) facing the board with an aisle down the middle, a bookshelf.</summary>
    private static void Classroom(RoomWork w)
    {
        // the board's wall: a side wall (across the rows of windows) with no door, else one with the fewest
        var walls = new[] { 2, 3 }.OrderBy(e => (EdgeHasDoor(w, e) ? 2 : 0) + (EdgeHasWindow(w, e) ? 1 : 0)).ThenBy(_ => w.Rng.NextDouble()).ToList();
        int board = walls[0];
        float along0 = w.Area.V0, along1 = w.Area.V1, len = w.Area.W;
        if (len < 4.2f || along1 - along0 < 3.0f) { Office(w); return; }
        float BoardLine(float d) => board == 2 ? w.Area.U0 + d : w.Area.U1 - d;   // d out from the board's wall
        Rect Across(float d0, float d1, float a0, float a1) => new(MathF.Min(BoardLine(d0), BoardLine(d1)), a0, MathF.Max(BoardLine(d0), BoardLine(d1)), a1);
        Place(w, new Spot("blackboard", Across(0, 0.08f, (along0 + along1) * 0.5f - 1.5f, (along0 + along1) * 0.5f + 1.5f), 2.05f, RoomWork.Facing(board), board, false));
        // the teacher's desk, turned to face the class (its chair on the board's side)
        float mid = (along0 + along1) * 0.5f;
        Place(w, new Spot("desk", Across(0.5f, 1.6f, mid - 0.7f, mid + 0.7f), 0.76f, -RoomWork.Facing(board), board == 2 ? 3 : 2, false));
        // the pupils' desks, the chair behind each (away from the board): rows from 2.2 m out, columns either side of an aisle
        const float dw = 1.2f, dd = 1.1f, gap = 0.45f, aisle = 0.8f;
        int perSide = Math.Max(1, (int)((along1 - along0 - aisle - 1.0f) * 0.5f / dw));
        for (float d = 2.2f; d + dd <= len - 0.7f; d += dd + gap)
            for (int k = 0; k < perSide; k++)
                foreach (float a in new[] { mid - aisle * 0.5f - (k + 1) * dw, mid + aisle * 0.5f + k * dw })
                    Place(w, new Spot("desk", Across(d, d + dd, a, a + dw), 0.76f, RoomWork.Facing(board), board, false));
        AgainstWall(w, "bookshelf", 1.0f, 0.4f, 1.9f, (e, r) => (e == board ? -5f : 0f) + Corner(w, e, r), tall: true);
    }

    /// <summary>A kindergarten's playroom (D61): low tables, shelves of toys, a sofa for stories, a few cots for the
    /// afternoon nap in a big one.</summary>
    private static void Playroom(RoomWork w)
    {
        var centre = w.Area.Centre;
        for (int k = 0; k < (w.Room.Area > 24f ? 2 : 1); k++)
            FreeStanding(w, "kitchen_table", 1.2f, 1.8f, 0.55f, r => -Vector2.Distance(r.Centre, centre) * 0.5f + NearestDoor(w, r) * 0.2f);
        for (int k = 0; k < 2; k++) AgainstWall(w, "shelves", 1.2f, 0.4f, 1.2f, (e, r) => Corner(w, e, r));
        AgainstWall(w, "sofa", 1.8f, 0.85f, 0.85f, (e, r) => (EdgeHasDoor(w, e) ? -1f : 0f) + Corner(w, e, r) * 0.3f);
        if (w.Room.Area > 30f)
            for (int k = 0; k < 3; k++) AgainstWall(w, "bed_single", 0.7f, 1.4f, 0.4f, (e, r) => -NearestDoor(w, r) * -0.2f, noWindow: true);
    }

    /// <summary>A fire station's garage (D61): a fire engine behind each vehicle door, its cab to the door; shelves of
    /// hoses and gear along the walls.</summary>
    private static void Garage(RoomWork w)
    {
        // the vehicle doors: the wide shut openings in the front wall
        var doors = w.Edges[0].Where(b => b.A1 - b.A0 >= 2.6f).Select(b => (b.A0 + b.A1) * 0.5f).ToList();
        float len = MathF.Min(7.6f, w.Area.H - 1.2f);
        if (len >= 5f)
            foreach (float at in doors)
            {
                var r = new Rect(at - 1.25f, w.Area.V0 + 0.6f, at + 1.25f, w.Area.V0 + 0.6f + len);
                if (r.U0 >= w.Area.U0 && r.U1 <= w.Area.U1) Place(w, new Spot("fire_engine", r, 3.0f, new Vector2(0, -1), -1, false));
            }
        for (int k = 0; k < 2; k++) AgainstWall(w, "shelves", 1.2f, 0.45f, 2.0f, (e, r) => (e == 1 ? 2f : 0f) + Corner(w, e, r), tall: true);
    }

    /// <summary>A hall's floor (D65): a warehouse's pallet racks in rows along its long way, pallets waiting between the
    /// docks; a workshop's machines and benches on a grid, more benches and shelves along its walls. The floor by the
    /// docks and the doors stays clear.</summary>
    private static void HallFurniture(RoomWork w, float storey)
    {
        float wide = w.Area.W, deep = w.Area.H;
        bool store = w.Room.Kind == "warehouse";
        // the loading docks: wide shut openings near the floor
        static bool Dock(EdgeBlock b) => b.Kind == Block.Window && b.A1 - b.A0 >= 2.6f && b.Sill < 1f;
        float Clear(int e)
        {
            float across = e < 2 ? deep : wide;
            return w.Edges[e].Any(Dock) ? Math.Clamp(across * 0.3f, 2.8f, 5f) : EdgeHasDoor(w, e) ? 2.2f : 1.3f;
        }
        var floor = new Rect(w.Area.U0 + Clear(2), w.Area.V0 + Clear(0), w.Area.U1 - Clear(3), w.Area.V1 - Clear(1));
        bool Free(Rect r) => r.U0 >= w.Area.U0 && r.U1 <= w.Area.U1 && r.V0 >= w.Area.V0 && r.V1 <= w.Area.V1
                             && !w.Keep.Any(k => k.Overlaps(r)) && !w.Placed.Any(p => p.R.Overlaps(r, 0.6f));

        // (placed all together and checked once: a hall can be a hundred metres long)
        if (store)
        {
            const float bay = 2.7f, rack = 1.1f, aisle = 2.8f, cross = 2.6f;
            float high = Math.Clamp(storey - 1.6f, 2.4f, 5.6f);
            bool alongU = floor.W >= floor.H;
            float run = alongU ? floor.W : floor.H, span = alongU ? floor.H : floor.W, r0 = alongU ? floor.U0 : floor.V0, s0 = alongU ? floor.V0 : floor.U0;
            int rows = run >= bay && span >= rack ? (int)((span + aisle) / (rack + aisle)) : 0;
            float gap = rows > 1 ? (span - rows * rack) / (rows - 1) : 0;
            for (int k = 0; k < rows; k++)
            {
                float c = rows > 1 ? s0 + k * (rack + gap) : s0 + (span - rack) * 0.5f;
                for (float x = r0; x + bay <= r0 + run + 0.01f;)
                {
                    int bays = Math.Min(4, (int)((r0 + run - x + 0.01f) / bay));
                    // beside the columns, not through them
                    foreach (float off in new[] { 0f, 0.4f, -0.4f, 0.8f, -0.8f })
                    {
                        var r = alongU ? new Rect(x, c + off, x + bays * bay, c + off + rack) : new Rect(c + off, x, c + off + rack, x + bays * bay);
                        if (!Free(r)) continue;
                        w.Placed.Add(new Spot("pallet_rack", r, high, alongU ? new Vector2(0, 1) : new Vector2(1, 0), -1, false));
                        break;
                    }
                    x += bays * bay + cross;
                }
            }
        }
        else
        {
            bool big = wide * deep > 1200f;
            float du = big ? 6.5f : 4.6f, dv = big ? 5.5f : 3.8f;
            int nu = Math.Max(1, (int)((floor.W + du - 2.4f) / du)), nv = Math.Max(1, (int)((floor.H + dv - 1.4f) / dv));
            if (floor.W >= 2.4f && floor.H >= 1.4f)
                for (int i = 0; i < nu; i++)
                    for (int j = 0; j < nv; j++)
                    {
                        if (w.Rng.Chance(0.15)) continue;
                        var (kind, a, b, h) = w.Rng.Weighted<(string, float, float, float)>([(("machine_lathe", 2.4f, 1.0f, 1.4f), 3), (("machine_press", 1.5f, 1.4f, 2.5f), 2), (("workbench", 2.0f, 0.8f, 0.9f), 2), (("pallet", 1.2f, 0.8f, 1.1f), 1)]);
                        float u = floor.U0 + floor.W * (i + 0.5f) / nu, v = floor.V0 + floor.H * (j + 0.5f) / nv;
                        var r = new Rect(u - a * 0.5f, v - b * 0.5f, u + a * 0.5f, v + b * 0.5f);
                        if (Free(r)) w.Placed.Add(new Spot(kind, r, h, new Vector2(0, 1), -1, false));
                    }
        }
        if (!Walkable(w)) w.Placed.Clear();

        // along the walls, every few metres where there's neither door, dock nor window in the way
        int before = w.Placed.Count;
        for (int e = 0; e < 4; e++)
        {
            var (lo, hi) = w.EdgeSpan(e);
            if (store)
            {
                // a pallet between one dock and the next
                var docks = w.Edges[e].Where(Dock).OrderBy(b => b.A0).ToList();
                for (int k = 0; k + 1 < docks.Count; k++)
                    if (w.Rng.Chance(0.6)) AtWall(e, "pallet", (docks[k].A1 + docks[k + 1].A0) * 0.5f - 0.6f, 1.2f, 0.8f, 1.1f);
                continue;
            }
            for (float a = lo + 0.8f; a + 2.0f <= hi; a += wide * deep > 1200f ? 7.5f : 4.2f)
                if (w.Rng.Chance(0.5)) AtWall(e, "workbench", a, 2.0f, 0.8f, 0.9f);
                else AtWall(e, "shelves", a, 1.2f, 0.45f, 2.0f);
        }
        if (!Walkable(w)) w.Placed.RemoveRange(before, w.Placed.Count - before);

        void AtWall(int e, string kind, float a, float width, float depth, float h)
        {
            // only where a wall really stands: a part of the hall is open to the next on some sides
            if (!w.Walls[e] || w.Edges[e].Any(b => b.A1 > a && b.A0 < a + width && (b.Kind == Block.Door || h > b.Sill + 0.02f))) return;
            var r = e switch
            {
                0 => new Rect(a, w.Area.V0, a + width, w.Area.V0 + depth),
                1 => new Rect(a, w.Area.V1 - depth, a + width, w.Area.V1),
                2 => new Rect(w.Area.U0, a, w.Area.U0 + depth, a + width),
                _ => new Rect(w.Area.U1 - depth, a, w.Area.U1, a + width),
            };
            if (Free(r)) w.Placed.Add(new Spot(kind, r, h, RoomWork.Facing(e), e, false));
        }
    }

    /// <summary>A church's nave (D66): the altar at the far end (in the chancel, when there is one), two blocks of pews
    /// facing it with an aisle down the middle, a pulpit, confessionals by the side walls, a font by the way in. An
    /// Orthodox one: the iconostasis on the sanctuary's wall, stands for icons and candles before it, benches only
    /// along the walls (people stand).</summary>
    private static void Nave(InteriorModel m, RoomWork w, int part)
    {
        bool orthodox = m.Style == "orthodox_church", chancel = w.Room.Rects.Count > 1 && w.Room.Rects[0].Max.Y < w.Room.Rects[1].Min.Y + 0.01f;
        float mid = w.Area.Centre.X, wide = w.Area.W, deep = w.Area.H, high = m.StoreyHeight;
        Spot? At(string kind, int e, float a, float width, float depth, float h)
        {
            var rect = e switch
            {
                1 => new Rect(a, w.Area.V1 - depth, a + width, w.Area.V1),
                2 => new Rect(w.Area.U0, a, w.Area.U0 + depth, a + width),
                3 => new Rect(w.Area.U1 - depth, a, w.Area.U1, a + width),
                _ => new Rect(a, w.Area.V0, a + width, w.Area.V0 + depth),
            };
            if (w.Edges[e].Any(b => b.A1 > a && b.A0 < a + width && b.Kind == Block.Door)) return null;
            return Place(w, new Spot(kind, rect, h, RoomWork.Facing(e), e, false));
        }
        Spot? Stand(string kind, float u, float v, float a, float b, float h, float face = -1) =>
            Place(w, new Spot(kind, new Rect(u - a * 0.5f, v - b * 0.5f, u + a * 0.5f, v + b * 0.5f), h, new Vector2(0, face), -1, false));

        if (orthodox)
        {
            if (part != 0) return;
            // either side of the doors in the middle, as far as the walls
            // (in a church too small for a sanctuary, a screen of icons on the end wall)
            float h = MathF.Min(high - 0.8f, 4.2f), gap = m.Rooms.Any(r => r.Kind == "sanctuary") ? 0.75f : 0f;
            At("iconostasis", 1, w.Area.U0, mid - gap - w.Area.U0, 0.3f, h);
            At("iconostasis", 1, mid + gap + (gap > 0 ? 0 : 0.03f), w.Area.U1 - mid - gap - (gap > 0 ? 0 : 0.03f), 0.3f, h);
            Stand("icon_stand", mid, w.Area.V1 - 2.6f, 0.7f, 0.5f, 1.2f);
            foreach (float sg in new[] { -1f, 1f }) Stand("candle_stand", mid + sg * MathF.Min(1.8f, wide * 0.25f), w.Area.V1 - 2.4f, 0.45f, 0.45f, 1.1f);
            for (float v = w.Area.V0 + 1.2f; v + 2.0f <= w.Area.V1 - 2.5f; v += MathF.Max(2.6f, (deep - 4f) / 7f))
                foreach (int e in new[] { 2, 3 }) At("pew", e, v, 2.0f, 0.5f, 0.9f);
            return;
        }

        bool altarHere = chancel ? part == 1 : part == 0;
        float altarD = deep >= 9f || part == 1 ? 2.6f : 1.4f;
        if (altarHere)
        {
            float aw = Math.Clamp(wide * 0.55f, 1.6f, 5f);
            At("altar", 1, mid - aw * 0.5f, aw, MathF.Min(altarD, deep - 1.2f), MathF.Min(high - 0.6f, wide < 6f ? 2.6f : 5.5f));
        }
        if (part != 0) return;
        // the pews: between the pillars in a wide nave, else leaving a way along the walls
        float front = w.Area.V1 - (altarHere ? altarD + 2.0f : 1.8f), from = w.Area.V0 + (deep > 8f ? 2.0f : 1.2f);
        float aisle = wide >= 6f ? 0.9f : 0.55f, outer = wide >= 13f ? wide * 0.28f - 0.7f : wide * 0.5f - (wide >= 6f ? 1.0f : 0.1f);
        int before = w.Placed.Count;
        for (float v = front - 0.6f; v >= from; v -= 1.0f)
            foreach (float sg in new[] { -1f, 1f })
            {
                float a = mid + sg * aisle, b = mid + sg * outer;
                var rect = new Rect(MathF.Min(a, b), v, MathF.Max(a, b), v + 0.6f);
                if (rect.W < 1.0f || w.Keep.Any(k => k.Overlaps(rect))) continue;
                w.Placed.Add(new Spot("pew", rect, 0.95f, new Vector2(0, 1), -1, false));
            }
        if (!Walkable(w)) w.Placed.RemoveRange(before, w.Placed.Count - before);   // (checked once for them all)
        if (wide >= 7f) Stand("pulpit", w.Area.U0 + wide * 0.5f - MathF.Min(outer + 0.2f, wide * 0.5f - 1.0f), w.Area.V1 - (altarHere ? altarD + 0.9f : 0.9f), 1.2f, 1.2f, 2.4f);
        if (wide >= 6f) Stand("font", mid + wide * 0.5f - 1.0f, w.Area.V0 + 1.0f, 0.8f, 0.8f, 1.0f);
        if (wide >= 10f)
            foreach (int e in new[] { 2, 3 }) At("confessional", e, w.Area.V0 + deep * 0.4f, 2.2f, 1.0f, 2.3f);
    }

    /// <summary>A mosque's prayer hall (D66): the mihrab in the middle of the wall nearest the way to Mecca, the minbar to its
    /// right, shelves of books by the entrance. The carpet stays clear.</summary>
    private static void PrayerHall(InteriorModel m, RoomWork w)
    {
        if (w.Room.Rects[0].Min != new Vector2(w.Raw.U0, w.Raw.V0)) return;
        Vector2 Outward(int e) => -(new Vector2(m.Frame.AxisU.X, m.Frame.AxisU.Z) * RoomWork.Facing(e).X + new Vector2(m.Frame.AxisV.X, m.Frame.AxisV.Z) * RoomWork.Facing(e).Y);
        // (not the wall the way in is in)
        int wall = new[] { 1, 2, 3 }.OrderByDescending(e => Vector2.Dot(Outward(e), InteriorGenerator.Qibla)).First();
        var (lo, hi) = w.EdgeSpan(wall);
        float mid = (lo + hi) * 0.5f, h = MathF.Min(m.StoreyHeight - 0.5f, 3.2f);
        Rect Along(float a, float b, float depth) => wall switch
        {
            1 => new Rect(a, w.Area.V1 - depth, b, w.Area.V1),
            2 => new Rect(w.Area.U0, a, w.Area.U0 + depth, b),
            _ => new Rect(w.Area.U1 - depth, a, w.Area.U1, b),
        };
        Place(w, new Spot("mihrab", Along(mid - 0.9f, mid + 0.9f, 0.45f), h, RoomWork.Facing(wall), wall, false));
        // to the right as you face the wall
        var right = new Vector2(-Outward(wall).Y, Outward(wall).X);
        var along = wall == 1 ? new Vector2(m.Frame.AxisU.X, m.Frame.AxisU.Z) : new Vector2(m.Frame.AxisV.X, m.Frame.AxisV.Z);
        float sg = Vector2.Dot(right, along) >= 0 ? 1f : -1f, c = mid + sg * 1.9f;
        if (hi - lo >= 5.4f) Place(w, new Spot("minbar", Along(c - 0.5f, c + 0.5f, 2.4f), 2.6f, RoomWork.Facing(wall), wall, false));
        AgainstWall(w, "bookshelf", 1.0f, 0.4f, 1.9f, (e, r) => -NearestDoor(w, r) * 0.2f + (e == wall ? -5f : 0f), tall: true);
    }

    /// <summary>The porch (D66): a bench and a noticeboard's shelf in a church, racks for shoes in a mosque.</summary>
    private static void Porch(RoomWork w, InteriorModel m)
    {
        if (m.Rooms.Any(r => r.Kind == "prayer_hall"))
        {
            for (int k = 0; k < 3; k++) AgainstWall(w, "shoe_cabinet", 0.9f, 0.35f, 0.9f, (e, r) => Corner(w, e, r), access: false);
            AgainstWall(w, "coat_rack", 0.8f, 0.3f, 1.8f, (e, r) => Corner(w, e, r), tall: true, access: false);
            return;
        }
        AgainstWall(w, "pew", 1.6f, 0.5f, 0.9f, (e, r) => Corner(w, e, r), access: false);
        AgainstWall(w, "candle_stand", 0.45f, 0.45f, 1.1f, (e, r) => Corner(w, e, r), access: false);
    }

    /// <summary>The sacristy (D66): wardrobes for vestments, a table, a basin.</summary>
    private static void Sacristy(RoomWork w)
    {
        for (int k = 0; k < 2; k++) AgainstWall(w, "wardrobe", 1.2f, 0.6f, 2.1f, (e, r) => Corner(w, e, r), tall: true);
        AgainstWall(w, "desk", 1.4f, 1.1f, 0.76f, (e, r) => EdgeHasWindow(w, e) ? 1f : 0f);
        AgainstWall(w, "basin", 0.6f, 0.45f, 0.88f, (e, r) => -NearestDoor(w, r) * 0.1f);
    }

    /// <summary>An Orthodox church's sanctuary (D66): the holy table in the middle, a table for the gifts by the wall.</summary>
    private static void Sanctuary(RoomWork w)
    {
        var centre = w.Area.Centre;
        FreeStanding(w, "altar_table", 1.1f, 1.1f, 1.0f, r => -Vector2.Distance(r.Centre, centre) * 2f);
        AgainstWall(w, "altar_table", 1.0f, 0.7f, 1.0f, (e, r) => e == 1 ? 1f : 0f);
    }

    /// <summary>Somebody's garage (D67): often a small car in it, shelves and a bench at the back.</summary>
    private static void CarGarage(RoomWork w)
    {
        const float cw = 1.4f, cl = 3.05f;
        float mid = w.Area.Centre.X;
        if (w.Area.H >= cl + 1.25f && w.Area.W >= cw + 0.7f && w.Rng.Chance(0.6))
            Place(w, new Spot("small_car", new Rect(mid - cw * 0.5f, w.Area.V0 + 1.1f, mid + cw * 0.5f, w.Area.V0 + 1.1f + cl), 1.3f, new Vector2(0, -1), -1, false));
        else if (w.Rng.Chance(0.6)) AgainstWall(w, "workbench", 1.6f, 0.6f, 0.9f, (e, r) => e == 1 ? 2f : 0f, access: false);
        for (int k = 0; k < 2; k++) AgainstWall(w, "shelves", 1.0f, 0.4f, 1.9f, (e, r) => (e == 1 ? 1f : 0f) + Corner(w, e, r), tall: true, access: false);
    }

    /// <summary>A barn (D67): the way in from the big doors stays clear right through; hay, bales, a cart and a tractor in
    /// the bays either side of it.</summary>
    private static void Barn(RoomWork w)
    {
        foreach (int e in new[] { 0, 1 })
            foreach (var b in w.Edges[e].Where(b => b.Kind == Block.Door && b.A1 - b.A0 > 1.5f).ToList())
                w.Keep.Add(new Rect(b.A0 - 0.1f, w.Area.V0, b.A1 + 0.1f, w.Area.V1));
        // the bays: what's left of the length either side of the ways through
        var bays = new List<(float A, float B)>();
        float cur = w.Area.U0;
        foreach (var k in w.Keep.Where(k => k.V0 <= w.Area.V0 + 0.01f && k.V1 >= w.Area.V1 - 0.01f).OrderBy(k => k.U0))
        {
            bays.Add((cur, k.U0));
            cur = MathF.Max(cur, k.U1);
        }
        bays.Add((cur, w.Area.U1));
        bool tractor = w.Room.Area > 60f;
        foreach (var (a0, a1) in bays)
        {
            if (a1 - a0 < 1.3f) continue;
            int nu = Math.Max(1, (int)((a1 - a0) / 3.4f)), nv = Math.Max(1, (int)(w.Area.H / 3.0f));
            float cw = (a1 - a0) / nu, ch = w.Area.H / nv;
            for (int i = 0; i < nu; i++)
                for (int j = 0; j < nv; j++)
                {
                    float u = a0 + cw * (i + 0.5f), v = w.Area.V0 + ch * (j + 0.5f);
                    bool Put(string kind, float a, float b, float h)
                    {
                        var r = new Rect(u - a * 0.5f, v - b * 0.5f, u + a * 0.5f, v + b * 0.5f);
                        if (a > cw || b > ch || w.Keep.Any(k => k.Overlaps(r)) || w.Placed.Any(p => p.R.Overlaps(r, 0.05f))) return false;
                        w.Placed.Add(new Spot(kind, r, h, new Vector2(0, -1), -1, false));
                        return true;
                    }
                    double roll = w.Rng.NextDouble();
                    if (tractor && roll < 0.3 && Put("tractor", 1.7f, 2.9f, 2.3f)) { tractor = false; continue; }
                    if (roll < 0.65) Put("hay", MathF.Min(3.0f, cw - 0.2f), MathF.Min(2.6f, ch - 0.2f), 2.2f);
                    else if (roll < 0.85) Put("bales", MathF.Min(2.4f, cw - 0.2f), 1.8f, 1.5f);
                }
        }
        if (!Walkable(w)) w.Placed.Clear();
        for (int k = 0; k < 2; k++) AgainstWall(w, "shelves", 1.2f, 0.45f, 1.9f, (e, r) => Corner(w, e, r), tall: true);
    }

    /// <summary>A cowshed, a sty or a stable (D67): stalls along the long walls, a passage between them.</summary>
    private static void Stable(RoomWork w)
    {
        int[] sides = w.Area.W >= w.Area.H ? [1, 0] : [3, 2];
        float across = MathF.Min(w.Area.W, w.Area.H), deep = across >= 6f ? 2.2f : MathF.Min(2.2f, across - 1.4f);
        if (deep < 1.2f) { Storage(w); return; }
        foreach (int e in sides.Take(across >= 6f ? 2 : 1))
        {
            var (lo, hi) = w.EdgeSpan(e);
            int n = (int)((hi - lo) / 1.7f);
            float width = (hi - lo) / Math.Max(1, n);
            for (int k = 0; k < n; k++)
            {
                float a = lo + k * width;
                var r = e switch
                {
                    0 => new Rect(a, w.Area.V0, a + width, w.Area.V0 + deep),
                    1 => new Rect(a, w.Area.V1 - deep, a + width, w.Area.V1),
                    2 => new Rect(w.Area.U0, a, w.Area.U0 + deep, a + width),
                    _ => new Rect(w.Area.U1 - deep, a, w.Area.U1, a + width),
                };
                if (w.Edges[e].Any(b => b.Kind == Block.Door && b.A1 > a && b.A0 < a + width) || w.Keep.Any(x => x.Overlaps(r)) || w.Placed.Any(p => p.R.Overlaps(r, -0.02f))) continue;
                w.Placed.Add(new Spot("stall", r, 1.3f, RoomWork.Facing(e), e, false));
            }
        }
        if (!Walkable(w)) w.Placed.Clear();
        AgainstWall(w, "hay", 1.4f, 1.2f, 1.2f, (e, r) => Corner(w, e, r), access: false);
    }

    /// <summary>A greenhouse (D67): long beds of plants with paths between.</summary>
    private static void Beds(RoomWork w)
    {
        bool alongU = w.Area.W >= w.Area.H;
        float run = (alongU ? w.Area.W : w.Area.H) - 1.6f, span = alongU ? w.Area.H : w.Area.W;
        int n = (int)((span + 0.2f) / 1.9f);
        if (run < 1.5f) return;
        for (int k = 0; k < n; k++)
        {
            float c = span * (k + 0.5f) / n;
            int parts = Math.Max(1, (int)MathF.Round(run / 4f));
            for (int j = 0; j < parts; j++)
            {
                float a = 0.8f + run * j / parts, b = a + run / parts - 0.15f;
                var r = alongU ? new Rect(w.Area.U0 + a, w.Area.V0 + c - 0.5f, w.Area.U0 + b, w.Area.V0 + c + 0.5f) : new Rect(w.Area.U0 + c - 0.5f, w.Area.V0 + a, w.Area.U0 + c + 0.5f, w.Area.V0 + b);
                if (w.Keep.Any(x => x.Overlaps(r))) continue;
                w.Placed.Add(new Spot("plant_bed", r, 1.1f, new Vector2(0, 1), -1, false));
            }
        }
        if (!Walkable(w)) w.Placed.Clear();
    }

    /// <summary>An allotment hut (D67): a bed for a nap, a table, a cupboard.</summary>
    private static void Hut(RoomWork w)
    {
        AgainstWall(w, "bed_single", 0.9f, 1.9f, 0.6f, (e, r) => NearestDoor(w, r) * 0.5f + Corner(w, e, r), noWindow: true);
        AgainstWall(w, "counter", 1.2f, 0.6f, 0.9f, (e, r) => Corner(w, e, r));
        if (w.Room.Area >= 9f) FreeStanding(w, "kitchen_table", 0.8f, 1.8f, 0.76f, r => -NearestWall(w, r) * 0.5f);
        AgainstWall(w, "shelves", 1.0f, 0.4f, 1.8f, (e, r) => Corner(w, e, r), tall: true);
    }

    /// <summary>A hospital ward (D67): beds with their heads to the walls and a locker by each, a basin by the door.</summary>
    private static void Ward(RoomWork w)
    {
        AgainstWall(w, "basin", 0.6f, 0.45f, 0.88f, (e, r) => -NearestDoor(w, r) * 0.3f);
        int beds = Math.Clamp((int)(w.Room.Area / 7f), 1, 8);
        for (int k = 0; k < beds; k++)
            if (AgainstWall(w, "bed_single", 0.9f, 2.0f, 0.6f, (e, r) => (e >= 2 ? 1.5f : 0f) + NearestDoor(w, r) * 0.1f, noWindow: true) is { } bed)
                AgainstWall(w, "nightstand", 0.45f, 0.4f, 0.75f, (e, r) => -Vector2.Distance(r.Centre, bed.R.Centre), access: false, onlyEdge: bed.Edge);
    }

    /// <summary>The staff's changing room (D65): lockers along the walls, a bench in the middle.</summary>
    private static void Changing(RoomWork w)
    {
        for (int k = 0; k < 4; k++) AgainstWall(w, "locker", 1.2f, 0.5f, 1.85f, (e, r) => Corner(w, e, r), tall: true);
        var centre = w.Area.Centre;
        FreeStanding(w, "bench", 1.4f, 0.4f, 0.45f, r => -Vector2.Distance(r.Centre, centre));
    }

    /// <summary>One piece at a spot of its own, if it's clear and leaves the room walkable.</summary>
    private static Spot? Place(RoomWork w, Spot p)
    {
        if (p.R.U0 < w.Area.U0 - 0.01f || p.R.U1 > w.Area.U1 + 0.01f || p.R.V0 < w.Area.V0 - 0.01f || p.R.V1 > w.Area.V1 + 0.01f) return null;
        if (w.Keep.Any(k => k.Overlaps(p.R)) || w.Placed.Any(q => q.R.Overlaps(p.R, 0.02f))) return null;
        return Take(w, [(0f, p)]);
    }

    private static void Storage(RoomWork w, int shelves = 3)
    {
        for (int k = 0; k < shelves; k++) AgainstWall(w, "shelves", 1.2f, 0.45f, 2.0f, (e, r) => Corner(w, e, r), tall: true);
    }

    // ---- building the pieces -------------------------------------------------------------------------------------

    private static void Materials(InteriorModel m)
    {
        var r = Rng.Stream(m.Seed, "fengshui.look");
        var mm = m.Materials;
        mm["f_wood"] = Kit.Mat("f_wood", r.Weighted<string>([("a07850", 3), ("c8a070", 2), ("6e4a30", 2), ("d8c8a8", 1)]), 0.6f);
        mm["f_wood_dark"] = Kit.Mat("f_wood_dark", r.Weighted<string>([("5a3c28", 2), ("3e2c20", 1), ("7a5a3a", 1)]), 0.55f);
        mm["f_fabric"] = Kit.Mat("f_fabric", r.Weighted<string>([("7a5a48", 2), ("4f6a5a", 2), ("6a6e80", 2), ("8a4a40", 1), ("b0a080", 1)]), 0.95f);
        mm["f_fabric2"] = Kit.Mat("f_fabric2", r.Weighted<string>([("a8b0b8", 2), ("c8a8a0", 1), ("9ab08a", 1), ("d0c090", 1)]), 0.95f);
        mm["f_white"] = Kit.Mat("f_white", "e8e6e0", 0.5f);
        mm["f_metal"] = Kit.Mat("f_metal", "9aa0a4", 0.35f, 0.7f);
        mm["f_black"] = Kit.Mat("f_black", "1c1c1e", 0.3f);
        mm["f_kitchen"] = Kit.Mat("f_kitchen", r.Weighted<string>([("e8e4d8", 2), ("c86040", 1), ("6a8a5a", 1), ("a8b8c8", 1), ("8a6a48", 1)]), 0.5f);
        mm["f_top"] = Kit.Mat("f_top", r.Weighted<string>([("4a4a48", 2), ("b8b0a0", 1), ("6a5040", 1)]), 0.4f);
    }

    private static readonly Dictionary<string, string> Loot = new()
    {
        ["nightstand"] = "drawer", ["wardrobe"] = "wardrobe", ["desk"] = "drawer", ["bookshelf"] = "shelf", ["tv_unit"] = "drawer",
        ["fridge"] = "fridge", ["counter"] = "cupboard", ["shop_counter"] = "till", ["display_stand"] = "shelf", ["checkout"] = "till", ["pallet_rack"] = "shelf", ["workbench"] = "drawer", ["locker"] = "wardrobe", ["shop_shelf"] = "shelf", ["shop_cooler"] = "fridge", ["basin"] = "medicine", ["shoe_cabinet"] = "drawer", ["shelves"] = "shelf",
    };

    private static void Build(InteriorModel m, RoomWork w, Spot p, int n)
    {
        string id = $"{w.Room.Id}/f{n}.{p.Kind}";
        float f = w.Floor;
        var item = new FurnitureItem(id, p.Kind, w.Room.Id, new Vector2(p.R.U0, p.R.V0), new Vector2(p.R.U1, p.R.V1), p.H, p.Facing, f) { AgainstWall = p.Edge >= 0 };
        m.Furniture.Add(item);
        var c = p.R.Centre;
        // physics: one box for the piece
        m.Colliders.Add(new Collider(m.Frame.P(c.X, f + p.H * 0.5f, c.Y), new Vector3(p.R.W * 0.5f, p.H * 0.5f, p.R.H * 0.5f), m.Frame.AxisU, Vector3.UnitY));
        if (Loot.TryGetValue(p.Kind, out var loot))
        {
            var face = m.Frame.AxisU * p.Facing.X + m.Frame.AxisV * p.Facing.Y;
            m.Markers.Add(new Marker(id + ".loot", "loot_" + loot, m.Frame.P(c.X, f + MathF.Min(p.H, 1.0f), c.Y), face, new Vector2(p.R.W, p.R.H)));
        }

        // the piece's own frame: a along the wall (0..W), d out from the wall (0..D), y up from the floor
        bool alongU = p.Edge < 0 || p.Edge < 2;
        float W = alongU ? p.R.W : p.R.H, D = alongU ? p.R.H : p.R.W;
        float wallLine = p.Edge switch { 1 => p.R.V1, 3 => p.R.U1, 2 => p.R.U0, _ => p.R.V0 };
        float sgn = p.Edge is 1 or 3 ? -1f : 1f;
        void Part(string role, float a0, float a1, float d0, float d1, float y0, float y1)
        {
            float u0, u1, v0, v1;
            if (alongU) { u0 = p.R.U0 + a0; u1 = p.R.U0 + a1; v0 = wallLine + sgn * d0; v1 = wallLine + sgn * d1; }
            else { v0 = p.R.V0 + a0; v1 = p.R.V0 + a1; u0 = wallLine + sgn * d0; u1 = wallLine + sgn * d1; }
            BoxMesh(m.Frame, item.Shape, role, MathF.Min(u0, u1), MathF.Max(u0, u1), MathF.Min(v0, v1), MathF.Max(v0, v1), f + y0, f + y1);
        }
        // the colours only a school or a fire station needs (D61), added when first used
        if (p.Kind == "fire_engine") m.Materials.TryAdd("f_red", Kit.Mat("f_red", "b02a22", 0.45f));
        if (p.Kind == "blackboard") m.Materials.TryAdd("f_board", Kit.Mat("f_board", "2f4a3a", 0.8f));
        // what's on a shop's shelves (D64)
        if (p.Kind is "shop_shelf" or "shop_cooler")
        {
            m.Materials.TryAdd("f_goods_a", Kit.Mat("f_goods_a", "c2483a", 0.6f));
            m.Materials.TryAdd("f_goods_b", Kit.Mat("f_goods_b", "e0b84a", 0.6f));
            m.Materials.TryAdd("f_goods_c", Kit.Mat("f_goods_c", "4a7fa5", 0.6f));
        }
        // a factory's and a warehouse's colours (D65)
        if (p.Kind is "pallet_rack" or "pallet" or "machine_lathe" or "machine_press" or "workbench" or "locker")
        {
            m.Materials.TryAdd("f_rack", Kit.Mat("f_rack", "2f5a8c", 0.5f, 0.3f));
            m.Materials.TryAdd("f_beam", Kit.Mat("f_beam", "d9772b", 0.5f, 0.2f));
            m.Materials.TryAdd("f_carton", Kit.Mat("f_carton", "b08d5f", 0.9f));
            m.Materials.TryAdd("f_machine", Kit.Mat("f_machine", "5c7a66", 0.5f, 0.2f));
        }
        // a farm's and a garage's colours (D67)
        string paint = "";
        if (p.Kind is "hay" or "bales" or "stall" or "tractor" or "small_car" or "plant_bed")
        {
            m.Materials.TryAdd("f_hay", Kit.Mat("f_hay", "c8a850", 1f));
            m.Materials.TryAdd("f_leaf", Kit.Mat("f_leaf", "4f7a3a", 0.9f));
            m.Materials.TryAdd("f_soil", Kit.Mat("f_soil", "4a3828", 1f));
            // each car in its own colour
            string[] colours = ["b03a2e", "d9c24a", "3f6fa8", "e6e2d8", "4d7a4a", "c86a2e"];
            int pick = Rng.Stream(Rng.Fnv1a(id), "paint").Int(0, colours.Length - 1);
            paint = $"f_paint{pick}";
            if (p.Kind is "tractor" or "small_car") m.Materials.TryAdd(paint, Kit.Mat(paint, colours[pick], 0.4f, 0.2f));
        }
        // a place of worship's colours (D66)
        if (p.Kind is "stall" or "altar" or "altar_table" or "iconostasis" or "pulpit" or "font" or "mihrab" or "minbar" or "confessional" or "icon_stand" or "candle_stand" or "pew")
        {
            m.Materials.TryAdd("f_gold", Kit.Mat("f_gold", "c9a03a", 0.35f, 0.7f));
            m.Materials.TryAdd("f_stone", Kit.Mat("f_stone", "cfc8b8", 0.8f));
            m.Materials.TryAdd("f_icon", Kit.Mat("f_icon", "8a3f2c", 0.6f));
            m.Materials.TryAdd("f_tile", Kit.Mat("f_tile", "2f6f78", 0.35f));
        }
        switch (p.Kind)
        {
            case "hay":
                // a heap: three layers, each smaller
                for (int k = 0; k < 3; k++) Part("f_hay", W * 0.08f * k, W * (1 - 0.08f * k), D * 0.08f * k, D * (1 - 0.08f * k), p.H * k / 3, p.H * (k + 1) / 3);
                break;
            case "bales":
                for (int k = 0; k < 3; k++) for (int j = 0; j < 2; j++) Part("f_hay", W * k / 3 + 0.02f, W * (k + 1) / 3 - 0.02f, D * j / 2 + 0.02f, D * (j + 1) / 2 - 0.02f, 0, p.H * 0.5f);
                for (int k = 0; k < 2; k++) Part("f_hay", W * (0.17f + k / 3f) + 0.02f, W * (0.5f + k / 3f) - 0.02f, D * 0.1f, D * 0.9f, p.H * 0.5f, p.H);
                break;
            case "stall":
                // straw, a partition at one side, a trough at the wall, a rail across the front
                Part("f_hay", 0.06f, W, 0.4f, D - 0.1f, 0, 0.1f);
                Part("f_wood_dark", 0, 0.06f, 0, D, 0, p.H);
                Part("f_stone", 0.1f, W - 0.04f, 0, 0.4f, 0, 0.6f);
                Part("f_metal", 0.06f, W, D - 0.06f, D - 0.02f, 0.55f, 0.6f); Part("f_metal", 0.06f, W, D - 0.06f, D - 0.02f, 1.0f, 1.05f);
                break;
            case "tractor":
                // the bonnet to the doors (d = 0), big wheels behind, a roof on four posts
                foreach (float a in new[] { 0f, W - 0.4f }) { Part("f_black", a, a + 0.4f, D - 1.35f, D, 0, 1.35f); Part("f_black", a + 0.08f, a + 0.32f, 0.2f, 0.9f, 0, 0.7f); }
                Part(paint, W * 0.3f, W * 0.7f, 0, D - 1.2f, 0.55f, 1.35f);
                Part(paint, 0.35f, W - 0.35f, D - 1.3f, D - 0.1f, 0.6f, 1.1f);
                Part("f_black", W * 0.35f, W * 0.65f, D - 0.75f, D - 0.3f, 1.1f, 1.25f);
                foreach (float a in new[] { 0.4f, W - 0.45f }) foreach (float d in new[] { D - 1.25f, D - 0.15f }) Part("f_black", a, a + 0.05f, d, d + 0.05f, 1.1f, p.H - 0.06f);
                Part(paint, 0.3f, W - 0.3f, D - 1.4f, D, p.H - 0.06f, p.H);
                break;
            case "small_car":
                // the little one every street had: its nose to the door (d = 0)
                foreach (float a in new[] { 0.02f, W - 0.17f }) foreach (float d in new[] { 0.4f, D - 0.95f }) Part("f_black", a, a + 0.15f, d, d + 0.52f, 0, 0.52f);
                Part(paint, 0, W, 0, D, 0.22f, 0.78f);
                Part("f_black", 0.12f, W - 0.12f, 0.85f, D - 0.35f, 0.78f, 1.2f);
                Part(paint, 0.1f, W - 0.1f, 0.95f, D - 0.45f, 1.2f, p.H);
                Part("f_metal", 0.02f, W - 0.02f, -0.04f, 0.02f, 0.3f, 0.4f); Part("f_metal", 0.02f, W - 0.02f, D - 0.02f, D + 0.04f, 0.3f, 0.4f);
                Part("f_white", 0.1f, 0.3f, -0.015f, 0.01f, 0.5f, 0.65f); Part("f_white", W - 0.3f, W - 0.1f, -0.015f, 0.01f, 0.5f, 0.65f);
                break;
            case "plant_bed":
            {
                bool longU = W >= D;
                float run = longU ? W : D, wide = longU ? D : W;
                void P(string role, float x0, float x1, float c0, float c1, float y0, float y1) { if (longU) Part(role, x0, x1, c0, c1, y0, y1); else Part(role, c0, c1, x0, x1, y0, y1); }
                P("f_wood", 0, run, 0, wide, 0, 0.25f);
                P("f_soil", 0.04f, run - 0.04f, 0.04f, wide - 0.04f, 0.25f, 0.28f);
                var dice = Rng.Stream(Rng.Fnv1a(id), "plants");
                for (float x = 0.3f; x < run - 0.2f; x += 0.6f)
                    foreach (float c1 in new[] { wide * 0.28f, wide * 0.72f })
                    {
                        float h = dice.Range(0.45f, p.H), s1 = dice.Range(0.1f, 0.18f);
                        P("f_leaf", x - s1, x + s1, c1 - s1, c1 + s1, 0.35f, h);
                    }
                break;
            }
            case "pew":
            {
                // the seat, its back (at d = 0), an end at either side; a shelf for books behind
                bool back1 = p.Edge < 0 && p.Facing.Y < 0;
                void P(string role, float a0, float a1, float d0, float d1, float y0, float y1) => Part(role, a0, a1, back1 ? D - d1 : d0, back1 ? D - d0 : d1, y0, y1);
                P("f_wood_dark", 0, W, 0.05f, 0.1f, 0.1f, p.H);
                P("f_wood_dark", 0, W, 0.1f, MathF.Min(D, 0.5f), 0.42f, 0.46f);
                P("f_wood_dark", 0, 0.06f, 0, MathF.Min(D, 0.5f), 0, p.H); P("f_wood_dark", W - 0.06f, W, 0, MathF.Min(D, 0.5f), 0, p.H);
                break;
            }
            case "altar":
            {
                // a step up, the table on it in white linen, and behind it (d = 0) a retable with a picture and a cross
                float tw = MathF.Min(W * 0.6f, 2.6f), th = MathF.Min(p.H, 1.2f + W * 0.75f), c0 = W * 0.5f;
                Part("f_stone", 0, W, 0, D, 0, 0.16f);
                Part("f_stone", 0.3f, W - 0.3f, 0, D - 0.35f, 0.16f, 0.32f);
                float t0 = MathF.Max(0.5f, D - 1.5f), t1 = D - 0.6f;
                Part("f_stone", c0 - tw * 0.4f, c0 + tw * 0.4f, t0 + 0.1f, t1 - 0.1f, 0.32f, 1.24f);
                Part("f_white", c0 - tw * 0.5f, c0 + tw * 0.5f, t0, t1, 1.24f, 1.32f);
                Part("f_wood_dark", c0 - W * 0.36f, c0 + W * 0.36f, 0, 0.3f, 0.32f, th - 0.5f);
                Part("f_icon", c0 - W * 0.2f, c0 + W * 0.2f, 0.3f, 0.33f, 1.5f, th - 0.8f);
                foreach (float a in new[] { -0.3f, 0.3f }) Part("f_gold", c0 + W * a - 0.08f, c0 + W * a + 0.08f, 0.3f, 0.42f, 0.32f, th - 0.5f);
                Part("f_gold", c0 - W * 0.38f, c0 + W * 0.38f, 0, 0.38f, th - 0.5f, th - 0.38f);
                Part("f_gold", c0 - 0.04f, c0 + 0.04f, 0.1f, 0.18f, th - 0.38f, th); Part("f_gold", c0 - 0.14f, c0 + 0.14f, 0.1f, 0.18f, th - 0.16f, th - 0.1f);
                break;
            }
            case "altar_table":
                Part("f_white", 0.04f, W - 0.04f, 0.04f, D - 0.04f, 0, 0.94f);
                Part("f_gold", 0, W, 0, D, 0.94f, 1.0f);
                break;
            case "iconostasis":
            {
                // a carved screen: two tiers of icons in gilded frames
                Part("f_wood_dark", 0, W, 0, 0.16f, 0, p.H);
                Part("f_gold", 0, W, 0, 0.26f, p.H - 0.12f, p.H); Part("f_gold", 0, W, 0, 0.22f, p.H * 0.6f, p.H * 0.6f + 0.08f); Part("f_gold", 0, W, 0, 0.22f, 0.75f, 0.83f);
                int panels = Math.Max(1, (int)(W / 1.1f));
                for (int k = 0; k < panels; k++)
                {
                    float a = W * (k + 0.5f) / panels, hw = MathF.Min(0.38f, W / panels * 0.4f);
                    foreach (var (y0, y1) in new[] { (0.95f, p.H * 0.6f - 0.12f), (p.H * 0.6f + 0.2f, p.H - 0.25f) })
                    {
                        if (y1 - y0 < 0.3f) continue;
                        Part("f_gold", a - hw - 0.05f, a + hw + 0.05f, 0.16f, 0.18f, y0 - 0.05f, y1 + 0.05f);
                        Part(k % 2 == 0 ? "f_icon" : "f_tile", a - hw, a + hw, 0.18f, 0.195f, y0, y1);
                    }
                }
                break;
            }
            case "pulpit":
                Part("f_wood_dark", W * 0.4f, W * 0.6f, D * 0.4f, D * 0.6f, 0, 1.0f);
                Part("f_wood_dark", 0, W, 0, D, 1.0f, 1.1f);
                Part("f_wood_dark", 0, W, 0, 0.06f, 1.1f, 2.1f); Part("f_wood_dark", 0, W, D - 0.06f, D, 1.1f, 2.1f); Part("f_wood_dark", 0, 0.06f, 0, D, 1.1f, 2.1f);
                Part("f_gold", 0, W, 0, D, 2.1f, 2.14f);
                break;
            case "font":
                Part("f_stone", W * 0.3f, W * 0.7f, D * 0.3f, D * 0.7f, 0, 0.65f);
                Part("f_stone", 0, W, 0, D, 0.65f, 0.95f);
                Part("f_gold", W * 0.1f, W * 0.9f, D * 0.1f, D * 0.9f, 0.95f, 1.0f);
                break;
            case "confessional":
                // the priest's box in the middle, a curtain, a kneeler at either side
                Part("f_wood_dark", W * 0.3f, W * 0.7f, 0, D, 0, p.H); Part("f_wood_dark", 0, W, 0, D, p.H - 0.15f, p.H);
                Part("f_icon", W * 0.35f, W * 0.65f, D, D + 0.01f, 0.2f, 1.95f);
                Part("f_wood_dark", 0, 0.05f, 0, D * 0.7f, 0, p.H); Part("f_wood_dark", W - 0.05f, W, 0, D * 0.7f, 0, p.H);
                Part("f_wood", 0.1f, W * 0.28f, 0.2f, D * 0.6f, 0, 0.2f); Part("f_wood", W * 0.72f, W - 0.1f, 0.2f, D * 0.6f, 0, 0.2f);
                break;
            case "icon_stand":
                Part("f_wood_dark", W * 0.4f, W * 0.6f, D * 0.3f, D * 0.7f, 0, 1.0f);
                Part("f_white", 0, W, 0, D, 1.0f, 1.08f);
                Part("f_gold", W * 0.15f, W * 0.85f, D * 0.15f, D * 0.85f, 1.08f, 1.12f);
                break;
            case "candle_stand":
                Part("f_gold", W * 0.45f, W * 0.55f, D * 0.45f, D * 0.55f, 0, 0.9f);
                Part("f_gold", 0, W, 0, D, 0.88f, 0.92f);
                foreach (var (a, d) in new[] { (0.2f, 0.2f), (0.8f, 0.2f), (0.5f, 0.5f), (0.2f, 0.8f), (0.8f, 0.8f) }) Part("f_white", W * a - 0.015f, W * a + 0.015f, D * d - 0.015f, D * d + 0.015f, 0.92f, p.H);
                break;
            case "mihrab":
                // the niche: tiled, dark inside, in a pale frame
                Part("f_stone", 0, 0.3f, 0, D, 0, p.H); Part("f_stone", W - 0.3f, W, 0, D, 0, p.H);
                Part("f_stone", 0.3f, W - 0.3f, 0, D, p.H - 0.5f, p.H);
                Part("f_tile", 0.3f, W - 0.3f, 0, 0.06f, 0, p.H - 0.5f);
                Part("f_gold", 0.3f, W - 0.3f, D - 0.04f, D, p.H - 0.62f, p.H - 0.5f);
                break;
            case "minbar":
            {
                // steps up towards the wall to a small platform, a panel either side
                const int steps = 6;
                float rise = 1.5f / steps, run = (D - 0.8f) / steps;
                for (int k = 0; k < steps; k++) Part("f_wood", 0.06f, W - 0.06f, D - (k + 1) * run, D - k * run, 0, rise * (k + 1));
                Part("f_wood", 0.06f, W - 0.06f, 0, 0.8f, 0, 1.5f);
                Part("f_wood_dark", 0, 0.06f, 0, D, 0, 1.0f); Part("f_wood_dark", W - 0.06f, W, 0, D, 0, 1.0f);
                Part("f_wood_dark", 0, 0.06f, 0, 0.8f, 1.0f, p.H); Part("f_wood_dark", W - 0.06f, W, 0, 0.8f, 1.0f, p.H);
                Part("f_wood_dark", 0, W, 0, 0.06f, 1.5f, p.H);
                break;
            }
            case "pallet_rack":
            {
                // bays of 2.7 m between uprights, beams every 1.6 m, loads on most of them; x runs along the rack
                bool longU = W >= D;
                float run = longU ? W : D, wide = longU ? D : W;
                void P(string role, float x0, float x1, float c0, float c1, float y0, float y1)
                {
                    if (longU) Part(role, x0, x1, c0, c1, y0, y1); else Part(role, c0, c1, x0, x1, y0, y1);
                }
                int bays = Math.Max(1, (int)MathF.Round(run / 2.7f)), tiers = Math.Max(1, (int)((p.H - 0.6f) / 1.6f) + 1);
                var dice = Rng.Stream(Rng.Fnv1a(id), "rack");
                for (int k = 0; k <= bays; k++)
                {
                    float x = MathF.Min(run * k / bays, run - 0.08f);
                    P("f_rack", x, x + 0.08f, 0, 0.08f, 0, p.H); P("f_rack", x, x + 0.08f, wide - 0.08f, wide, 0, p.H);
                }
                for (int t = 0; t < tiers; t++)
                {
                    float y = t * 1.6f;
                    if (t > 0) { P("f_beam", 0, run, 0, 0.05f, y - 0.12f, y); P("f_beam", 0, run, wide - 0.05f, wide, y - 0.12f, y); }
                    for (int k = 0; k < bays; k++)
                        for (int half = 0; half < 2; half++)
                        {
                            if (dice.Chance(0.2)) continue;
                            float x0 = run * k / bays + 0.14f + half * 1.26f, top = MathF.Min(dice.Range(0.6f, 1.25f), p.H - y);
                            P("f_wood", x0, x0 + 1.16f, 0.06f, wide - 0.06f, y, y + 0.12f);
                            if (top > 0.3f) P(dice.Chance(0.75) ? "f_carton" : "f_white", x0 + 0.04f, x0 + 1.12f, 0.1f, wide - 0.1f, y + 0.12f, y + top);
                        }
                }
                break;
            }
            case "pallet":
                Part("f_wood", 0, W, 0, D, 0, 0.14f);
                Part("f_carton", 0.05f, W * 0.5f - 0.01f, 0.05f, D - 0.05f, 0.14f, p.H);
                Part("f_carton", W * 0.5f + 0.01f, W - 0.05f, 0.05f, D - 0.05f, 0.14f, p.H * 0.7f);
                break;
            case "machine_lathe":
                // the bed on its two feet, the headstock at one end, the tailstock, a guard behind
                Part("f_machine", 0, 0.7f, 0.1f, D - 0.1f, 0, 0.8f); Part("f_machine", W - 0.5f, W, 0.1f, D - 0.1f, 0, 0.8f);
                Part("f_metal", 0, W, 0.2f, D - 0.2f, 0.8f, 0.95f);
                Part("f_machine", 0, 0.75f, 0.12f, D - 0.12f, 0.95f, p.H);
                Part("f_metal", 0.75f, 0.9f, D * 0.5f - 0.15f, D * 0.5f + 0.15f, 1.05f, 1.35f);
                Part("f_machine", W - 0.5f, W - 0.15f, 0.25f, D - 0.25f, 0.95f, 1.3f);
                Part("f_metal", 0.75f, W, 0.05f, 0.09f, 0.95f, p.H);
                break;
            case "machine_press":
                // two uprights, the head across them, the ram, the table
                Part("f_machine", 0, 0.3f, 0.15f, D - 0.15f, 0, p.H); Part("f_machine", W - 0.3f, W, 0.15f, D - 0.15f, 0, p.H);
                Part("f_machine", 0.3f, W - 0.3f, 0.1f, D - 0.1f, p.H - 0.6f, p.H);
                Part("f_machine", 0.3f, W - 0.3f, 0, D, 0, 0.8f);
                Part("f_metal", W * 0.5f - 0.25f, W * 0.5f + 0.25f, D * 0.5f - 0.2f, D * 0.5f + 0.2f, 1.3f, p.H - 0.6f);
                break;
            case "workbench":
                Part("f_wood", 0, W, 0, D, 0.84f, 0.9f);
                Part("f_metal", 0.05f, 0.13f, 0.05f, D - 0.05f, 0, 0.84f); Part("f_machine", W - 0.6f, W - 0.05f, 0.05f, D - 0.05f, 0.1f, 0.84f);
                Part("f_metal", 0.2f, 0.45f, D - 0.3f, D - 0.05f, 0.9f, 1.1f);   // a vice
                break;
            case "locker":
                Part("f_rack", 0, W, 0, D, 0.1f, p.H);
                for (int k = 1; k < 3; k++) Part("f_black", W * k / 3 - 0.006f, W * k / 3 + 0.006f, D, D + 0.005f, 0.15f, p.H - 0.05f);
                break;
            case "shop_shelf":
            {
                // double-sided: a spine down the middle, shelves and goods either side of it
                string[] goods = ["f_goods_a", "f_goods_b", "f_goods_c"];
                Part("f_white", 0, W, 0, D, 0, 0.12f);
                Part("f_metal", W * 0.5f - 0.02f, W * 0.5f + 0.02f, 0, D, 0.12f, p.H);
                int at = (int)(Rng.Fnv1a(id) % 3), bays = Math.Max(1, (int)MathF.Round(D / 1.6f));
                for (int lv = 0; lv < 3; lv++)
                {
                    float y = 0.12f + lv * 0.48f, inset = lv * 0.05f;
                    if (lv > 0) Part("f_white", inset, W - inset, 0, D, y, y + 0.03f);
                    for (int k = 0; k < bays; k++)
                    {
                        float d0 = D * k / bays + 0.05f, d1 = D * (k + 1) / bays - 0.05f;
                        Part(goods[at++ % 3], inset + 0.06f, W * 0.5f - 0.04f, d0, d1, y + 0.03f, y + 0.34f);
                        Part(goods[at++ % 3], W * 0.5f + 0.04f, W - inset - 0.06f, d0, d1, y + 0.03f, y + 0.34f);
                    }
                }
                break;
            }
            case "shop_cooler":
                Part("f_white", 0, W, 0, 0.08f, 0, p.H); Part("f_white", 0, 0.05f, 0.08f, D, 0, p.H); Part("f_white", W - 0.05f, W, 0.08f, D, 0, p.H);
                Part("f_white", 0.05f, W - 0.05f, 0.08f, D, 0, 0.25f); Part("f_black", 0.05f, W - 0.05f, 0.08f, D, p.H - 0.2f, p.H);
                for (int lv = 0; lv < 3; lv++)
                {
                    float y = 0.25f + lv * 0.5f;
                    if (lv > 0) Part("f_metal", 0.05f, W - 0.05f, 0.08f, D - 0.1f, y, y + 0.02f);
                    Part(lv == 0 ? "f_goods_c" : lv == 1 ? "f_white" : "f_goods_b", 0.1f, W - 0.1f, 0.1f, D - 0.18f, y + 0.02f, y + 0.3f);
                }
                break;
            case "checkout":
            {
                // the belt on the customers' side, the till and its chair on the other
                bool flip = p.Facing.X < 0;
                void P(string role, float a0, float a1, float d0, float d1, float y0, float y1) => Part(role, flip ? W - a1 : a0, flip ? W - a0 : a1, d0, d1, y0, y1);
                P("f_kitchen", 0.5f, W, 0, D, 0, 0.82f);
                P("f_black", 0.56f, W - 0.06f, D * 0.4f, D - 0.1f, 0.82f, 0.85f);
                P("f_metal", 0.5f, W, 0, D * 0.4f, 0.82f, 0.86f);
                P("f_black", 0.5f, 0.75f, D * 0.28f, D * 0.28f + 0.35f, 0.86f, 1.2f);
                P("f_fabric", 0.02f, 0.42f, D * 0.3f, D * 0.3f + 0.4f, 0.45f, 0.5f);
                P("f_metal", 0.19f, 0.25f, D * 0.3f + 0.17f, D * 0.3f + 0.23f, 0, 0.45f);
                break;
            }
            case "bed_double" or "bed_single":
                Part("f_wood", 0, W, 0, 0.06f, 0, 1.0f);                     // headboard
                Part("f_wood", 0, W, 0.06f, D, 0, 0.35f);                     // frame
                Part("f_white", 0.03f, W - 0.03f, 0.08f, D - 0.03f, 0.35f, 0.52f);   // mattress
                Part("f_fabric2", 0.02f, W - 0.02f, 0.62f, D - 0.01f, 0.52f, 0.58f); // duvet
                if (W > 1.2f) { Part("f_white", 0.12f, W * 0.5f - 0.06f, 0.12f, 0.5f, 0.52f, 0.64f); Part("f_white", W * 0.5f + 0.06f, W - 0.12f, 0.12f, 0.5f, 0.52f, 0.64f); }
                else Part("f_white", 0.12f, W - 0.12f, 0.12f, 0.5f, 0.52f, 0.64f);
                break;
            case "nightstand":
                Part("f_wood", 0, W, 0, D, 0, 0.5f);
                Part("f_wood_dark", 0.05f, W - 0.05f, D, D + 0.01f, 0.32f, 0.44f);   // a drawer front
                break;
            case "wardrobe":
                Part("f_wood", 0, W, 0, D, 0, 2.1f);
                Part("f_wood_dark", W * 0.5f - 0.01f, W * 0.5f + 0.01f, D, D + 0.01f, 0.1f, 2.0f);   // the doors' meeting line
                break;
            case "desk":
            {
                const float top = 0.6f;   // the desk; its chair stands in the rest of the footprint
                Part("f_wood", 0, W, 0, top, 0.72f, 0.76f);
                Part("f_wood", 0, 0.04f, 0, top, 0, 0.72f); Part("f_wood", W - 0.4f, W, 0, top, 0, 0.72f);   // a leg and a drawer unit
                Part("f_fabric", W * 0.5f - 0.45f, W * 0.5f, top + 0.05f, top + 0.5f, 0.42f, 0.47f);
                Part("f_fabric", W * 0.5f - 0.45f, W * 0.5f, top + 0.45f, top + 0.5f, 0.47f, 0.9f);
                Part("f_metal", W * 0.5f - 0.25f, W * 0.5f - 0.2f, top + 0.25f, top + 0.3f, 0, 0.42f);
                break;
            }
            case "blackboard":
                Part("f_wood", 0, W, 0, 0.06f, 0.82f, 0.88f);                // the chalk tray
                Part("f_board", 0.04f, W - 0.04f, 0, 0.03f, 0.88f, 2.0f);
                Part("f_wood", 0, W, 0, 0.04f, 2.0f, 2.05f);
                break;
            case "fire_engine":
                // its cab toward the door (d = 0), the body behind with a ladder on the roof
                Part("f_black", 0.15f, W - 0.15f, 0.3f, D - 0.2f, 0.35f, 0.85f);                    // the chassis
                foreach (float d0 in new[] { 0.6f, D - 2.4f, D - 1.2f })
                {
                    Part("f_black", 0, 0.3f, d0, d0 + 0.95f, 0, 1.0f); Part("f_black", W - 0.3f, W, d0, d0 + 0.95f, 0, 1.0f);   // wheels
                }
                Part("f_red", 0.05f, W - 0.05f, 0, 2.0f, 0.6f, 2.75f);                                // the cab
                Part("f_black", 0.2f, W - 0.2f, -0.01f, 0.02f, 1.65f, 2.5f);                         // its windscreen
                Part("f_white", 0.3f, W - 0.3f, 0.6f, 1.2f, 2.75f, 2.9f);                            // the light bar
                Part("f_red", 0.05f, W - 0.05f, 2.1f, D, 0.85f, 2.9f);                               // the body
                Part("f_metal", 0.1f, W - 0.1f, 2.4f, D - 0.2f, 1.6f, 1.65f);                       // its lockers' line
                Part("f_metal", 0.55f, W - 0.55f, 2.3f, D - 0.1f, 2.9f, 3.0f);                      // the ladder
                break;
            case "bookshelf" or "shelves":
            {
                string role = p.Kind == "shelves" ? "f_metal" : "f_wood";
                Part(role, 0, 0.03f, 0, D, 0, p.H); Part(role, W - 0.03f, W, 0, D, 0, p.H); Part(role, 0, W, 0, 0.02f, 0, p.H);
                for (float y = 0.05f; y < p.H; y += 0.42f) Part(role, 0.03f, W - 0.03f, 0, D, y, y + 0.03f);
                Part(role, 0, W, 0, D, p.H - 0.03f, p.H);
                if (p.Kind == "bookshelf")
                    for (float y = 0.08f; y < p.H - 0.4f; y += 0.42f) Part("f_fabric", 0.08f, W * 0.6f, 0.05f, D - 0.06f, y, y + 0.26f);   // books
                else
                    for (float y = 0.08f; y < p.H - 0.4f; y += 0.84f) Part("f_wood", 0.1f, W * 0.45f, 0.05f, D - 0.05f, y, y + 0.3f);  // boxes
                break;
            }
            case "sofa":
                Part("f_fabric", 0, W, 0, D, 0.08f, 0.42f);
                Part("f_fabric", 0, W, 0, 0.24f, 0.42f, 0.85f);
                Part("f_fabric", 0, 0.2f, 0.24f, D, 0.42f, 0.62f); Part("f_fabric", W - 0.2f, W, 0.24f, D, 0.42f, 0.62f);
                Part("f_black", 0.05f, W - 0.05f, 0.05f, D - 0.05f, 0, 0.08f);
                break;
            case "armchair":
                Part("f_fabric2", 0, W, 0, D, 0.08f, 0.42f);
                Part("f_fabric2", 0, W, 0, 0.22f, 0.42f, 0.8f);
                Part("f_fabric2", 0, 0.16f, 0.22f, D, 0.42f, 0.6f); Part("f_fabric2", W - 0.16f, W, 0.22f, D, 0.42f, 0.6f);
                break;
            case "tv_unit":
                Part("f_wood_dark", 0, W, 0, D, 0, 0.5f);
                Part("f_black", W * 0.5f - 0.55f, W * 0.5f + 0.55f, 0.15f, 0.2f, 0.52f, 1.15f);
                Part("f_black", W * 0.5f - 0.15f, W * 0.5f + 0.15f, 0.1f, 0.3f, 0.5f, 0.52f);
                break;
            case "coffee_table" or "dining_table" or "kitchen_table":
            {
                // a dining or kitchen table's footprint holds a chair on each long side (0.5 m each)
                float top = p.H, leg = 0.05f, t0 = p.Kind == "coffee_table" ? 0 : 0.5f, t1 = p.Kind == "coffee_table" ? D : D - 0.5f;
                Part("f_wood", 0, W, t0, t1, top - 0.04f, top);
                foreach (var (la, ld) in new[] { (0f, t0), (W - leg, t0), (0f, t1 - leg), (W - leg, t1 - leg) }) Part("f_wood", la, la + leg, ld, ld + leg, 0, top - 0.04f);
                if (p.Kind != "coffee_table")
                    foreach (bool near in new[] { true, false })
                    {
                        float c0 = near ? 0.02f : t1 + 0.03f;
                        Part("f_wood_dark", W * 0.5f - 0.22f, W * 0.5f + 0.22f, c0, c0 + 0.45f, 0.42f, 0.46f);
                        float back = near ? c0 : c0 + 0.41f;
                        Part("f_wood_dark", W * 0.5f - 0.22f, W * 0.5f + 0.22f, back, back + 0.04f, 0.46f, 0.9f);
                    }
                break;
            }
            case "counter":
            {
                Part("f_kitchen", 0, W, 0, D - 0.02f, 0.1f, 0.86f);
                Part("f_black", 0, W, 0.05f, D - 0.07f, 0, 0.1f);
                Part("f_top", 0, W, 0, D + 0.02f, 0.86f, 0.9f);
                // the sink under a window if there is one on this wall, else at one end; the cooker away from it
                float sinkAt = W * 0.25f;
                var win = w.Edges[p.Edge].Where(b => b.Kind == Block.Window).Select(b => (b.A0 + b.A1) * 0.5f - (alongU ? p.R.U0 : p.R.V0)).Where(x => x > 0.35f && x < W - 0.35f).ToList();
                if (win.Count > 0) sinkAt = win[0];
                Part("f_metal", sinkAt - 0.3f, sinkAt + 0.3f, 0.08f, 0.5f, 0.9f, 0.91f);
                float cook = sinkAt < W * 0.5f ? W - 0.4f : 0.4f;
                if (W >= 1.6f) { Part("f_black", cook - 0.3f, cook + 0.3f, 0.02f, 0.58f, 0.9f, 0.92f); Part("f_black", cook - 0.3f, cook + 0.3f, D - 0.02f, D, 0.15f, 0.8f); }
                // wall cupboards, not over a window
                for (float a = 0; a + 0.6f <= W + 1e-3f; a += 0.6f)
                {
                    float ga = (alongU ? p.R.U0 : p.R.V0) + a;
                    if (w.Edges[p.Edge].Any(b => b.Kind == Block.Window && b.A1 > ga && b.A0 < ga + 0.6f)) continue;
                    Part("f_kitchen", a + 0.01f, a + 0.59f, 0, 0.35f, 1.45f, 2.15f);
                }
                break;
            }
            case "fridge":
                Part("f_white", 0, W, 0, D, 0, 1.8f);
                Part("f_metal", W - 0.08f, W - 0.05f, D, D + 0.03f, 0.9f, 1.4f);
                break;
            case "bath":
                Part("f_white", 0, W, 0, 0.07f, 0, 0.55f); Part("f_white", 0, W, D - 0.07f, D, 0, 0.55f);
                Part("f_white", 0, 0.07f, 0, D, 0, 0.55f); Part("f_white", W - 0.07f, W, 0, D, 0, 0.55f);
                Part("f_white", 0.07f, W - 0.07f, 0.07f, D - 0.07f, 0, 0.12f);
                break;
            case "shower":
                Part("f_white", 0, W, 0, D, 0, 0.1f);
                Part("f_metal", W - 0.02f, W, 0, D, 0.1f, 2.0f);
                Part("f_metal", 0, W, D - 0.02f, D, 0.1f, 2.0f);
                break;
            case "toilet":
                Part("f_white", 0.02f, W - 0.02f, 0, 0.18f, 0.4f, 0.8f);      // the tank
                Part("f_white", 0.05f, W - 0.05f, 0.1f, D, 0, 0.42f);         // the bowl
                break;
            case "basin":
                Part("f_white", 0, W, 0, D, 0.8f, 0.88f);
                Part("f_white", W * 0.5f - 0.1f, W * 0.5f + 0.1f, 0, 0.2f, 0, 0.8f);
                Part("f_wood", 0.05f, W - 0.05f, 0, 0.12f, 1.2f, 1.8f);       // a mirror cabinet
                Part("f_metal", 0.08f, W - 0.08f, 0.12f, 0.13f, 1.25f, 1.75f);
                break;
            case "washer":
                Part("f_white", 0, W, 0, D, 0, 0.85f);
                Part("f_black", W * 0.5f - 0.18f, W * 0.5f + 0.18f, D, D + 0.01f, 0.25f, 0.61f);
                break;
            case "shoe_cabinet":
                Part("f_wood", 0, W, 0, D, 0, 0.9f);
                break;
            case "coat_rack":
                Part("f_metal", 0, W, 0, 0.03f, 1.6f, 1.66f);
                Part("f_wood", 0, W, 0, 0.3f, 1.7f, 1.73f);
                Part("f_fabric", 0.1f, 0.35f, 0.03f, 0.2f, 0.9f, 1.6f);       // a coat left behind
                break;
            default:
                Part("f_wood", 0, W, 0, D, 0, p.H);
                break;
        }
    }

    /// <summary>A box in the frame (no underside), faces outward.</summary>
    private static void BoxMesh(Frame F, Geometry.Mesh mesh, string role, float u0, float u1, float v0, float v1, float y0, float y1)
    {
        if (u1 - u0 < 1e-3f || v1 - v0 < 1e-3f || y1 - y0 < 1e-3f) return;
        Vector3 P(float u, float y, float v) => F.P(u, y, v);
        mesh.AddQuad(role, P(u0, y1, v0), P(u1, y1, v0), P(u1, y1, v1), P(u0, y1, v1), Vector3.UnitY);
        mesh.AddQuad(role, P(u0, y0, v0), P(u1, y0, v0), P(u1, y1, v0), P(u0, y1, v0), -F.AxisV);
        mesh.AddQuad(role, P(u0, y0, v1), P(u1, y0, v1), P(u1, y1, v1), P(u0, y1, v1), F.AxisV);
        mesh.AddQuad(role, P(u0, y0, v0), P(u0, y0, v1), P(u0, y1, v1), P(u0, y1, v0), -F.AxisU);
        mesh.AddQuad(role, P(u1, y0, v0), P(u1, y0, v1), P(u1, y1, v1), P(u1, y1, v0), F.AxisU);
    }
}
