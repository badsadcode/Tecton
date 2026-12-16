using System.Globalization;
using System.Xml;

namespace Tecton.Geo;

public sealed record OsmNode(long Id, double Lat, double Lon, IReadOnlyDictionary<string, string> Tags, int? Version);
public sealed record OsmWay(long Id, IReadOnlyList<long> Nodes, IReadOnlyDictionary<string, string> Tags, int? Version)
{
    public bool Closed => Nodes.Count >= 4 && Nodes[0] == Nodes[^1];
}
public sealed record OsmMember(string Type, long Ref, string Role);
public sealed record OsmRelation(long Id, IReadOnlyList<OsmMember> Members, IReadOnlyDictionary<string, string> Tags, int? Version);

/// <summary>An area of OpenStreetMap data, as the OSM API's <c>map</c> call or Overpass (<c>out meta</c>) return it.</summary>
public sealed class OsmData
{
    public Dictionary<long, OsmNode> Nodes { get; } = [];
    public Dictionary<long, OsmWay> Ways { get; } = [];
    public Dictionary<long, OsmRelation> Relations { get; } = [];
    /// <summary>The area asked for, when the data says (<c>&lt;bounds&gt;</c>).</summary>
    public (double MinLat, double MinLon, double MaxLat, double MaxLon)? Bounds { get; set; }

    private static readonly Dictionary<string, string> NoTags = [];

    /// <summary>Reads OSM XML (.osm). Unknown elements are skipped; a broken file throws <see cref="FormatException"/>.</summary>
    public static OsmData Read(Stream stream)
    {
        var d = new OsmData();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true, IgnoreComments = true };
        try
        {
            using var r = XmlReader.Create(stream, settings);
            if (!r.ReadToFollowing("osm")) throw new FormatException("not OpenStreetMap XML (no <osm> element)");
            while (r.Read())
            {
                if (r.NodeType != XmlNodeType.Element || r.Depth != 1) continue;
                switch (r.Name)
                {
                    case "bounds":
                        d.Bounds = (D(r, "minlat"), D(r, "minlon"), D(r, "maxlat"), D(r, "maxlon"));
                        break;
                    case "node":
                    {
                        long id = L(r, "id"); double lat = D(r, "lat"), lon = D(r, "lon"); var v = V(r);
                        var (tags, _, _) = Children(r);
                        d.Nodes[id] = new OsmNode(id, lat, lon, tags, v);
                        break;
                    }
                    case "way":
                    {
                        long id = L(r, "id"); var v = V(r);
                        var (tags, nds, _) = Children(r);
                        d.Ways[id] = new OsmWay(id, nds, tags, v);
                        break;
                    }
                    case "relation":
                    {
                        long id = L(r, "id"); var v = V(r);
                        var (tags, _, members) = Children(r);
                        d.Relations[id] = new OsmRelation(id, members, tags, v);
                        break;
                    }
                }
            }
        }
        catch (XmlException e) { throw new FormatException($"not valid OpenStreetMap XML: {e.Message}", e); }
        return d;
    }

    public static OsmData Read(string path)
    {
        using var f = File.OpenRead(path);
        return Read(f);
    }

    private static (IReadOnlyDictionary<string, string> Tags, List<long> Nds, List<OsmMember> Members) Children(XmlReader r)
    {
        Dictionary<string, string>? tags = null;
        var nds = new List<long>();
        var members = new List<OsmMember>();
        if (r.IsEmptyElement) return (NoTags, nds, members);
        var depth = r.Depth;
        while (r.Read() && !(r.NodeType == XmlNodeType.EndElement && r.Depth == depth))
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.Name)
            {
                case "tag": (tags ??= new(StringComparer.Ordinal))[r.GetAttribute("k") ?? ""] = r.GetAttribute("v") ?? ""; break;
                case "nd": nds.Add(L(r, "ref")); break;
                case "member": members.Add(new OsmMember(r.GetAttribute("type") ?? "", L(r, "ref"), r.GetAttribute("role") ?? "")); break;
            }
        }
        return (tags ?? NoTags, nds, members);
    }

    private static string A(XmlReader r, string name) => r.GetAttribute(name) ?? throw new FormatException($"<{r.Name}> without {name}");
    private static long L(XmlReader r, string name) => long.Parse(A(r, name), CultureInfo.InvariantCulture);
    private static double D(XmlReader r, string name) => double.Parse(A(r, name), CultureInfo.InvariantCulture);
    private static int? V(XmlReader r) => int.TryParse(r.GetAttribute("version"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>The coordinates of a way (missing nodes skipped: data cut at an edge).</summary>
    public List<OsmNode> NodesOf(OsmWay w) => w.Nodes.Select(id => Nodes.GetValueOrDefault(id)).OfType<OsmNode>().ToList();
}
