using System.Numerics;

namespace Tecton.Model;

/// <summary>
/// Optional geographic placement (T5): how the project's plan metres map to the real world. Projects that are pure
/// imagination have none.
/// </summary>
public sealed class GeoReference
{
    /// <summary>A PROJ string for the plan coordinates, e.g. Baltic Drive's "+proj=lcc +lat_1=53 +lat_2=67 +lat_0=58 +lon_0=20".</summary>
    public string? Projection { get; set; }
    /// <summary>Where the project's (0, 0) sits in the projection, metres east and south (+Z south, like the plan).</summary>
    public Vector2 Origin { get; set; }
    /// <summary>The same point as latitude and longitude, for people and tools that don't speak PROJ.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>Metres above sea level of the project's y = 0 (terrain heights are relative to it). Null: unknown.</summary>
    public double? Elevation { get; set; }
    /// <summary>Attribution required by the data's licence, e.g. "© OpenStreetMap contributors, ODbL 1.0".</summary>
    public List<string> Attribution { get; set; } = [];
}

/// <summary>A Tecton project: one .tct file (T3). The format is documented in docs/PROJECT_FORMAT.md.</summary>
public sealed class Project
{
    public const string FormatName = "tecton.project";
    public const int CurrentFormatVersion = 1;

    public string Format { get; set; } = FormatName;
    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Untitled";
    public string Units { get; set; } = "metres";
    public string Axes { get; set; } = "+X east, +Y up, +Z south";
    public GeoReference? Geo { get; set; }
    public List<Node> Nodes { get; set; } = [];

    /// <summary>Every node, depth first, with its parent (null at the top).</summary>
    public IEnumerable<(Node Node, Node? Parent)> Walk()
    {
        var stack = new Stack<(Node, Node?)>();
        for (var i = Nodes.Count - 1; i >= 0; i--) stack.Push((Nodes[i], null));
        while (stack.Count > 0)
        {
            var (n, p) = stack.Pop();
            yield return (n, p);
            for (var i = n.Children.Count - 1; i >= 0; i--) stack.Push((n.Children[i], n));
        }
    }

    public Node? Find(string id) => Walk().FirstOrDefault(e => e.Node.Id == id).Node;

    public Node? ParentOf(string id) => Walk().FirstOrDefault(e => e.Node.Id == id).Parent;

    /// <summary>The list a node lives in: its parent's children, or the top level.</summary>
    public List<Node> SiblingsOf(Node? parent) => parent?.Children ?? Nodes;

    /// <summary>
    /// Finds a node by id, else by a name only one node has (case ignored). People and agents can type names; scripts
    /// should use ids.
    /// </summary>
    public Node? Resolve(string idOrName, out string? error)
    {
        error = null;
        if (Find(idOrName) is { } byId) return byId;
        var named = Walk().Where(e => string.Equals(e.Node.Name, idOrName, StringComparison.OrdinalIgnoreCase)).Select(e => e.Node).ToList();
        if (named.Count == 1) return named[0];
        error = named.Count == 0
            ? $"no node with id or name '{idOrName}'"
            : $"{named.Count} nodes are named '{idOrName}' ({string.Join(", ", named.Select(n => n.Id))}): use an id";
        return null;
    }

    /// <summary>
    /// The ground height (project y) under a project-space point: the last visible terrain that covers it, else the
    /// last visible terrain (its edge carries on), else null (no terrain: the ground is each node's own base).
    /// </summary>
    public float? GroundAt(Vector2 projectPoint) => GroundSampler()(projectPoint);

    /// <summary>
    /// <see cref="GroundAt"/> for many points: finds the terrain once, then samples cheaply. Take a new one after the
    /// project changes.
    /// </summary>
    public Func<Vector2, float?> GroundSampler()
    {
        var terrains = Walk().Select(e => e.Node).OfType<TerrainNode>().Where(t => t.Columns >= 1 && t.Rows >= 1 && IsShown(t))
            .Select(t => (T: t, Local: ToNodeSpace(t), Base: BaseHeight(t))).ToList();
        if (terrains.Count == 0) return _ => null;
        return q =>
        {
            var pick = terrains[^1];
            var local = pick.Local(q);
            for (var i = terrains.Count - 1; i >= 0; i--)
            {
                var (t, toLocal, _) = terrains[i];
                var l = toLocal(q);
                if (l.X >= t.Corner.X && l.Y >= t.Corner.Y && l.X <= t.Corner.X + (t.Columns - 1) * t.Spacing && l.Y <= t.Corner.Y + (t.Rows - 1) * t.Spacing)
                { pick = terrains[i]; local = l; break; }
            }
            return pick.T.HeightAt(local) + pick.Base;
        };
    }

    /// <summary>True when the node and all its ancestors are visible.</summary>
    public bool IsShown(Node n)
    {
        for (Node? x = n; x != null; x = ParentOf(x.Id)) if (!x.Visible) return false;
        return true;
    }

    /// <summary>A node's transform composed with its ancestors': plan point (x, z) in the node's space → project space.</summary>
    public Func<Vector2, Vector2> ToProjectSpace(Node node)
    {
        var chain = new List<Transform>();
        for (Node? n = node; n != null; n = ParentOf(n.Id)) chain.Add(n.Transform);
        return p =>
        {
            foreach (var t in chain) p = Geometry.Plan.Apply(t, p);
            return p;
        };
    }

    /// <summary>The inverse of <see cref="ToProjectSpace"/>: project space → the node's own plan space.</summary>
    public Func<Vector2, Vector2> ToNodeSpace(Node node)
    {
        var chain = new List<Transform>();
        for (Node? n = node; n != null; n = ParentOf(n.Id)) chain.Add(n.Transform);
        chain.Reverse();
        return p =>
        {
            foreach (var t in chain) p = Geometry.Plan.Inverse(t, p);
            return p;
        };
    }

    /// <summary>The height of a node's origin in project space (its own and its ancestors' Y).</summary>
    public float BaseHeight(Node node)
    {
        float y = 0;
        for (Node? n = node; n != null; n = ParentOf(n.Id)) y += n.Transform.Position.Y;
        return y;
    }

    /// <summary>The total turn of a node (its own and its ancestors'), degrees.</summary>
    public float TotalRotation(Node node)
    {
        float r = 0;
        for (Node? n = node; n != null; n = ParentOf(n.Id)) r += n.Transform.Rotation;
        return r;
    }
}
