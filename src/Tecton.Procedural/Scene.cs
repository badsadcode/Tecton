using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Tecton.Model;
using BB = BadBuilding;

namespace Tecton.Procedural;

/// <summary>One building ready to draw (by the desktop viewport or the CLI's renderer): triangles in project space with a colour per vertex, and what came out.</summary>
public sealed class SceneMesh
{
    public required string NodeId { get; init; }
    public required string Key { get; init; }
    /// <summary>Interleaved position (3), normal (3), colour (3): 9 floats per vertex, triangles in order.</summary>
    public required float[] Vertices { get; init; }
    public Vector3 Min { get; init; }
    public Vector3 Max { get; init; }
    public string Summary { get; init; } = "";
    public bool Ok { get; init; }
    public List<Tecton.Validation.Issue> Issues { get; init; } = [];
    public int TriangleCount => Vertices.Length / 27;

    /// <summary>The generated interior's triangles (same layout), empty when the building has none.</summary>
    public float[] Interior { get; init; } = [];
    /// <summary>The interior as a plan, for the floor-plan panel.</summary>
    public InteriorPlan? Plan { get; init; }
    /// <summary>The interior's solid boxes in project space, for walking around in it (T28).</summary>
    public List<WalkBox> Colliders { get; init; } = [];
    /// <summary>The interior's front doors: the sill in project space and which way is out.</summary>
    public List<(Vector3 Position, Vector2 Out)> Doors { get; init; } = [];
    /// <summary>How many of <see cref="Doors"/> (the first ones) are the building's own front doors; the rest are shops'.</summary>
    public int MainDoors { get; init; }
    /// <summary>The parts of the building the interior fills (its sections' outer walls), project space: elsewhere
    /// (a courtyard tenement's closed wings) a walker finds solid building.</summary>
    public List<Vector2[]> Sections { get; init; } = [];
    /// <summary>Door leaves that swing (T30), not in <see cref="Vertices"/> or <see cref="Interior"/>: draw them at an
    /// angle (<see cref="DoorLeaf.Default"/> when nobody is walking).</summary>
    public List<DoorLeaf> Leaves { get; init; } = [];

    /// <summary>The height a cutaway of a storey slices at: a little above its floor, like an architect's plan cut.</summary>
    public float? CutHeight(int storey) => Plan == null || storey >= Plan.Levels ? null : Plan.FloorOf(Math.Max(storey, 0)) + 1.4f;
}

/// <summary>
/// Turns generated buildings into flat triangle lists in project space. <see cref="Key(Project, BuildingNode)"/> captures everything that
/// decides a building's shape, so a viewer can cache meshes and regenerate only what changed.
/// </summary>
public static class Scene
{
    /// <summary>What decides a building's geometry: its own JSON, where it is, and its neighbours' outlines.</summary>
    public static string Key(Project p, BuildingNode b)
    {
        var req = Bridge.ToRequest(p, b);
        var sb = new StringBuilder();
        sb.Append(System.Text.Json.JsonSerializer.Serialize<Node>(b, Serialization.ProjectFile.Options));
        sb.Append('|').Append(p.BaseHeight(b)).Append('|').Append(p.TotalRotation(b)).Append('|').Append(p.ToProjectSpace(b)(Vector2.Zero));
        foreach (var n in req.Neighbours) { sb.Append('|'); foreach (var q in n.Points) sb.Append(q.X).Append(',').Append(q.Y).Append(';'); }
        foreach (var s in req.Streets) { sb.Append("|s"); foreach (var q in s.Points) sb.Append(q.X).Append(',').Append(q.Y).Append(';'); }
        sb.Append("|g"); foreach (var g in req.Ground) sb.Append(g).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>A terrain grid as triangles in project space, earth-coloured, a little darker in the hollows.</summary>
    public static SceneMesh Terrain(Project p, TerrainNode t)
    {
        var toProject = p.ToProjectSpace(t);
        var baseY = p.BaseHeight(t);
        float lo = t.Heights.Length > 0 ? t.Heights.Min() : 0, hi = t.Heights.Length > 0 ? t.Heights.Max() : 1;
        Vector3 P(int c, int r)
        {
            var q = toProject(t.Corner + new Vector2(c * t.Spacing, r * t.Spacing));
            return new Vector3(q.X, t.Heights[r * t.Columns + c] + baseY, q.Y);
        }
        var low = new Vector3(0.075f, 0.10f, 0.065f); var high = new Vector3(0.13f, 0.15f, 0.10f);
        var verts = new List<float>((t.Columns - 1) * (t.Rows - 1) * 54);
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            // counter-clockwise seen from above, like every face Tecton draws (the viewport culls the other side)
            var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (n.Y < 0) { n = -n; (b, c) = (c, b); }
            foreach (var v in new[] { a, b, c })
            {
                var col = Vector3.Lerp(low, high, hi > lo ? (v.Y - baseY - lo) / (hi - lo) : 0.5f);
                verts.AddRange([v.X, v.Y, v.Z, n.X, n.Y, n.Z, col.X, col.Y, col.Z]);
                min = Vector3.Min(min, v); max = Vector3.Max(max, v);
            }
        }
        if (t.Columns >= 2 && t.Rows >= 2 && t.Heights.Length >= t.Columns * t.Rows)
            for (var r = 0; r + 1 < t.Rows; r++)
                for (var c = 0; c + 1 < t.Columns; c++)
                {
                    Tri(P(c, r), P(c + 1, r), P(c + 1, r + 1));
                    Tri(P(c, r), P(c + 1, r + 1), P(c, r + 1));
                }
        var key = string.Join(',', t.Corner.X, t.Corner.Y, t.Spacing, t.Columns, t.Rows, t.Heights.Length > 0 ? t.Heights.Sum() : 0, baseY, p.TotalRotation(t), toProject(Vector2.Zero));
        return new SceneMesh { NodeId = t.Id, Key = key, Vertices = [.. verts], Min = min, Max = max, Ok = true, Summary = $"terrain {t.Columns} × {t.Rows}, every {t.Spacing:0.#} m" };
    }

    /// <summary>A street's centre line in project space, split every few metres and lifted onto the ground.</summary>
    public static List<Vector3> StreetLine(Project p, StreetNode s, float step = 8, Func<Vector2, float?>? ground = null)
    {
        ground ??= p.GroundSampler();
        var pts = s.Points.Select(p.ToProjectSpace(s)).ToList();
        var y0 = p.BaseHeight(s);
        var outp = new List<Vector3>();
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var steps = i + 1 < pts.Count ? Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, pts[i + 1]) / step)) : 1;
            for (var k = 0; k < steps; k++)
            {
                if (i + 1 >= pts.Count && k > 0) break;
                var q = i + 1 < pts.Count ? Vector2.Lerp(a, pts[i + 1], (float)k / steps) : a;
                outp.Add(new Vector3(q.X, (ground(q) ?? y0) + 0.03f, q.Y));
            }
        }
        return outp;
    }

    /// <summary>What decides a fence's geometry: its own JSON, where it is, and the ground under it.</summary>
    public static string Key(Project p, FenceNode f)
    {
        var sb = new StringBuilder(System.Text.Json.JsonSerializer.Serialize<Node>(f, Serialization.ProjectFile.Options));
        sb.Append('|').Append(p.BaseHeight(f)).Append('|').Append(p.TotalRotation(f)).Append('|').Append(p.ToProjectSpace(f)(Vector2.Zero));
        foreach (var g in Bridge.ToRequest(p, f).Ground) sb.Append(';').Append(g);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>A fence ready to draw (T57), and solid to walk into: a box along each stretch between gaps, its gates
    /// shut as drawn.</summary>
    public static SceneMesh Build(Project p, FenceNode f, string key)
    {
        var b = Bridge.Generate(p, f);
        var yaw = p.TotalRotation(f) * MathF.PI / 180f;
        var origin = p.ToProjectSpace(f)(Vector2.Zero);
        var m = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(origin.X, p.BaseHeight(f), origin.Y);
        var verts = new List<float>();
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var module in b.Modules)
            if ((module.Lods & 1) != 0) Flatten(module.Mesh, b.Materials, m, verts, ref min, ref max);
        var colliders = verts.Count > 0 ? FenceBoxes(Bridge.ToRequest(p, f), b, m) : [];
        var issues = b.Report.Issues.Select(i => new Tecton.Validation.Issue(
            i.Severity == BB.Validation.Severity.Error ? Tecton.Validation.Severity.Error : i.Severity == BB.Validation.Severity.Warn ? Tecton.Validation.Severity.Warning : Tecton.Validation.Severity.Info,
            i.Code, f.Id, $"{f.Name}: {i.Message}")).ToList();
        bool ok = !b.Report.HasErrors && verts.Count > 0;
        string Metric(string k) => b.Report.Metrics.TryGetValue(k, out var v) ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" : "";
        return new SceneMesh
        {
            NodeId = f.Id, Key = key, Vertices = [.. verts], Min = verts.Count > 0 ? min : Vector3.Zero, Max = verts.Count > 0 ? max : Vector3.Zero, Ok = ok,
            Summary = ok ? $"{f.Style.Replace('_', ' ')}, {Metric("length")} m, {Metric("gates")} gaps, {b.TriangleCount:N0} triangles" : "could not be generated",
            Issues = issues, Colliders = colliders,
        };
    }

    /// <summary>Walking into a fence: an upright box along each straight stretch between its gaps, from the lower
    /// ground to its top (gates are left open: they don't swing in Tecton yet).</summary>
    private static List<WalkBox> FenceBoxes(BB.Boundaries.BoundaryRequest r, BB.Model.Building b, Matrix4x4 m)
    {
        var path = r.Path.ToList();
        var ground = r.Ground.Count >= path.Count ? r.Ground.ToList() : path.Select(_ => 0f).ToList();
        if (r.Closed && path.Count > 2) { path.Add(path[0]); ground.Add(ground[0]); }
        float top = (b.Modules.FirstOrDefault(x => x.Type == "mass") is { Mesh.IsEmpty: false } mass ? mass.Mesh.Positions.Max(q => q.Y) : 2f);
        var gaps = r.Gates.Select(g => (From: g.At - g.Width * 0.5f, To: g.At + g.Width * 0.5f)).ToList();
        var boxes = new List<WalkBox>();
        float at = 0;
        for (var i = 0; i + 1 < path.Count; i++)
        {
            var len = Vector2.Distance(path[i], path[i + 1]);
            if (len < 1e-3f) continue;
            var d = (path[i + 1] - path[i]) / len;
            float g0 = ground[i], g1 = ground[i + 1];
            // the stretch's solid pieces: [at, at+len] less the gaps
            var pieces = new List<(float A, float Z)> { (at, at + len) };
            foreach (var (gf, gt) in gaps)
                pieces = pieces.SelectMany(q => gt <= q.A || gf >= q.Z ? [q] : new[] { (q.A, gf), (gt, q.Z) }.Where(x => x.Item2 - x.Item1 > 0.05f)).ToList();
            foreach (var (pa, pz) in pieces)
            {
                float ua = pa - at, uz = pz - at;
                float ya = g0 + (g1 - g0) * ua / len, yz = g0 + (g1 - g0) * uz / len;
                var mid = path[i] + d * ((ua + uz) * 0.5f);
                float lo = MathF.Min(ya, yz) - 0.3f, hi = MathF.Max(ya, yz) + MathF.Max(0.5f, top - MathF.Max(g0, g1)) ;
                var centre = Vector3.Transform(new Vector3(mid.X, (lo + hi) * 0.5f, mid.Y), m);
                var x = Vector3.Normalize(Vector3.TransformNormal(new Vector3(d.X, 0, d.Y), m));
                boxes.Add(new WalkBox(centre, new Vector3((uz - ua) * 0.5f, (hi - lo) * 0.5f, 0.12f), x, Vector3.UnitY, Vector3.Cross(x, Vector3.UnitY)));
            }
            at += len;
        }
        return boxes;
    }

    public static SceneMesh Build(Project p, BuildingNode b, string key, Catalogue.Catalogue? catalogue = null)
    {
        Generated g;
        try { g = Bridge.Generate(p, b); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return new SceneMesh { NodeId = b.Id, Key = key, Vertices = [], Summary = e.Message, Ok = false,
                Issues = [new(Tecton.Validation.Severity.Error, "generate.refused", b.Id, e.Message)] };
        }

        var toProject = p.ToProjectSpace(b);
        var origin = toProject(Vector2.Zero);
        var yaw = p.TotalRotation(b) * MathF.PI / 180f;
        var baseY = p.BaseHeight(b);
        // Building space -> project space: the same turn and move as the plan transform, plus the height.
        var m = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(origin.X, baseY, origin.Y);
        var verts = new List<float>();
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var module in g.Building.Modules)
            if ((module.Lods & 1) != 0)   // LOD0 only: the bare mass (collision, LOD2) is not drawn
                Flatten(module.Mesh, g.Building.Materials, m, verts, ref min, ref max);

        var issues = g.Issues.ToList();
        float[] inside = [];
        List<WalkBox> colliders = [];
        List<(Vector3, Vector2)> doors = [];
        var mainDoors = 0;
        List<Vector2[]> sections = [];
        var leaves = new List<DoorLeaf>();
        InteriorPlan? plan = null;
        var summary = g.Ok ? $"{g.Style}, {g.Levels} storeys, {g.Height:0.#} m, {g.Roof} roof, {g.Triangles:N0} triangles" : "could not be generated";
        if (b.Interior != null && g.Ok)
        {
            var (model, why) = Interiors.Generate(b, g.Building, catalogue, out var stale, out var generatedKinds);
            foreach (var st in stale) issues.Add(new(Tecton.Validation.Severity.Warning, "interior.stale_edit", b.Id, $"{b.Name}: an edit no longer applies: {st} (kept; Reset plan edits clears it)"));
            if (model == null)
                issues.Add(new(Tecton.Validation.Severity.Warning, "interior.unavailable", b.Id, $"{b.Name}: no interior: {why}"));
            else
            {
                var iv = new List<float>();
                Vector3 imin = min, imax = max;
                // door leaves swing (T30): BadBuilding's baked ones come out of the meshes and become leaves
                var set = DoorLeaves.Find(g.Building, model, b.Id);
                Flatten(model.Mesh, model.Materials, m, iv, ref imin, ref imax, set.Inside);
                leaves.AddRange(set.Leaves.Select(l => l.Transformed(m)));
                if (set.Leaves.Any(l => l.Front))
                {
                    // the front doors' panels come out of the exterior too
                    verts.Clear();
                    min = new(float.MaxValue); max = new(float.MinValue);
                    foreach (var module in g.Building.Modules)
                        if ((module.Lods & 1) != 0)
                            Flatten(module.Mesh, g.Building.Materials, m, verts, ref min, ref max, module.Type is "gate" or "passage" ? null : set.Outside);
                }
                // furniture keeps its own shapes (stand-ins a game may swap for its own models, BadBuilding D39)
                foreach (var f in model.Furniture) Flatten(f.Shape, model.Materials, m, iv, ref imin, ref imax);
                inside = [.. iv];
                plan = Interiors.Plan(model, m, b.Interior, generatedKinds);
                // the leaves in the plan too, by storey (the floor just below the hinge)
                var pl = plan;
                int StoreyOf(float y) => Enumerable.Range(0, pl.Levels).LastOrDefault(s => pl.FloorOf(s) <= y + 0.3f, 0);
                plan = plan with { Swings = leaves.Select(l => new PlanSwing(StoreyOf(l.Hinge.Y), new Vector2(l.Hinge.X, l.Hinge.Z), l.Closed, l.Open, l.Width, l.Front)).ToList() };
                colliders = model.Colliders.Select(c => WalkBox.From(c, m)).ToList();
                // the front doors, a building's own ways in (its staircases' street doors) before its shops' (D49)
                var shopDoors = BB.Interior.Shell.Of(g.Building)?.ShopDoors.Select(d => d.Id).ToHashSet() ?? [];
                // a free-standing shop's own way in is its shop door; its service door at the back comes last (D64, T51)
                int Rank(BB.Interior.EntranceDoor e) => e.Id.Contains("/entrance.service.", StringComparison.Ordinal) ? 2 : shopDoors.Contains(e.Id) ? 1 : 0;
                var ways = model.Entrances.OrderBy(Rank).ToList();
                doors = ways.Select(e =>
                {
                    var o = Vector3.TransformNormal(e.Out, m);
                    return (Vector3.Transform(e.Position, m), Vector2.Normalize(new Vector2(o.X, o.Z)));
                }).ToList();
                mainDoors = ways.Count > 0 ? ways.Count(e => Rank(e) == Rank(ways[0])) : 0;
                if (model.Plan is { } ap)
                    sections = ap.Sections.Select(sec =>
                    {
                        Vector2 Q(float u, float v) { var q = Vector3.Transform(new Vector3(model.Frame.Plan(u, v).X, 0, model.Frame.Plan(u, v).Y), m); return new Vector2(q.X, q.Z); }
                        return new[] { Q(sec.Box.U0, sec.Box.V0), Q(sec.Box.U1, sec.Box.V0), Q(sec.Box.U1, sec.Box.V1), Q(sec.Box.U0, sec.Box.V1) };
                    }).ToList();
                var flats = plan.Rooms.Select(r => r.Flat).OfType<string>().Distinct().Count();
                summary += $"; inside: {plan.Rooms.Count} rooms{(flats > 0 ? $" in {flats} flats" : "")}, {plan.Furniture.Count} pieces of furniture";
                issues.AddRange(model.Report.Issues.Where(i => i.Severity != BB.Validation.Severity.Info).Select(i => new Tecton.Validation.Issue(
                    i.Severity == BB.Validation.Severity.Error ? Tecton.Validation.Severity.Error : Tecton.Validation.Severity.Warning,
                    "interior." + i.Code, b.Id, $"{b.Name} (inside): {i.Message}")));
            }
        }
        return new SceneMesh
        {
            NodeId = b.Id, Key = key, Vertices = verts.ToArray(), Min = min, Max = max, Ok = g.Ok,
            Summary = summary, Issues = issues, Interior = inside, Plan = plan, Colliders = colliders, Doors = doors, MainDoors = mainDoors, Sections = sections, Leaves = leaves,
        };
    }

    /// <summary>A BadBuilding mesh as flat triangles in project space, coloured by material.</summary>
    private static void Flatten(BB.Geometry.Mesh mesh, IReadOnlyDictionary<string, BB.Model.MaterialDef> materials, Matrix4x4 m, List<float> verts, ref Vector3 min, ref Vector3 max,
        Func<string, Vector3, bool>? skip = null)
    {
        foreach (var (role, idx) in mesh.Groups)
        {
            var color = materials.TryGetValue(role, out var mat) ? mat.Color : new Vector3(0.6f);
            if (mat != null && mat.Alpha < 0.99f) color = Vector3.Lerp(color, new Vector3(0.55f, 0.65f, 0.7f), 0.5f);
            for (var k = 0; k + 2 < idx.Count; k += 3)
            {
                // a triangle someone else draws (a door leaf that swings): its middle, building space
                if (skip != null && skip(role, (mesh.Positions[idx[k]] + mesh.Positions[idx[k + 1]] + mesh.Positions[idx[k + 2]]) / 3)) continue;
                foreach (var i in new[] { idx[k], idx[k + 1], idx[k + 2] })
                {
                var pos = Vector3.Transform(mesh.Positions[i], m);
                var nrm = Vector3.Normalize(Vector3.TransformNormal(mesh.Normals[i], m));
                verts.Add(pos.X); verts.Add(pos.Y); verts.Add(pos.Z);
                verts.Add(nrm.X); verts.Add(nrm.Y); verts.Add(nrm.Z);
                verts.Add(color.X); verts.Add(color.Y); verts.Add(color.Z);
                min = Vector3.Min(min, pos); max = Vector3.Max(max, pos);
                }
            }
        }
    }
}
