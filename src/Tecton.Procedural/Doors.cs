using System.Numerics;
using BB = BadBuilding;

namespace Tecton.Procedural;

/// <summary>
/// A door leaf that swings (DECISIONS T30): a thin box hinged on a vertical axis, project space. At 0° it shuts the
/// opening (it runs from the hinge along <see cref="Closed"/>); at 90° it stands open along <see cref="Open"/>.
/// BadBuilding bakes its leaves (and a front door's panel) into the building's meshes; Tecton takes them out and
/// draws them here, so a walk can open and shut them. Everywhere else a leaf stands at <see cref="Default"/>, as
/// BadBuilding drew it.
/// </summary>
public sealed class DoorLeaf
{
    public required string Id { get; init; }
    public required string Building { get; init; }
    /// <summary>A way in from outside (a front door), else a door between rooms.</summary>
    public bool Front { get; init; }
    /// <summary>The bottom of the hinge axis.</summary>
    public Vector3 Hinge { get; init; }
    public Vector2 Closed { get; init; }
    public Vector2 Open { get; init; }
    public float Width { get; init; }
    public float Height { get; init; }
    public float Thickness { get; init; } = 0.04f;
    public Vector3 Color { get; init; } = new(0.5f, 0.4f, 0.3f);
    /// <summary>The angle it stands at when nobody is walking around: open (90°) inside, shut (0°) at the front.</summary>
    public float Default { get; init; }
    /// <summary>The rooms a door between rooms joins (it swings into <see cref="To"/>); null for a front door.</summary>
    public string? From { get; init; }
    public string? To { get; init; }

    /// <summary>Which way about +Y (right-handed, y up) the leaf turns as it opens: +1 or -1.</summary>
    public int OpenSign
    {
        get
        {
            // turning Closed a little about +Y moves it towards (Closed.z, -Closed.x)
            var towards = new Vector2(Closed.Y, -Closed.X);
            return Vector2.Dot(towards, Open) >= 0 ? 1 : -1;
        }
    }

    /// <summary>The same leaf through a transform (building space to project space, or to an asset's own space).</summary>
    public DoorLeaf Transformed(Matrix4x4 m)
    {
        Vector2 Flat(Vector2 d) { var q = Vector3.TransformNormal(new Vector3(d.X, 0, d.Y), m); return Vector2.Normalize(new Vector2(q.X, q.Z)); }
        return new DoorLeaf
        {
            Id = Id, Building = Building, Front = Front, Hinge = Vector3.Transform(Hinge, m), Closed = Flat(Closed), Open = Flat(Open),
            Width = Width, Height = Height, Thickness = Thickness, Color = Color, Default = Default, From = From, To = To,
        };
    }

    /// <summary>The leaf as quads in a BadBuilding mesh, at an angle (for exports: its own node).</summary>
    public void AddTo(BB.Geometry.Mesh mesh, string role, float angle)
    {
        var b = Box(angle);
        Vector3 P(float sx, float sy, float sz) => b.Centre + b.X * (sx * b.Half.X) + b.Y * (sy * b.Half.Y) + b.Z * (sz * b.Half.Z);
        void Q(Vector3 n, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n) < 0) (p1, p3) = (p3, p1);
            mesh.AddQuad(role, p0, p1, p2, p3, n);
        }
        Q(b.X, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1));
        Q(-b.X, P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1));
        Q(b.Y, P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1));
        Q(-b.Y, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1));
        Q(b.Z, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1));
        Q(-b.Z, P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1));
    }

    /// <summary>Which way the leaf runs from the hinge at an angle (degrees, 0 shut, 90 open).</summary>
    public Vector2 Along(float angle)
    {
        var a = angle * MathF.PI / 180;
        return Vector2.Normalize(Closed * MathF.Cos(a) + Open * MathF.Sin(a));
    }

    /// <summary>The middle of the leaf, at an angle.</summary>
    public Vector3 Middle(float angle)
    {
        var d = Along(angle) * Width / 2;
        return Hinge + new Vector3(d.X, Height / 2, d.Y);
    }

    /// <summary>The leaf as a solid box, at an angle (walking: a shut door is in the way).</summary>
    public WalkBox Box(float angle)
    {
        var d = Along(angle);
        var x = new Vector3(d.X, 0, d.Y);
        var z = Vector3.Cross(x, Vector3.UnitY);
        return new WalkBox(Middle(angle), new Vector3(Width / 2, Height / 2, Thickness / 2), x, Vector3.UnitY, z);
    }

    /// <summary>The leaf's triangles at an angle, in the scene's layout (position, normal, colour), appended.</summary>
    public void Append(List<float> v, float angle)
    {
        var b = Box(angle);
        Vector3 P(float sx, float sy, float sz) => b.Centre + b.X * (sx * b.Half.X) + b.Y * (sy * b.Half.Y) + b.Z * (sz * b.Half.Z);
        void Quad(Vector3 n, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            // outward, counter-clockwise (the viewport culls back faces)
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n) < 0) (p1, p3) = (p3, p1);
            foreach (var p in new[] { p0, p1, p2, p0, p2, p3 })
            {
                v.Add(p.X); v.Add(p.Y); v.Add(p.Z);
                v.Add(n.X); v.Add(n.Y); v.Add(n.Z);
                v.Add(Color.X); v.Add(Color.Y); v.Add(Color.Z);
            }
        }
        Quad(b.X, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1));
        Quad(-b.X, P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1));
        Quad(b.Y, P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1));
        Quad(-b.Y, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1));
        Quad(b.Z, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1));
        Quad(-b.Z, P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1));
    }

    /// <summary>Every leaf of a list at its default angle, as triangles (for pictures without a walk).</summary>
    public static float[] AtRest(IEnumerable<DoorLeaf> leaves)
    {
        var v = new List<float>();
        foreach (var l in leaves) l.Append(v, l.Default);
        return [.. v];
    }
}

/// <summary>A building's door leaves (building space) and how to leave BadBuilding's baked ones out of its meshes:
/// which triangles (by role and middle, building space) belong to a leaf, inside and in the exterior.</summary>
public sealed record DoorSet(List<DoorLeaf> Leaves, Func<string, Vector3, bool> Inside, Func<string, Vector3, bool> Outside)
{
    public static readonly DoorSet None = new([], (_, _) => false, (_, _) => false);
}

/// <summary>Finds the leaves BadBuilding baked into a building's meshes and makes them <see cref="DoorLeaf"/>s.</summary>
public static class DoorLeaves
{
    /// <summary>
    /// Every door leaf of a building with an interior, in building space: the doors between rooms BadBuilding drew
    /// (recognised by their triangles, so a decayed building's missing doors stay missing) and the front doors'
    /// panels at the ways in.
    /// </summary>
    public static DoorSet Find(BB.Model.Building exterior, BB.Interior.InteriorModel model, string buildingId)
    {
        var places = Inside(model).ToList();
        var drawn = new HashSet<int>();
        if (model.Mesh.Groups.TryGetValue("door_leaf", out var idx))
            for (var k = 0; k + 2 < idx.Count; k += 3)
            {
                var c = (model.Mesh.Positions[idx[k]] + model.Mesh.Positions[idx[k + 1]] + model.Mesh.Positions[idx[k + 2]]) / 3;
                var hit = places.FindIndex(x => Contains(x.Baked, c));
                if (hit >= 0) drawn.Add(hit);
            }
        var leaves = new List<DoorLeaf>();
        var color = model.Materials.TryGetValue("door_leaf", out var lm) ? lm.Color : new Vector3(0.6f, 0.48f, 0.33f);
        foreach (var i in drawn.Order())
        {
            var x = places[i];
            leaves.Add(new DoorLeaf
            {
                Id = x.Id, Building = buildingId, Hinge = new Vector3(x.Hinge.X, x.Floor, x.Hinge.Y),   // its rooms' ids name the building already
                Closed = Vector2.Normalize(x.Closed), Open = Vector2.Normalize(x.Open), Width = x.Width, Height = x.Height, Color = color, Default = 90,
                From = x.From, To = x.To,
            });
        }
        var baked = drawn.Select(i => places[i].Baked).ToList();
        var fronts = Fronts(exterior, model, buildingId);
        leaves.AddRange(fronts.Select(f => f.Leaf));
        var frontBoxes = fronts.Select(f => f.Baked).ToList();
        return new DoorSet(leaves,
            (role, at) => role == "door_leaf" && baked.Any(bx => Contains(bx, at)),
            (role, at) => Panel(exterior, role) && frontBoxes.Any(bx => Contains(bx, at)));
    }

    /// <summary>Takes a door's triangles out of a mesh (their vertices stay, unused).</summary>
    public static void Remove(BB.Geometry.Mesh mesh, Func<string, Vector3, bool> leaf)
    {
        foreach (var (role, idx) in mesh.Groups)
        {
            var keep = new List<int>(idx.Count);
            for (var k = 0; k + 2 < idx.Count; k += 3)
            {
                var c = (mesh.Positions[idx[k]] + mesh.Positions[idx[k + 1]] + mesh.Positions[idx[k + 2]]) / 3;
                if (leaf(role, c)) continue;
                keep.Add(idx[k]); keep.Add(idx[k + 1]); keep.Add(idx[k + 2]);
            }
            if (keep.Count != idx.Count) { idx.Clear(); idx.AddRange(keep); }
        }
    }

    /// <summary>Whether a material is what the exterior's door panels are made of: a garage row's have a colour each, a
    /// barn's are boards and a farm hall's rollers (BadBuilding D67).</summary>
    private static bool Panel(BB.Model.Building ext, string role) => role == "door" || ext.Plan?.Style switch
    {
        "garages" => role.StartsWith("door", StringComparison.Ordinal),
        "farm" => role is "boards" or "roller",
        _ => false,
    };

    /// <summary>The exterior's door panel at each way in (its "door" triangles just there), as a leaf hinged at one
    /// side that swings into the building; shut when nobody is walking. Ways in without a panel (a shop door drawn in
    /// front of its window) get none.</summary>
    private static List<(DoorLeaf Leaf, (Vector3 Min, Vector3 Max) Baked)> Fronts(BB.Model.Building ext, BB.Interior.InteriorModel model, string id)
    {
        var found = new List<(DoorLeaf, (Vector3, Vector3))>();
        var color = ext.Materials.TryGetValue("door", out var dm) ? dm.Color : new Vector3(0.25f);
        foreach (var e in model.Entrances)
        {
            var o = Vector2.Normalize(new Vector2(e.Out.X, e.Out.Z));
            var along = new Vector2(-o.Y, o.X);
            float a0 = float.MaxValue, a1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, d0 = float.MaxValue, d1 = float.MinValue;
            // a brama's gate leaves (D7) are its own: not a door panel, even in the door's colours
            // (a farm's big doors reach further, and stand back from the wall, which may be boards too: only what's behind it)
            var farm = ext.Plan?.Style == "farm";
            var made = "door";
            foreach (var module in ext.Modules.Where(x => (x.Lods & 1) != 0 && x.Type is not ("gate" or "passage")))
                foreach (var (role, idx) in module.Mesh.Groups)
                {
                    if (!Panel(ext, role)) continue;
                    for (var k = 0; k + 2 < idx.Count; k += 3)
                    {
                        var tri = new[] { idx[k], idx[k + 1], idx[k + 2] }.Select(i =>
                        {
                            var p = module.Mesh.Positions[i];
                            var rel = new Vector2(p.X - e.Position.X, p.Z - e.Position.Z);
                            return (A: Vector2.Dot(rel, along), D: Vector2.Dot(rel, o), p.Y);
                        }).ToArray();
                        if (farm && role != "door" && tri.Any(t => t.D > -0.1f)) continue;
                        foreach (var t in tri)
                        {
                            if (MathF.Abs(t.A) > (farm ? 2.2f : 1.6f) || MathF.Abs(t.D) > 0.7f || t.Y < e.Position.Y - 0.4f || t.Y > e.Position.Y + (farm ? 4.5f : 3.5f)) continue;
                            if (role != "door") made = role;
                            a0 = MathF.Min(a0, t.A); a1 = MathF.Max(a1, t.A); y0 = MathF.Min(y0, t.Y); y1 = MathF.Max(y1, t.Y); d0 = MathF.Min(d0, t.D); d1 = MathF.Max(d1, t.D);
                        }
                    }
                }
            if (a1 - a0 < 0.5f || y1 - y0 < 1.5f) continue;   // no panel here
            var dm2 = (d0 + d1) / 2;
            var hinge = new Vector2(e.Position.X, e.Position.Z) + along * a0 + o * dm2;
            var leaf = new DoorLeaf
            {
                Id = $"{id}/front/{e.Id}", Building = id, Front = true, Hinge = new Vector3(hinge.X, y0, hinge.Y),
                Closed = along, Open = -o, Width = a1 - a0, Height = y1 - y0, Thickness = Math.Clamp(d1 - d0, 0.05f, farm ? 0.12f : 10f), Color = made == "door" ? color : ext.Materials.TryGetValue(made, out var pm) ? pm.Color : color, Default = 0,
            };
            var lo3 = new Vector3(float.MaxValue); var hi3 = new Vector3(float.MinValue);
            foreach (var (a, d) in new[] { (a0, d0), (a0, d1), (a1, d0), (a1, d1) })
            {
                var q = new Vector2(e.Position.X, e.Position.Z) + along * a + o * d;
                lo3 = Vector3.Min(lo3, new Vector3(q.X, y0, q.Y)); hi3 = Vector3.Max(hi3, new Vector3(q.X, y1, q.Y));
            }
            found.Add((leaf, (lo3 - new Vector3(0.02f), hi3 + new Vector3(0.02f))));
        }
        return found;
    }

    /// <summary>A leaf BadBuilding stood open in a doorway between rooms, where it is in building space: the same
    /// place its generator puts one (hinged at the far end of the opening, swung against the wall inside room B,
    /// 0.95 of the opening long, 4 cm thick), as the hinge, the way across the opening, the way it opens, its floor.</summary>
    private static IEnumerable<(string Id, Vector2 Hinge, Vector2 Closed, Vector2 Open, float Width, float Height, float Floor, (Vector3 Min, Vector3 Max) Baked, string From, string To)>
        Inside(BB.Interior.InteriorModel m)
    {
        if (m.Plan is not { } plan) yield break;
        const float half = 0.07f;   // half a partition (BadBuilding's)
        var f = m.Frame;
        foreach (var sec in plan.Sections)
            foreach (var st in sec.Storeys)
                for (var i = 0; i < st.Doors.Count; i++)
                {
                    var d = st.Doors[i];
                    if (!d.Leaf) continue;
                    var b = st.Rooms.FirstOrDefault(r => r.Id == d.To);
                    bool InB(float u, float v) => b != null && b.Rects.Any(q => u > q.U0 && u < q.U1 && v > q.V0 && v < q.V1);
                    float sgn = (d.AlongU ? InB(d.At, d.Line + 0.2f) : InB(d.Line + 0.2f, d.At)) ? 1 : -1;
                    float hinge = d.At + d.Width / 2 - 0.03f - 0.02f, wall = d.Line + sgn * half, len = d.Width * 0.95f;
                    // frame (along the wall a, across it c) to building plan
                    Vector2 P(float a, float c) => d.AlongU ? f.Plan(a, c) : f.Plan(c, a);
                    Vector2 Dir(float da, float dc) => d.AlongU ? f.U * da + f.In * dc : f.U * dc + f.In * da;
                    var floor = m.Rooms.FirstOrDefault(r => r.Id == d.To)?.Floor ?? m.Floor + st.Storey * m.StoreyHeight;
                    // where BadBuilding's own (open) leaf is, to take it out of the mesh: its box with a little give
                    var c0 = P(hinge - 0.04f, wall); var c1 = P(hinge + 0.04f, wall + sgn * len);
                    var lo = Vector2.Min(c0, c1) - new Vector2(0.03f); var hi = Vector2.Max(c0, c1) + new Vector2(0.03f);
                    yield return ($"{d.From}>{d.To}#{i}", P(hinge, wall), Dir(-1, 0), Dir(0, sgn), len, d.Height - 0.02f, floor,
                        (new Vector3(lo.X, floor - 0.05f, lo.Y), new Vector3(hi.X, floor + d.Height + 0.05f, hi.Y)), d.From, d.To);
                }
    }

    private static bool Contains((Vector3 Min, Vector3 Max) box, Vector3 p) =>
        p.X >= box.Min.X && p.X <= box.Max.X && p.Y >= box.Min.Y && p.Y <= box.Max.Y && p.Z >= box.Min.Z && p.Z <= box.Max.Z;
}
