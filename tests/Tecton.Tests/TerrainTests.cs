using System.Numerics;
using Tecton.Geo;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;
using Tecton.Validation;

namespace Tecton.Tests;

public class TerrainTests
{
    /// <summary>A 100 m square slope: 0 m at the west edge, 10 m at the east edge.</summary>
    internal static TerrainNode Slope(string id = "e_1") => new()
    {
        Id = id, Name = "Terrain", Corner = new Vector2(-50, -50), Spacing = 50, Columns = 3, Rows = 3,
        Heights = [0, 5, 10, 0, 5, 10, 0, 5, 10],
    };

    [Fact]
    public void HeightsAreBilinearAndClampAtTheEdge()
    {
        var t = Slope();
        Assert.Equal(5, t.HeightAt(Vector2.Zero), 3);
        Assert.Equal(7.5f, t.HeightAt(new Vector2(25, 10)), 3);
        Assert.Equal(10, t.HeightAt(new Vector2(500, 0)), 3);    // past the east edge: the edge
        Assert.Equal(0, t.HeightAt(new Vector2(-500, 0)), 3);
    }

    [Fact]
    public void GroundFollowsTheTerrainNodeTransform()
    {
        var t = Slope();
        t.Transform = new Model.Transform { Position = new Vector3(100, 2, 0) };   // moved east and lifted
        var p = new Project { Nodes = [t] };
        Assert.Equal(7, p.GroundAt(new Vector2(100, 0))!.Value, 3);
        Assert.Null(new Project().GroundAt(Vector2.Zero));
        t.Visible = false;
        Assert.Null(p.GroundAt(Vector2.Zero));
    }

    [Fact]
    public void BuildingsStandOnTheSlope()
    {
        var b = Make.Building("b", 20, 10);
        var p = new Project { Nodes = [Slope(), b] };
        var req = Bridge.ToRequest(p, b);
        Assert.Equal(4, req.Ground.Count);
        Assert.Equal(4, req.Ground.Min(), 2);     // west corners: x = -10
        Assert.Equal(6, req.Ground.Max(), 2);     // east corners: x = +10
        var g = Bridge.Generate(p, b);
        Assert.True(g.Ok);
        Assert.InRange(g.Building.Plan!.Datum, 5.9f, 7f);            // the ground floor sits on the high side
        Assert.InRange(g.Building.Plan.GroundLow, 3.9f, 4.1f);       // the plinth reaches the low side
        // moving the terrain regenerates the building (it's part of the cache key)
        var key = Scene.Key(p, b);
        ((TerrainNode)p.Nodes[0]).Heights[4] = 9;
        Assert.NotEqual(key, Scene.Key(p, b));
    }

    [Fact]
    public void TerrainIsOneLineInTheFileAndRoundTrips()
    {
        var p = new Project { Nodes = [Slope()] };
        var json = ProjectFile.ToJson(p);
        Assert.Contains("\"heights\": [0, 5, 10, 0, 5, 10, 0, 5, 10]", json);
        var back = Assert.IsType<TerrainNode>(ProjectFile.FromJson(json).Nodes[0]);
        Assert.Equal(9, back.Heights.Length);
        Assert.Equal(json, ProjectFile.ToJson(ProjectFile.FromJson(json)));
    }

    [Fact]
    public void TerrainMeshesAndRendersAndIsNotExported()
    {
        var b = Make.Building("b", 20, 10);
        var p = new Project { Nodes = [Slope(), b] };
        Assert.Equal(2 * 2 * 2, Scene.Terrain(p, (TerrainNode)p.Nodes[0]).TriangleCount);
        var (png, _) = Renderer.Render(p, new RenderOptions { Width = 64, Height = 40, Samples = 1 });
        Assert.True(png.Length > 100);
        var (_, assets, _) = Exporter.Export(p, Directory.CreateTempSubdirectory().FullName);
        Assert.Equal(["b"], assets.Select(a => a.NodeId));
    }

    [Fact]
    public void BrokenGridsAreReported()
    {
        var t = Slope();
        t.Heights = [1, 2, 3];
        Assert.Contains(Validator.Check(new Project { Nodes = [t] }), i => i.Code == "terrain.grid");
        Assert.DoesNotContain(Validator.Check(new Project { Nodes = [Slope()] }), i => i.Code == "terrain.grid");
    }

    [Fact]
    public void GridsStayUnderTheServiceCap()
    {
        var (_, spacing, cols, rows) = Elevation.Grid(new Vector2(-2000, -2000), new Vector2(2000, 2000), 5);
        Assert.True(cols * rows <= Elevation.MaxPoints + cols + rows + 1);
        Assert.True(spacing > 5);
        var (corner, s2, c2, r2) = Elevation.Grid(new Vector2(-100, -60), new Vector2(100, 60), 20);
        Assert.Equal(20, s2);
        Assert.True(corner.X <= -100 && corner.Y <= -60);
        Assert.True(corner.X + (c2 - 1) * s2 >= 100 && corner.Y + (r2 - 1) * s2 >= 60);
    }

    [Fact]
    public async Task DownloadNeedsAPlaceOnEarth() =>
        await Assert.ThrowsAsync<OperationException>(() => Elevation.DownloadAsync(new Project(), Vector2.Zero, Vector2.One));
}

public class ShopTests
{
    [Fact]
    public void ShopsGoToTheirBuilding()
    {
        var f = OsmFixture.Street();
        f.Node(-20, 4, ("shop", "bakery"));          // just inside the house's south wall
        f.Node(40, -19.5, ("amenity", "pharmacy"));  // on the courtyard block's north wall
        f.Node(0, 40, ("amenity", "bench"));         // not a shop
        var p = new Project();
        new History(p).Execute(OsmImport.Import(p, f.Data(), new OsmImportOptions()).Op);
        var buildings = p.Walk().Select(e => e.Node).OfType<BuildingNode>().ToList();
        var house = buildings.Single(b => b.Source.Osm?.Id == 100);
        Assert.Single(house.Shops!);
        Assert.Single(buildings.Single(b => b.Source.Osm?.Id == 300).Shops!);
        var tower = buildings.First(b => b.Tags.ContainsKey("osm:part_of"));
        Assert.NotNull(tower.Shops);                 // the area has shops: no shop here is known, not unknown
        Assert.Empty(tower.Shops!);
        Assert.Single(Bridge.ToRequest(p, house).Shops!);
    }

    [Fact]
    public void NoShopsMappedMeansUnknown()
    {
        var p = new Project();
        new History(p).Execute(OsmImport.Import(p, OsmFixture.Street().Data(), new OsmImportOptions()).Op);
        Assert.All(p.Walk().Select(e => e.Node).OfType<BuildingNode>(), b => Assert.Null(b.Shops));
    }
}

public class TerrainWindingTests
{
    [Fact]
    public void TerrainFacesUpAndWindsCounterClockwiseFromAbove()
    {
        var p = new Project { Nodes = [TerrainTests.Slope()] };
        var v = Scene.Terrain(p, (TerrainNode)p.Nodes[0]).Vertices;
        for (var t = 0; t + 26 < v.Length; t += 27)
        {
            var a = new Vector3(v[t], v[t + 1], v[t + 2]); var b = new Vector3(v[t + 9], v[t + 10], v[t + 11]); var c = new Vector3(v[t + 18], v[t + 19], v[t + 20]);
            var n = new Vector3(v[t + 3], v[t + 4], v[t + 5]);
            Assert.True(n.Y > 0);
            Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), n) > 0, "the winding must agree with the normal");
        }
    }
}
