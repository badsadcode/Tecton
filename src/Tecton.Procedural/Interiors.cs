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
}
/// <summary>A doorway: the middle of its sill (project plan), the way it is passed, its width.</summary>
public sealed record PlanDoor(int Storey, Vector2 Position, Vector2 Normal, float Width, string From, string To);
/// <summary>A piece of furniture: its footprint as a quad in project space, and which way its front faces.</summary>
public sealed record PlanItem(int Storey, string Kind, string Room, Vector2[] Quad, Vector2 Facing)
{
    public string Id { get; init; } = "";
    /// <summary>Moved or turned by the author.</summary>
    public bool Edited { get; init; }
}

/// <summary>A building's interior as a plan in project space, for the floor-plan panel, the CLI and exports.</summary>
public sealed record InteriorPlan(int Levels, float StoreyHeight, float FirstFloor, IReadOnlyList<Vector2> Outline,
    IReadOnlyList<PlanRoom> Rooms, IReadOnlyList<PlanDoor> Doors, IReadOnlyList<PlanItem> Furniture)
{
    /// <summary>The project height of a storey's floor.</summary>
    public float FloorOf(int storey) => FirstFloor + storey * StoreyHeight;
}

/// <summary>
/// Interiors from BadBuilding (DECISIONS T24): the building's generated exterior gives the shell (outline, storeys,
/// doors, every window), BadBuilding plans the rooms, doorways and furniture, and the result comes back in project
/// space. What BadBuilding can't furnish yet (other styles, courtyards) is reported, not faked.
/// </summary>
public static class Interiors
{
    // InteriorGenerator.Furnish is a static switch: generations that change it take turns
    private static readonly object Gate = new();

    public static IReadOnlyCollection<string> Styles => BB.Interior.Shell.Styles;

    /// <summary>The room kinds BadBuilding furnishes; any other kind is allowed and stays empty.</summary>
    public static readonly string[] FurnishedKinds = ["living", "bedroom", "kitchen", "bathroom", "hall", "storage"];

    /// <summary>The interior of a generated building, or why there is none.</summary>
    public static (BB.Interior.InteriorModel? Model, string? Why) Generate(BuildingNode node, BB.Model.Building exterior) =>
        Generate(node, exterior, out _, out _);

    /// <summary>
    /// The interior with the author's edits applied (DECISIONS T26): room kinds first, then the furniture is placed for
    /// those kinds, then pieces are moved, turned or taken away. Edits whose room or piece no longer exists (another
    /// seed, a reshaped building) are reported in <paramref name="stale"/> and kept, never dropped.
    /// </summary>
    public static (BB.Interior.InteriorModel? Model, string? Why) Generate(BuildingNode node, BB.Model.Building exterior, out List<string> stale, out Dictionary<string, string> generatedKinds)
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
        foreach (var e in settings.Furniture)
        {
            var i = m.Furniture.FindIndex(f => f.Id == e.Id);
            if (i < 0) { stale.Add($"furniture {e.Id} is no longer in the plan"); continue; }
            if (e.Removed) { m.Furniture.RemoveAt(i); continue; }
            m.Furniture[i] = Move(m, m.Furniture[i], e.Turns, e.Offset);
        }
        return (m, null);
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
                : exterior.Request.Holes.Count > 0 ? "buildings with courtyards don't get interiors yet"
                : exterior.Request.Raised ? "a part standing in the air doesn't get an interior"
                : "the building has no entrance or too few storeys for an interior";
            return (null, why);
        }
        if (node.Interior.Seed is { } seed) shell = shell with { Seed = seed };
        lock (Gate)
        {
            var before = BB.Interior.InteriorGenerator.Furnish;
            // room kind edits furnish afterwards, for the new kinds
            BB.Interior.InteriorGenerator.Furnish = node.Interior.Furnished && !node.Interior.Rooms.Any(r => r.Kind != null);
            try
            {
                var m = BB.Interior.InteriorGenerator.Generate(shell, out var why);
                return m == null ? (null, string.IsNullOrEmpty(why) ? "the footprint doesn't suit a floor plan" : why) : (m, null);
            }
            finally { BB.Interior.InteriorGenerator.Furnish = before; }
        }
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
            return new PlanRoom(r.Id, r.Kind, r.Storey, r.Flat, quads, r.Area, c) { Name = edit?.Name, GeneratedKind = edit?.Kind != null ? generatedKinds?.GetValueOrDefault(r.Id) : null };
        }).ToList();
        var doors = m.Doors.Select(d => new PlanDoor(m.StoreyAt(d.Position.Y + 0.1f), P(new Vector2(d.Position.X, d.Position.Z)), D(new Vector2(d.Normal.X, d.Normal.Z)), d.Width, d.From, d.To)).ToList();
        var items = m.Furniture.Select(f => new PlanItem(m.StoreyAt(f.Floor + 0.1f), f.Kind, f.Room, Quad(f.Min, f.Max),
            D(m.Frame.U * f.Facing.X + m.Frame.In * f.Facing.Y)) { Id = f.Id, Edited = edits?.Furniture.Any(e => e.Id == f.Id && !e.Removed) == true }).ToList();
        return new InteriorPlan(m.Levels, m.StoreyHeight, floor0, m.Footprint.Select(P).ToList(), rooms, doors, items);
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
