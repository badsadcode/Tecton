using Tecton.Geometry;
using Tecton.Model;

namespace Tecton.Validation;

public enum Severity { Info, Warning, Error }

/// <summary>One finding: a stable code agents can match on, the node it is about and a sentence for people.</summary>
public sealed record Issue(Severity Severity, string Code, string? NodeId, string Message);

/// <summary>
/// Checks a project's model without generating anything: ids, footprints, facts. Generation adds its own checks
/// (see Tecton.Procedural).
/// </summary>
public static class Validator
{
    /// <param name="projectFolder">Where the project file lives, to check that referenced files exist; null skips that.</param>
    public static List<Issue> Check(Project p, string? projectFolder = null)
    {
        var issues = new List<Issue>();
        var seen = new HashSet<string>();
        foreach (var (n, parent) in p.Walk())
        {
            if (string.IsNullOrWhiteSpace(n.Id)) issues.Add(new(Severity.Error, "node.no_id", null, $"a {n.Kind} named '{n.Name}' has no id"));
            else if (!seen.Add(n.Id)) issues.Add(new(Severity.Error, "node.duplicate_id", n.Id, $"id '{n.Id}' is used more than once"));
            if (parent != null && !parent.IsContainer) issues.Add(new(Severity.Error, "node.bad_parent", n.Id, $"a {parent.Kind} cannot hold other nodes"));
            if (n is BuildingNode b) CheckBuilding(b, issues);
            if (n is TerrainNode tn && (tn.Columns < 2 || tn.Rows < 2 || tn.Heights.Length != tn.Columns * tn.Rows || tn.Spacing <= 0))
                issues.Add(new(Severity.Error, "terrain.grid", tn.Id, $"{tn.Name}: the grid needs at least 2 × 2 heights, {tn.Columns} × {tn.Rows} = {tn.Columns * tn.Rows}, and a spacing above 0"));
            if (n is FenceNode fn && (fn.Points.Count < 2 || fn.Points.Zip(fn.Points.Skip(1)).Sum(q => System.Numerics.Vector2.Distance(q.First, q.Second)) < 0.3f))
                issues.Add(new(Severity.Error, "fence.too_short", fn.Id, $"{fn.Name}: a fence needs a line of at least 2 points, 0.3 m long"));
            if (n is StreetNode st && st.Points.Count < 2)
                issues.Add(new(Severity.Error, "street.too_few_points", st.Id, $"{st.Name}: a street needs at least 2 points"));
            if (n is ReferenceNode r)
            {
                if (string.IsNullOrWhiteSpace(r.Image)) issues.Add(new(Severity.Error, "reference.no_image", r.Id, $"{r.Name}: no image file"));
                else if (projectFolder != null && !File.Exists(Path.Combine(projectFolder, r.Image)))
                    issues.Add(new(Severity.Warning, "reference.missing_image", r.Id, $"{r.Name}: image '{r.Image}' not found"));
                if (r.Width <= 0) issues.Add(new(Severity.Error, "reference.width", r.Id, $"{r.Name}: width must be above 0"));
            }
        }
        CheckOverlaps(p, issues);
        return issues;
    }

    /// <summary>
    /// Buildings whose footprints overlap (not merely touch: walls shared with a neighbour are normal and become party
    /// walls). Hidden buildings are ignored, like everywhere else.
    /// </summary>
    private static void CheckOverlaps(Project p, List<Issue> issues)
    {
        const float tolerance = 0.05f;
        var shapes = p.Walk().Select(e => e.Node).OfType<BuildingNode>()
            .Where(b => b.Footprint.Outer.Count >= 3 && Shown(p, b))
            .Select(b =>
            {
                var pts = b.Footprint.Outer.Select(p.ToProjectSpace(b)).ToList();
                return (B: b, Pts: pts, Min: pts.Aggregate(System.Numerics.Vector2.Min), Max: pts.Aggregate(System.Numerics.Vector2.Max));
            }).ToList();
        for (var i = 0; i < shapes.Count; i++)
        for (var j = i + 1; j < shapes.Count; j++)
        {
            var (a, b) = (shapes[i], shapes[j]);
            if (a.Min.X > b.Max.X || b.Min.X > a.Max.X || a.Min.Y > b.Max.Y || b.Min.Y > a.Max.Y) continue;
            // parts of one OSM building stack and nest by design (a tower over its podium)
            if (a.B.Tags.GetValueOrDefault("osm:part_of") is { } owner && b.B.Tags.GetValueOrDefault("osm:part_of") == owner) continue;
            if (IsOsmPart(a.B) && IsOsmPart(b.B)) continue;
            if (Plan.Overlap(a.Pts, b.Pts, tolerance))
                issues.Add(new(Severity.Warning, "buildings.overlap", a.B.Id, $"{a.B.Name} overlaps {b.B.Name}"));
        }
    }

    private static bool IsOsmPart(BuildingNode b) => b.Source.Osm?.Tags.ContainsKey("building:part") == true;

    private static bool Shown(Project p, Node n)
    {
        for (Node? x = n; x != null; x = p.ParentOf(x.Id)) if (!x.Visible) return false;
        return true;
    }

    private static void CheckBuilding(BuildingNode b, List<Issue> issues)
    {
        void Add(Severity s, string code, string msg) => issues.Add(new(s, code, b.Id, $"{b.Name}: {msg}"));
        var outer = b.Footprint.Outer;
        if (outer.Count < 3) { Add(Severity.Error, "footprint.too_few_points", $"the footprint has {outer.Count} points, it needs at least 3"); return; }
        if (Plan.SelfIntersects(outer)) Add(Severity.Error, "footprint.self_intersecting", "the footprint crosses itself");
        var area = Plan.Area(outer);
        if (area < 4f) Add(Severity.Warning, "footprint.too_small", $"the footprint is {area:0.##} m², under 4 m²: too small to build, it will be skipped");
        for (var i = 0; i < b.Footprint.Holes.Count; i++)
        {
            var h = b.Footprint.Holes[i];
            if (h.Count < 3) Add(Severity.Error, "footprint.hole_too_few_points", $"hole {i + 1} has fewer than 3 points");
            else if (h.Any(pt => !Inside(outer, pt))) Add(Severity.Error, "footprint.hole_outside", $"hole {i + 1} is not inside the outline");
        }
        var f = b.Facts;
        if (f.Height is { } top && f.MinHeight is { } bottom && bottom >= top)
            Add(Severity.Error, "facts.min_height_above_height", $"min_height {bottom} m is not below height {top} m");
        if (f.Height is { } h2 && f.Levels is { } l && h2 / l < 1.8f)
            Add(Severity.Warning, "facts.low_storeys", $"{l} storeys in {h2} m leaves {h2 / l:0.##} m each");
        if (f.Decay is < 0 or > 1) Add(Severity.Error, "facts.decay_range", "decay must be between 0 and 1");
    }

    private static bool Inside(IReadOnlyList<System.Numerics.Vector2> ring, System.Numerics.Vector2 p) => Plan.Contains(ring, p);
}
