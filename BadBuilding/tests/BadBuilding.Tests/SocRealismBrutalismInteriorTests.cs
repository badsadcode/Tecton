using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Interiors for socialist realism's blocks and brutalism's blocks of flats (D57).</summary>
public class SocRealismBrutalismInteriorTests
{
    private static Ring Rect(float x0, float z0, float x1, float z1) => new([new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)]);
    private static readonly StreetLine Avenue = new([new(-120, 12), new(120, 12)], 12f);

    private static (Building B, Shell? S, InteriorModel? M, string Why) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        var s = Shell.Of(b);
        string why = "no shell";
        var m = s == null ? null : InteriorGenerator.Generate(s, out why);
        return (b, s, m, why);
    }

    private static void Sound(Shell s, InteriorModel m)
    {
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        Assert.False(InteriorGenerator.Check(s, m.Plan!).HasErrors);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void A_socialist_realist_avenue_block_has_flats_over_shops(ulong seed)
    {
        // MDM: a long block of seven storeys on an avenue, between neighbours
        var (b, s, m, why) = Make(new BuildingRequest
        {
            Id = $"test:mdm{seed}", Seed = seed, Outer = Rect(-36, -14, 36, 0), Style = "socrealism", Levels = 7, Type = "apartments",
            Neighbours = [Rect(-56, -14, -36, 0), Rect(36, -14, 56, 0)], Streets = [Avenue],
        });
        Assert.Equal("socrealism", b.Plan!.Style);
        if (Shell.SetBack(b)) { Assert.Null(s); return; }   // an arcade: not yet
        Assert.True(m != null, why);
        Sound(s!, m!);
        // planned as the tenement plans its street front (staircases behind the street doors, enfilade flats)
        Assert.Equal("kamienica", m!.Plan!.Archetype);
        Assert.NotEmpty(m.Plan.Sections[0].Stairs);
        Assert.Contains(m.Rooms, r => r.Storey == 3 && r.Kind == "kitchen");
        // shops behind the shop fronts, each with its own street door
        if (b.Markers.Any(k => k.Kind == "shop_entrance"))
        {
            var shops = m.Rooms.Where(r => r.Kind == "shop" && r.Storey == 0).ToList();
            Assert.NotEmpty(shops);
            Assert.All(shops, sh => Assert.Contains(m.Plan.Sections.SelectMany(x => x.Entrances), en => en.Room == sh.Id));
        }
    }

    [Fact]
    public void A_socialist_realist_block_round_a_courtyard_has_its_street_front()
    {
        var (b, s, m, why) = Make(new BuildingRequest
        {
            Id = "test:mdmyard", Seed = 4, Outer = Rect(-20, -32, 20, 0), Holes = [Rect(-12, -24, 12, -14)], Style = "socrealism", Levels = 6,
            Type = "apartments", Neighbours = [Rect(-40, -32, -20, 0), Rect(20, -32, 40, 0)], Streets = [Avenue],
        });
        Assert.Equal("socrealism", b.Plan!.Style);
        if (Shell.SetBack(b)) { Assert.Null(s); return; }
        Assert.NotNull(s);
        Assert.Single(s!.Yards);
        Assert.True(m != null, why);
        Sound(s!, m!);
        Assert.Contains(m!.Rooms, r => r.Storey == 2 && r.Kind == "living");
    }

    [Fact]
    public void Brutalist_blocks_of_flats_have_flats_except_on_pilotis()
    {
        int built = 0, pilotis = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var (b, s, m, why) = Make(new BuildingRequest
            {
                Id = $"test:brut{seed}", Seed = seed, Outer = Rect(-30, -6, 30, 6), Type = "apartments", Levels = 10, Preset = "brutalist",
                Streets = [new([new(-80, 14), new(80, 14)], 4f)],
            });
            Assert.Equal("brutalism", b.Plan!.Style);
            if (Shell.SetBack(b)) { Assert.Null(s); pilotis++; continue; }
            Assert.True(m != null, why);
            Sound(s!, m!);
            Assert.Equal("block", m!.Plan!.Archetype);
            Assert.Contains(m.Rooms, r => r.Storey == 6 && r.Kind == "kitchen");
            built++;
        }
        Assert.True(built >= 4, $"{built} of 30 brutalist blocks got flats");
        Assert.True(pilotis >= 1, "no seed chose pilotis: the test doesn't see the set-back case");
    }

    [Fact]
    public void A_brutalist_office_is_not_furnished_as_flats()
    {
        var (b, s, _, _) = Make(new BuildingRequest
        {
            Id = "test:brutoffice", Seed = 2, Outer = Rect(-30, -8, 30, 8), Type = "office", Levels = 6, Architecture = "brutalist",
            Streets = [new([new(-80, 16), new(80, 16)], 4f)],
        });
        Assert.Equal("brutalism", b.Plan!.Style);
        Assert.Null(s);
    }
}
