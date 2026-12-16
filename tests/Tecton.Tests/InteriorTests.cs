using System.Text.Json;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;

namespace Tecton.Tests;

public class InteriorTests
{
    private static (Project P, BuildingNode B) Block(string style = "prl_block", float w = 30, float d = 12, int levels = 4)
    {
        var b = Make.Building("b_1", w, d);
        b.Generator.Style = style;
        b.Facts.Levels = levels;
        b.Interior = new InteriorSettings();
        return (new Project { Nodes = [b] }, b);
    }

    [Fact]
    public void SettingsArePropertiesAndRoundTrip()
    {
        var p = new Project { Nodes = [Make.Building("b_1")] };
        var h = new History(p);
        h.Execute(new SetProperty("b_1", "interior", "generated"));
        h.Execute(new SetProperty("b_1", "interior_seed", "99"));
        h.Execute(new SetProperty("b_1", "furnished", "false"));
        var b = (BuildingNode)p.Nodes[0];
        Assert.Equal(99ul, b.Interior!.Seed);
        Assert.False(b.Interior.Furnished);
        var back = (BuildingNode)ProjectFile.FromJson(ProjectFile.ToJson(p)).Nodes[0];
        Assert.Equal(99ul, back.Interior!.Seed);
        h.Execute(new SetProperty("b_1", "interior", "none"));
        Assert.Null(b.Interior);
        Assert.Throws<OperationException>(() => h.Execute(new SetProperty("b_1", "interior_seed", "5")));   // nothing to seed
        Assert.DoesNotContain("\"interior\"", ProjectFile.ToJson(new Project { Nodes = [Make.Building("x")] }));   // exteriors stay lean
    }

    [Fact]
    public void BlocksOfFlatsGetRoomsDoorsAndFurniture()
    {
        var (p, b) = Block();
        var m = Scene.Build(p, b, "");
        var plan = Assert.IsType<InteriorPlan>(m.Plan);
        Assert.Equal(4, plan.Levels);
        Assert.Contains(plan.Rooms, r => r.Kind == "stair");
        Assert.Contains(plan.Rooms, r => r.Kind == "kitchen");
        Assert.NotEmpty(plan.Doors);
        Assert.NotEmpty(plan.Furniture);
        Assert.True(m.Interior.Length > 0);
        // the plan is in project space, inside the outline (30 × 12 centred on the origin)
        Assert.All(plan.Rooms.SelectMany(r => r.Quads).SelectMany(q => q), v => { Assert.InRange(v.X, -15.1f, 15.1f); Assert.InRange(v.Y, -6.1f, 6.1f); });
        Assert.Equal(plan.StoreyHeight, m.CutHeight(1)!.Value - m.CutHeight(0)!.Value, 3);   // cuts are a storey apart
        Assert.Null(m.CutHeight(9));
        Assert.Contains("rooms", m.Summary);
    }

    [Fact]
    public void FurnitureCanBeLeftOutAndTheLayoutRerolled()
    {
        var (p, b) = Block();
        var furnished = Scene.Build(p, b, "").Plan!;
        b.Interior!.Furnished = false;
        Assert.Empty(Scene.Build(p, b, "").Plan!.Furniture);
        Assert.True(BadBuilding.Interior.InteriorGenerator.Furnish);   // the shared switch is put back
        b.Interior.Furnished = true;
        b.Interior.Seed = 12345;
        var other = Scene.Build(p, b, "").Plan!;
        Assert.NotEqual(furnished.Furniture.Select(f => f.Kind + f.Quad[0]), other.Furniture.Select(f => f.Kind + f.Quad[0]));
    }

    [Fact]
    public void StylesWithoutInteriorsSaySo()
    {
        var (p, b) = Block("office", 22, 14, 5);
        var m = Scene.Build(p, b, "");
        Assert.Null(m.Plan);
        Assert.Contains(m.Issues, i => i.Code == "interior.unavailable" && i.Message.Contains("office"));
    }

    [Fact]
    public void KamieniceHaveInteriorsNow()
    {
        // BadBuilding D49: a street-front tenement, staircase behind the street door, flats either side of the landing
        var (p, b) = Block("kamienica", 22, 14, 5);
        var plan = Scene.Build(p, b, "").Plan;
        Assert.NotNull(plan);
        Assert.Contains(plan!.Rooms, r => r.Kind == "stair");
        Assert.True(plan.Rooms.Select(r => r.Flat).OfType<string>().Distinct().Count() >= 4);
    }

    [Fact]
    public void ExportWritesTheInteriorBesideTheExterior()
    {
        var (p, b) = Block();
        b.Name = "Blok";
        var dir = Directory.CreateTempSubdirectory().FullName;
        var (manifest, assets, _) = Exporter.Export(p, dir);
        var a = Assert.Single(assets);
        Assert.Equal("Blok/Blok.interior.glb", a.InteriorModel);
        Assert.True(File.Exists(Path.Combine(dir, "Blok", "Blok.interior.glb")));
        using var plan = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "Blok", "Blok.interior.json")));
        Assert.Equal("tecton.interior", plan.RootElement.GetProperty("format").GetString());
        Assert.True(plan.RootElement.GetProperty("rooms").GetArrayLength() > 10);
        Assert.True(plan.RootElement.GetProperty("doorways").GetArrayLength() > 5);
        using var m = JsonDocument.Parse(File.ReadAllText(manifest));
        Assert.Equal("Blok/Blok.interior.json", m.RootElement.GetProperty("assets")[0].GetProperty("interior").GetProperty("plan").GetString());
        // a style without interiors says why in the manifest, and exports its exterior as usual
        b.Generator.Style = "office";
        var (_, again, _) = Exporter.Export(p, Directory.CreateTempSubdirectory().FullName);
        Assert.Contains("office", again[0].InteriorNote);
        Assert.Null(again[0].InteriorModel);
    }

    [Fact]
    public void CutawayRendersDiffer()
    {
        var (p, _) = Block();
        var whole = Renderer.Render(p, new RenderOptions { Width = 120, Height = 80, Samples = 1 }).Png;
        var cut = Renderer.Render(p, new RenderOptions { Width = 120, Height = 80, Samples = 1, Cut = 1 }).Png;
        Assert.NotEqual(whole, cut);
    }
}
