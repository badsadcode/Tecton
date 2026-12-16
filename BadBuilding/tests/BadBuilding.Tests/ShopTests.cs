using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Free-standing shops (D64): who gets the style, its front and back, and what's inside.</summary>
public class ShopTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest Req(string? type, float w, float d, ulong seed = 1, int? levels = null) => new()
    {
        Id = $"test:shop{seed}", Seed = seed, Outer = Rect(w, d), Type = type, Levels = levels, Streets = [new([new(-120, d / 2 + 8), new(120, d / 2 + 8)], 4f)],
    };

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        Assert.Equal("shop", b.Plan!.Style);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.Equal("shop", m!.Plan!.Archetype);
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        var check = InteriorGenerator.Check(s!, m.Plan);
        Assert.False(check.HasErrors, string.Join("; ", check.Issues.Select(i => i.Message)));
        return (b, s!, m);
    }

    [Theory]
    [InlineData("retail", null, "shop")]
    [InlineData("commercial", 2, "shop")]
    [InlineData("supermarket", null, "shop")]
    [InlineData("commercial", 8, "office")]      // still an office building
    [InlineData("townhall", 2, "plain")]         // not a shop
    public void The_style_takes_only_the_shops_that_came_out_plain(string type, int? levels, string style) =>
        Assert.Equal(style, BuildingGenerator.Generate(Req(type, 20, 14, levels: levels)).Plan!.Style);

    [Fact]
    public void A_shop_with_a_courtyard_or_in_the_air_stays_as_it_was()
    {
        var yard = new Ring([new(-5, -5), new(-5, 5), new(5, 5), new(5, -5)]);
        Assert.NotEqual("shop", BuildingGenerator.Generate(Req("retail", 30, 30, levels: 1) with { Holes = [yard] }).Plan!.Style);
        Assert.NotEqual("shop", BuildingGenerator.Generate(Req("retail", 20, 14, levels: 1) with { MinHeight = 4, Height = 8 }).Plan!.Style);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void A_village_shop_has_glass_to_the_street_and_goods_in_at_the_back(ulong seed)
    {
        var (b, s, m) = Make(Req("retail", 13, 10, seed, 1));
        var door = Assert.Single(b.Markers, k => k.Kind == "shop_entrance");
        Assert.True(door.Direction.Z > 0.9f, "the shop's door isn't on the street");
        var service = Assert.Single(b.Markers, k => k.Kind == "entrance");
        Assert.True(service.Direction.Z < -0.9f, "the service door isn't at the back");
        Assert.True(s.Openings.Count(o => o.Kind == "shopfront") >= 3);

        var shop = Assert.Single(m.Rooms, r => r.Kind == "shop");
        var back = Assert.Single(m.Rooms, r => r.Kind == "backroom");
        Assert.True(shop.Area > back.Area * 2, $"shop {shop.Area:0} m², back room {back.Area:0} m²");
        Assert.Contains(m.Rooms, r => r.Kind == "toilet");
        // customers into the shop, goods into the back room
        var ways = m.Plan!.Sections.Single().Entrances.ToDictionary(e => e.Door, e => e.Room);
        Assert.Equal(shop.Id, ways[door.Id]);
        Assert.Equal(back.Id, ways[service.Id]);
        Assert.Contains(m.Furniture, f => f.Kind == "shop_counter");
        Assert.Contains(m.Furniture, f => f.Kind == "shop_shelf");
        Assert.DoesNotContain(m.Furniture, f => f.Kind == "checkout");
    }

    [Fact]
    public void A_supermarket_has_checkouts_aisles_and_a_loading_door()
    {
        var (b, _, m) = Make(Req("supermarket", 38, 24));
        Assert.Equal(1, b.Plan!.Levels.Value);
        Assert.Contains(b.Markers, k => k.Kind == "loading_dock");
        var shop = Assert.Single(m.Rooms, r => r.Kind == "shop");
        Assert.True(m.Furniture.Count(f => f.Kind == "checkout") >= 3);
        var rows = m.Furniture.Where(f => f.Kind == "shop_shelf").OrderBy(f => f.Min.X).ToList();
        Assert.True(rows.Count >= 6, $"{rows.Count} rows of shelving");
        for (int i = 1; i < rows.Count; i++)
            if (rows[i].Min.X > rows[i - 1].Max.X) Assert.True(rows[i].Min.X - rows[i - 1].Max.X >= 1.4f, "an aisle too narrow for a trolley");
        Assert.All(rows, f => Assert.Equal(shop.Id, f.Room));
    }

    [Fact]
    public void Flats_over_a_shop_have_a_street_door_of_their_own()
    {
        var (b, _, m) = Make(Req("retail", 18, 12, levels: 2));
        var stair = Assert.Single(b.Markers, k => k.Kind == "entrance");
        Assert.True(stair.Direction.Z > 0.9f);
        Assert.Equal(2, m.Levels);
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind == "shop");
        Assert.Contains(m.Rooms, r => r.Storey == 1 && r.Kind == "kitchen");
        Assert.DoesNotContain(m.Rooms, r => r.Storey == 1 && r.Kind == "shop");
        Assert.Equal("stair", m.Rooms.Single(r => r.Id == m.Plan!.Sections[0].Entrances.Single(e => e.Door == stair.Id).Room).Kind);
    }

    [Fact]
    public void Too_small_for_a_staircase_only_the_shop_has_rooms()
    {
        var (b, _, m) = Make(Req("retail", 7, 8, levels: 2));
        Assert.Equal(2, b.Plan!.Levels.Value);
        Assert.Equal(1, m.Plan!.Levels);
        Assert.Contains(m.Rooms, r => r.Kind == "shop");
    }

    [Fact]
    public void Shops_of_all_sizes_hold_together()
    {
        // widths, depths and storeys a map is full of: never an error, every room reached
        foreach (float w in new[] { 6f, 9f, 14f, 22f, 40f })
            foreach (float d in new[] { 6f, 9f, 13f, 25f })
                foreach (int levels in new[] { 1, 2, 3 })
                {
                    var b = BuildingGenerator.Generate(Req("retail", w, d, (ulong)(w * 100 + d), levels));
                    if (b.Plan!.Style != "shop") continue;
                    var s = Shell.Of(b);
                    Assert.True(s != null, $"{w} x {d}, {levels}: no shell");
                    var m = InteriorGenerator.Generate(s!, out var why);
                    Assert.True(m != null, $"{w} x {d}, {levels}: {why}");
                    Assert.True(!m!.Report.HasErrors, $"{w} x {d}, {levels}: {string.Join("; ", m.Report.Issues.Select(i => i.Message))}");
                    Assert.False(InteriorGenerator.Check(s!, m.Plan!).HasErrors, $"{w} x {d}, {levels}");
                }
    }
}
