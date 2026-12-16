using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>House interiors (D45): a hall from the front door, rooms either side, a straight flight upstairs.</summary>
public class HouseInteriorTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest House(float w, float d, int? levels, ulong seed = 5, string? preset = null) => new()
    {
        Id = $"test:house{seed}", Seed = seed, Outer = Rect(w, d), Type = "house", Levels = levels, Preset = preset, FromOsm = false,
        Streets = [new StreetLine([new(-40, -d / 2 - 6), new(40, -d / 2 - 6)])],
    };

    private static (Building B, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        Assert.Equal("house", b.Plan!.Style);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, $"no interior: {why}");
        return (b, m!);
    }

    [Theory]
    [InlineData(10f, 8f, 1, null)]        // a cottage
    [InlineData(11f, 9f, 2, null)]        // a two-storey house
    [InlineData(14f, 9f, 1, "podlasie")]  // a wooden house
    [InlineData(21f, 15f, 2, null)]       // a big villa (Zone builds houses 1.5x)
    public void A_house_gets_a_hall_rooms_and_stairs(float w, float d, int levels, string? preset)
    {
        var (b, m) = Make(House(w, d, levels, preset: preset));
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Validation.Severity.Error);
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind == "hall");
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind == "living");
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind == "kitchen");
        Assert.Contains(m.Rooms, r => r.Kind == "bathroom");
        Assert.Equal(b.Plan!.Levels.Value, m.Levels);
        if (m.Levels > 1)
        {
            Assert.Contains(m.Rooms, r => r.Storey == 1 && r.Kind == "bedroom");
            Assert.Contains(m.KeepOut, k => k.Storey == 1);                 // the well
            Assert.Contains(m.Colliders, c => MathF.Abs(c.AxisY.Y) < 0.99f);   // the flight's ramp is tilted
        }
        Assert.Single(m.Entrances);
        Assert.True(m.Furniture.Count > 3, $"furniture {m.Furniture.Count}");
    }

    [Fact]
    public void Rooms_stay_inside_and_furniture_keeps_off_the_stairs()
    {
        var (_, m) = Make(House(12, 10, 2, seed: 9));
        foreach (var r in m.Rooms)
            foreach (var q in r.Rects)
            {
                var c = m.Frame.Plan((q.Min.X + q.Max.X) * 0.5f, (q.Min.Y + q.Max.Y) * 0.5f);
                Assert.True(Geometry.Polygon.Contains(m.Footprint, c), $"{r.Id} outside");
            }
        foreach (var x in m.Furniture)
        {
            int st = m.StoreyAt(x.Floor + 0.1f);
            foreach (var (ks, min, max) in m.KeepOut)
                if (ks == st)
                    Assert.False(x.Min.X < max.X && x.Max.X > min.X && x.Min.Y < max.Y && x.Max.Y > min.Y, $"{x.Id} ({x.Kind}) on the stairs");
        }
    }

    [Fact]
    public void Most_houses_get_an_interior()
    {
        var rng = new Random(11);
        int ok = 0, total = 60;
        var whys = new List<string>();
        for (int i = 0; i < total; i++)
        {
            float w = 8 + (float)rng.NextDouble() * 13, d = 7 + (float)rng.NextDouble() * 9;
            var b = BuildingGenerator.Generate(House(MathF.Max(w, d), MathF.Min(w, d), rng.Next(1, 3), seed: (ulong)(100 + i)));
            if (Shell.Of(b) is not { } s) { whys.Add("no shell"); continue; }
            var m = InteriorGenerator.Generate(s, out var why);
            if (m == null) { whys.Add(why); continue; }
            if (m.Report.Issues.Any(x => x.Severity == Validation.Severity.Error)) { whys.Add(string.Join("; ", m.Report.Issues.Select(x => x.Message))); continue; }
            ok++;
        }
        Assert.True(ok >= total * 0.9, $"{ok}/{total}: {string.Join(" | ", whys.Distinct())}");
    }

    [Fact]
    public void Same_house_same_interior()
    {
        var (_, a) = Make(House(12, 9, 2, seed: 4));
        var (_, b) = Make(House(12, 9, 2, seed: 4));
        Assert.Equal(a.PlanJson("house"), b.PlanJson("house"));
        Assert.Equal(a.Mesh.TriangleCount, b.Mesh.TriangleCount);
    }
}
