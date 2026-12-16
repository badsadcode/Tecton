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
        Assert.NotNull(s);
        Assert.Single(s!.Yards);
        Assert.True(m != null, why);
        Sound(s!, m!);
        Assert.Contains(m!.Rooms, r => r.Storey == 2 && r.Kind == "living");
    }

    private static bool Inside(Collider c, Vector3 p)
    {
        var d = p - c.Centre;
        var z = Vector3.Cross(c.AxisX, c.AxisY);
        return MathF.Abs(Vector3.Dot(d, c.AxisX)) < c.Half.X && MathF.Abs(Vector3.Dot(d, c.AxisY)) < c.Half.Y && MathF.Abs(Vector3.Dot(d, z)) < c.Half.Z;
    }

    /// <summary>A ground floor behind columns (D59): nothing in the colonnade, rooms behind it, the floors above over it.</summary>
    private static void Colonnade(Shell s, InteriorModel m)
    {
        var plan = m.Plan!;
        Assert.Contains(plan.Sections.SelectMany(x => x.Storeys), x => x.Storey == 0 && x.Box != null);
        foreach (var sb in s.SetBacks)
        {
            var mid = (sb.A + sb.B) * 0.5f - sb.Out * (sb.Depth * 0.5f);
            var ground = new Vector3(mid.X, s.Datum + 1f, mid.Y);
            Assert.Null(m.RoomAt(ground));
            Assert.DoesNotContain(m.Colliders, c => Inside(c, ground));
            // the floor above reaches out over it
            var above = new Vector3(mid.X, s.Datum + s.StoreyHeight + 1f, mid.Y);
            Assert.NotNull(m.RoomAt(above));
        }
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind != "stair");
    }

    [Fact]
    public void Brutalist_blocks_of_flats_have_flats_on_pilotis_too()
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
            Assert.True(m != null, why);
            Sound(s!, m!);
            Assert.Equal("block", m!.Plan!.Archetype);
            Assert.Contains(m.Rooms, r => r.Storey == 6 && r.Kind == "kitchen");
            if (s!.SetBacks.Count > 0)
            {
                // its door at the back of the colonnade opens onto the staircase's landing
                Colonnade(s, m);
                var door = s.Entrances.First(e => m.Plan.Sections.SelectMany(x => x.Entrances).Any(en => en.Door == e.Id));
                Assert.Equal("stair", m.RoomAt(door.Position - door.Out * 0.6f + Vector3.UnitY)?.Kind);
                pilotis++;
            }
            built++;
        }
        Assert.Equal(30, built);
        Assert.True(pilotis >= 1, "no seed chose pilotis: the test doesn't see the set-back case");
    }

    [Fact]
    public void A_socialist_realist_corner_block_with_an_arcade_has_rooms_behind_it()
    {
        // a corner block: the doors on the long avenue front, an arcade on the side street's
        int arcades = 0;
        for (ulong seed = 1; seed <= 60 && arcades < 3; seed++)
        {
            var (b, s, m, why) = Make(new BuildingRequest
            {
                Id = $"test:mdmcorner{seed}", Seed = seed, Outer = Rect(-25, -20, 25, 0), Style = "socrealism", Levels = 6, Type = "apartments",
                Neighbours = [Rect(-45, -20, -25, 0)], Streets = [Avenue, new([new(37, -80), new(37, 40)], 8f)],
            });
            if (!Shell.SetBack(b)) continue;
            arcades++;
            Assert.True(m != null, why);
            Sound(s!, m!);
            Colonnade(s!, m!);
        }
        Assert.True(arcades >= 1, "no seed built an arcade: the test doesn't see one");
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
