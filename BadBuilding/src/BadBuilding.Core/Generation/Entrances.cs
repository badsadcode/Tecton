using System.Numerics;
using BadBuilding.Geometry;
using BadBuilding.Model;

namespace BadBuilding.Generation;

/// <summary>A door on a wall: which edge, how far along it (m), and whether it was mapped or inferred.</summary>
public readonly record struct DoorSite(int Edge, float U, Source Source, string Kind);

/// <summary>
/// Where the doors go. Mapped entrances (OSM entrance=* nodes) are snapped onto the nearest outer wall that can take a
/// door (not a party wall or a sliver). Without any, the style says how many it wants and they go on the best wall: the
/// longest street-facing one, else the longest open one, spread evenly and snapped to bay centres. Every courtyard also
/// gets a door on its longest wall (D7). Doors keep clear of passages.
/// </summary>
public static class Entrances
{
    public const float Snap = 3f;
    /// <summary>A stairwell reaches through to the yard when the yard wall is within this of the street door (a block's depth).</summary>
    public const float ThroughDepth = 16f;

    /// <summary>A courtyard wing (D53) needs this much depth behind its yard wall for a staircase (outer walls included).</summary>
    public const float WingDepth = 5.1f;

    /// <param name="c">The building being generated.</param>
    /// <param name="wanted">How many doors a wall wants when the map gives none.</param>
    /// <param name="bay">The style's bay width: doors are snapped to bay centres.</param>
    /// <param name="wings">A courtyard tenement (D53): every yard wall with a wing behind it gets the wing's own
    /// staircase doors, one per 13 m or so.</param>
    public static List<DoorSite> Place(BuildingGenerator.Context c, Func<WallEdge, int> wanted, float bay, bool wings = false)
    {
        var edges = c.Site.Edges;
        var doors = new List<DoorSite>();
        bool Free(int edge, float u) => !Passages.Blocks(c.Passages, edge, u, bay * 0.5f) && !doors.Any(o => o.Edge == edge && MathF.Abs(o.U - u) < 2.5f);
        foreach (var e in c.Request.Entrances)
        {
            int best = -1; float bd = Snap, bu = 0;
            for (int i = 0; i < edges.Count; i++)
            {
                var w = edges[i];
                if (w.Ring != 0 || w.Exposure is Exposure.Party or Exposure.Sliver) continue;
                var q = Polygon.ClosestOnSegment(e.Position, w.A, w.B, out float t);
                float d = Vector2.Distance(q, e.Position);
                if (d < bd) { bd = d; best = i; bu = t * w.Length; }
            }
            if (best < 0) continue;
            var we = edges[best];
            bu = Math.Clamp(bu, 1.2f, MathF.Max(1.2f, we.Length - 1.2f));
            // a mapped entrance on a passage is the passage itself
            if (!Free(best, bu)) continue;
            doors.Add(new DoorSite(best, bu, c.Request.FromOsm ? Source.Osm : Source.Request, e.Kind));
        }
        if (doors.Count == 0)
        {
            int pick = -1; float score = 0;
            for (int i = 0; i < edges.Count; i++)
            {
                var w = edges[i];
                if (w.Ring != 0 || w.Exposure is Exposure.Party or Exposure.Sliver || w.Length < 2.5f) continue;
                float s = w.Length * (w.Exposure == Exposure.Street ? 3f : 1f);
                if (s > score) { score = s; pick = i; }
            }
            if (pick >= 0)
            {
                var edge = edges[pick];
                int n = Math.Max(1, wanted(edge));
                for (int k = 0; k < n; k++) AddInBay(edge, pick, (k + 0.5f) / n);
            }
        }
        // through-staircases (Noor Q2): a stairwell whose back wall is a courtyard wall gets a door into the yard too
        foreach (var d in doors.ToList())
        {
            var w = edges[d.Edge];
            if (w.Ring != 0) continue;
            var o = w.A + w.Dir * d.U;
            int hit = -1; float best = ThroughDepth;
            for (int j = 0; j < edges.Count; j++)
                if (j != d.Edge && Passages.Ray(o, -w.Out, edges[j].A, edges[j].B) is { } t && t > 0.05f && t < best) { best = t; hit = j; }
            if (hit < 0 || edges[hit].Ring == 0 || !Passages.IsCourtyard(c, edges[hit].Ring - 1, out _)) continue;
            var he = edges[hit];
            if (Vector2.Dot(he.Out, -w.Out) < 0.9f) continue;   // the yard wall must be roughly parallel
            float hu = Vector2.Dot(o - w.Out * best - he.A, he.Dir);
            if (hu < 1.2f || hu > he.Length - 1.2f || !Free(hit, hu)) continue;
            doors.Add(new DoorSite(hit, hu, Source.Inferred, "through"));
        }
        // at least one door from every courtyard into the building: a staircase opening onto the yard
        for (int h = 0; h < c.Site.Holes.Count; h++)
        {
            if (!Passages.IsCourtyard(c, h, out _)) continue;
            if (doors.Any(d => edges[d.Edge].Ring == h + 1)) continue;
            int pick = -1; float longest = 0;
            for (int i = 0; i < edges.Count; i++)
                if (edges[i].Ring == h + 1 && edges[i].Length > longest) { longest = edges[i].Length; pick = i; }
            if (pick >= 0 && longest >= 2.5f) AddInBay(edges[pick], pick, 0.5f, "courtyard");
        }
        // the wings round a tenement's yard (D53, the oficyny): each has staircases of its own, reached from the yard.
        // Not the front house's yard wall (behind it is the street front: its staircases reach through, above), not a
        // wing too thin for a staircase, not a block so deep it isn't a wing
        if (wings)
            for (int i = 0; i < edges.Count; i++)
            {
                var w = edges[i];
                if (w.Ring == 0 || w.Length < 6f || !Passages.IsCourtyard(c, w.Ring - 1, out _) || doors.Any(d => d.Edge == i)) continue;
                var o = w.A + w.Dir * (w.Length * 0.5f);
                int hit = -1; float best = 20f;
                for (int j = 0; j < edges.Count; j++)
                    if (j != i && Passages.Ray(o, -w.Out, edges[j].A, edges[j].B) is { } t && t > 0.05f && t < best) { best = t; hit = j; }
                if (hit < 0 || best < WingDepth || edges[hit].Ring == 0 && edges[hit].Exposure == Exposure.Street) continue;
                int n = Math.Clamp((int)MathF.Round(w.Length / 13f), 1, 3);
                for (int k = 0; k < n; k++) AddInBay(w, i, (k + 0.5f) / n, "courtyard");
            }
        return doors;

        // a door in the bay at fraction f along the edge, or the nearest free bay to it
        void AddInBay(WallEdge edge, int ei, float f, string kind = "main")
        {
            int bays = Math.Max(1, (int)MathF.Round(edge.Length / bay));
            float bw = edge.Length / bays;
            int start = Math.Clamp((int)(f * bays), 0, bays - 1);
            for (int step = 0; step < bays * 2; step++)
            {
                int bi = start + (step % 2 == 0 ? step / 2 : -(step / 2 + 1));
                if (bi < 0 || bi >= bays) continue;
                float u = (bi + 0.5f) * bw;
                if (!Free(ei, u)) continue;
                doors.Add(new DoorSite(ei, u, Source.Inferred, kind));
                return;
            }
        }
    }
}
