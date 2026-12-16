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
    public void BuildingsWithoutInteriorsSaySo()
    {
        // (every style has interiors since BadBuilding D67; a shed you can't turn round in doesn't)
        var (p, b) = Block("garages", 2.4f, 2.4f, 1);
        var m = Scene.Build(p, b, "");
        Assert.Null(m.Plan);
        Assert.Contains(m.Issues, i => i.Code == "interior.unavailable" && i.Message.Contains("too small"));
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
        // a building without an interior says why in the manifest, and exports its exterior as usual
        b.Generator.Style = "garages";
        b.Facts.Levels = 1;
        b.Footprint = new Footprint { Outer = Geometry.Plan.Rectangle(2.4f, 2.4f) };
        var (_, again, _) = Exporter.Export(p, Directory.CreateTempSubdirectory().FullName);
        Assert.Contains("too small", again[0].InteriorNote);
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

    [Fact]
    public void ACourtyardTenementsFrontHouseHasRoomsAndTheBramaStaysOpen()
    {
        // BadBuilding D52: a tenement round a yard, between neighbours: the front house gets its interior
        var b = Make.Building("b_1", 28, 30);
        b.Generator.Style = "kamienica";
        b.Facts.Levels = 5;
        b.Footprint.Holes = [[new(-9, -2), new(9, -2), new(9, 9), new(-9, 9)]];   // the yard behind the front house (z = -15..-2)
        b.Interior = new InteriorSettings();
        var west = Make.Building("b_2", 20, 30, x: -24);
        var east = Make.Building("b_3", 20, 30, x: 24);
        var street = new StreetNode { Id = "t_1", Name = "Ulica", Points = [new(-60, -21), new(60, -21)] };   // north of the front house
        var p = new Project { Nodes = [b, west, east, street] };
        var m = Scene.Build(p, b, "");
        Assert.DoesNotContain(m.Issues, i => i.Code == "interior.unavailable");
        var plan = m.Plan!;
        Assert.Contains(plan.Rooms, r => r.Kind == "stair");
        // nothing on the ground floor in the yard's width, straight through from the street (the brama is there)
        Assert.Contains(plan.Rooms, r => r.Storey == 2 && r.Kind == "kitchen");
    }

    [Fact]
    public void APokojBerlinskisDoorwayIsFoundFromEitherOfItsRooms()
    {
        // BadBuilding D54: the doorway between the front house and a side wing is kept in one section's storey
        var b = Make.Building("b_1", 28, 30);
        b.Generator.Style = "kamienica";
        b.Facts.Levels = 5;
        b.Footprint.Holes = [[new(-7, -2), new(7, -2), new(7, 8), new(-7, 8)]];
        b.Interior = new InteriorSettings();
        var p = new Project { Nodes = [b, Make.Building("b_2", 20, 30, x: -24), Make.Building("b_3", 20, 30, x: 24), new StreetNode { Id = "t_1", Points = [new(-60, -21), new(60, -21)] }] };
        string? Try(Func<BadBuilding.Interior.AuthoredPlan, string?> e) => Interiors.EditPlan(p, b, (pl, _) => e(pl), out _);
        (string A, string B) door = ("", "");
        Try(pl =>
        {
            var front = pl.Sections[0].Storeys.SelectMany(x => x.Rooms).Select(r => r.Id).ToHashSet();
            var d = pl.Sections.Skip(1).SelectMany(x => x.Storeys).SelectMany(x => x.Doors).First(d => front.Contains(d.From) != front.Contains(d.To));
            door = (d.From, d.To);
            return null;
        });
        Assert.NotEqual("", door.A);
        foreach (var (a, c) in new[] { door, (door.B, door.A) })
        {
            Assert.NotNull(PlanEdits.FindDoor(PlanOf(p, b), a, c, null));
            // a door leaf there: BadBuilding builds none yet, and says so
            var why = Try(pl => PlanEdits.SetLeaf(pl, a, c, null, true));
            Assert.NotNull(why);
            Assert.Contains("leaf", why);
        }
        // nor can the user join two sections themselves: two outer walls apart
        Assert.Contains("different parts", Try(pl => PlanEdits.AddDoor(pl, door.A, door.B, null)));
    }

    private static BadBuilding.Interior.AuthoredPlan PlanOf(Project p, BuildingNode b)
    {
        BadBuilding.Interior.AuthoredPlan? plan = null;
        Interiors.EditPlan(p, b, (pl, _) => { plan = pl; return null; }, out _);
        return plan!;
    }

    [Fact]
    public void SocialistRealistAndBrutalistBlocksGetFlats()
    {
        // BadBuilding D57: the two styles' blocks of flats get interiors (on columns too since D59)
        foreach (var style in new[] { "socrealism", "brutalism" })
        {
            int built = 0, setBack = 0;
            for (ulong seed = 1; seed <= 16; seed++)
            {
                var (p, b) = Block(style, 48, 13, 7);
                b.Facts.Type = "apartments";
                b.Generator.Seed = seed;
                var m = Scene.Build(p, b, "");
                if (m.Plan is { } plan)
                {
                    Assert.Contains(plan.Rooms, r => r.Storey == 3 && r.Kind == "kitchen");
                    built++;
                }
                else setBack++;
            }
            Assert.True(built >= 14, $"{style}: only {built} of 16 got flats ({16 - built} didn't)");
        }
        // a brutalist office keeps its function: offices off a corridor, no flats (D60)
        var (po, office) = Block("brutalism", 48, 13, 7);
        office.Facts.Type = "office";
        var plan2 = Scene.Build(po, office, "").Plan;
        Assert.NotNull(plan2);
        Assert.Contains(plan2!.Rooms, r => r.Kind == "office");
        Assert.DoesNotContain(plan2.Rooms, r => r.Kind is "kitchen" or "bedroom");
    }

    [Fact]
    public void ShopsGetAShopFloorAndABackRoom()
    {
        // BadBuilding D64
        var (p, b) = Block("shop", 14, 11, 1);
        b.Facts.Type = "retail";
        var plan = Scene.Build(p, b, "").Plan;
        Assert.NotNull(plan);
        foreach (var kind in new[] { "shop", "backroom" })
        {
            Assert.Contains(plan!.Rooms, r => r.Kind == kind);
            Assert.Contains(kind, Interiors.FurnishedKinds);
        }
        Assert.Contains(plan!.Furniture, f => f.Kind == "shop_shelf");
    }

    [Fact]
    public void FactoriesAndWarehousesGetTheirHalls()
    {
        // BadBuilding D65
        foreach (var (type, kind) in new[] { ("industrial", "workshop"), ("warehouse", "warehouse") })
        {
            var (p, b) = Block("industrial", 48, 22, 1);
            b.Facts.Type = type;
            var plan = Scene.Build(p, b, "").Plan;
            Assert.True(plan != null, type);
            foreach (var k in new[] { kind, "changing" })
            {
                Assert.Contains(plan!.Rooms, r => r.Kind == k);
                Assert.Contains(k, Interiors.FurnishedKinds);
            }
        }
    }

    [Fact]
    public void PlacesOfWorshipGetTheirRooms()
    {
        // BadBuilding D66
        foreach (var (style, type, kind) in new[] { ("church", "church", "sacristy"), ("orthodox_church", "church", "sanctuary"), ("mosque", "mosque", "prayer_hall") })
        {
            var (p, b) = Block(style, 36, 18, 1);
            b.Facts.Type = type;
            var plan = Scene.Build(p, b, "").Plan;
            Assert.True(plan != null, style);
            foreach (var k in new[] { kind, "porch" })
            {
                Assert.Contains(plan!.Rooms, r => r.Kind == k);
                Assert.Contains(k, Interiors.FurnishedKinds);
            }
        }
    }

    [Fact]
    public void FarmsGaragesAndHospitalsGetTheirRooms()
    {
        // BadBuilding D67
        foreach (var (style, type, kind, w, d, levels) in new[] { ("farm", "barn", "barn", 20f, 10f, 1), ("farm", "cowshed", "stable", 24f, 9f, 1), ("farm", "greenhouse", "greenhouse", 16f, 7f, 1),
                     ("garages", "allotment_house", "hut", 5f, 4f, 1), ("plain", "hospital", "ward", 40f, 13f, 2) })
        {
            var (p, b) = Block(style, w, d, levels);
            b.Facts.Type = type;
            var plan = Scene.Build(p, b, "").Plan;
            Assert.True(plan != null, type);
            Assert.Contains(plan!.Rooms, r => r.Kind == kind);
            Assert.Contains(kind, Interiors.FurnishedKinds);
        }
    }

    [Fact]
    public void SchoolsKindergartensAndFireStationsGetTheirRooms()
    {
        // BadBuilding D61: the Civic style's three kinds of building, each with its own rooms
        foreach (var (type, kind, levels) in new[] { ("school", "classroom", 2), ("kindergarten", "playroom", 1), ("fire_station", "garage", 2) })
        {
            var (p, b) = Block("civic", type == "fire_station" ? 22 : 36, 13, levels);
            b.Facts.Type = type;
            b.Generator.Seed = 2;
            var plan = Scene.Build(p, b, "").Plan;
            Assert.True(plan != null, type);
            Assert.Contains(plan!.Rooms, r => r.Kind == kind);
            Assert.Contains(kind, Interiors.FurnishedKinds);
        }
    }
}
