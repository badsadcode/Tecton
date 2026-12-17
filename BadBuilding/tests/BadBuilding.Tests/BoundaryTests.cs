using System.Numerics;
using System.Text.Json;
using BadBuilding.Boundaries;
using BadBuilding.Export;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Fences and walls (D70).</summary>
public class BoundaryTests
{
    private static BoundaryRequest Yard(string style, params (float At, float Width, string Kind)[] gates) => new()
    {
        Id = "fence:test", Seed = 7, Style = style,
        Path = [new(0, 0), new(20, 0), new(20, 12)],
        Gates = gates.Select(g => new Gate(g.At, g.Width, g.Kind)).ToList(),
    };

    [Fact]
    public void Every_style_builds_with_its_gates()
    {
        foreach (var style in BoundaryGenerator.Styles)
        {
            var b = BoundaryGenerator.Generate(Yard(style, (6, 3.5f, "gate"), (12, 1f, "wicket"), (26, 1.2f, "opening")));
            Assert.False(b.Report.HasErrors, style);
            Assert.Equal(32f, Convert.ToSingle(b.Report.Metrics["length"]), 2);
            // two leaves for a wide gate, one for a wicket, nothing in an opening
            var gates = b.Modules.Where(m => m.Type == "gate").ToList();
            Assert.Equal(2, gates.Count);
            Assert.Equal(["gate", "wicket"], b.Markers.Select(m => m.Kind).Order());
            Assert.All(b.Modules.Where(m => m.Type is "fence" or "gate" or "mass"), m => Assert.False(m.Mesh.IsEmpty, $"{style} {m.Type}"));
            // the GLB writes, with its collision
            Assert.NotEmpty(GlbWriter.Write(b, collision: true));
        }
    }

    [Fact]
    public void The_gaps_are_empty()
    {
        // nothing of the fence itself in a gate's gap (the gate's own leaves are a part apart)
        var b = BoundaryGenerator.Generate(Yard("wooden_picket", (6, 3.5f, "gate"), (14, 1.2f, "opening")));
        foreach (var m in b.Modules.Where(m => m.Type is "fence" or "fence_detail" or "mass"))
            foreach (var p in m.Mesh.Positions.Where(p => p.Y > 0.1f && MathF.Abs(p.Z) < 0.5f))
            {
                Assert.False(p.X > 4.35f + 0.1f && p.X < 7.65f - 0.1f, $"{m.Type} at {p} in the gate");
                Assert.False(p.X > 13.5f && p.X < 14.5f, $"{m.Type} at {p} in the opening");
            }
    }

    [Fact]
    public void Gates_say_how_they_swing()
    {
        var b = BoundaryGenerator.Generate(Yard("metal_railing", (6, 3.5f, "gate"), (12, 1f, "wicket")));
        var pivot = Noor.Pivot(b);
        var gate = b.Modules.First(m => m.Type == "gate");
        var json = JsonSerializer.SerializeToElement(gate.Extras!["gate"]);
        var leaves = json.GetProperty("leaves");
        Assert.Equal(2, leaves.GetArrayLength());
        // the first leaf hangs on the post at the gap's start (4.25 m along), measured from the export's origin
        var hinge = leaves[0].GetProperty("hinge").EnumerateArray().Select(e => e.GetSingle()).ToArray();
        Assert.Equal(4.25f + 0.07f, hinge[0] + pivot.X, 1);
        Assert.Equal(0f, hinge[2] + pivot.Z, 2);
        // and shuts towards the other leaf
        Assert.Equal(1f, leaves[0].GetProperty("shut_direction")[0].GetSingle(), 3);
        Assert.Equal(-1f, leaves[1].GetProperty("shut_direction")[0].GetSingle(), 3);
    }

    [Fact]
    public void Light_fences_follow_the_slope_and_walls_step_down_it()
    {
        static (float Lo, float Hi) TopAt(BadBuilding.Model.Building b, float x) =>
            (b.Modules.First(m => m.Type == "fence").Mesh.Positions.Where(p => MathF.Abs(p.X - x) < 0.3f && MathF.Abs(p.Z) < 0.5f).Select(p => p.Y).DefaultIfEmpty().Min(),
             b.Modules.First(m => m.Type == "fence").Mesh.Positions.Where(p => MathF.Abs(p.X - x) < 0.3f && MathF.Abs(p.Z) < 0.5f).Select(p => p.Y).DefaultIfEmpty().Max());
        var slope = new BoundaryRequest { Seed = 1, Style = "chain_link", Path = [new(0, 0), new(20, 0)], Ground = [0, 2] };
        var chain = BoundaryGenerator.Generate(slope);
        // the mesh's top rises with the ground: about 1.5 m over it at both end posts
        Assert.InRange(TopAt(chain, 0.1f).Hi, 1.4f, 1.8f);
        Assert.InRange(TopAt(chain, 19.9f).Hi, 3.3f, 3.7f);
        var wall = BoundaryGenerator.Generate(slope with { Style = "plaster_wall" });
        // a wall's stretch is level: its top is the same across a stretch, stepping up from one to the next
        var wallTops = wall.Modules.First(m => m.Type == "fence").Mesh.Positions.Where(p => p.X > 0.1f && p.X < 3.9f).Max(p => p.Y);
        var later = wall.Modules.First(m => m.Type == "fence").Mesh.Positions.Where(p => p.X > 16.1f && p.X < 19.9f).Max(p => p.Y);
        Assert.True(later > wallTops + 1, $"{wallTops} then {later}");
        // and goes down into the ground at its low end: no gap under it
        Assert.True(wall.Modules.First(m => m.Type == "fence").Mesh.Positions.Where(p => p.X > 0.1f && p.X < 3.9f).Min(p => p.Y) < 0);
    }

    [Fact]
    public void Gates_stand_on_the_ground_on_a_slope()
    {
        // up on a hillside, a gate is as tall as its fence, from the ground up: not hanging from its top down to zero
        foreach (var style in BoundaryGenerator.Styles)
        {
            var b = BoundaryGenerator.Generate(new BoundaryRequest { Seed = 3, Style = style, Path = [new(0, 0), new(20, 0)], Ground = [5, 6], Gates = [new(10, 3)] });
            var gate = b.Modules.Single(m => m.Type == "gate").Mesh.Positions;
            Assert.InRange(gate.Min(p => p.Y), 5.4f, 5.7f);
            Assert.InRange(gate.Max(p => p.Y) - gate.Min(p => p.Y), 0.8f, 3f);
        }
    }

    [Fact]
    public void A_closed_fence_goes_round()
    {
        var r = new BoundaryRequest { Seed = 2, Style = "wooden_boards", Path = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)], Closed = true };
        var b = BoundaryGenerator.Generate(r);
        Assert.Equal(40f, Convert.ToSingle(b.Report.Metrics["length"]), 2);
        // the fourth side is there
        Assert.Contains(b.Modules.First(m => m.Type == "fence").Mesh.Positions, p => MathF.Abs(p.X) < 0.2f && p.Z > 3 && p.Z < 7 && p.Y > 1);
        Assert.Equal(20f, Convert.ToSingle(BoundaryGenerator.Generate(r with { Closed = false }).Report.Metrics["length"]) - 10f, 2);
    }

    [Fact]
    public void The_same_request_makes_the_same_fence_and_decay_takes_parts_away()
    {
        var r = Yard("wooden_picket", (6, 3.5f, "gate"));
        Assert.Equal(GlbWriter.Write(BoundaryGenerator.Generate(r)), GlbWriter.Write(BoundaryGenerator.Generate(r)));
        Assert.True(BoundaryGenerator.Generate(r with { Decay = 0.8f }).TriangleCount < BoundaryGenerator.Generate(r).TriangleCount);
    }

    [Fact]
    public void A_bad_request_says_so()
    {
        var b = BoundaryGenerator.Generate(new BoundaryRequest { Seed = 1, Path = [new(0, 0)] });
        Assert.Contains(b.Report.Issues, i => i.Code == "fence.path" && i.Severity == Severity.Error);
        var odd = BoundaryGenerator.Generate(new BoundaryRequest { Seed = 1, Style = "hedge", Path = [new(0, 0), new(5, 0)] });
        Assert.Contains(odd.Report.Issues, i => i.Code == "fence.style");
        Assert.False(odd.Report.HasErrors);
        // a gate too wide for its fence, or over another, is left out rather than breaking it
        var tight = BoundaryGenerator.Generate(new BoundaryRequest { Seed = 1, Path = [new(0, 0), new(5, 0)], Gates = [new(2.5f, 6f), new(2, 1), new(2.4f, 1)] });
        Assert.Single(tight.Markers);
    }

    [Fact]
    public void It_exports_as_a_noor_asset()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bb-fence-" + Guid.NewGuid().ToString("N"));
        try
        {
            var b = BoundaryGenerator.Generate(Yard("brick_wall", (6, 3f, "gate")));
            BuildingFiles.Save(b, dir, "wall");
            var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "wall.noor.json"))).RootElement;
            Assert.Equal("mesh", manifest.GetProperty("collision").GetString());
            Assert.Contains("osm.fence", manifest.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
            Assert.True(File.Exists(Path.Combine(dir, "wall.glb")));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
