using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Farm buildings, garages, and the plain style's mixed bag inside (D67).</summary>
public class OutbuildingInteriorTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest Req(string type, float w, float d, ulong seed = 1, int? levels = null, string? style = null) => new()
    {
        Id = $"test:{type}{seed}", Seed = seed, Outer = Rect(w, d), Type = type, Levels = levels, Style = style,
        Streets = [new([new(-150, d / 2 + 8), new(150, d / 2 + 8)], 4f)],
    };

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.DoesNotContain(m!.Report.Issues, i => i.Severity == Severity.Error);
        var check = InteriorGenerator.Check(s!, m.Plan!);
        Assert.False(check.HasErrors, string.Join("; ", check.Issues.Select(i => i.Message)));
        return (b, s!, m);
    }

    [Fact]
    public void Every_style_has_interiors_now()
    {
        var styles = typeof(BuildingGenerator).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(BadBuilding.Styles.IStyle).IsAssignableFrom(t))
            .Select(t => (string)t.GetField("Name")!.GetRawConstantValue()!).ToList();
        Assert.Equal(16, styles.Count);
        Assert.All(styles, s => Assert.Contains(s, Shell.Styles));
    }

    [Theory]
    [InlineData("cowshed", 24, 9, "stable", "stall")]
    [InlineData("greenhouse", 16, 7, "greenhouse", "plant_bed")]
    [InlineData("allotment_house", 5, 4, "hut", "bed_single")]
    public void One_room_kept_for_what_its_for(string type, float w, float d, string kind, string piece)
    {
        var (_, _, m) = Make(Req(type, w, d));
        Assert.Equal("outbuilding", m.Plan!.Archetype);
        Assert.Equal(kind, Assert.Single(m.Rooms).Kind);
        Assert.Contains(m.Furniture, f => f.Kind == piece);
    }

    [Fact]
    public void A_barn_is_clear_right_through_from_its_big_doors()
    {
        int through = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (b, s, m) = Make(Req("barn", 20, 10, seed));
            Assert.Equal("barn", Assert.Single(m.Rooms).Kind);
            Assert.Contains(m.Furniture, f => f.Kind is "hay" or "bales");
            // each big door is read, whatever the walls are made of, and every one is a way in
            var doors = b.Markers.Where(k => k.Kind == "entrance").ToList();
            Assert.Equal(doors.Count, m.Entrances.Count);
            Assert.Equal(doors.Count, s.Openings.Count(o => o.Kind == "door" && Vector2.Distance(o.A, o.B) > 3f));
            var (u, _) = m.Frame.Local(new Vector2(doors[0].Position.X, doors[0].Position.Z));
            Assert.DoesNotContain(m.Furniture, f => f.Min.X < u + 1.5f && f.Max.X > u - 1.5f);
            if (doors.Count > 1) through++;
        }
        Assert.True(through > 0, "no barn with doors both sides in ten");
    }

    [Fact]
    public void A_row_of_garages_has_a_room_behind_each_door()
    {
        var (b, _, m) = Make(Req("garages", 28, 6));
        int doors = b.Markers.Count(k => k.Kind == "entrance");
        Assert.True(doors >= 6);
        Assert.Equal(doors, m.Rooms.Count);
        Assert.Equal(doors, m.Entrances.Count);
        Assert.Equal(doors, m.Plan!.Sections[0].Entrances.Select(e => e.Room).Distinct().Count());
        Assert.Contains(m.Furniture, f => f.Kind == "small_car");
        // under 3 m deep, as many are
        Assert.NotEmpty(Make(Req("garage", 5.8f, 2.8f)).M.Rooms);
    }

    [Fact]
    public void A_greenhouse_has_a_door_to_go_with_its_way_in()
    {
        var (b, s, _) = Make(Req("greenhouse", 16, 7));
        var way = b.Markers.Single(k => k.Kind == "entrance").Position;
        var door = Assert.Single(s.Openings, o => o.Kind == "door");
        Assert.True(Vector2.Distance((door.A + door.B) * 0.5f, new Vector2(way.X, way.Z)) < 0.2f);
    }

    [Theory]
    [InlineData("hospital", "office", "ward")]
    [InlineData("townhall", "office", "office")]
    [InlineData("apartments", "block", "kitchen")]
    public void A_plain_building_takes_the_plan_its_use_calls_for(string type, string archetype, string kind)
    {
        var (b, _, m) = Make(Req(type, 40, 13, levels: 3, style: "plain"));
        Assert.Equal("plain", b.Plan!.Style);
        Assert.Equal(archetype, m.Plan!.Archetype);
        Assert.Equal(3, m.Levels);
        Assert.Contains(m.Rooms, r => r.Kind == kind);
        if (type == "hospital") Assert.True(m.Furniture.Count(f => f.Kind == "bed_single") > 10);
    }

    [Fact]
    public void A_hospital_no_plan_fits_says_so_rather_than_be_a_store_room()
    {
        // a cross with short arms: nowhere for a staircase and a corridor
        var r = Req("hospital", 10, 10, levels: 3, style: "plain") with
        {
            Outer = new Ring([new(-3, -12), new(3, -12), new(3, -3), new(12, -3), new(12, 3), new(3, 3), new(3, 12), new(-3, 12), new(-3, 3), new(-12, 3), new(-12, -3), new(-3, -3)]),
        };
        var s = Shell.Of(BuildingGenerator.Generate(r));
        Assert.NotNull(s);
        Assert.Null(InteriorGenerator.Generate(s!, out var why));
        Assert.Contains("office:", why);
    }

    [Fact]
    public void Outbuildings_of_all_sizes_hold_together()
    {
        foreach (var type in new[] { "barn", "cowshed", "outbuilding", "greenhouse", "garage", "garages", "shed", "allotment_house" })
            foreach (float w in new[] { 3.5f, 6f, 12f, 30f })
                foreach (float d in new[] { 3f, 5f, 9f, 16f })
                {
                    var s = Shell.Of(BuildingGenerator.Generate(Req(type, w, d, (ulong)(w * 100 + d))));
                    if (s == null) continue;   // (a greenhouse under 4 m long has no door)
                    var m = InteriorGenerator.Generate(s, out var why);
                    Assert.True(m != null, $"{type} {w} x {d}: {why}");
                    Assert.True(!m!.Report.HasErrors, $"{type} {w} x {d}: {string.Join("; ", m.Report.Issues.Select(i => i.Message))}");
                    var check = InteriorGenerator.Check(s, m.Plan!);
                    Assert.True(!check.HasErrors, $"{type} {w} x {d}: {string.Join("; ", check.Issues.Select(i => i.Message))}");
                }
    }
}
