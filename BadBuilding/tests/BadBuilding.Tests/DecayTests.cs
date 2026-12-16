using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>Abandonment (D46): broken and boarded openings, roof holes, grime; inside, rubble and an open ceiling.</summary>
public class DecayTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest House(float decay, ulong seed = 3, int levels = 2) => new()
    {
        Id = $"test:ruin{seed}", Seed = seed, Outer = Rect(14, 11), Type = "house", Levels = levels, FromOsm = false, Decay = decay,
        Streets = [new StreetLine([new(-40, -12), new(40, -12)])],
    };

    private static int Tris(Building b, string role) => b.Modules.Sum(m => m.Mesh.Groups.TryGetValue(role, out var i) ? i.Count / 3 : 0);

    [Fact]
    public void No_decay_changes_nothing()
    {
        var a = BuildingGenerator.Generate(House(0));
        var b = BuildingGenerator.Generate(House(0) with { Decay = 0 });
        Assert.Equal(a.Modules.Sum(m => m.Mesh.TriangleCount), b.Modules.Sum(m => m.Mesh.TriangleCount));
        Assert.Equal(0, Tris(a, Decay.Void));
        Assert.DoesNotContain(a.Markers, m => m.Kind == "roof_hole");
    }

    [Fact]
    public void A_ruin_has_broken_and_boarded_openings_a_holed_roof_and_grime()
    {
        var fresh = BuildingGenerator.Generate(House(0));
        var ruin = BuildingGenerator.Generate(House(0.95f));
        Assert.True(Tris(ruin, Decay.Void) >= 4, $"voids {Tris(ruin, Decay.Void)}");
        Assert.True(Tris(ruin, Decay.Boards) > 0, "no boards");
        Assert.True(Tris(ruin, "glass") < Tris(fresh, "glass") + Tris(ruin, Decay.Void), "panes not broken");
        Assert.Contains(ruin.Markers, m => m.Kind == "roof_hole");
        Assert.True(ruin.Materials["wall"].Color.Length() < fresh.Materials["wall"].Color.Length(), "no grime");
        Assert.DoesNotContain(ruin.Report.Issues, i => i.Severity == Validation.Severity.Error);
    }

    [Fact]
    public void Inside_a_ruin_rubble_lies_under_an_open_ceiling()
    {
        var ruin = BuildingGenerator.Generate(House(0.95f));
        var s = Shell.Of(ruin)!;
        Assert.True(s.RoofHoles.Count > 0);
        Assert.Contains(s.Openings, o => o.Kind == "broken");
        var m = InteriorGenerator.Generate(s, out var why);
        Assert.True(m != null, why);
        var clean = InteriorGenerator.Generate(Shell.Of(BuildingGenerator.Generate(House(0)))!)!;
        int Ceil(InteriorModel x) => x.Mesh.Groups.TryGetValue("ceiling", out var i) ? i.Count : 0;
        Assert.True(m!.Mesh.Groups.ContainsKey("rubble"), "no rubble");
        Assert.True(m.Furniture.Count < clean.Furniture.Count, $"nothing looted ({m.Furniture.Count} vs {clean.Furniture.Count})");
        int Win(InteriorModel x) => x.Mesh.Groups.TryGetValue("window", out var i) ? i.Count : 0;
        Assert.True(Win(m) < Win(clean), "the broken panes still have glass inside");
        Assert.True(Ceil(m) != Ceil(clean), "the ceiling is whole under the roof's holes");
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Validation.Severity.Error);
    }

    [Fact]
    public void The_same_ruin_every_time()
    {
        var a = BuildingGenerator.Generate(House(0.7f, seed: 8));
        var b = BuildingGenerator.Generate(House(0.7f, seed: 8));
        Assert.Equal(a.Modules.Sum(m => m.Mesh.TriangleCount), b.Modules.Sum(m => m.Mesh.TriangleCount));
        Assert.Equal(a.Markers.Count(m => m.Kind == "roof_hole"), b.Markers.Count(m => m.Kind == "roof_hole"));
    }

    [Theory]
    [InlineData("apartments", 5)]
    [InlineData("barn", 1)]
    public void Other_styles_decay_too(string type, int levels)
    {
        var r = new BuildingRequest { Id = "test:" + type, Seed = 4, Outer = Rect(30, 12), Type = type, Levels = levels, FromOsm = false, Decay = 0.9f };
        var b = BuildingGenerator.Generate(r);
        Assert.True(Tris(b, Decay.Void) > 0, $"{b.Plan!.Style}: no broken openings");
        Assert.DoesNotContain(b.Report.Issues, i => i.Severity == Validation.Severity.Error);
    }
}
