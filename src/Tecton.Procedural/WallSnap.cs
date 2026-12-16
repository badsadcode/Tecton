using System.Numerics;

namespace Tecton.Procedural;

/// <summary>
/// Puts a piece of furniture against a wall (DECISIONS T31): its back flush with the wall's face, its front into the
/// room, slid along the wall to stay clear of doorways and inside the room. Works on the floor plan alone (rooms are
/// rectangles in the interior's frame, so every wall runs along one of its axes), fast enough to run while dragging.
/// </summary>
public static class WallSnap
{
    private const float Partition = 0.07f;   // half a wall between rooms (BadBuilding's)
    private const float DoorMargin = 0.1f;

    /// <summary>A wall face of a room, in the frame: along u (v = <see cref="Line"/>) or along v (u = Line), from
    /// <see cref="From"/> to <see cref="To"/>, and the way into the room.</summary>
    public readonly record struct Face(bool AlongU, float Line, float From, float To, Vector2 Inward);

    /// <summary>
    /// Where a piece <paramref name="width"/> × <paramref name="depth"/> centred at <paramref name="centre"/> (project
    /// space) stands against a wall of the room it is in on a storey: its new centre and the way its front faces
    /// (project space). With <paramref name="within"/>, only a wall its back is that close to already (dragging);
    /// without, the nearest one (a button). Null: no room there, no wall near enough, or no wall it fits along.
    /// </summary>
    public static (Vector2 Centre, Vector2 Facing)? Snap(InteriorPlan plan, int storey, Vector2 centre, float width, float depth, float? within, string? self = null,
        IReadOnlyList<Vector2>? footprint = null)
    {
        var c = plan.ToFrame(centre);
        var corners = footprint?.Select(plan.ToFrame).ToList();
        var room = plan.Rooms.FirstOrDefault(r => r.Storey == storey && r.FrameRects.Any(q => Inside(q, c)));
        if (room == null) return null;
        (Vector2 Centre, Vector2 Facing, float Score)? best = null;
        foreach (var f in Faces(plan, room))
        {
            // how far the piece's back is from this face, as it stands now (its back towards the wall)
            var across = f.AlongU ? c.Y : c.X;
            // how far it is from this wall now: its nearest corner as it stands, else its back as if turned to it
            var gap = corners != null
                ? corners.Min(k => MathF.Abs((f.AlongU ? k.Y : k.X) - f.Line))
                : MathF.Abs(MathF.Abs(across - f.Line) - depth / 2);
            if (within is { } w && gap > w) continue;
            // facing the room: is the piece on the room side of this face at all?
            if ((across - f.Line) * (f.AlongU ? f.Inward.Y : f.Inward.X) < -0.05f) continue;
            if (Along(plan, room, f, f.AlongU ? c.X : c.Y, width, depth, self) is not { } along) continue;
            var score = gap + MathF.Abs(along - (f.AlongU ? c.X : c.Y)) * 0.5f;   // a little slide costs less than another wall
            if (best is { } b && b.Score <= score) continue;
            var at = f.AlongU ? new Vector2(along, f.Line) : new Vector2(f.Line, along);
            at += f.Inward * (depth / 2);
            best = (plan.FromFrame(at), Vector2.Normalize(plan.FrameU * f.Inward.X + plan.FrameIn * f.Inward.Y), score);
        }
        return best is { } r ? (r.Centre, r.Facing) : null;
    }

    /// <summary>Where along a face the piece's middle can go nearest <paramref name="want"/>: inside the face, clear of
    /// its doorways and of the furniture already along it (in the strip the piece would stand in); null when it doesn't
    /// fit anywhere.</summary>
    private static float? Along(InteriorPlan plan, PlanRoom room, Face f, float want, float width, float depth, string? self)
    {
        float lo = f.From + width / 2, hi = f.To - width / 2;
        if (lo > hi + 1e-4f) return null;
        // doorways in this wall: the stretches the piece mustn't stand across
        var blocked = new List<(float A, float B)>();
        foreach (var d in plan.Doors.Where(d => d.Storey == room.Storey && (d.From == room.Id || d.To == room.Id)))
        {
            var p = plan.ToFrame(d.Position);
            var n = new Vector2(Vector2.Dot(d.Normal, plan.FrameU), Vector2.Dot(d.Normal, plan.FrameIn));
            var wallAlongU = MathF.Abs(n.Y) > MathF.Abs(n.X);   // passed along v: the wall runs along u
            if (wallAlongU != f.AlongU) continue;
            var line = f.AlongU ? p.Y : p.X;
            if (MathF.Abs(line - f.Line) > 0.25f) continue;
            var at = f.AlongU ? p.X : p.Y;
            blocked.Add((at - d.Width / 2 - DoorMargin - width / 2, at + d.Width / 2 + DoorMargin + width / 2));
        }
        // furniture in the strip along the wall the piece would stand in (rugs lie flat: they don't count)
        var inward = f.AlongU ? f.Inward.Y : f.Inward.X;
        foreach (var it in plan.Furniture.Where(x => x.Storey == room.Storey && x.Id != self && x.Kind != "rug"))
        {
            var q = it.Quad.Select(plan.ToFrame).ToList();
            float a0 = q.Min(p => f.AlongU ? p.X : p.Y), a1 = q.Max(p => f.AlongU ? p.X : p.Y);
            float c0 = q.Min(p => f.AlongU ? p.Y : p.X), c1 = q.Max(p => f.AlongU ? p.Y : p.X);
            float s0 = MathF.Min(f.Line, f.Line + inward * depth), s1 = MathF.Max(f.Line, f.Line + inward * depth);
            if (c1 <= s0 + 0.01f || c0 >= s1 - 0.01f) continue;   // not in the strip
            blocked.Add((a0 - width / 2 - 0.02f, a1 + width / 2 + 0.02f));
        }
        // the nearest spot to the wish that nothing takes: the wish itself, or just beside a doorway or a piece
        var candidates = new List<float> { Math.Clamp(want, lo, hi) };
        foreach (var (a, b) in blocked) { candidates.Add(a); candidates.Add(b); }
        return candidates.Where(x => x >= lo - 1e-4f && x <= hi + 1e-4f && blocked.All(bk => x <= bk.A + 1e-4f || x >= bk.B - 1e-4f))
            .OrderBy(x => MathF.Abs(x - want)).Cast<float?>().FirstOrDefault();
    }

    /// <summary>A room's wall faces: each edge of its rectangles that another of its rectangles doesn't continue
    /// across, pulled in to the wall's face (half a partition where another room is behind it; outer walls already
    /// stand at the room's edge).</summary>
    public static IEnumerable<Face> Faces(InteriorPlan plan, PlanRoom room)
    {
        var others = plan.Rooms.Where(r => r.Storey == room.Storey && r.Id != room.Id).SelectMany(r => r.FrameRects).ToList();
        foreach (var q in room.FrameRects)
        {
            // (along u?, line, from, to, inward, a point just outside the middle of the edge)
            var edges = new (bool AlongU, float Line, float From, float To, Vector2 In, Vector2 Out)[]
            {
                (true, q.Min.Y, q.Min.X, q.Max.X, new(0, 1), new((q.Min.X + q.Max.X) / 2, q.Min.Y - 0.1f)),
                (true, q.Max.Y, q.Min.X, q.Max.X, new(0, -1), new((q.Min.X + q.Max.X) / 2, q.Max.Y + 0.1f)),
                (false, q.Min.X, q.Min.Y, q.Max.Y, new(1, 0), new(q.Min.X - 0.1f, (q.Min.Y + q.Max.Y) / 2)),
                (false, q.Max.X, q.Min.Y, q.Max.Y, new(-1, 0), new(q.Max.X + 0.1f, (q.Min.Y + q.Max.Y) / 2)),
            };
            foreach (var e in edges)
            {
                if (room.FrameRects.Any(o => !o.Equals(q) && Inside(o, e.Out))) continue;   // the room goes on: no wall
                var behind = others.Any(o => Inside(o, e.Out));
                var inset = behind ? Partition : 0;
                yield return new Face(e.AlongU, e.Line + (e.AlongU ? e.In.Y : e.In.X) * inset, e.From + Partition, e.To - Partition, e.In);
            }
        }
    }

    private static bool Inside((Vector2 Min, Vector2 Max) q, Vector2 p) => p.X > q.Min.X && p.X < q.Max.X && p.Y > q.Min.Y && p.Y < q.Max.Y;
}
