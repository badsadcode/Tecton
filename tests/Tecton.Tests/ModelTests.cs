using System.Numerics;
using Tecton.Geometry;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Serialization;
using Tecton.Validation;

namespace Tecton.Tests;

internal static class Make
{
    public static BuildingNode Building(string id, float w = 20, float d = 12, float x = 0, float z = 0, string? name = null) => new()
    {
        Id = id,
        Name = name ?? id,
        Footprint = new Footprint { Outer = Plan.Rectangle(w, d) },
        Transform = new Transform { Position = new Vector3(x, 0, z) },
        Generator = new GeneratorSettings { Seed = 42 },
    };
}

public class SerializationTests
{
    private static Project Sample()
    {
        var p = new Project { Name = "Próżna 7 — test" };
        var site = new SiteNode { Id = "s_1", Name = "Site" };
        var b = Make.Building("b_1");
        b.Footprint.Holes.Add([new(-2, -2), new(2, -2), new(2, 2), new(-2, 2)]);
        b.Facts.Levels = 4;
        b.Facts.Decay = 0.25f;
        b.Source = new Provenance { Origin = Origin.Osm, Osm = new OsmRef { Type = "way", Id = 123, Tags = { ["building"] = "apartments", ["building:levels"] = "4" } } };
        b.Tags["note"] = "łódź";
        site.Children.Add(b);
        p.Nodes.Add(site);
        p.Geo = new GeoReference { Projection = "+proj=lcc +lat_1=53 +lat_2=67 +lat_0=58 +lon_0=20", Origin = new(1000.5f, -250) };
        return p;
    }

    [Fact]
    public void RoundTripIsByteIdentical()
    {
        var json = ProjectFile.ToJson(Sample());
        var again = ProjectFile.ToJson(ProjectFile.FromJson(json));
        Assert.Equal(json, again);
    }

    [Fact]
    public void FileIsReadable()
    {
        var json = ProjectFile.ToJson(Sample());
        Assert.Contains("\"kind\": \"building\"", json);
        Assert.Contains("\"outer\": [[-10, 6], [10, 6], [10, -6], [-10, -6]]", json);
        Assert.Contains("\"building:levels\": \"4\"", json);   // tag keys are kept verbatim
        Assert.Contains("łódź", json);                          // not ł
        Assert.DoesNotContain("\"stage_seeds\"", json);        // empty collections are left out
        Assert.True(json.IndexOf("\"id\": \"b_1\"") < json.IndexOf("\"footprint\""), "id comes first");
    }

    [Fact]
    public void ReadsPolymorphicTree()
    {
        var p = ProjectFile.FromJson(ProjectFile.ToJson(Sample()));
        var b = Assert.IsType<BuildingNode>(Assert.IsType<SiteNode>(p.Nodes[0]).Children[0]);
        Assert.Equal(4, b.Facts.Levels);
        Assert.Single(b.Footprint.Holes);
        Assert.Equal(123, b.Source.Osm!.Id);
        Assert.Equal(new Vector2(1000.5f, -250), p.Geo!.Origin);
    }

    [Fact]
    public void RejectsUnknownFieldsWithLine()
    {
        var json = ProjectFile.ToJson(Sample()).Replace("\"levels\": 4", "\"levles\": 4");
        var e = Assert.Throws<ProjectFormatException>(() => ProjectFile.FromJson(json));
        Assert.Contains("line", e.Message);
    }

    [Fact]
    public void RejectsNewerFormatAndForeignFiles()
    {
        var json = ProjectFile.ToJson(new Project());
        Assert.Contains("newer", Assert.Throws<ProjectFormatException>(() => ProjectFile.FromJson(json.Replace("\"format_version\": 1", "\"format_version\": 99"))).Message);
        Assert.Throws<ProjectFormatException>(() => ProjectFile.FromJson(json.Replace("tecton.project", "something.else")));
        Assert.Throws<ProjectFormatException>(() => ProjectFile.FromJson("{ nope"));
    }

    [Fact]
    public void SaveIsAtomicAndLoads()
    {
        var dir = Directory.CreateTempSubdirectory("tecton");
        var path = Path.Combine(dir.FullName, "a", "p.tct");
        ProjectFile.Save(Sample(), path);
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Equal("Próżna 7 — test", ProjectFile.Load(path).Name);
    }
}

public class GeometryAndIdTests
{
    [Fact]
    public void TransformInverseRoundTrips()
    {
        var t = new Transform { Position = new Vector3(12, 3, -7), Rotation = 37 };
        var p = new Vector2(4.5f, -2);
        var back = Plan.Inverse(t, Plan.Apply(t, p));
        Assert.True(Vector2.Distance(p, back) < 1e-4f);
    }

    [Fact]
    public void RotationIsCounterClockwiseFromAbove()
    {
        // +X east turned 90° counter-clockwise (seen from above, +Z south) points north, which is -Z.
        var p = Plan.Apply(new Transform { Rotation = 90 }, new Vector2(1, 0));
        Assert.True(Vector2.Distance(p, new Vector2(0, -1)) < 1e-5f);
    }

    [Fact]
    public void NestedTransformsCompose()
    {
        var p = new Project();
        var site = new SiteNode { Id = "s", Transform = new Transform { Position = new(100, 0, 0), Rotation = 90 } };
        var b = Make.Building("b", x: 10);
        site.Children.Add(b);
        p.Nodes.Add(site);
        var world = p.ToProjectSpace(b)(Vector2.Zero);
        Assert.True(Vector2.Distance(world, new Vector2(100, -10)) < 1e-4f, world.ToString());
        Assert.True(Vector2.Distance(p.ToNodeSpace(b)(world), Vector2.Zero) < 1e-4f);
    }

    [Fact]
    public void UuidV5MatchesTheRfc()
    {
        var dns = new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8");
        Assert.Equal(new Guid("2ed6657d-e927-568b-95e1-2665a8aea6a2"), Ids.UuidV5(dns, "www.example.com"));
    }

    [Fact]
    public void AssetIdsAreStablePerProjectAndNode()
    {
        var p = new Project { Id = new Guid("11111111-2222-3333-4444-555555555555") };
        var a = Make.Building("b_1");
        Assert.Equal(Ids.AssetId(p, a), Ids.AssetId(p, Make.Building("b_1")));
        Assert.NotEqual(Ids.AssetId(p, a), Ids.AssetId(p, Make.Building("b_2")));
        Assert.Equal(Ids.SeedFor("b_1"), Ids.SeedFor("b_1"));
        Assert.True(Ids.SeedFor("b_1") <= int.MaxValue);
    }

    [Fact]
    public void NewIdsAvoidTakenOnes()
    {
        var taken = new HashSet<string>();
        for (var i = 0; i < 200; i++) Assert.True(taken.Add(Ids.New("building", taken.Contains)));
        Assert.All(taken, id => Assert.StartsWith("b_", id));
    }
}

public class OperationTests
{
    private static (Project, History) Setup()
    {
        var p = new Project();
        p.Nodes.Add(new SiteNode { Id = "s_1", Name = "Site" });
        return (p, new History(p));
    }

    [Fact]
    public void AddRemoveUndoRedo()
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1"), "s_1"));
        Assert.NotNull(p.Find("b_1"));
        h.Execute(new RemoveNode("b_1"));
        Assert.Null(p.Find("b_1"));
        h.Undo();
        Assert.Equal("s_1", p.ParentOf("b_1")!.Id);
        h.Undo();
        Assert.Null(p.Find("b_1"));
        h.Redo();
        Assert.NotNull(p.Find("b_1"));
    }

    [Fact]
    public void SetPropertyParsesAndUndoes()
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1")));
        h.Execute(new Batch("several", [new SetProperty("b_1", "levels", "5"), new SetProperty("b_1", "style", "kamienica"), new SetProperty("b_1", "position", "3,4")]));
        var b = (BuildingNode)p.Find("b_1")!;
        Assert.Equal(5, b.Facts.Levels);
        Assert.Equal("kamienica", b.Generator.Style);
        Assert.Equal(new Vector3(3, 0, 4), b.Transform.Position);
        h.Execute(new SetProperty("b_1", "levels", null));
        Assert.Null(b.Facts.Levels);
        h.Undo(); h.Undo();
        Assert.Null(b.Facts.Levels);
        Assert.Null(b.Generator.Style);
        Assert.Equal(Vector3.Zero, b.Transform.Position);
    }

    [Theory]
    [InlineData("levels", "0")]
    [InlineData("levels", "four")]
    [InlineData("decay", "1.5")]
    [InlineData("footprint", "0,0 1,1")]
    [InlineData("heritage", "maybe")]
    [InlineData("nonsense", "1")]
    public void BadValuesAreRefusedAndChangeNothing(string key, string value)
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1")));
        var before = ProjectFile.ToJson(p);
        Assert.Throws<OperationException>(() => h.Execute(new SetProperty("b_1", key, value)));
        Assert.Equal(before, ProjectFile.ToJson(p));
    }

    [Fact]
    public void FailedBatchRollsBack()
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1")));
        var before = ProjectFile.ToJson(p);
        Assert.Throws<OperationException>(() => h.Execute(new Batch("x", [new SetProperty("b_1", "levels", "7"), new SetProperty("b_1", "levels", "-1")])));
        Assert.Equal(before, ProjectFile.ToJson(p));
        Assert.Equal("add building 'b_1'", h.NextUndo);
    }

    [Fact]
    public void LockedNodesRefuseChanges()
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1"), "s_1"));
        h.Execute(new SetProperty("b_1", "locked", "true"));
        Assert.Throws<OperationException>(() => h.Execute(new SetProperty("b_1", "levels", "3")));
        Assert.Throws<OperationException>(() => h.Execute(new RemoveNode("b_1")));
        Assert.Throws<OperationException>(() => h.Execute(new RemoveNode("s_1")));   // nor through its parent
        h.Execute(new SetProperty("b_1", "locked", "false"));
        h.Execute(new SetProperty("b_1", "levels", "3"));
    }

    [Fact]
    public void BuildingsHoldNoChildrenAndNodesDontMoveIntoThemselves()
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1")));
        Assert.Throws<OperationException>(() => h.Execute(new AddNode(Make.Building("b_2"), "b_1")));
        h.Execute(new AddNode(new GroupNode { Id = "g_1" }, "s_1"));
        Assert.Throws<OperationException>(() => h.Execute(new MoveNode("s_1", "g_1")));
        h.Execute(new MoveNode("b_1", "g_1"));
        Assert.Equal("g_1", p.ParentOf("b_1")!.Id);
        h.Undo();
        Assert.Null(p.ParentOf("b_1"));
        Assert.Throws<OperationException>(() => h.Execute(new AddNode(Make.Building("b_1"))));   // duplicate id
    }

    [Fact]
    public void ResolveByIdOrUniqueName()
    {
        var (p, h) = Setup();
        h.Execute(new AddNode(Make.Building("b_1", name: "Kamienica")));
        h.Execute(new AddNode(Make.Building("b_2", name: "Twin")));
        h.Execute(new AddNode(Make.Building("b_3", name: "twin")));
        Assert.Equal("b_1", p.Resolve("kamienica", out _)!.Id);
        Assert.Null(p.Resolve("Twin", out var err));
        Assert.Contains("use an id", err);
        Assert.Equal("b_3", p.Resolve("b_3", out _)!.Id);
    }
}

public class ValidatorTests
{
    private static List<Issue> Check(BuildingNode b) => Validator.Check(new Project { Nodes = [b] });

    [Fact]
    public void CleanBuildingPasses() => Assert.Empty(Check(Make.Building("b")));

    [Fact]
    public void FindsBadFootprints()
    {
        var bow = Make.Building("b");
        bow.Footprint.Outer = [new(0, 0), new(10, 10), new(10, 0), new(0, 10)];
        Assert.Contains(Check(bow), i => i.Code == "footprint.self_intersecting");
        Assert.Contains(Check(Make.Building("b", 1, 1)), i => i.Code == "footprint.too_small");
        var hole = Make.Building("b");
        hole.Footprint.Holes.Add([new(50, 50), new(51, 50), new(51, 51)]);
        Assert.Contains(Check(hole), i => i.Code == "footprint.hole_outside");
    }

    [Fact]
    public void FindsBadFactsAndDuplicateIds()
    {
        var b = Make.Building("b");
        b.Facts.Height = 5; b.Facts.MinHeight = 6; b.Facts.Levels = 10;
        var issues = Check(b);
        Assert.Contains(issues, i => i.Code == "facts.min_height_above_height");
        Assert.Contains(issues, i => i.Code == "facts.low_storeys");
        Assert.Contains(Validator.Check(new Project { Nodes = [Make.Building("x"), Make.Building("x")] }), i => i.Code == "node.duplicate_id");
    }
}

public class OverlapTests
{
    [Fact]
    public void TouchingIsFineOverlappingIsNot()
    {
        // wall to wall: a party wall, no warning
        Assert.DoesNotContain(Validator.Check(new Project { Nodes = [Make.Building("a"), Make.Building("b", x: 20)] }), i => i.Code == "buildings.overlap");
        // 2 m into each other
        Assert.Contains(Validator.Check(new Project { Nodes = [Make.Building("a"), Make.Building("b", x: 18)] }), i => i.Code == "buildings.overlap");
        // one entirely inside the other
        Assert.Contains(Validator.Check(new Project { Nodes = [Make.Building("a", 30, 30), Make.Building("b", 4, 4)] }), i => i.Code == "buildings.overlap");
        // a cross: edges cross but no corner is inside the other
        Assert.True(Plan.Overlap(Plan.Rectangle(20, 4), Plan.Rectangle(4, 20)));
        // hidden buildings don't count
        var hidden = Make.Building("b", x: 18);
        hidden.Visible = false;
        Assert.DoesNotContain(Validator.Check(new Project { Nodes = [Make.Building("a"), hidden] }), i => i.Code == "buildings.overlap");
    }
}
