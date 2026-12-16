using System.Globalization;
using System.Numerics;
using System.Text;
using Tecton.Geo;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Validation;
using BB = BadBuilding;

namespace Tecton.Tests;

/// <summary>Builds small OSM XML files in metres around a point, so tests don't need real map data.</summary>
internal sealed class OsmFixture
{
    public const double Lat0 = 52.23, Lon0 = 21.0;
    private readonly StringBuilder _nodes = new(), _ways = new(), _rels = new();
    private long _next = 1;
    public double Version = 1;

    /// <summary>A node at x metres east, z metres south of the centre.</summary>
    public long Node(double x, double z, params (string K, string V)[] tags)
    {
        var id = _next++;
        double lat = Lat0 - z / 111_320.0, lon = Lon0 + x / (111_320.0 * Math.Cos(Lat0 * Math.PI / 180));
        _nodes.Append(CultureInfo.InvariantCulture, $"<node id=\"{id}\" version=\"1\" lat=\"{lat:0.#########}\" lon=\"{lon:0.#########}\">{Tags(tags)}</node>\n");
        return id;
    }

    public long Way(long id, IEnumerable<long> nodes, params (string K, string V)[] tags)
    {
        _ways.Append($"<way id=\"{id}\" version=\"{Version}\">{string.Concat(nodes.Select(n => $"<nd ref=\"{n}\"/>"))}{Tags(tags)}</way>\n");
        return id;
    }

    /// <summary>A closed rectangle w × d centred on (x, z); returns the way id.</summary>
    public long Rect(long id, double x, double z, double w, double d, params (string K, string V)[] tags)
    {
        var ns = new[] { Node(x - w / 2, z - d / 2), Node(x + w / 2, z - d / 2), Node(x + w / 2, z + d / 2), Node(x - w / 2, z + d / 2) };
        return Way(id, [.. ns, ns[0]], tags);
    }

    public void Relation(long id, IEnumerable<(string Type, long Ref, string Role)> members, params (string K, string V)[] tags) =>
        _rels.Append($"<relation id=\"{id}\" version=\"1\">{string.Concat(members.Select(m => $"<member type=\"{m.Type}\" ref=\"{m.Ref}\" role=\"{m.Role}\"/>"))}{Tags(tags)}</relation>\n");

    private static string Tags((string K, string V)[] tags) =>
        string.Concat(tags.Select(t => $"<tag k=\"{System.Security.SecurityElement.Escape(t.K)}\" v=\"{System.Security.SecurityElement.Escape(t.V)}\"/>"));

    public OsmData Data(double radius = 300)
    {
        var b = GeoBox.Around(Lat0, Lon0, radius);
        var xml = string.Create(CultureInfo.InvariantCulture,
            $"<?xml version=\"1.0\"?><osm version=\"0.6\"><bounds minlat=\"{b.MinLat}\" minlon=\"{b.MinLon}\" maxlat=\"{b.MaxLat}\" maxlon=\"{b.MaxLon}\"/>\n{_nodes}{_ways}{_rels}</osm>");
        return OsmData.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
    }

    public string Save(string path) { using var _ = File.Create(path); return path; }

    /// <summary>The standard test neighbourhood.</summary>
    public static OsmFixture Street()
    {
        var f = new OsmFixture();
        // a house: 20 × 10 m, with facts and a door on its south wall
        var a = f.Node(-30, -5); var b = f.Node(-10, -5); var door = f.Node(-20, 5, ("entrance", "main")); var c = f.Node(-10, 5); var d = f.Node(-30, 5);
        f.Way(100, [a, b, c, door, d, a], ("building", "house"), ("building:levels", "2"), ("roof:shape", "gabled"), ("start_date", "~1905"),
            ("addr:street", "Próżna"), ("addr:housenumber", "7"), ("height", "9,5 m"));
        // a courtyard block as a multipolygon: the outer ring in two open ways, a courtyard inside
        var o = new[] { f.Node(20, -20), f.Node(60, -20), f.Node(60, 20), f.Node(20, 20) };
        f.Way(200, [o[0], o[1], o[2]]);
        f.Way(201, [o[2], o[3], o[0]]);
        var i = new[] { f.Node(30, -10), f.Node(50, -10), f.Node(50, 10), f.Node(30, 10) };
        f.Way(202, [i[0], i[1], i[2], i[3], i[0]]);
        f.Relation(300, [("way", 200, "outer"), ("way", 201, "outer"), ("way", 202, "inner")], ("type", "multipolygon"), ("building", "apartments"), ("building:levels", "5"));
        // a tower with a podium: an outline and two parts
        f.Rect(400, -30, 60, 30, 30, ("building", "office"), ("name", "Tower"));
        f.Rect(401, -30, 60, 30, 30, ("building:part", "yes"), ("building:levels", "2"), ("height", "8"));
        f.Rect(402, -30, 60, 12, 12, ("building:part", "yes"), ("min_height", "8"), ("height", "60"), ("building:levels", "16"));
        // not buildings, or not usable
        f.Rect(500, 80, 80, 6, 6, ("building", "no"));
        f.Way(501, [f.Node(100, 0), f.Node(106, 0), f.Node(106, 6)], ("building", "shed"));
        // a street along the south of the house
        f.Way(600, [f.Node(-80, 15), f.Node(0, 15), f.Node(80, 15)], ("highway", "residential"), ("name", "Próżna"));
        f.Way(601, [f.Node(-80, 30), f.Node(80, 30)], ("highway", "footway"));
        return f;
    }
}

public class OsmImportTests
{
    private static (Project P, OsmImportReport R) Imported(OsmFixture? f = null, string? projection = null)
    {
        var p = new Project();
        var (op, r) = OsmImport.Import(p, (f ?? OsmFixture.Street()).Data(), new OsmImportOptions { Name = "Test", Projection = projection });
        new History(p).Execute(op);
        return (p, r);
    }

    private static BuildingNode Named(Project p, string name) => p.Walk().Select(e => e.Node).OfType<BuildingNode>().Single(b => b.Name == name);

    [Fact]
    public void ReadsTheParts()
    {
        var d = OsmFixture.Street().Data();
        Assert.Equal(11, d.Ways.Count);
        Assert.Single(d.Relations);
        Assert.NotNull(d.Bounds);
        Assert.Throws<FormatException>(() => OsmData.Read(new MemoryStream("<html>nope"u8.ToArray())));
        Assert.Throws<FormatException>(() => OsmData.Read(new MemoryStream("<root/>"u8.ToArray())));
    }

    [Fact]
    public void ImportsBuildingsPartsAndStreets()
    {
        var (p, r) = Imported();
        Assert.Equal(3, r.Buildings);            // house, courtyard block, tower (as a group of parts)
        Assert.Equal(2, r.Parts);
        Assert.Equal(1, r.Streets);               // the footway is not a street
        Assert.Contains(r.Skipped, s => s.Contains("way/501"));   // unclosed
        Assert.DoesNotContain(p.Walk(), e => e.Node.Source.Osm?.Id == 500);   // building=no
        var site = Assert.IsType<SiteNode>(Assert.Single(p.Nodes));
        Assert.Equal("Test", site.Name);
        Assert.True(site.Tags.ContainsKey("osm:bbox"));
    }

    [Fact]
    public void FactsComeFromTags()
    {
        var (p, _) = Imported();
        var house = Named(p, "Próżna 7");
        Assert.Equal("house", house.Facts.Type);
        Assert.Equal(2, house.Facts.Levels);
        Assert.Equal("gabled", house.Facts.Roof);
        Assert.Equal(1905, house.Facts.StartYear);
        Assert.Equal(9.5f, house.Facts.Height);
        Assert.Equal("7", house.Facts.HouseNumber);
        Assert.Equal(Origin.Osm, house.Source.Origin);
        Assert.Equal(100, house.Source.Osm!.Id);
        Assert.Equal("Próżna", house.Source.Osm.Tags["addr:street"]);
        Assert.NotNull(house.Source.Osm.Geometry);
    }

    [Fact]
    public void GeometryIsInMetresWhereOsmPutsIt()
    {
        var (p, _) = Imported();
        var house = Named(p, "Próżna 7");
        Assert.Equal(200, Geometry.Plan.Area(house.Footprint.Outer), 1.0);   // 20 × 10 m
        var c = p.ToProjectSpace(house)(Vector2.Zero);
        Assert.Equal(-20, c.X, 0.05);
        Assert.Equal(0, c.Y, 0.05);
        var door = Assert.Single(house.Entrances);
        Assert.Equal(new Vector2(0, 5), door.Position, new ToleranceComparer(0.05f));
        var block = p.Walk().Select(e => e.Node).OfType<BuildingNode>().Single(b => b.Source.Osm?.Type == "relation");
        Assert.Equal(1600, Geometry.Plan.Area(block.Footprint.Outer), 5.0);      // 40 × 40, joined from two ways (the fixture's degrees are spherical)
        Assert.Equal(400, Geometry.Plan.Area(Assert.Single(block.Footprint.Holes)), 2.0);
    }

    [Fact]
    public void PartsAreGroupedUnderTheirBuilding()
    {
        var (p, _) = Imported();
        var tower = Assert.IsType<GroupNode>(p.Walk().Single(e => e.Node.Name == "Tower").Node);
        Assert.Equal(400, tower.Source.Osm!.Id);
        Assert.Equal(2, tower.Children.Count);
        Assert.All(tower.Children, c => Assert.Equal("way/400", c.Tags["osm:part_of"]));
        Assert.Equal(["Tower · part 1", "Tower · part 2"], tower.Children.Select(c => c.Name));
        var top = tower.Children.Cast<BuildingNode>().Single(b => b.Facts.MinHeight == 8);
        Assert.Equal(60, top.Facts.Height);
        // stacked parts are not "overlapping buildings"
        Assert.DoesNotContain(Validator.Check(p), i => i.Code == "buildings.overlap");
    }

    [Fact]
    public void TheProjectGetsItsPlaceOnEarth()
    {
        var (p, r) = Imported();
        Assert.StartsWith("+proj=tmerc +lat_0=52.23", p.Geo!.Projection);
        Assert.Equal(52.23, p.Geo.Latitude!.Value, 1e-5);
        Assert.Contains(OsmImport.Attribution, p.Geo.Attribution);
        var (lat, lon) = OsmImport.ToGeo(p.Geo)(Vector2.Zero);
        Assert.Equal(52.23, lat, 1e-5);
        Assert.Equal(21.0, lon, 1e-5);
        // in Baltic Drive's projection the origin is a round number near the site, so coordinates stay small
        var (pb, _) = Imported(projection: Projection.BalticDrive);
        Assert.Equal(Projection.BalticDrive, pb.Geo!.Projection);
        Assert.Equal(0, pb.Geo.Origin.X % 10, 1e-3);
        Assert.InRange(Named(pb, "Próżna 7").Transform.Position.X, -30, -10);
    }

    [Fact]
    public void StreetsReachTheGeneratorAndPartsKnowEachOther()
    {
        var (p, _) = Imported();
        var house = Named(p, "Próżna 7");
        var req = Bridge.ToRequest(p, house);
        Assert.Single(req.Streets);
        var g = Bridge.Generate(p, house);
        Assert.Contains(g.Building.Plan!.Edges, e => e.Exposure == BB.Model.Exposure.Street);   // the south wall faces Próżna

        var podium = p.Walk().Select(e => e.Node).OfType<BuildingNode>().Single(b => b.Name == "Tower · part 1");
        var tower = Bridge.ToRequest(p, p.Walk().Select(e => e.Node).OfType<BuildingNode>().Single(b => b.Name == "Tower · part 2"));
        var n = tower.Neighbours.Single(r => r.PartTop != null);
        Assert.Equal(0, n.PartMin);
        Assert.Equal(8, n.PartTop);
        Assert.Equal(8, Bridge.ToRequest(p, podium).Neighbours.Single(r => r.PartTop != null).PartMin);
    }

    [Fact]
    public void ExportNamesTheFeatures()
    {
        var (p, _) = Imported();
        var dir = Directory.CreateTempSubdirectory().FullName;
        var (manifest, assets, _) = Exporter.Export(p, dir);
        Assert.Contains(assets, a => a.Replaces == "osm:way/100");
        Assert.Contains(assets, a => a.Replaces == "osm:relation/300");
        Assert.Equal(2, assets.Count(a => a.PartOf == "osm:way/400"));
        Assert.Contains("OpenStreetMap", File.ReadAllText(manifest));
        Assert.DoesNotContain(assets, a => a.Kind != "building");   // streets aren't exported
    }

    [Fact]
    public void ImportIsOneUndoStep()
    {
        var p = new Project();
        var h = new History(p);
        h.Execute(OsmImport.Import(p, OsmFixture.Street().Data(), new OsmImportOptions()).Op);
        Assert.NotNull(p.Geo);
        h.Undo();
        Assert.Empty(p.Nodes);
        Assert.Null(p.Geo);
    }

    private sealed class ToleranceComparer(float t) : IEqualityComparer<Vector2>
    {
        public bool Equals(Vector2 a, Vector2 b) => Vector2.Distance(a, b) <= t;
        public int GetHashCode(Vector2 v) => 0;
    }
}

public class OsmRefreshTests
{
    private static (Project P, History H) Fresh()
    {
        var p = new Project();
        var h = new History(p);
        h.Execute(OsmImport.Import(p, OsmFixture.Street().Data(), new OsmImportOptions()).Op);
        return (p, h);
    }

    private static BuildingNode House(Project p) => p.Walk().Select(e => e.Node).OfType<BuildingNode>().Single(b => b.Source.Osm?.Id == 100);

    /// <summary>The same neighbourhood, edited "in OSM": the house gets 3 levels and moves its east wall out by 4 m.</summary>
    private static OsmData Updated(bool moveWall = true, bool levels = true, bool dropBlock = false, bool newShed = false)
    {
        var f = new OsmFixture();
        var east = moveWall ? -6 : -10;
        var a = f.Node(-30, -5); var b = f.Node(east, -5); var door = f.Node(-20, 5, ("entrance", "main")); var c = f.Node(east, 5); var d = f.Node(-30, 5);
        f.Way(100, [a, b, c, door, d, a], ("building", "house"), ("building:levels", levels ? "3" : "2"), ("roof:shape", "gabled"), ("start_date", "~1905"),
            ("addr:street", "Próżna"), ("addr:housenumber", "7"), ("height", "9,5 m"));
        if (!dropBlock)
        {
            var o = new[] { f.Node(20, -20), f.Node(60, -20), f.Node(60, 20), f.Node(20, 20) };
            f.Way(200, [o[0], o[1], o[2]]); f.Way(201, [o[2], o[3], o[0]]);
            var i = new[] { f.Node(30, -10), f.Node(50, -10), f.Node(50, 10), f.Node(30, 10) };
            f.Way(202, [i[0], i[1], i[2], i[3], i[0]]);
            f.Relation(300, [("way", 200, "outer"), ("way", 201, "outer"), ("way", 202, "inner")], ("type", "multipolygon"), ("building", "apartments"), ("building:levels", "5"));
        }
        if (newShed) f.Rect(700, 0, -60, 4, 3, ("building", "shed"));
        return f.Data();
    }

    [Fact]
    public void NothingChangedNothingHappens()
    {
        var (p, _) = Fresh();
        var (op, r) = OsmRefresh.Refresh(p, OsmFixture.Street().Data());
        Assert.Equal(0, r.Updated);
        Assert.Empty(r.Conflicts);
        Assert.Empty(r.Changes);
    }

    [Fact]
    public void UntouchedBuildingsFollowOsm()
    {
        var (p, h) = Fresh();
        var (op, r) = OsmRefresh.Refresh(p, Updated());
        h.Execute(op);
        Assert.Equal(1, r.Updated);
        Assert.Equal(3, House(p).Facts.Levels);
        Assert.Equal(240, Geometry.Plan.Area(House(p).Footprint.Outer), 1.5);   // 24 × 10 now
        Assert.Contains(r.Changes, c => c.Contains("levels 2 → 3"));
        Assert.Empty(r.Conflicts);
        // a second refresh with the same data finds nothing new
        Assert.Equal(0, OsmRefresh.Refresh(p, Updated()).Report.Updated);
        h.Undo();
        Assert.Equal(2, House(p).Facts.Levels);
    }

    [Fact]
    public void EditsAreKeptAndConflictsReported()
    {
        var (p, h) = Fresh();
        var id = House(p).Id;
        h.Execute(new SetProperty(id, "levels", "4"));                                   // the author's decision
        h.Execute(new SetProperty(id, "footprint", "-10,-5 12,-5 12,5 -10,5"));          // and a reshaped outline
        var (op, r) = OsmRefresh.Refresh(p, Updated());
        h.Execute(op);
        Assert.Equal(4, House(p).Facts.Levels);
        Assert.Equal(220, Geometry.Plan.Area(House(p).Footprint.Outer), 0.5);
        Assert.Contains(r.Conflicts, c => c.Contains("levels"));
        Assert.Contains(r.Conflicts, c => c.Contains("outline"));
    }

    [Fact]
    public void EditedButUnchangedInOsmIsSilent()
    {
        var (p, h) = Fresh();
        h.Execute(new SetProperty(House(p).Id, "style", "kamienica"));
        h.Execute(new SetProperty(House(p).Id, "levels", "6"));
        var (_, r) = OsmRefresh.Refresh(p, Updated(moveWall: false, levels: false));
        Assert.Empty(r.Conflicts);
        Assert.Empty(r.Changes);
    }

    [Fact]
    public void GoneAndNewAreReportedAndNewCanBeAdded()
    {
        var (p, h) = Fresh();
        var (op, r) = OsmRefresh.Refresh(p, Updated(dropBlock: true, newShed: true), addNew: true);
        Assert.Contains(r.Missing, m => m.Contains("relation/300"));
        Assert.Contains(r.NewInOsm, m => m.Contains("way/700"));
        h.Execute(op);
        Assert.NotNull(p.Walk().FirstOrDefault(e => e.Node.Source.Osm?.Id == 300).Node);   // kept, not deleted
        var shed = p.Walk().Single(e => e.Node.Source.Osm?.Id == 700);
        Assert.Equal(p.Nodes[0].Id, shed.Parent!.Id);                                        // into the OSM site
    }

    [Fact]
    public void RefreshNeedsAPlaceOnEarth() =>
        Assert.Throws<OperationException>(() => OsmRefresh.Refresh(new Project(), OsmFixture.Street().Data()));
}
