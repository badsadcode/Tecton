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

/// <summary>Finds the leaves BadBuilding baked into a building's meshes and makes them <see cref="DoorLeaf"/>s.</summary>
internal static class DoorLeaves
{
    /// <summary>A leaf BadBuilding stood open in a doorway between rooms, where it is in building space: the same
    /// place its generator puts one (hinged at the far end of the opening, swung against the wall inside room B,
    /// 0.95 of the opening long, 4 cm thick), as the hinge, the way across the opening, the way it opens, its floor.</summary>
    public static IEnumerable<(string Id, Vector2 Hinge, Vector2 Closed, Vector2 Open, float Width, float Height, float Floor, (Vector3 Min, Vector3 Max) Baked)>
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
                        (new Vector3(lo.X, floor - 0.05f, lo.Y), new Vector3(hi.X, floor + d.Height + 0.05f, hi.Y)));
                }
    }

    public static bool Contains((Vector3 Min, Vector3 Max) box, Vector3 p) =>
        p.X >= box.Min.X && p.X <= box.Max.X && p.Y >= box.Min.Y && p.Y <= box.Max.Y && p.Z >= box.Min.Z && p.Z <= box.Max.Z;
}
