using System.Numerics;
using BadBuilding.Geometry;
using BadBuilding.Model;

namespace BadBuilding.Generation;

/// <summary>
/// Abandonment (D46): <see cref="BuildingRequest.Decay"/> 0 (kept) .. 1 (long abandoned), applied to a finished
/// exterior, seeded per building. Window panes break (a dark void with shards left in the corners) and some are boarded
/// over; doors go missing or are boarded; roofs fall in (jagged holes, a few rafters left across them, recorded as
/// <c>roof_hole</c> markers so the interior opens its ceiling and heaps rubble under them); every material darkens
/// and dulls. It works on what the styles drew, by role ("glass", "balcony_door", "door" infill quads at the back of
/// the openings; the "roof" module), so it applies to every style.
/// </summary>
public static class Decay
{
    public const string Void = "void", Boards = "boards_old", Rafter = "rafter", Shard = "shard";

    public static void Apply(BuildingGenerator.Context c)
    {
        float d = Math.Clamp(c.Request.Decay, 0f, 1f);
        if (d <= 0.001f) return;
        var b = c.Building;
        var rng = Rng.Stream(c.Request.Seed, "decay");
        Materials(b, d);
        foreach (var m in b.Modules.Where(m => m.Type == "wall").ToList()) Openings(b, m, d, rng);
        if (d >= 0.35f) Roof(c, d, rng);
        b.Report.Metrics["decay"] = d;
    }

    /// <summary>Everything grimier: darker and duller with decay; glass loses its shine.</summary>
    private static void Materials(Building b, float d)
    {
        var stain = new Vector3(0.24f, 0.22f, 0.19f);
        if (b.Materials.TryGetValue("glass", out var g)) b.Materials[Shard] = g with { Role = Shard };
        foreach (var (role, m) in b.Materials.ToList())
        {
            float k = d * (role is "glass" or "balcony_door" or Shard ? 0.2f : 0.55f);
            b.Materials[role] = m with { Color = Vector3.Lerp(m.Color, stain * (m.Color.X + m.Color.Y + m.Color.Z) / 1.2f, k), Roughness = MathF.Min(1, m.Roughness + d * 0.25f) };
        }
        b.Materials[Void] = new MaterialDef(Void, new Vector3(0.015f, 0.014f, 0.013f), 1f, 0f);
        b.Materials[Boards] = new MaterialDef(Boards, new Vector3(0.28f, 0.23f, 0.17f), 0.95f, 0f);
        b.Materials[Rafter] = new MaterialDef(Rafter, new Vector3(0.22f, 0.17f, 0.12f), 0.9f, 0f);
        b.Materials.TryAdd("rubble", new MaterialDef("rubble", new Vector3(0.36f, 0.33f, 0.3f), 1f, 0f));
    }

    /// <summary>The panes and doors of one wall module: each infill quad broken, boarded or left by chance.</summary>
    private static void Openings(Building b, Module module, float d, Rng rng)
    {
        var mesh = module.Mesh;
        foreach (var role in new[] { "glass", "balcony_door", "door" })
        {
            if (!mesh.Groups.TryGetValue(role, out var idx)) continue;
            // quads: a fan from their first vertex (Kit.WallWithOpening's infill); their two triangles share the smallest index
            var quads = new SortedDictionary<int, List<int>>();
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                int k = Math.Min(idx[t], Math.Min(idx[t + 1], idx[t + 2]));
                if (!quads.TryGetValue(k, out var l)) quads[k] = l = [];
                l.AddRange([idx[t], idx[t + 1], idx[t + 2]]);
            }
            var keep = new List<int>();
            foreach (var (_, tris) in quads)
            {
                var pts = tris.Select(i => mesh.Positions[i]).ToList();
                var n = mesh.Normals[tris[0]];
                var min = pts.Aggregate(Vector3.Min); var max = pts.Aggregate(Vector3.Max);
                bool door = role == "door";
                float roll = (float)rng.NextDouble();
                float broken = door ? d * 0.6f : d * 0.85f, boarded = d * (door ? 0.35f : 0.25f);
                if (MathF.Abs(n.Y) > 0.3f || roll >= broken + boarded) { keep.AddRange(tris); continue; }
                // the opening's own axes: along it (horizontal), up, out
                var outN = Vector3.Normalize(n with { Y = 0 });
                var along = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, outN));
                float a0 = pts.Min(p => Vector3.Dot(p, along)), a1 = pts.Max(p => Vector3.Dot(p, along));
                float y0 = min.Y, y1 = max.Y, w = Vector3.Dot(pts[0], outN);
                Vector3 P(float a, float y, float o) => along * a + outN * (w + o) + Vector3.UnitY * y;
                // the dark beyond, a little behind where the pane was
                mesh.AddQuad(Void, P(a0, y0, -0.02f), P(a1, y0, -0.02f), P(a1, y1, -0.02f), P(a0, y1, -0.02f), outN);
                if (!door)
                {
                    // shards left in two corners
                    float sw = (a1 - a0) * rng.Range(0.15f, 0.35f), sh = (y1 - y0) * rng.Range(0.2f, 0.45f);
                    mesh.AddPolygon(Shard, [P(a0, y0, 0), P(a0 + sw, y0, 0), P(a0, y0 + sh, 0)], outN);
                    mesh.AddPolygon(Shard, [P(a1, y1, 0), P(a1 - sw * 0.7f, y1, 0), P(a1, y1 - sh * 0.8f, 0)], outN);
                }
                if (roll >= broken)
                {
                    // boarded over: planks across the opening, nailed on the facade in front of it
                    int planks = Math.Max(2, (int)MathF.Round((y1 - y0) / 0.32f));
                    for (int p = 0; p < planks; p++)
                    {
                        if ((float)rng.NextDouble() < 0.25f) continue;   // one fallen off
                        float yc = y0 + (p + 0.5f) * (y1 - y0) / planks + rng.Range(-0.04f, 0.04f);
                        float tilt = rng.Range(-0.12f, 0.12f);
                        Plank(mesh, P(a0 - 0.12f, yc - tilt, 0.24f), P(a1 + 0.12f, yc + tilt, 0.24f), outN, 0.2f, 0.025f);
                    }
                }
            }
            mesh.Groups[role] = keep;
        }
    }

    /// <summary>A plank from <paramref name="a"/> to <paramref name="b"/>, <paramref name="width"/> tall, lying flat
    /// against a wall facing <paramref name="outN"/>.</summary>
    private static void Plank(Mesh m, Vector3 a, Vector3 b, Vector3 outN, float width, float thick)
    {
        var dir = Vector3.Normalize(b - a);
        var up = Vector3.Normalize(Vector3.Cross(outN, dir)) * (width * 0.5f);
        var o = outN * thick;
        Vector3[] c = [a - up, b - up, b + up, a + up];
        m.AddQuad(Boards, c[0] + o, c[1] + o, c[2] + o, c[3] + o, outN);
        m.AddQuad(Boards, c[0] + o, c[3] + o, c[3], c[0], -dir);
        m.AddQuad(Boards, c[1], c[2], c[2] + o, c[1] + o, dir);
        m.AddQuad(Boards, c[3], c[2], c[2] + o, c[3] + o, Vector3.Normalize(up));
        m.AddQuad(Boards, c[0] + o, c[1] + o, c[1], c[0], -Vector3.Normalize(up));
    }

    /// <summary>Holes fallen in the roof: up to three, bigger with decay; every roof triangle near one is cut into
    /// pieces ~0.75 m across and those inside a ragged circle dropped; a few rafters survive across the hole.</summary>
    private static void Roof(BuildingGenerator.Context c, float d, Rng rng)
    {
        var b = c.Building;
        var roof = b.Modules.FirstOrDefault(m => m.Type == "roof");
        if (roof == null || !roof.Mesh.Groups.TryGetValue("roof", out var top) || top.Count == 0) return;
        var mesh = roof.Mesh;
        // where the roof's upper surface is: candidate centres on its triangles, sloping ones preferred
        var tris = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        for (int t = 0; t + 2 < top.Count; t += 3) tris.Add((mesh.Positions[top[t]], mesh.Positions[top[t + 1]], mesh.Positions[top[t + 2]]));
        float area = tris.Sum(t => Vector3.Cross(t.B - t.A, t.C - t.A).Length() * 0.5f);
        if (area < 12f) return;
        int holes = Math.Clamp((int)MathF.Round(d * 3 * rng.Range(0.5f, 1.2f)), 1, 3);
        var centres = new List<(Vector3 C, float R, Vector3 N)>();
        for (int h = 0; h < holes * 4 && centres.Count < holes; h++)
        {
            var t = tris[rng.Int(0, tris.Count - 1)];
            float u = (float)rng.NextDouble(), v = (float)rng.NextDouble();
            if (u + v > 1) { u = 1 - u; v = 1 - v; }
            var p = t.A + (t.B - t.A) * u + (t.C - t.A) * v;
            var n = Vector3.Normalize(Vector3.Cross(t.B - t.A, t.C - t.A));
            if (n.Y < 0) n = -n;
            float r = rng.Range(0.7f, 1.0f + 1.4f * d);
            // keep clear of the roof's edges (a hole at the eaves reads as a broken model, not a fallen roof)
            // the slope's outline: edges of its triangles not shared by two of them (a quad's diagonal is inside)
            var edges = tris.Where(o => MathF.Abs(Vector3.Dot(Vector3.Normalize(Vector3.Cross(o.B - o.A, o.C - o.A)), n)) > 0.99f)
                            .SelectMany(o => new[] { (o.A, o.B), (o.B, o.C), (o.C, o.A) }).ToList();
            bool Same((Vector3, Vector3) x, (Vector3, Vector3) y) =>
                Vector3.Distance(x.Item1, y.Item1) < 0.01f && Vector3.Distance(x.Item2, y.Item2) < 0.01f
                || Vector3.Distance(x.Item1, y.Item2) < 0.01f && Vector3.Distance(x.Item2, y.Item1) < 0.01f;
            var outline = edges.Where(e => edges.Count(o => Same(o, e)) == 1).ToList();
            if (outline.Count == 0) continue;
            float edge = outline.Min(e => DistanceToSegment(p, e.Item1, e.Item2));
            if (edge < r + 0.6f || centres.Any(o => Vector3.Distance(o.C, p) < o.R + r + 1f)) continue;
            centres.Add((p, r, n));
        }
        if (centres.Count == 0) return;
        float Ragged(Vector3 p, (Vector3 C, float R, Vector3 N) h)
        {
            var dlt = p - h.C;
            float ang = MathF.Atan2(dlt.Z, dlt.X);
            return h.R * (0.8f + 0.15f * MathF.Sin(ang * 3 + h.C.X) + 0.1f * MathF.Sin(ang * 7 + h.C.Z));
        }
        bool Inside(Vector3 p) => centres.Any(h => Vector3.Distance(p, h.C) < Ragged(p, h));
        // every group of the roof module near a hole (the upper surface, its underside, battens...): cut and drop
        foreach (var (role, idx) in mesh.Groups.ToList())
        {
            var keep = new List<int>();
            var cut = new List<(Vector3, Vector3, Vector3, Vector3 N)>();
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                var (a, bb, cc) = (mesh.Positions[idx[t]], mesh.Positions[idx[t + 1]], mesh.Positions[idx[t + 2]]);
                var mid = (a + bb + cc) / 3;
                float reach = MathF.Max(Vector3.Distance(a, mid), MathF.Max(Vector3.Distance(bb, mid), Vector3.Distance(cc, mid)));
                if (!centres.Any(h => Vector3.Distance(mid, h.C) < h.R * 1.3f + reach)) { keep.AddRange([idx[t], idx[t + 1], idx[t + 2]]); continue; }
                cut.Add((a, bb, cc, mesh.Normals[idx[t]]));
            }
            if (cut.Count == 0) continue;
            mesh.Groups[role] = keep;
            foreach (var (a, bb, cc, n) in cut)
                foreach (var (p, q, r) in Subdivide(a, bb, cc, 0.75f, centres.Select(h => (h.C, h.R * 1.15f)).ToList()))
                    if (!Inside((p + q + r) / 3)) mesh.AddPolygon(role, [p, q, r], n);
        }
        // rafters left across each hole, running down the slope; and the record for the interior
        int ri = 0;
        foreach (var h in centres)
        {
            var down = Vector3.Normalize(new Vector3(h.N.X, 0, h.N.Z) is var hz && hz.LengthSquared() > 1e-4f ? hz : Vector3.UnitX);
            var slope = Vector3.Normalize(down - h.N * Vector3.Dot(down, h.N));     // down the roof's plane
            var across = Vector3.Normalize(Vector3.Cross(h.N, slope));
            for (float o = -h.R * 0.6f; o <= h.R * 0.6f; o += 0.6f)
            {
                if ((float)rng.NextDouble() < 0.35f) continue;
                var start = h.C + across * o - slope * (h.R + 0.3f) - h.N * 0.12f;
                var end = h.C + across * o + slope * (h.R * rng.Range(0.3f, 1.2f)) - h.N * 0.12f;
                Plank(mesh, start, end, -across, 0.12f, 0.08f);
            }
            b.Markers.Add(new Marker($"{b.Request.Id}.roof_hole.{ri++}", "roof_hole", h.C, h.N, new Vector2(h.R, h.R)));
        }
    }

    /// <summary>Splits a triangle into pieces of at most <paramref name="max"/>, but only where it overlaps one of the
    /// <paramref name="near"/> circles (centre, radius): far from a hole it stays whole (a big hall's roof would
    /// otherwise turn into tens of thousands of triangles).</summary>
    private static IEnumerable<(Vector3, Vector3, Vector3)> Subdivide(Vector3 a, Vector3 b, Vector3 c, float max, IReadOnlyList<(Vector3 C, float R)> near)
    {
        var mid = (a + b + c) / 3;
        float reach = MathF.Max(Vector3.Distance(a, mid), MathF.Max(Vector3.Distance(b, mid), Vector3.Distance(c, mid)));
        float l = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
        if (l <= max || !near.Any(h => Vector3.Distance(mid, h.C) < h.R + reach)) { yield return (a, b, c); yield break; }
        var ab = (a + b) / 2; var bc = (b + c) / 2; var ca = (c + a) / 2;
        foreach (var t in Subdivide(a, ab, ca, max, near)) yield return t;
        foreach (var t in Subdivide(ab, b, bc, max, near)) yield return t;
        foreach (var t in Subdivide(ca, bc, c, max, near)) yield return t;
        foreach (var t in Subdivide(ab, bc, ca, max, near)) yield return t;
    }

    private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector3.Dot(p - a, ab) / MathF.Max(ab.LengthSquared(), 1e-9f), 0, 1);
        return Vector3.Distance(p, a + ab * t);
    }
}
