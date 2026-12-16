using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Churches, Orthodox churches and mosques inside (D66).</summary>
public class WorshipInteriorTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest Req(string style, float w, float d, ulong seed = 1) => new()
    {
        Id = $"test:{style}{seed}", Seed = seed, Outer = Rect(w, d), Style = style, Type = style == "mosque" ? "mosque" : "church",
        Streets = [new([new(-120, d / 2 + 8), new(120, d / 2 + 8)], 4f)],
    };

    private static InteriorModel Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.Equal("worship", m!.Plan!.Archetype);
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        var check = InteriorGenerator.Check(s!, m.Plan);
        Assert.False(check.HasErrors, string.Join("; ", check.Issues.Select(i => i.Message)));
        return m;
    }

    private static Vector2 Mid(FurnitureItem f) => (f.Min + f.Max) * 0.5f;

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void A_big_church_has_a_porch_pews_facing_the_altar_and_a_sacristy(ulong seed)
    {
        var m = Make(Req("church", 40, 21, seed));
        foreach (var kind in new[] { "porch", "nave", "sacristy" }) Assert.Single(m.Rooms, r => r.Kind == kind);
        var altar = Assert.Single(m.Furniture, f => f.Kind == "altar");
        var pews = m.Furniture.Where(f => f.Kind == "pew" && m.Rooms.Single(r => r.Id == f.Room).Kind == "nave").ToList();
        Assert.True(pews.Count >= 20, $"{pews.Count} pews");
        // v runs from the door to the altar: every pew looks that way, and the aisle down the middle is clear
        Assert.All(pews, p => Assert.True(p.Facing.Y > 0.9f && Mid(p).Y < Mid(altar).Y));
        Assert.All(pews, p => Assert.False(p.Min.X < Mid(altar).X && p.Max.X > Mid(altar).X, "a pew stands in the aisle"));
        // the pillars, and the organ over the porch
        Assert.NotEmpty(m.KeepOut);
        Assert.Contains("organ_pipes", m.Mesh.Groups.Keys);
        // in through the porch
        Assert.Equal("porch", m.Rooms.Single(r => r.Id == m.Plan!.Sections[0].Entrances.Single().Room).Kind);
    }

    [Fact]
    public void A_chapel_is_one_room_with_an_altar()
    {
        var m = Make(Req("church", 8, 6));
        Assert.Equal("nave", Assert.Single(m.Rooms).Kind);
        Assert.Contains(m.Furniture, f => f.Kind == "altar");
        Assert.Contains(m.Furniture, f => f.Kind == "pew");
    }

    [Fact]
    public void An_orthodox_church_keeps_its_sanctuary_behind_the_iconostasis()
    {
        var m = Make(Req("orthodox_church", 24, 13));
        var nave = Assert.Single(m.Rooms, r => r.Kind == "nave");
        var sanctuary = Assert.Single(m.Rooms, r => r.Kind == "sanctuary");
        Assert.Single(m.Doors, d => d.From == nave.Id && d.To == sanctuary.Id);
        Assert.Equal(2, m.Furniture.Count(f => f.Kind == "iconostasis" && f.Room == nave.Id));
        Assert.Contains(m.Furniture, f => f.Kind == "altar_table" && f.Room == sanctuary.Id);
        Assert.DoesNotContain(m.Furniture, f => f.Kind is "altar" or "confessional" or "pulpit");
    }

    [Theory]
    [InlineData(22, 18)]
    [InlineData(18, 22)]
    [InlineData(17, 12)]
    public void A_mosques_mihrab_is_on_the_wall_towards_Mecca(float w, float d)
    {
        var m = Make(Req("mosque", w, d));
        Assert.Single(m.Rooms, r => r.Kind == "prayer_hall");
        var mihrab = Assert.Single(m.Furniture, f => f.Kind == "mihrab");
        // you face it with your back to the room: the way out of the building there is nearer south-east than any other
        // wall's but the one with the door
        Vector2 World(Vector2 p) { var q = m.Frame.AxisU * p.X + m.Frame.AxisV * p.Y; return new Vector2(q.X, q.Z); }
        var qibla = Vector2.Normalize(new Vector2(0.5f, 0.866f));
        float chosen = Vector2.Dot(World(-mihrab.Facing), qibla);
        foreach (var facing in new[] { new Vector2(0, -1), new Vector2(1, 0), new Vector2(-1, 0) })
            Assert.True(chosen >= Vector2.Dot(World(-facing), qibla) - 1e-3f, "a wall nearer to Mecca was passed over");
        Assert.DoesNotContain(m.Furniture, f => f.Kind is "pew" or "altar");
        // the minbar to its right, as you face it
        if (m.Furniture.FirstOrDefault(f => f.Kind == "minbar") is { } minbar)
        {
            var ahead = World(-mihrab.Facing);
            var right = new Vector2(-ahead.Y, ahead.X);   // (x east, z south)
            Assert.True(Vector2.Dot(World(Mid(minbar) - Mid(mihrab)), right) > 0);
        }
    }

    [Fact]
    public void A_ruined_church_keeps_its_altar()
    {
        for (ulong seed = 1; seed <= 6; seed++)
            Assert.Contains(Make(Req("church", 30, 14, seed) with { Decay = 0.9f }).Furniture, f => f.Kind == "altar");
    }

    [Fact]
    public void Places_of_worship_of_all_sizes_hold_together()
    {
        foreach (var style in new[] { "church", "orthodox_church", "mosque" })
            foreach (float w in new[] { 6f, 11f, 18f, 30f, 60f })
                foreach (float d in new[] { 5f, 9f, 14f, 24f })
                {
                    var b = BuildingGenerator.Generate(Req(style, w, d, (ulong)(w * 100 + d)));
                    if (Shell.Of(b) is not { } s) { Assert.Fail($"{style} {w} x {d}: no shell"); return; }
                    var m = InteriorGenerator.Generate(s, out var why);
                    Assert.True(m != null, $"{style} {w} x {d}: {why}");
                    Assert.True(!m!.Report.HasErrors, $"{style} {w} x {d}: {string.Join("; ", m.Report.Issues.Select(i => i.Message))}");
                    var check = InteriorGenerator.Check(s, m.Plan!);
                    Assert.True(!check.HasErrors, $"{style} {w} x {d}: {string.Join("; ", check.Issues.Select(i => i.Message))}");
                }
    }
}
