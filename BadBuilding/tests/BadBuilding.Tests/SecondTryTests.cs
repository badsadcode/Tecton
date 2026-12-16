using System.Numerics;
using BadBuilding.Cli;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>Buildings whose own plan doesn't fit, planned again with the rules bent (D68).</summary>
public class SecondTryTests
{
    private static Ring R(params (float X, float Y)[] p) => new(p.Select(q => new Vector2(q.X, q.Y)).ToList());

    private static BuildingRequest Req(string style, string type, Ring outer, int levels, ulong seed = 1) => new()
    {
        Id = $"test:second{seed}", Seed = seed, Outer = outer, Style = style, Type = type, Levels = levels,
        Streets = [new([new(-150, outer.Points.Max(p => p.Y) + 8), new(150, outer.Points.Max(p => p.Y) + 8)], 4f)],
    };

    private static InteriorModel Make(BuildingRequest r)
    {
        var s = Shell.Of(BuildingGenerator.Generate(r));
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.False(m!.Report.HasErrors, string.Join("; ", m.Report.Issues.Select(i => i.Message)));
        Assert.False(InteriorGenerator.Check(s!, m.Plan!).HasErrors);
        return m;
    }

    private static readonly Ring U = R((0, 0), (37, 0), (37, 21), (29.5f, 21), (29.5f, 7.6f), (7.6f, 7.6f), (7.6f, 21), (0, 21));

    [Fact]
    public void A_U_shaped_hospital_has_wards_off_a_corridor()
    {
        // (no street: the door is in the recess. With one in front it is in an arm's end, and only that arm has rooms)
        var m = Make(Req("plain", "hospital", U, 2) with { Streets = [] });
        Assert.Equal(2, m.Levels);
        for (int st = 0; st < 2; st++)
        {
            // (its own corridor: the wings' go on from it, D69)
            var corridor = Assert.Single(m.Rooms, r => r.Storey == st && r.Kind == "corridor" && r.Id.EndsWith($"/s{st}/corridor0"));
            var wards = m.Rooms.Where(r => r.Storey == st && r.Kind == "ward").ToList();
            Assert.True(wards.Count >= 3, $"storey {st}: {wards.Count} wards");
            Assert.All(wards.Where(w => !w.Id.Contains("/w")), w => Assert.Contains(m.Doors, d => d.From == corridor.Id && d.To == w.Id || d.To == corridor.Id && d.From == w.Id));
        }
    }

    [Theory]
    [InlineData("prl_block")]
    [InlineData("socrealism")]
    [InlineData("kamienica")]
    public void A_shallow_block_has_whole_flats(string style)
    {
        var m = Make(Req(style, "apartments", R((0, 0), (26, 0), (26, 7.4f), (0, 7.4f)), 4));
        foreach (var flat in m.Rooms.Where(r => r.Flat != null && r.Storey > 0).GroupBy(r => r.Flat))
            foreach (var kind in new[] { "kitchen", "bathroom", "living" })
                Assert.True(flat.Any(r => r.Kind == kind), $"{style}: no {kind} in {flat.Key}");
    }

    [Fact]
    public void A_block_round_a_courtyard_has_flats_and_keeps_its_passage_clear()
    {
        var r = Req("prl_block", "apartments", R((0, 0), (32, 0), (32, 33), (0, 33)), 4) with { Holes = [R((9, 9), (9, 21), (23, 21), (23, 9))] };
        var s = Shell.Of(BuildingGenerator.Generate(r))!;
        var m = Make(r);
        Assert.Contains(m.Rooms, x => x.Kind == "kitchen");
        foreach (var pw in s.Passages)
        {
            var mid = (pw.Street + pw.Yard) * 0.5f;
            var (u, v) = m.Frame.Local(new Vector2(mid.X, mid.Z));
            Assert.DoesNotContain(m.Rooms, x => x.Storey == 0 && x.Rects.Any(q => u > q.Min.X && u < q.Max.X && v > q.Min.Y && v < q.Max.Y));
        }
    }

    [Fact]
    public void A_small_L_shaped_house_takes_its_bigger_arm()
    {
        var m = Make(Req("house", "house", R((0, 0), (11.2f, 0), (11.2f, 8.1f), (4.1f, 8.1f), (4.1f, 4.1f), (0, 4.1f)), 2));
        Assert.Equal("house", m.Plan!.Archetype);
        Assert.Equal(2, m.Levels);
    }

    [Fact]
    public void A_small_school_planned_as_a_house_has_classrooms_not_bedrooms()
    {
        var m = Make(Req("civic", "school", R((0, 0), (7.2f, 0), (7.2f, 9.9f), (0, 9.9f)), 2));
        Assert.Contains(m.Rooms, r => r.Kind == "classroom");
        Assert.DoesNotContain(m.Rooms, r => r.Kind is "bedroom" or "living");
        Assert.Equal(m.Rooms.Count, m.Rooms.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public void A_very_deep_block_isnt_one_enormous_bedroom()
    {
        var m = Make(Req("kamienica", "apartments", R((0, 0), (34, 0), (34, 30), (0, 30)), 5) with { StartYear = 1905 });
        Assert.All(m.Rooms.Where(r => r.Kind == "bedroom"), r => Assert.True(r.Area < 50f, $"{r.Id}: {r.Area:0} m²"));
    }

    [Fact]
    public void An_office_with_no_street_near_still_has_a_door()
    {
        var b = BuildingGenerator.Generate(Req("office", "office", R((0, 0), (35, 0), (35, 14), (0, 14)), 6) with { Streets = [] });
        Assert.Contains(b.Markers, m => m.Kind == "entrance");
        Assert.NotNull(InteriorGenerator.Generate(Shell.Of(b)!, out _));
    }

    [Fact]
    public void Nearly_every_building_of_the_set_can_be_entered()
    {
        var entries = Corpus.Build(null).ToList();
        int shut = entries.AsParallel().Count(e => Shell.Of(BuildingGenerator.Generate(e.Request)) is not { } s || InteriorGenerator.Plan(s, out _) == null);
        Assert.True(shut <= 12, $"{shut} of {entries.Count} have no interior");
    }
}
