using System.Numerics;
using System.Text.Json;
using BB = BadBuilding;
using Tecton.Model;
using Tecton.Procedural;

namespace Tecton.Tests;

public class ProceduralTests
{
    [Fact]
    public void StylesComeFromBadBuilding()
    {
        var names = StyleCatalog.All.Select(s => s.Name).ToList();
        Assert.Contains("kamienica", names);
        Assert.Contains("prl_block", names);
        Assert.Equal("plain", names[0]);
        Assert.All(StyleCatalog.All, s => Assert.False(string.IsNullOrEmpty(s.Description), $"{s.Name} has no description"));
    }

    [Fact]
    public void GenerationIsDeterministic()
    {
        var p = new Project { Nodes = [Make.Building("b_1")] };
        var b = (BuildingNode)p.Nodes[0];
        var a1 = Bridge.Generate(p, b);
        var a2 = Bridge.Generate(p, b);
        Assert.True(a1.Ok);
        Assert.Equal(a1.Triangles, a2.Triangles);
        Assert.Equal(BB.Export.BuildingFiles.Lod(a1.Building, 0), BB.Export.BuildingFiles.Lod(a2.Building, 0));
    }

    [Fact]
    public void FactsAndStyleReachTheGenerator()
    {
        var b = Make.Building("b_1", 24, 14);
        b.Facts.Levels = 5;
        b.Generator.Style = "kamienica";
        var g = Bridge.Generate(new Project { Nodes = [b] }, b);
        Assert.Equal("kamienica", g.Style);
        Assert.Equal(5, g.Levels);
        Assert.Equal(BB.Model.Source.Request, g.Building.Plan!.Levels.Source);   // the author's decision, not inferred
    }

    [Fact]
    public void BuildingsWallToWallGetAPartyWall()
    {
        // Two blocks touching along x = 10, the second one turned and placed inside a site: the neighbour must arrive
        // in the first building's own space.
        var a = Make.Building("b_a", 20, 12);
        var site = new SiteNode { Id = "s", Transform = new Transform { Position = new(20, 0, 0), Rotation = 180 } };
        var other = Make.Building("b_b", 20, 12);
        site.Children.Add(other);
        var p = new Project { Nodes = [a, site] };
        var req = Bridge.ToRequest(p, a);
        Assert.Single(req.Neighbours);
        var g = Bridge.Generate(p, a);
        var east = g.Building.Plan!.Edges.Single(e => MathF.Abs(e.A.X - 10) < 0.01f && MathF.Abs(e.B.X - 10) < 0.01f);
        Assert.Equal(BB.Model.Exposure.Party, east.Exposure);
        Assert.All(g.Building.Plan.Edges.Where(e => e != east), e => Assert.NotEqual(BB.Model.Exposure.Party, e.Exposure));
    }

    [Fact]
    public void HiddenBuildingsAreNotNeighboursNorExported()
    {
        var a = Make.Building("b_a");
        var b = Make.Building("b_b", x: 20);
        b.Visible = false;
        var p = new Project { Nodes = [a, b] };
        Assert.Empty(Bridge.ToRequest(p, a).Neighbours);
        Assert.Equal(["b_a"], Bridge.Buildings(p).Select(x => x.Id));
    }

    [Fact]
    public void OsmBuildingsKeepTheirIdentity()
    {
        var b = Make.Building("b_1");
        b.Source = new Provenance { Origin = Origin.Osm, Osm = new OsmRef { Type = "way", Id = 4242 } };
        var p = new Project { Nodes = [b] };
        var req = Bridge.ToRequest(p, b);
        Assert.Equal("osm:w4242", req.Id);
        Assert.True(req.FromOsm);
        Assert.Equal(Ids.AssetId(p, b), req.AssetId);
    }

    [Fact]
    public void UnknownStyleIsAClearError()
    {
        var b = Make.Building("b_1");
        b.Generator.Style = "gothic_spaceport";
        Assert.Contains("unknown style", Assert.Throws<ArgumentException>(() => Bridge.Generate(new Project { Nodes = [b] }, b)).Message);
    }

    [Fact]
    public void ExportWritesFilesAndPlacement()
    {
        var b = Make.Building("b_1", name: "Dom Łódzki");
        b.Transform = new Transform { Position = new(100, 2, 50), Rotation = 90 };
        b.Source = new Provenance { Origin = Origin.Osm, Osm = new OsmRef { Type = "way", Id = 77 } };
        var p = new Project { Name = "Test Site", Nodes = [b] };
        var dir = Directory.CreateTempSubdirectory("tecton-export").FullName;
        var (manifest, assets, _) = Exporter.Export(p, dir);

        var asset = Assert.Single(assets);
        Assert.Equal("pass", asset.Status);
        Assert.True(File.Exists(Path.Combine(dir, "Dom_Lodzki", "Dom_Lodzki.glb")));
        Assert.True(File.Exists(Path.Combine(dir, "Dom_Lodzki", "Dom_Lodzki.lod2.glb")));
        Assert.EndsWith("Test_Site.tecton-export.json", manifest);

        using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = doc.RootElement;
        Assert.Equal("tecton.export", root.GetProperty("format").GetString());
        Assert.Contains("OpenStreetMap", root.GetProperty("attribution")[0].GetString());
        var a = root.GetProperty("assets")[0];
        Assert.Equal("osm:way/77", a.GetProperty("replaces").GetString());
        Assert.Equal(90, a.GetProperty("rotation").GetSingle());
        // The footprint is centred on the node's origin and the ground is flat, so the model's origin is the node's.
        var pos = a.GetProperty("position");
        Assert.Equal(100, pos[0].GetSingle(), 3);
        Assert.Equal(2, pos[1].GetSingle(), 3);
        Assert.Equal(50, pos[2].GetSingle(), 3);

        // The Noor manifest carries the same asset id as Tecton's.
        using var noor = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "Dom_Lodzki", "Dom_Lodzki.noor.json")));
        Assert.Equal(a.GetProperty("asset_id").GetString(), noor.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public void ExportIsRepeatable()
    {
        var p = new Project { Nodes = [Make.Building("b_1")] };
        string d1 = Directory.CreateTempSubdirectory().FullName, d2 = Directory.CreateTempSubdirectory().FullName;
        var m1 = Exporter.Export(p, d1).ManifestPath;
        var m2 = Exporter.Export(p, d2).ManifestPath;
        Assert.Equal(File.ReadAllText(m1), File.ReadAllText(m2));
        Assert.Equal(File.ReadAllBytes(Path.Combine(d1, "b_1", "b_1.glb")), File.ReadAllBytes(Path.Combine(d2, "b_1", "b_1.glb")));
    }

    [Theory]
    [InlineData("Kamienica 12", "Kamienica_12")]
    [InlineData("Żółć / Łąka", "Zolc_Laka")]
    [InlineData("///", "fallback")]
    public void Slugs(string name, string slug) => Assert.Equal(slug, Exporter.Slug(name, "fallback"));
}
