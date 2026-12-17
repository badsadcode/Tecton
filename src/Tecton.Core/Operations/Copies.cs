using System.Numerics;
using System.Text.Json;
using Tecton.Model;
using Tecton.Serialization;

namespace Tecton.Operations;

/// <summary>
/// Copies of nodes: for duplicate, copy and paste, in the app and the CLI alike. A copy gets new ids throughout
/// (ids are permanent and unique, T4). A copy of an OpenStreetMap building is no longer that real building, so it
/// loses the OSM reference (an export must never claim two models replace the same feature) and remembers where it
/// came from in its note instead.
/// </summary>
public static class Copies
{
    public const string ClipboardFormat = "tecton.clipboard";

    public static Node Clone(Node source, Func<string, bool> taken, bool newSeeds = false)
    {
        var copy = JsonSerializer.Deserialize<Node>(JsonSerializer.Serialize(source, ProjectFile.Options), ProjectFile.Options)!;
        var used = new HashSet<string>();
        foreach (var (n, _) in new Project { Nodes = [copy] }.Walk())
        {
            n.Id = Ids.New(n.Kind, id => taken(id) || used.Contains(id));
            used.Add(n.Id);
            if (n.Source.Osm is { } osm)
            {
                n.Source.Note = $"copied from OpenStreetMap {osm}";
                n.Source.Osm = null;
                n.Source.Origin = Origin.Handcrafted;
            }
            if (newSeeds && n is BuildingNode b) { b.Generator.Seed = Ids.SeedFor(b.Id); b.Generator.StageSeeds.Clear(); }
            if (newSeeds && n is FenceNode fc) fc.Seed = Ids.SeedFor(fc.Id);
        }
        return copy;
    }

    /// <summary>Clones that sit beside their originals, moved by an offset in their parent's plan space.</summary>
    public static IOperation Duplicate(Project p, IReadOnlyList<Node> sources, Vector2 offset, bool newSeeds, out List<Node> copies)
    {
        var taken = new HashSet<string>(p.Walk().Select(e => e.Node.Id));
        var ops = new List<IOperation>();
        copies = [];
        foreach (var src in TopLevel(p, sources))
        {
            var c = Clone(src, id => taken.Contains(id), newSeeds);
            foreach (var (n, _) in new Project { Nodes = [c] }.Walk()) taken.Add(n.Id);
            c.Name = CopyName(p, src.Name);
            c.Locked = false;
            c.Transform.Position += new Vector3(offset.X, 0, offset.Y);
            var parent = p.ParentOf(src.Id);
            var index = p.SiblingsOf(parent).IndexOf(src) + 1;
            ops.Add(new AddNode(c, parent?.Id, index));
            copies.Add(c);
        }
        return new Batch(newSeeds ? "duplicate as variants" : "duplicate", ops);
    }

    /// <summary>Of a selection, only the nodes whose ancestors aren't selected too (moving a site moves its houses).</summary>
    public static List<Node> TopLevel(Project p, IEnumerable<Node> nodes)
    {
        var ids = nodes.Select(n => n.Id).ToHashSet();
        return nodes.Where(n =>
        {
            for (var a = p.ParentOf(n.Id); a != null; a = p.ParentOf(a.Id)) if (ids.Contains(a.Id)) return false;
            return true;
        }).DistinctBy(n => n.Id).ToList();
    }

    /// <summary>"Kamienica 12" → "Kamienica 12 copy", then "copy 2", "copy 3"…</summary>
    public static string CopyName(Project p, string name)
    {
        var names = p.Walk().Select(e => e.Node.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var stem = System.Text.RegularExpressions.Regex.Replace(name, @" copy( \d+)?$", "");
        var candidate = $"{stem} copy";
        for (var i = 2; names.Contains(candidate); i++) candidate = $"{stem} copy {i}";
        return candidate;
    }

    /// <summary>Nodes as clipboard text: JSON any Tecton (or a text editor) can read.</summary>
    public static string ToClipboard(Project p, IEnumerable<Node> nodes) =>
        JsonSerializer.Serialize(new ClipboardData { Nodes = TopLevel(p, nodes) }, ProjectFile.Options);

    /// <summary>Nodes from clipboard text, or null when the text isn't Tecton's.</summary>
    public static List<Node>? FromClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Contains(ClipboardFormat)) return null;
        try
        {
            var d = JsonSerializer.Deserialize<ClipboardData>(text, ProjectFile.Options);
            return d?.Format == ClipboardFormat ? d.Nodes : null;
        }
        catch (JsonException) { return null; }
    }

    private sealed class ClipboardData
    {
        public string Format { get; set; } = ClipboardFormat;
        public List<Node> Nodes { get; set; } = [];
    }
}
