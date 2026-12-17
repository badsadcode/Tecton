using System.Numerics;
using System.Text.Json;
using Tecton.Geo;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;
using Tecton.Validation;

namespace Tecton.Tests;

/// <summary>Fences and walls (T57).</summary>
public class FenceTests
{
    private static FenceNode Fence(string id = "f_1", params Vector2[] points) => new()
    {
        Id = id, Name = "Fence", Seed = 5, Style = "wooden_boards",
        Points = points.Length > 0 ? [.. points] : [new(-10, 0), new(10, 0)],
    };

    [Fact]
    public void A_fence_is_a_node_with_properties()
    {
        var f = Fence();
        var p = new Project { Nodes = [f] };
        var h = new History(p);
        h.Execute(new Batch("fence", [
            new SetProperty("f_1", "style", "concrete_panel"),
            new SetProperty("f_1", "height", "2.4"),
            new SetProperty("f_1", "gates", "5:3.5:gate; 12:1:wicket"),
            new SetProperty("f_1", "closed", "true"),
            new SetProperty("f_1", "path", "0,0 10,0 10,10"),
        ]));
        Assert.Equal("concrete_panel", f.Style);
        Assert.Equal(2.4f, f.Height);
        Assert.True(f.Closed);
        Assert.Equal(3, f.Points.Count);
        Assert.Equal([5f, 12f], f.Gates.Select(g => g.At));
        Assert.Equal("wicket", f.Gates[1].Kind);
        Assert.Equal("5:3.5:gate; 12:1:wicket", Properties.Find("gates")!.Get(f));
        // what isn't a fence's
        Assert.ThrowsAny<Exception>(() => h.Execute(new SetProperty("f_1", "style", "hedge")));
        Assert.ThrowsAny<Exception>(() => h.Execute(new SetProperty("f_1", "gates", "5:3:door")));
        Assert.ThrowsAny<Exception>(() => h.Execute(new SetProperty("f_1", "path", "0,0")));
        Assert.False(Properties.Find("levels")!.AppliesTo(f));
        // and it comes back from its file as a fence
        var back = Assert.IsType<FenceNode>(ProjectFile.FromJson(ProjectFile.ToJson(p)).Nodes[0]);
        Assert.Equal(f.Gates.Count, back.Gates.Count);
        Assert.Equal("fence", back.Kind);
        h.Undo();
        Assert.Equal("wooden_boards", f.Style);
    }

    [Fact]
    public void A_fence_too_short_is_a_problem()
    {
        var p = new Project { Nodes = [Fence("f_1", new(0, 0), new(0.1f, 0))] };
        Assert.Contains(Validator.Check(p), i => i.Code == "fence.too_short");
        Assert.DoesNotContain(Validator.Check(new Project { Nodes = [Fence()] }), i => i.NodeId == "f_1");
    }

    [Fact]
    public void It_stands_on_the_ground()
    {
        var f = Fence();
        var p = new Project { Nodes = [TerrainTests.Slope(), f] };
        var r = Bridge.ToRequest(p, f);
        Assert.Equal([4f, 6f], r.Ground);   // 10 m west and east of the middle of a slope 10 m in 100
        var m = Scene.Build(p, f, Scene.Key(p, f));
        Assert.True(m.Ok, m.Summary);
        Assert.InRange(m.Min.Y, 3f, 4f);    // into the ground at the low end
        Assert.InRange(m.Max.Y, 7.5f, 8.5f);  // boards 1.8 m over the high end
        // the key changes with the ground
        var flat = new Project { Nodes = [Fence()] };
        Assert.NotEqual(Scene.Key(flat, (FenceNode)flat.Nodes[0]), Scene.Key(p, f));
    }

    [Fact]
    public void You_walk_into_a_fence_and_through_its_gate()
    {
        var f = Fence();
        f.Gates = [new GateDef { At = 15, Width = 1.2f, Kind = "wicket" }];   // at x = 5
        var p = new Project { Nodes = [f] };
        var world = WalkWorld.From(p, [Scene.Build(p, f, "")]);
        Walker At(float x) { var w = new Walker(); w.Place(world, new Vector2(x, 3)); w.Face(new Vector2(0, -1)); return w; }
        var blocked = At(-3);
        for (var t = 0f; t < 4; t += 1 / 60f) blocked.Step(world, new Vector2(0, 1), 1 / 60f, false);
        Assert.True(blocked.Feet.Z > 0, $"walked through the fence to {blocked.Feet}");
        var through = At(5);
        for (var t = 0f; t < 4; t += 1 / 60f) through.Step(world, new Vector2(0, 1), 1 / 60f, false);
        Assert.True(through.Feet.Z < -1, $"stuck at the wicket, at {through.Feet}");
    }

    [Fact]
    public void The_command_line_adds_a_fence()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tecton-fence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "yard.tct");
            var o = new StringWriter();
            Assert.Equal(0, Cli.Cli.Run(["new", file], o, o));
            Assert.Equal(0, Cli.Cli.Run(["add", "fence", file, "--path", "0,0 12,0 12,8", "--style", "metal_railing", "--gates", "6:4", "--at", "5,5"], o, o));
            Assert.NotEqual(0, Cli.Cli.Run(["add", "fence", file, "--rect", "10x5"], o, o));
            var f = Assert.IsType<FenceNode>(ProjectFile.Load(file).Nodes.Single());
            Assert.Equal("metal_railing", f.Style);
            Assert.Equal(new Vector3(5, 0, 5), f.Transform.Position);
            Assert.Single(f.Gates);
            Assert.NotEqual(0ul, f.Seed);
            // and exports it beside the buildings, kind "fence"
            Assert.Equal(0, Cli.Cli.Run(["export", file, "--out", Path.Combine(dir, "out")], o, o));
            var manifest = JsonDocument.Parse(File.ReadAllText(Directory.GetFiles(Path.Combine(dir, "out"), "*.tecton-export.json").Single())).RootElement;
            var asset = manifest.GetProperty("assets").EnumerateArray().Single();
            Assert.Equal("fence", asset.GetProperty("kind").GetString());
            Assert.True(File.Exists(Path.Combine(dir, "out", asset.GetProperty("model").GetString()!)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Fences_and_walls_come_from_the_map()
    {
        var map = new OsmFixture();
        map.Rect(100, 0, 0, 10, 8, ("building", "house"));
        // a chain-link fence round the garden, its gate a node on it; a brick wall; a hedge (not ours)
        var a = map.Node(-15, -12); var b = map.Node(15, -12); var gate = map.Node(15, 0, ("barrier", "gate"), ("width", "3")); var c = map.Node(15, 12); var d = map.Node(-15, 12);
        map.Way(200, [a, b, gate, c, d, a], ("barrier", "fence"), ("fence_type", "chain_link"));
        map.Way(201, [map.Node(-30, -12), map.Node(-30, 12)], ("barrier", "wall"), ("material", "brick"), ("height", "2.2"));
        map.Way(202, [map.Node(30, -12), map.Node(30, 12)], ("barrier", "hedge"));
        var p = new Project();
        var (op, r) = OsmImport.Import(p, map.Data(), new OsmImportOptions { Name = "Map" });
        new History(p).Execute(op);
        Assert.Equal(2, r.Fences);
        var fences = p.Walk().Select(e => e.Node).OfType<FenceNode>().ToList();
        var garden = fences.Single(f => f.Source.Osm!.Id == 200);
        Assert.Equal("chain_link", garden.Style);
        Assert.True(garden.Closed);
        Assert.Equal(5, garden.Points.Count);   // the gate's node is a point on the line too
        var g = Assert.Single(garden.Gates);
        Assert.Equal(30 + 12, g.At, 0);   // along the north side, then half way down the east one
        Assert.Equal(3, g.Width, 2);
        var wall = fences.Single(f => f.Source.Osm!.Id == 201);
        Assert.Equal("brick_wall", wall.Style);
        Assert.Equal(2.2f, wall.Height);
        // and they're built
        Assert.All(fences, f => Assert.True(Scene.Build(p, f, "").Ok));
        Assert.Equal("metal_railing", OsmImport.FenceStyleOf("fence", new Dictionary<string, string> { ["fence_type"] = "railing" }));
        Assert.Null(OsmImport.FenceStyleOf("hedge", new Dictionary<string, string>()));
    }
}
