using System.Numerics;
using BB = BadBuilding;
using Tecton.Model;

namespace Tecton.Procedural;

/// <summary>A room on a storey: its rectangles as quads in project space (plan x, z), its kind and size.</summary>
public sealed record PlanRoom(string Id, string Kind, int Storey, string? Flat, IReadOnlyList<Vector2[]> Quads, float Area, Vector2 Centre)
{
    /// <summary>The author's name for it, if any.</summary>
    public string? Name { get; init; }
    /// <summary>The kind the generator chose, when the author changed it.</summary>
    public string? GeneratedKind { get; init; }
    /// <summary>Its rectangles in the interior's frame (u, v; min and max), on its walls' centre lines.</summary>
    public IReadOnlyList<(Vector2 Min, Vector2 Max)> FrameRects { get; init; } = [];
}
/// <summary>A doorway: the middle of its sill (project plan), the way it is passed, its width.</summary>
public sealed record PlanDoor(int Storey, Vector2 Position, Vector2 Normal, float Width, string From, string To);

/// <summary>A wall between two rooms (T29), project space: its ends, and which way is towards room <see cref="B"/>;
/// dragging it moves it (and every room along its straight line).</summary>
/// <summary>A staircase (T33), project space: <see cref="Index"/> among the plan's stairs (as <see cref="PlanEdits.MoveStairs"/>
/// counts them), "straight" (a house's flight) or "dogleg" (a block's or tenement's core from the front wall), its
/// outline, which way it rises (straight) or goes in from the front wall (dogleg), its steps, and the storeys it's
/// drawn on (a flight on the storey it climbs from).</summary>
public sealed record PlanStair(int Index, string Kind, Vector2[] Quad, Vector2 Up, int Steps, IReadOnlyList<int> Storeys);

public sealed record PlanSwing(int Storey, Vector2 Hinge, Vector2 Closed, Vector2 Open, float Width, bool Front);

public sealed record PlanWall(int Storey, string A, string B, Vector2 P0, Vector2 P1, Vector2 TowardsB);
/// <summary>A piece of furniture: its footprint as a quad in project space, and which way its front faces.</summary>
public sealed record PlanItem(int Storey, string Kind, string Room, Vector2[] Quad, Vector2 Facing)
{
    public string Id { get; init; } = "";
    /// <summary>Moved or turned by the author.</summary>
    public bool Edited { get; init; }
    /// <summary>Added by the author from the catalogue (its id is "added/&lt;id&gt;").</summary>
    public bool Added => Id.StartsWith(Interiors.AddedPrefix, StringComparison.Ordinal);
}

/// <summary>A building's interior as a plan in project space, for the floor-plan panel, the CLI and exports.</summary>
public sealed record InteriorPlan(int Levels, float StoreyHeight, float FirstFloor, IReadOnlyList<Vector2> Outline,
    IReadOnlyList<PlanRoom> Rooms, IReadOnlyList<PlanDoor> Doors, IReadOnlyList<PlanItem> Furniture)
{
    /// <summary>The project height of a storey's floor.</summary>
    public float FloorOf(int storey) => FirstFloor + storey * StoreyHeight;

    /// <summary>The angle (degrees, building plan) that lines a new piece up with the rooms' walls.</summary>
    public float SquareAngle { get; init; }
    /// <summary>The walls between rooms, to drag (T29).</summary>
    public IReadOnlyList<PlanWall> Walls { get; init; } = [];
    /// <summary>The staircases, to drag (T33).</summary>
    public IReadOnlyList<PlanStair> Stairs { get; init; } = [];
    /// <summary>The rooms follow a plan the author drew (else the generator's).</summary>
    public bool Drawn { get; init; }
    /// <summary>The interior's frame in project space (x, z): rooms are rectangles in it (u along <see cref="FrameU"/>,
    /// v along <see cref="FrameIn"/>), so walls run along its axes.</summary>
    public Vector2 FrameOrigin { get; init; }
    public Vector2 FrameU { get; init; } = Vector2.UnitX;
    public Vector2 FrameIn { get; init; } = Vector2.UnitY;
    public Vector2 ToFrame(Vector2 project) { var d = project - FrameOrigin; return new Vector2(Vector2.Dot(d, FrameU), Vector2.Dot(d, FrameIn)); }
    public Vector2 FromFrame(Vector2 uv) => FrameOrigin + FrameU * uv.X + FrameIn * uv.Y;

    /// <summary>The door leaves (T30), drawn the architect's way: the hinge, where the leaf shuts and where it stands
    /// open, its length; by storey.</summary>
    public IReadOnlyList<PlanSwing> Swings { get; init; } = [];
}

/// <summary>
/// Interiors from BadBuilding (DECISIONS T24): the building's generated exterior gives the shell (outline, storeys,
/// doors, every window), BadBuilding plans the rooms, doorways and furniture, and the result comes back in project
/// space. What BadBuilding can't furnish yet (other styles, courtyards) is reported, not faked.
/// </summary>
public static class Interiors
{
    public static IReadOnlyCollection<string> Styles => BB.Interior.Shell.Styles;

    /// <summary>The room kinds BadBuilding furnishes; any other kind is allowed and stays empty.</summary>
    public static readonly string[] FurnishedKinds = ["living", "bedroom", "kitchen", "bathroom", "hall", "storage"];

    /// <summary>Furniture added from the catalogue is known by this prefix and the piece's own id.</summary>
    public const string AddedPrefix = "added/";

    /// <summary>The interior of a generated building, or why there is none.</summary>
    public static (BB.Interior.InteriorModel? Model, string? Why) Generate(BuildingNode node, BB.Model.Building exterior) =>
        Generate(node, exterior, out _, out _);

    public static (BB.Interior.InteriorModel? Model, string? Why) Generate(BuildingNode node, BB.Model.Building exterior, out List<string> stale, out Dictionary<string, string> generatedKinds) =>
        Generate(node, exterior, null, out stale, out generatedKinds);

    /// <summary>
    /// The interior with the author's edits applied (DECISIONS T26): room kinds first, then the furniture is placed for
    /// those kinds, then pieces are moved, turned or taken away. Edits whose room or piece no longer exists (another
    /// seed, a reshaped building) are reported in <paramref name="stale"/> and kept, never dropped.
    /// </summary>
    public static (BB.Interior.InteriorModel? Model, string? Why) Generate(BuildingNode node, BB.Model.Building exterior, Catalogue.Catalogue? catalogue,
        out List<string> stale, out Dictionary<string, string> generatedKinds)
    {
        stale = [];
        generatedKinds = [];
        var result = GenerateRaw(node, exterior);
        if (result.Model is not { } m || node.Interior is not { } settings) return result;
        foreach (var r in m.Rooms) generatedKinds[r.Id] = r.Kind;

        var kinds = settings.Rooms.Where(r => r.Kind != null).ToList();
        foreach (var e in settings.Rooms.Where(e => m.Rooms.All(r => r.Id != e.Id))) stale.Add($"room {e.Id} is no longer in the plan");
        if (kinds.Count > 0)
        {
            for (var i = 0; i < m.Rooms.Count; i++)
                if (kinds.FirstOrDefault(k => k.Id == m.Rooms[i].Id) is { } k && m.Rooms[i].Kind != "stair")
                    m.Rooms[i] = m.Rooms[i] with { Kind = k.Kind! };
            if (settings.Furnished)
            {
                // furnish again for the new kinds (NoorFengShui reads each room's kind)
                m.Furniture.Clear();
                BB.Interior.NoorFengShui.Furnish(m);
            }
        }
        // the pieces as furnished: their physics boxes and loot markers are rebuilt from the final pieces below
        var furnished = m.Furniture.ToList();
        foreach (var e in settings.Furniture)
        {
            var i = m.Furniture.FindIndex(f => f.Id == e.Id);
            if (i < 0) { stale.Add($"furniture {e.Id} is no longer in the plan"); continue; }
            if (e.Removed) { m.Furniture.RemoveAt(i); continue; }
            m.Furniture[i] = Move(m, m.Furniture[i], e.Turns, e.Offset);
        }
        if (settings.Added.Count > 0)
        {
            catalogue ??= Catalogue.Catalogue.For(null);
            foreach (var a in settings.Added)
            {
                if (catalogue.Find(a.Item) is not { } item) { stale.Add($"catalogue item {a.Item} isn't in any library (piece {a.Id})"); continue; }
                if (a.Storey < 0 || a.Storey >= m.Levels) { stale.Add($"piece {a.Id} is on storey {a.Storey}, the interior has {m.Levels}"); continue; }
                m.Furniture.Add(Place(m, a, item));
            }
        }
        if (settings.Furniture.Count > 0 || settings.Added.Count > 0) Resync(m, furnished);
        return (m, null);
    }

    /// <summary>The physics box NoorFengShui gives a piece (one upright box on its footprint), building space.</summary>
    public static BB.Interior.Collider ColliderOf(BB.Interior.InteriorModel m, BB.Interior.FurnitureItem f) =>
        new(m.Frame.P((f.Min.X + f.Max.X) / 2, f.Floor + f.Height / 2, (f.Min.Y + f.Max.Y) / 2),
            new Vector3((f.Max.X - f.Min.X) / 2, f.Height / 2, (f.Max.Y - f.Min.Y) / 2), m.Frame.AxisU, Vector3.UnitY);

    /// <summary>Moved, turned, removed and added pieces take their physics boxes and loot markers with them: the
    /// furnished pieces' own are taken out and every final piece gets its box (and its marker, where it had one) again.</summary>
    private static void Resync(BB.Interior.InteriorModel m, List<BB.Interior.FurnitureItem> furnished)
    {
        var old = furnished.Select(f => ColliderOf(m, f).Centre).ToList();
        m.Colliders.RemoveAll(c => old.Any(o => Vector3.DistanceSquared(o, c.Centre) < 1e-6f));
        var loot = m.Markers.Where(k => k.Id.EndsWith(".loot", StringComparison.Ordinal)).ToDictionary(k => k.Id[..^5]);
        m.Markers.RemoveAll(k => k.Id.EndsWith(".loot", StringComparison.Ordinal));
        foreach (var f in m.Furniture)
        {
            m.Colliders.Add(ColliderOf(m, f));
            if (!loot.TryGetValue(f.Id, out var k)) continue;
            var face = m.Frame.AxisU * f.Facing.X + m.Frame.AxisV * f.Facing.Y;
            m.Markers.Add(k with
            {
                Position = m.Frame.P((f.Min.X + f.Max.X) / 2, f.Floor + MathF.Min(f.Height, 1.0f), (f.Min.Y + f.Max.Y) / 2),
                Direction = face, Size = new Vector2(f.Max.X - f.Min.X, f.Max.Y - f.Min.Y),
            });
        }
    }

    /// <summary>A project-space point (x, z) in a building's own plan, where added pieces and edits are kept.</summary>
    public static Vector2 ToBuilding(Project p, BuildingNode b, Vector2 project)
    {
        var origin = p.ToProjectSpace(b)(Vector2.Zero);
        return Geometry.Plan.Inverse(new Transform { Rotation = p.TotalRotation(b) }, project - origin);
    }

    /// <summary>
    /// Puts an added piece against a wall (T31): back to the wall, front into the room, clear of doorways. With
    /// <paramref name="within"/> only when its back is that close to a wall already (dragging), else the nearest wall.
    /// Pieces that don't stand against walls (a table, the tree) aren't moved. True when it was.
    /// </summary>
    public static bool SnapToWall(Project p, BuildingNode b, InteriorPlan plan, AddedPiece piece, Catalogue.Item item, float? within)
    {
        if (!item.AgainstWall) return false;
        var toProject = p.ToProjectSpace(b);
        var centre = toProject(piece.Position);
        // its footprint as it stands (front towards +z at 0°), for how near a wall it is already
        var th = piece.Angle * MathF.PI / 180;
        Vector2 front = new(MathF.Sin(th), MathF.Cos(th)), side = new(front.Y, -front.X);
        var footprint = new[] { (1, 1), (-1, 1), (-1, -1), (1, -1) }
            .Select(k => toProject(piece.Position + side * (k.Item1 * item.Width / 2) + front * (k.Item2 * item.Depth / 2))).ToList();
        if (WallSnap.Snap(plan, piece.Storey, centre, item.Width, item.Depth, within, AddedPrefix + piece.Id, within != null ? footprint : null) is not { } s) return false;
        piece.Position = ToBuilding(p, b, s.Centre);
        // the facing, turned back into the building's own plan; 0° faces +z there
        var f = ToBuilding(p, b, s.Centre + s.Facing) - piece.Position;
        piece.Angle = ((MathF.Atan2(f.X, f.Y) * 180 / MathF.PI) % 360 + 360) % 360;
        piece.Angle = MathF.Round(piece.Angle * 1000) / 1000;
        piece.Position = new Vector2(MathF.Round(piece.Position.X * 1000) / 1000, MathF.Round(piece.Position.Y * 1000) / 1000);
        return true;
    }

    /// <summary>A new piece from the catalogue, numbered after the building's others, squared up with its rooms
    /// unless an angle is given.</summary>
    public static AddedPiece NewPiece(InteriorSettings settings, string item, int storey, Vector2 position, float? angle, InteriorPlan? plan)
    {
        var n = settings.Added.Select(a => a.Id.StartsWith('a') && int.TryParse(a.Id[1..], out var k) ? k : 0).DefaultIfEmpty(0).Max() + 1;
        var deg = angle ?? plan?.SquareAngle ?? 0;
        return new AddedPiece { Id = $"a{n}", Item = item, Storey = storey, Position = position, Angle = ((deg % 360) + 360) % 360 };
    }

    /// <summary>A catalogue piece as a furniture item: its boxes turned and placed in building space, its footprint and
    /// facing in the interior's frame, on its storey's floor (the room's own, where it stands in one).</summary>
    private static BB.Interior.FurnitureItem Place(BB.Interior.InteriorModel m, AddedPiece a, Catalogue.Item item)
    {
        var floor = m.Floor + a.Storey * m.StoreyHeight;
        var room = m.Rooms.FirstOrDefault(r => r.Storey == a.Storey && r.Rects.Any(q =>
        {
            var (u, v) = m.Frame.Local(a.Position);
            return u >= q.Min.X && u <= q.Max.X && v >= q.Min.Y && v <= q.Max.Y;
        }));
        if (room != null) floor = room.Floor;
        var t = Matrix4x4.CreateTranslation(-item.Width / 2, 0, -item.Depth / 2) * Matrix4x4.CreateRotationY(a.Angle * MathF.PI / 180) *
                Matrix4x4.CreateTranslation(a.Position.X, floor, a.Position.Y);
        Vector2 Frame(Vector3 p) { var (u, v) = m.Frame.Local(new Vector2(p.X, p.Z)); return new Vector2(u, v); }
        var corners = new[] { new Vector3(0, 0, 0), new Vector3(item.Width, 0, 0), new Vector3(item.Width, 0, item.Depth), new Vector3(0, 0, item.Depth) }
            .Select(c => Frame(Vector3.Transform(c, t))).ToList();
        var front = Vector3.TransformNormal(Vector3.UnitZ, t);
        var facing = new Vector2(Vector2.Dot(new Vector2(front.X, front.Z), m.Frame.U), Vector2.Dot(new Vector2(front.X, front.Z), m.Frame.In));
        var f = new BB.Interior.FurnitureItem(AddedPrefix + a.Id, item.Id, room?.Id ?? "", corners.Aggregate(Vector2.Min), corners.Aggregate(Vector2.Max),
            item.Height, facing, floor) { AgainstWall = item.AgainstWall };
        foreach (var part in item.Parts)
        {
            var role = part.Role;
            if (!m.Materials.ContainsKey(role))
                m.Materials[role] = new BB.Model.MaterialDef(role, Catalogue.Catalogue.Linear(Catalogue.Catalogue.ColorOf(part)), 0.8f, role.Contains("metal") ? 0.6f : 0f);
            Box(f.Shape, role, part.Box, t);
        }
        return f;
    }

    /// <summary>A box [a0, a1, d0, d1, y0, y1] of a piece, five faces (no bottom), through a placement.</summary>
    private static void Box(BB.Geometry.Mesh mesh, string role, float[] b, Matrix4x4 t)
    {
        float a0 = b[0], a1 = b[1], d0 = b[2], d1 = b[3], y0 = b[4], y1 = b[5];
        if (a1 - a0 < 1e-4f || d1 - d0 < 1e-4f || y1 - y0 < 1e-4f) return;
        Vector3 P(float x, float y, float z) => Vector3.Transform(new Vector3(x, y, z), t);
        Vector3 N(Vector3 n) => Vector3.Normalize(Vector3.TransformNormal(n, t));
        mesh.AddQuad(role, P(a0, y1, d0), P(a1, y1, d0), P(a1, y1, d1), P(a0, y1, d1), N(Vector3.UnitY));
        mesh.AddQuad(role, P(a0, y0, d0), P(a1, y0, d0), P(a1, y1, d0), P(a0, y1, d0), N(-Vector3.UnitZ));
        mesh.AddQuad(role, P(a0, y0, d1), P(a1, y0, d1), P(a1, y1, d1), P(a0, y1, d1), N(Vector3.UnitZ));
        mesh.AddQuad(role, P(a0, y0, d0), P(a0, y0, d1), P(a0, y1, d1), P(a0, y1, d0), N(-Vector3.UnitX));
        mesh.AddQuad(role, P(a1, y0, d0), P(a1, y0, d1), P(a1, y1, d1), P(a1, y1, d0), N(Vector3.UnitX));
    }

    /// <summary>Turns a piece about its centre by quarter turns, then moves it (building plan, metres).</summary>
    private static BB.Interior.FurnitureItem Move(BB.Interior.InteriorModel m, BB.Interior.FurnitureItem f, int turns, Vector2 offset)
    {
        turns = ((turns % 4) + 4) % 4;
        var f0 = m.Frame;
        var centre = f0.Plan((f.Min.X + f.Max.X) / 2, (f.Min.Y + f.Max.Y) / 2);
        var t = Matrix4x4.CreateTranslation(-centre.X, 0, -centre.Y) * Matrix4x4.CreateRotationY(turns * MathF.PI / 2) * Matrix4x4.CreateTranslation(centre.X + offset.X, 0, centre.Y + offset.Y);
        // the record copy shares the piece's Shape, and every generation makes a fresh model: transform it in place
        var shape = f.Shape;
        for (var i = 0; i < shape.Positions.Count; i++)
        {
            shape.Positions[i] = Vector3.Transform(shape.Positions[i], t);
            shape.Normals[i] = Vector3.Normalize(Vector3.TransformNormal(shape.Normals[i], t));
        }
        // the footprint and facing follow, in the interior's frame
        Vector2 ToFrame(Vector2 planPoint) { var (u, v) = f0.Local(planPoint); return new Vector2(u, v); }
        var corners = new[] { f0.Plan(f.Min.X, f.Min.Y), f0.Plan(f.Max.X, f.Min.Y), f0.Plan(f.Max.X, f.Max.Y), f0.Plan(f.Min.X, f.Max.Y) }
            .Select(c => { var q = Vector3.Transform(new Vector3(c.X, 0, c.Y), t); return ToFrame(new Vector2(q.X, q.Z)); }).ToList();
        var facingPlan = f0.U * f.Facing.X + f0.In * f.Facing.Y;
        var fq = Vector3.TransformNormal(new Vector3(facingPlan.X, 0, facingPlan.Y), t);
        var facing = new Vector2(Vector2.Dot(new Vector2(fq.X, fq.Z), f0.U), Vector2.Dot(new Vector2(fq.X, fq.Z), f0.In));
        return f with { Min = corners.Aggregate(Vector2.Min), Max = corners.Aggregate(Vector2.Max), Facing = new Vector2(MathF.Round(facing.X), MathF.Round(facing.Y)) };
    }

    private static (BB.Interior.InteriorModel? Model, string? Why) GenerateRaw(BuildingNode node, BB.Model.Building exterior)
    {
        if (node.Interior == null) return (null, null);
        var shell = BB.Interior.Shell.Of(exterior);
        if (shell == null)
        {
            var style = exterior.Plan?.Style ?? "?";
            var why = !Styles.Contains(style)
                ? $"interiors aren't available for the {style} style yet (BadBuilding plans them for {string.Join(", ", Styles)})"
                : exterior.Request.Holes.Count > 0 && !BB.Interior.Shell.CourtyardStyles.Contains(style)
                    ? "of buildings round a courtyard, only tenements and socialist-realist blocks get interiors so far"
                : exterior.Request.Raised ? "a part standing in the air doesn't get an interior"
                : style == "brutalism" && exterior.Request.Type is not ("apartments" or "residential" or "yes" or null)
                    ? "brutalist offices and civic buildings don't get interiors yet: only its blocks of flats do"
                : style is "socrealism" or "brutalism" && BB.Interior.Shell.SetBack(exterior)
                    ? "a ground floor set back behind columns (an arcade or pilotis) doesn't get an interior yet"
                : "the building has no entrance or too few storeys for an interior";
            return (null, why);
        }
        if (node.Interior.Seed is { } seed) shell = shell with { Seed = seed };
        var drawn = DrawnPlan(node);
        // room kind edits furnish afterwards, for the new kinds (BadBuilding D56: said per call, no shared switch)
        bool furnish = node.Interior.Furnished && !node.Interior.Rooms.Any(r => r.Kind != null);
        if (drawn != null)
        {
            var built = BB.Interior.InteriorGenerator.Generate(shell, drawn, out var problems, furnish);
            if (built == null) return (null, "the drawn plan can't be built: " + Plainly(problems));
            // the author answers for their own walls: warnings the generator's plan gives as well (its walls
            // behind windows, D33) aren't news, and each is said once
            var known = BB.Interior.InteriorGenerator.Plan(shell, out _) is { } own
                ? BB.Interior.InteriorGenerator.Check(shell, own).Issues.Select(i => i.Message).ToHashSet() : [];
            var seen = new HashSet<string>();
            built.Report.Issues.RemoveAll(i => i.Code.StartsWith("plan.", StringComparison.Ordinal) && (known.Contains(i.Message) || !seen.Add(i.Message)));
            return (built, null);
        }
        var m = BB.Interior.InteriorGenerator.Generate(shell, out var whyNot, furnish);
        return m == null ? (null, string.IsNullOrEmpty(whyNot) ? "the footprint doesn't suit a floor plan" : whyNot) : (m, null);
    }

    /// <summary>The building's drawn plan (authored mode, T29), or null: the generator plans the rooms.</summary>
    public static BB.Interior.AuthoredPlan? DrawnPlan(BuildingNode node) =>
        node.Interior is { Mode: InteriorMode.Authored, Plan: { } json } ? BB.Interior.AuthoredPlan.FromJson(json.ToJsonString()) : null;

    /// <summary>BadBuilding's messages with the long room ids cut to their ends ("s0/living0").</summary>
    public static string Plainly(string why) =>
        System.Text.RegularExpressions.Regex.Replace(why, @"[A-Za-z]+:[^\s'/]+/interior/", "").Replace("plan.", "");

    /// <summary>What a plan edit can use: project-space points in the interior's frame (u, v), and where the building's
    /// doors are in it, by id.</summary>
    public sealed record PlanContext(Func<Vector2, Vector2> ToFrame, IReadOnlyDictionary<string, Vector2> Ways);

    /// <summary>
    /// Edits a building's floor plan (T29): the drawn plan, or the generator's when the author hasn't drawn one yet,
    /// goes through <paramref name="edit"/> and then BadBuilding's check. The new plan, as the JSON to keep in
    /// <see cref="InteriorSettings.Plan"/>, or null and why not (the edit's own reason, or the check's errors).
    /// </summary>
    public static string? EditPlan(Project p, BuildingNode b, Func<BB.Interior.AuthoredPlan, PlanContext, string?> edit, out System.Text.Json.Nodes.JsonObject? result)
    {
        result = null;
        if (b.Interior == null) return "the building has no interior";
        var exterior = Bridge.Generate(p, b).Building;
        if (BB.Interior.Shell.Of(exterior) is not { } shell) return "this building can't have an interior yet";
        if (b.Interior.Seed is { } seed) shell = shell with { Seed = seed };
        var plan = DrawnPlan(b) ?? BB.Interior.InteriorGenerator.Plan(shell, out var why) ?? null;
        if (plan == null) return "the generator has no plan for this building";
        plan = plan.Clone();
        var origin = new Vector2(plan.Frame.OriginX, plan.Frame.OriginZ);
        var u = new Vector2(plan.Frame.UX, plan.Frame.UZ);
        var v = new Vector2(u.Y, -u.X);
        Vector2 Frame(Vector2 building) { var d = building - origin; return new Vector2(Vector2.Dot(d, u), Vector2.Dot(d, v)); }
        var ways = shell.Entrances.Concat(shell.ShopDoors).ToDictionary(e => e.Id, e => Frame(new Vector2(e.Position.X, e.Position.Z)));
        var ctx = new PlanContext(pt => Frame(ToBuilding(p, b, pt)), ways);
        if (edit(plan, ctx) is { } refused) return refused;
        var report = BB.Interior.InteriorGenerator.Check(shell, plan);
        var errors = report.Issues.Where(i => i.Severity == BB.Validation.Severity.Error).ToList();
        if (errors.Count > 0) return Plainly(errors[0].Message);
        result = System.Text.Json.Nodes.JsonNode.Parse(plan.ToJson())!.AsObject();
        return null;
    }

    /// <summary>The plan in project space: <paramref name="toProject"/> maps building space to project space.</summary>
    public static InteriorPlan Plan(BB.Interior.InteriorModel m, Matrix4x4 toProject, InteriorSettings? edits = null, IReadOnlyDictionary<string, string>? generatedKinds = null)
    {
        Vector2 P(Vector2 buildingPlan) { var q = Vector3.Transform(new Vector3(buildingPlan.X, 0, buildingPlan.Y), toProject); return new Vector2(q.X, q.Z); }
        Vector2 D(Vector2 dir) { var q = Vector3.TransformNormal(new Vector3(dir.X, 0, dir.Y), toProject); return Vector2.Normalize(new Vector2(q.X, q.Z)); }
        Vector2[] Quad(Vector2 min, Vector2 max) =>
            [P(m.Frame.Plan(min.X, min.Y)), P(m.Frame.Plan(max.X, min.Y)), P(m.Frame.Plan(max.X, max.Y)), P(m.Frame.Plan(min.X, max.Y))];
        var floor0 = Vector3.Transform(new Vector3(0, m.Floor, 0), toProject).Y;
        var rooms = m.Rooms.Select(r =>
        {
            var quads = r.Rects.Select(q => Quad(q.Min, q.Max)).ToList();
            var c = quads.SelectMany(q => q).Aggregate(Vector2.Zero, (a, b) => a + b) / (quads.Count * 4);
            // the label goes in the biggest rectangle, not between two
            var big = r.Rects.OrderByDescending(q => (q.Max.X - q.Min.X) * (q.Max.Y - q.Min.Y)).First();
            c = P(m.Frame.Plan((big.Min.X + big.Max.X) / 2, (big.Min.Y + big.Max.Y) / 2));
            var edit = edits?.Rooms.FirstOrDefault(e => e.Id == r.Id);
            return new PlanRoom(r.Id, r.Kind, r.Storey, r.Flat, quads, r.Area, c)
                { Name = edit?.Name, GeneratedKind = edit?.Kind != null ? generatedKinds?.GetValueOrDefault(r.Id) : null, FrameRects = r.Rects.ToList() };
        }).ToList();
        var doors = m.Doors.Select(d => new PlanDoor(m.StoreyAt(d.Position.Y + 0.1f), P(new Vector2(d.Position.X, d.Position.Z)), D(new Vector2(d.Normal.X, d.Normal.Z)), d.Width, d.From, d.To)).ToList();
        var items = m.Furniture.Select(f => new PlanItem(m.StoreyAt(f.Floor + 0.1f), f.Kind, f.Room, Quad(f.Min, f.Max),
            D(m.Frame.U * f.Facing.X + m.Frame.In * f.Facing.Y)) { Id = f.Id, Edited = edits?.Furniture.Any(e => e.Id == f.Id && !e.Removed) == true }).ToList();
        var walls = new List<PlanWall>();
        if (m.Plan is { } ap)
            foreach (var st in ap.Sections.SelectMany(s => s.Storeys))
                for (var i = 0; i < st.Rooms.Count; i++)
                    for (var j = i + 1; j < st.Rooms.Count; j++)
                        if (PlanEdits.SharedWall(st.Rooms[i], st.Rooms[j]) is { } w && w.To - w.From > 0.3f)
                        {
                            Vector2 F(float along) => w.AlongU ? P(m.Frame.Plan(along, w.Line)) : P(m.Frame.Plan(w.Line, along));
                            var towards = D(w.AlongU ? m.Frame.In * w.BSide : m.Frame.U * w.BSide);
                            walls.Add(new PlanWall(st.Storey, st.Rooms[i].Id, st.Rooms[j].Id, F(w.From), F(w.To), towards));
                        }
        var stairs = new List<PlanStair>();
        if (m.Plan is { } sp)
        {
            var k = 0;
            foreach (var sec in sp.Sections)
                foreach (var st in sec.Stairs)
                {
                    if (st.Kind == "straight" && st.Flight is { } fl)
                        stairs.Add(new PlanStair(k, st.Kind, Quad(new Vector2(fl.U0, fl.V0), new Vector2(fl.U1, fl.V1)), D((st.AlongU ? m.Frame.U : m.Frame.In) * (st.Reverse ? -1 : 1)), st.Steps,
                            Enumerable.Range(0, Math.Max(1, sp.Levels - 1)).ToList()));
                    else if (st.Kind == "dogleg")
                    {
                        // from the section's front in (a courtyard wing's faces the yard: turned, D53)
                        var c = sec.Core(st);
                        var (iu, iv) = sec.InAxis;
                        stairs.Add(new PlanStair(k, st.Kind, Quad(new Vector2(c.U0, c.V0), new Vector2(c.U1, c.V1)), D(m.Frame.U * iu + m.Frame.In * iv), 0,
                            Enumerable.Range(0, sp.Levels).ToList()));
                    }
                    k++;
                }
        }
        return new InteriorPlan(m.Levels, m.StoreyHeight, floor0, m.Footprint.Select(P).ToList(), rooms, doors, items)
            {
                Stairs = stairs,
                SquareAngle = MathF.Atan2(-m.Frame.U.Y, m.Frame.U.X) * 180 / MathF.PI, Walls = walls, Drawn = edits?.Mode == InteriorMode.Authored && edits.Plan != null,
                FrameOrigin = P(m.Frame.Plan(0, 0)), FrameU = D(m.Frame.U), FrameIn = D(m.Frame.In),
            };
    }

    /// <summary>A building made of nothing but the interior, for writing it as its own GLB with the exterior's pivot.</summary>
    public static BB.Model.Building AsBuilding(BB.Interior.InteriorModel m, BB.Model.Building exterior)
    {
        var b = new BB.Model.Building { Request = exterior.Request, Plan = exterior.Plan };
        var module = b.Add($"{exterior.Request.Id}/interior", "interior", BB.Model.ModuleTier.Primary, lods: 0b001);
        module.Mesh.AppendFrom(m.Mesh, 0);
        foreach (var f in m.Furniture)
        {
            var piece = b.Add($"{exterior.Request.Id}/interior/{f.Id}", "furniture", BB.Model.ModuleTier.Tertiary, module.Id, lods: 0b001);
            piece.Mesh.AppendFrom(f.Shape, 0);
            piece.Extras = new Dictionary<string, object> { ["kind"] = f.Kind, ["room"] = f.Room };
        }
        foreach (var (k, v) in m.Materials) b.Materials[k] = v;
        foreach (var (k, v) in exterior.Materials) b.Materials.TryAdd(k, v);
        // doorways go in the plan file, not as GLB markers: Noor Interchange has no doorway marker, and calling them
        // entrances would send a game's players through every bathroom door
        return b;
    }
}
