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

    /// <summary>Even-odd point in polygon.</summary>
    public static bool Contains(IReadOnlyList<Vector2> ring, Vector2 p)
    {
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            if ((ring[i].Y > p.Y) != (ring[j].Y > p.Y) &&
                p.X < (ring[j].X - ring[i].X) * (p.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
                inside = !inside;
        return inside;
    }

    public static float DistanceToRing(IReadOnlyList<Vector2> ring, Vector2 p)
    {
        var best = float.MaxValue;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            Vector2 a = ring[j], b = ring[i], ab = b - a;
            var t = ab.LengthSquared() < 1e-12f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1);
            best = MathF.Min(best, Vector2.Distance(p, a + ab * t));
        }
        return best;
    }

    /// <summary>
    /// True when two outlines share area, not just a boundary: an edge of one properly crosses an edge of the other, or a
    /// corner (or edge midpoint) of one lies inside the other further than <paramref name="tolerance"/> from its edge.
    /// </summary>
    public static bool Overlap(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b, float tolerance = 0.05f)
    {
        static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        for (var i = 0; i < a.Count; i++)
        {
            Vector2 p1 = a[i], p2 = a[(i + 1) % a.Count];
            for (var j = 0; j < b.Count; j++)
            {
                Vector2 q1 = b[j], q2 = b[(j + 1) % b.Count];
                float d1 = Cross(q2 - q1, p1 - q1), d2 = Cross(q2 - q1, p2 - q1), d3 = Cross(p2 - p1, q1 - p1), d4 = Cross(p2 - p1, q2 - p1);
                const float e = 1e-3f;
                if (((d1 > e && d2 < -e) || (d1 < -e && d2 > e)) && ((d3 > e && d4 < -e) || (d3 < -e && d4 > e))) return true;
            }
        }
        bool Deep(IReadOnlyList<Vector2> ring, Vector2 p) => Contains(ring, p) && DistanceToRing(ring, p) > tolerance;
        for (var i = 0; i < a.Count; i++) if (Deep(b, a[i]) || Deep(b, (a[i] + a[(i + 1) % a.Count]) / 2)) return true;
        for (var i = 0; i < b.Count; i++) if (Deep(a, b[i]) || Deep(a, (b[i] + b[(i + 1) % b.Count]) / 2)) return true;
        return false;
    }

    /// <summary>A w × d rectangle centred on the origin, counter-clockwise from above.</summary>
    public static List<Vector2> Rectangle(float w, float d) =>
        [new(-w / 2, d / 2), new(w / 2, d / 2), new(w / 2, -d / 2), new(-w / 2, -d / 2)];
}
