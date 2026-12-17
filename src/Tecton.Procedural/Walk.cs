using System.Numerics;
using Tecton.Model;

namespace Tecton.Procedural;

/// <summary>A solid box in project space (BadBuilding's colliders, moved where the building stands): its centre, half
/// sizes along its own three axes. Upright boxes are walls, slabs and furniture; tilted ones are stair flights and
/// ramps (they are walked on, never walked into).</summary>
public readonly record struct WalkBox(Vector3 Centre, Vector3 Half, Vector3 X, Vector3 Y, Vector3 Z)
{
    public bool Upright => Y.Y > 0.999f;

    public static WalkBox From(BadBuilding.Interior.Collider c, Matrix4x4 toProject)
    {
        var x = Vector3.Normalize(Vector3.TransformNormal(c.AxisX, toProject));
        var y = Vector3.Normalize(Vector3.TransformNormal(c.AxisY, toProject));
        return new WalkBox(Vector3.Transform(c.Centre, toProject), c.Half, x, y, Vector3.Cross(x, y));
    }

    /// <summary>Where a ray going straight down from <paramref name="from"/> first meets the box (its height), or null.</summary>
    public float? TopBelow(Vector3 from)
    {
        // slab test in the box's own axes
        var d = from - Centre;
        float tMin = 0, tMax = float.MaxValue;
        Span<Vector3> axes = [X, Y, Z];
        Span<float> half = [Half.X, Half.Y, Half.Z];
        for (var i = 0; i < 3; i++)
        {
            var o = Vector3.Dot(d, axes[i]);
            var dir = -axes[i].Y;   // the ray goes along -Y
            if (MathF.Abs(dir) < 1e-6f) { if (MathF.Abs(o) > half[i]) return null; continue; }
            float t0 = (-half[i] - o) / dir, t1 = (half[i] - o) / dir;
            if (t0 > t1) (t0, t1) = (t1, t0);
            tMin = MathF.Max(tMin, t0); tMax = MathF.Min(tMax, t1);
            if (tMin > tMax) return null;
        }
        return tMin > 0 ? from.Y - tMin : null;   // starting inside it: not something to stand on
    }

    /// <summary>The lowest and highest point of an upright box.</summary>
    public (float Low, float High) Span => (Centre.Y - Half.Y, Centre.Y + Half.Y);
}

/// <summary>Everything a walker can bump into or stand on: the interiors' colliders, buildings without an interior as
/// solid blocks, and the ground (the terrain, or the project's zero height).</summary>
public sealed class WalkWorld
{
    public List<WalkBox> Boxes { get; } = [];
    /// <summary>What's solid of the buildings, project space, from the ground to the roof: a building without an
    /// interior whole, one with an interior where the interior isn't (a courtyard tenement's closed wings, D52); never
    /// its yards.</summary>
    public List<SolidBlock> Blocks { get; } = [];
    /// <summary>Front doors: where they are (the sill, project space) and which way is out; <c>Main</c> false for a
    /// shop's door.</summary>
    public List<(Vector3 Position, Vector2 Out, string Building, bool Main)> Doors { get; } = [];
    public Func<Vector2, float?> Ground { get; init; } = _ => null;
    /// <summary>Door leaves (T30): solid at whatever angle they stand at (<see cref="AngleOf"/>).</summary>
    public List<DoorLeaf> Leaves { get; } = [];
    public Func<DoorLeaf, float> AngleOf { get; set; } = l => l.Default;

    /// <summary>Every solid box: the colliders, and the door leaves where they stand now.</summary>
    public IEnumerable<WalkBox> Solid => Boxes.Concat(Leaves.Select(l => l.Box(AngleOf(l))));

    public static WalkWorld From(Project p, IEnumerable<SceneMesh> meshes)
    {
        var w = new WalkWorld { Ground = p.GroundSampler() };
        foreach (var m in meshes)
        {
            // a fence (T57): its boxes, nothing else
            if (p.Find(m.NodeId) is FenceNode fence) { if (Bridge.Shown(p, fence)) w.Boxes.AddRange(m.Colliders); continue; }
            if (p.Find(m.NodeId) is not BuildingNode b || !Bridge.Shown(p, b) || m.Vertices.Length == 0) continue;
            var toProject = p.ToProjectSpace(b);
            var yards = b.Footprint.Holes.Select(h => h.Select(toProject).ToArray()).ToList();
            if (m.Colliders.Count > 0)
            {
                w.Boxes.AddRange(m.Colliders);
                w.Leaves.AddRange(m.Leaves);
                for (var i = 0; i < m.Doors.Count; i++) w.Doors.Add((m.Doors[i].Position, m.Doors[i].Out, b.Id, i < m.MainDoors));
                // the rest of the building, where no interior is, is solid (its colliders close the interior's own walls)
                w.Blocks.Add(new SolidBlock([.. b.Footprint.Outer.Select(toProject)], [.. yards, .. m.Sections], m.Min.Y, m.Max.Y));
            }
            else w.Blocks.Add(new SolidBlock([.. b.Footprint.Outer.Select(toProject)], yards, m.Min.Y, m.Max.Y));
        }
        return w;
    }

    /// <summary>The height a walker standing at <paramref name="at"/> stands on, looking no higher than
    /// <paramref name="reach"/>: the top of the highest box below that, or the ground.</summary>
    public float FloorAt(Vector2 at, float reach)
    {
        var best = Ground(at) ?? 0;
        var from = new Vector3(at.X, reach, at.Y);
        foreach (var b in Boxes)
            if (b.TopBelow(from) is { } y && y > best) best = y;
        foreach (var block in Blocks)
            if (block.High <= reach && block.Contains(at)) best = MathF.Max(best, block.High);
        return best;
    }
}

/// <summary>A solid piece of a building for walking (T34, D52): its outline less its openings (yards, and the parts an
/// interior fills), between two heights.</summary>
public sealed record SolidBlock(Vector2[] Outline, List<Vector2[]> Openings, float Low, float High)
{
    public bool Contains(Vector2 p) => Geometry.Plan.Contains(Outline, p) && !Openings.Any(o => Geometry.Plan.Contains(o, p));

    /// <summary>The nearest point of its walls: edges with solid building on one side and open space on the other
    /// (where an interior meets a yard, both sides are open: no wall there).</summary>
    public (Vector2 Point, float Dist) Nearest(Vector2 p)
    {
        var best = (Point: p, Dist: float.MaxValue);
        foreach (var ring in Openings.Prepend(Outline))
            for (var i = 0; i < ring.Length; i++)
            {
                Vector2 a = ring[i], b = ring[(i + 1) % ring.Length], ab = b - a;
                if (ab.LengthSquared() < 1e-9f) continue;
                var t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
                var q = a + ab * t;
                var d = Vector2.Distance(p, q);
                if (d >= best.Dist) continue;
                var n = Vector2.Normalize(new Vector2(-ab.Y, ab.X)) * 0.02f;
                if (Contains(q + n) == Contains(q - n)) continue;
                best = (q, d);
            }
        return best;
    }
}

/// <summary>
/// Someone walking around at eye level (DECISIONS T28): a 25 cm radius, 1.6 m eyes, steps up to 35 cm (stairs, a
/// kerb), falls down anything higher. Walls and furniture push back; nothing is walked through. Headings follow the
/// camera's yaw (0 looks north).
/// </summary>
public sealed class Walker
{
    public const float Radius = 0.25f, EyeHeight = 1.6f, StepUp = 0.35f, Speed = 1.4f, RunSpeed = 3.5f;
    /// <summary>Feet, project space.</summary>
    public Vector3 Feet;
    /// <summary>Degrees, as <see cref="Camera.Yaw"/>: 0 looks north (-Z), 90 looks west.</summary>
    public float Heading;
    /// <summary>Degrees above the horizon the eyes look.</summary>
    public float LookUp;
    private float _fall;

    public Vector3 Eye => Feet + new Vector3(0, EyeHeight, 0);
    public Vector2 Forward { get { var h = Heading * MathF.PI / 180; return new Vector2(-MathF.Sin(h), -MathF.Cos(h)); } }
    public Vector2 Right => new(-Forward.Y, Forward.X);

    public void Look(float dHeading, float dUp)
    {
        Heading = ((Heading + dHeading) % 360 + 360) % 360;
        LookUp = Math.Clamp(LookUp + dUp, -85, 85);
    }

    /// <summary>Stands somewhere: on whatever is under that spot.</summary>
    public void Place(WalkWorld w, Vector2 at, float? reach = null)
    {
        Feet = new Vector3(at.X, w.FloorAt(at, reach ?? 1e5f), at.Y);
        _fall = 0;
    }

    /// <summary>Stands outside a front door, a few steps away, looking at it.</summary>
    public void AtDoor(WalkWorld w, Vector3 door, Vector2 @out)
    {
        var at = new Vector2(door.X, door.Z) + @out * 4f;
        Place(w, at, door.Y + 0.3f);
        Face(-@out);
        LookUp = 5;
    }

    /// <summary>Turns to look along a direction on the ground.</summary>
    public void Face(Vector2 dir) => Heading = ((MathF.Atan2(-dir.X, -dir.Y) * 180 / MathF.PI) % 360 + 360) % 360;

    /// <summary>One frame: <paramref name="move"/> is (right, forward), each -1..1.</summary>
    public void Step(WalkWorld w, Vector2 move, float dt, bool run)
    {
        dt = Math.Clamp(dt, 0, 0.1f);
        if (move.LengthSquared() > 1) move = Vector2.Normalize(move);
        var d = (Right * move.X + Forward * move.Y) * (run ? RunSpeed : Speed) * dt;
        var steps = Math.Max(1, (int)MathF.Ceiling(d.Length() / 0.08f));
        for (var i = 0; i < steps; i++)
        {
            var next = new Vector2(Feet.X, Feet.Z) + d / steps;
            next = PushOut(w, next);
            var floor = w.FloorAt(next, Feet.Y + StepUp);
            Feet = new Vector3(next.X, MathF.Max(Feet.Y, floor), next.Y);
        }
        // fall to what's below
        var under = w.FloorAt(new Vector2(Feet.X, Feet.Z), Feet.Y + 0.05f);
        if (Feet.Y > under + 0.001f)
        {
            _fall += 9.81f * dt;
            Feet.Y = MathF.Max(under, Feet.Y - _fall * dt);
        }
        else { Feet.Y = MathF.Max(Feet.Y, under); _fall = 0; }
    }

    /// <summary>Moves a spot out of every wall, piece of furniture and solid building it overlaps (a few passes, so
    /// corners work).</summary>
    private Vector2 PushOut(WalkWorld w, Vector2 at)
    {
        float low = Feet.Y + StepUp, high = Feet.Y + 1.5f;
        for (var pass = 0; pass < 4; pass++)
        {
            var moved = false;
            foreach (var b in w.Solid)
            {
                if (!b.Upright) continue;
                var (bl, bh) = b.Span;
                if (bh <= low || bl >= high) continue;
                // the box's footprint in its own x and z axes
                var rel = new Vector2(at.X - b.Centre.X, at.Y - b.Centre.Z);
                Vector2 ax = new(b.X.X, b.X.Z), az = new(b.Z.X, b.Z.Z);
                float u = Vector2.Dot(rel, ax), v = Vector2.Dot(rel, az);
                float cu = Math.Clamp(u, -b.Half.X, b.Half.X), cv = Math.Clamp(v, -b.Half.Z, b.Half.Z);
                float du = u - cu, dv = v - cv;
                var dist = MathF.Sqrt(du * du + dv * dv);
                if (dist >= Radius) continue;
                if (dist > 1e-5f) { var k = (Radius - dist) / dist; u += du * k; v += dv * k; }
                else
                {
                    // the middle is inside: out through the nearest side
                    float pu = b.Half.X - MathF.Abs(u), pv = b.Half.Z - MathF.Abs(v);
                    if (pu < pv) u = MathF.Sign(u == 0 ? 1 : u) * (b.Half.X + Radius);
                    else v = MathF.Sign(v == 0 ? 1 : v) * (b.Half.Z + Radius);
                }
                at = new Vector2(b.Centre.X, b.Centre.Z) + ax * u + az * v;
                moved = true;
            }
            foreach (var block in w.Blocks)
            {
                if (block.High <= low || block.Low >= high) continue;
                var inside = block.Contains(at);
                var (near, dist) = block.Nearest(at);
                if (!inside && dist >= Radius) continue;
                // out past the nearest wall, a radius clear of it
                var dir = inside ? near - at : at - near;
                if (dir.LengthSquared() < 1e-10f) continue;
                at = near + Vector2.Normalize(dir) * Radius;
                moved = true;
            }
            if (!moved) break;
        }
        return at;
    }

    /// <summary>The door leaf the walker is looking at, near enough to reach (2 m), or null.</summary>
    public DoorLeaf? DoorAhead(WalkWorld w)
    {
        DoorLeaf? best = null; var bestD = float.MaxValue;
        foreach (var l in w.Leaves)
        {
            // the nearest point of the leaf's opening: where it stands shut (a leaf stood open is still reached by its door)
            foreach (var a in new[] { w.AngleOf(l), 0f })
            {
                var mid = l.Middle(a);
                var to = new Vector2(mid.X - Feet.X, mid.Z - Feet.Z);
                var d = to.Length();
                if (d > 2f || MathF.Abs(mid.Y - Eye.Y) > 2.2f || d > 1e-3f && Vector2.Dot(to / d, Forward) < 0.6f) continue;
                if (d < bestD) { bestD = d; best = l; }
            }
        }
        return best;
    }

    /// <summary>A shut leaf right in front, that walking forward runs into (to push it open).</summary>
    public DoorLeaf? DoorInTheWay(WalkWorld w)
    {
        // just ahead of the walker's front: a shut leaf it is pressed against is there
        var reach = new Vector2(Feet.X, Feet.Z) + Forward * (Radius + 0.1f);
        foreach (var l in w.Leaves)
        {
            if (w.AngleOf(l) > 45) continue;
            var b = l.Box(w.AngleOf(l));
            if (Feet.Y + StepUp > b.Span.High || Feet.Y + 1.5f < b.Span.Low) continue;
            var rel = new Vector2(reach.X - b.Centre.X, reach.Y - b.Centre.Z);
            float u = Vector2.Dot(rel, new Vector2(b.X.X, b.X.Z)), v = Vector2.Dot(rel, new Vector2(b.Z.X, b.Z.Z));
            if (MathF.Abs(u) <= b.Half.X + 0.05f && MathF.Abs(v) <= b.Half.Z + 0.15f) return l;
        }
        return null;
    }

    /// <summary>Points a camera out of the walker's eyes.</summary>
    public void Aim(Camera c)
    {
        const float d = 0.5f;
        c.Orthographic = false;
        c.Yaw = Heading;
        c.Pitch = -LookUp;
        c.Distance = d;
        var f = Forward;
        var up = LookUp * MathF.PI / 180;
        c.Target = Eye + new Vector3(f.X * MathF.Cos(up), MathF.Sin(up), f.Y * MathF.Cos(up)) * d;
        c.Near = 0.05f;
    }
}
