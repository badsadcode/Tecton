using System.Numerics;
using Tecton.Model;

namespace Tecton.Geometry;

/// <summary>Small plan (x, z) geometry the model and its validation need. Generators bring their own.</summary>
public static class Plan
{
    /// <summary>Applies a transform to a plan point: turn about the origin, then move.</summary>
    public static Vector2 Apply(Transform t, Vector2 p)
    {
        if (t.Rotation != 0)
        {
            // +Rotation turns +X towards -Z (counter-clockwise from above with +Z south).
            var a = t.Rotation * MathF.PI / 180f;
            var (s, c) = MathF.SinCos(a);
            p = new Vector2(p.X * c + p.Y * s, -p.X * s + p.Y * c);
        }
        return p + new Vector2(t.Position.X, t.Position.Z);
    }

    /// <summary>Undoes <see cref="Apply"/>: move back, then turn back.</summary>
    public static Vector2 Inverse(Transform t, Vector2 p)
    {
        p -= new Vector2(t.Position.X, t.Position.Z);
        if (t.Rotation == 0) return p;
        var a = -t.Rotation * MathF.PI / 180f;
        var (s, c) = MathF.SinCos(a);
        return new Vector2(p.X * c + p.Y * s, -p.X * s + p.Y * c);
    }

    /// <summary>Shoelace area in plan; the sign depends on winding.</summary>
    public static float SignedArea(IReadOnlyList<Vector2> ring)
    {
        double a = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            a += (double)ring[j].X * ring[i].Y - (double)ring[i].X * ring[j].Y;
        return (float)(a / 2);
    }

    public static float Area(IReadOnlyList<Vector2> ring) => MathF.Abs(SignedArea(ring));

    /// <summary>True when two non-adjacent edges of the ring cross or touch.</summary>
    public static bool SelfIntersects(IReadOnlyList<Vector2> ring)
    {
        var n = ring.Count;
        for (var i = 0; i < n; i++)
        for (var j = i + 1; j < n; j++)
        {
            if (j == i + 1 || (i == 0 && j == n - 1)) continue;
            if (SegmentsIntersect(ring[i], ring[(i + 1) % n], ring[j], ring[(j + 1) % n])) return true;
        }
        return false;
    }

    public static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
    {
        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
        float d1 = Cross(q2 - q1, p1 - q1), d2 = Cross(q2 - q1, p2 - q1);
        float d3 = Cross(p2 - p1, q1 - p1), d4 = Cross(p2 - p1, q2 - p1);
        if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return true;
        static bool On(Vector2 a, Vector2 b, Vector2 p, float d) =>
            MathF.Abs(d) < 1e-6f && p.X >= MathF.Min(a.X, b.X) - 1e-6f && p.X <= MathF.Max(a.X, b.X) + 1e-6f
                                 && p.Y >= MathF.Min(a.Y, b.Y) - 1e-6f && p.Y <= MathF.Max(a.Y, b.Y) + 1e-6f;
        return On(q1, q2, p1, d1) || On(q1, q2, p2, d2) || On(p1, p2, q1, d3) || On(p1, p2, q2, d4);
    }

    /// <summary>A w × d rectangle centred on the origin, counter-clockwise from above.</summary>
    public static List<Vector2> Rectangle(float w, float d) =>
        [new(-w / 2, d / 2), new(w / 2, d / 2), new(w / 2, -d / 2), new(-w / 2, -d / 2)];
}
