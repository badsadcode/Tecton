using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Offices and public buildings: the corridor building (D60).</summary>
public class OfficeInteriorTests
{
    private static Ring Rect(float x0, float z0, float x1, float z1) => new([new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)]);
    private static readonly StreetLine Street = new([new(-120, 14), new(120, 14)], 6f);

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.DoesNotContain(m!.Report.Issues, i => i.Severity == Severity.Error);
        Assert.False(InteriorGenerator.Check(s!, m.Plan!).HasErrors);
        Assert.Equal("office", m.Plan!.Archetype);
        return (b, s!, m);
    }

    /// <summary>Every office and meeting room opens onto its storey's corridor; every storey has toilets and desks.</summary>
    private static void CorridorBuilding(InteriorModel m)
    {
        for (int st = 0; st < m.Levels; st++)
        {
            var rooms = m.Rooms.Where(r => r.Storey == st).ToList();
            var corridor = Assert.Single(rooms, r => r.Kind == "corridor");
            var work = rooms.Where(r => r.Kind is "office" or "meeting").ToList();
            Assert.NotEmpty(work);
            foreach (var r in work)
                Assert.Contains(m.Doors, d => d.From == corridor.Id && d.To == r.Id || d.To == corridor.Id && d.From == r.Id);
            Assert.Contains(rooms, r => r.Kind == "toilet");
            Assert.Contains(m.Furniture, f => f.Kind == "desk" && work.Any(r => r.Id == f.Room));
        }
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void An_office_building_is_a_corridor_with_offices_either_side(ulong seed)
    {
        var (_, _, m) = Make(new BuildingRequest
        {
            Id = $"test:office{seed}", Seed = seed, Outer = Rect(-30, -8, 30, 8), Type = "office", Levels = 6, Streets = [Street],
        });
        CorridorBuilding(m);
        Assert.Contains(m.Rooms, r => r.Kind == "meeting");
    }

    [Fact]
    public void A_brutalist_ministry_has_offices_not_flats()
    {
        var (b, _, m) = Make(new BuildingRequest
        {
            Id = "test:ministry", Seed = 2, Outer = Rect(-30, -8, 30, 8), Type = "office", Levels = 6, Architecture = "brutalist", Streets = [Street],
        });
        Assert.Equal("brutalism", b.Plan!.Style);
        CorridorBuilding(m);
        Assert.DoesNotContain(m.Rooms, r => r.Kind is "kitchen" or "bedroom" or "living");
    }

    [Fact]
    public void A_glass_curtain_office_has_windows_all_round_inside()
    {
        // a glass tower's curtain wall is glass from end to end: every storey above the lobby sees out of it
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var r = new BuildingRequest { Id = $"test:curtain{seed}", Seed = seed, Outer = Rect(-25, -8, 25, 8), Type = "office", Levels = 10, StartYear = 2010, Streets = [Street] };
            var b = BuildingGenerator.Generate(r);
            if (!b.Modules.Any(x => x.Mesh.Groups.ContainsKey("curtain"))) continue;
            var (_, _, m) = Make(r);
            for (int st = 1; st < m.Levels; st++)
                Assert.Contains(m.Apertures, a => a.Storey == st && a.Kind == "curtain");
            Assert.Contains(m.Furniture, f => f.Kind == "desk");
            return;
        }
        Assert.Fail("no seed built a curtain wall: the test doesn't see one");
    }
}
