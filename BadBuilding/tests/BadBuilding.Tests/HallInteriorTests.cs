using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Works and warehouses inside (D65): the hall, the staff's low rooms, the frame, racks and machines.</summary>
public class HallInteriorTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest Req(string type, float w, float d, int year, ulong seed = 1, int? levels = 1, bool street = true) => new()
    {
        Id = $"test:hall{seed}", Seed = seed, Outer = Rect(w, d), Type = type, Levels = levels, StartYear = year,
        Streets = street ? [new([new(-200, d / 2 + 8), new(200, d / 2 + 8)], 4f)] : [],
    };

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        Assert.Equal("industrial", b.Plan!.Style);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.Equal("industrial", m!.Plan!.Archetype);
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        var check = InteriorGenerator.Check(s!, m.Plan);
        Assert.False(check.HasErrors, string.Join("; ", check.Issues.Select(i => i.Message)));
        return (b, s!, m);
    }

    [Theory]
    [InlineData("warehouse", 1970, "warehouse", "pallet_rack")]
    [InlineData("warehouse", 2010, "warehouse", "pallet_rack")]
    [InlineData("industrial", 1970, "workshop", "machine_lathe")]
    [InlineData("factory", 1910, "workshop", "machine_lathe")]
    public void A_hall_is_one_room_with_what_its_for_in_it(string type, int year, string kind, string piece)
    {
        var (_, s, m) = Make(Req(type, 48, 22, year));
        var hall = Assert.Single(m.Rooms, r => r.Kind == kind);
        Assert.True(hall.Area > 0.85f * 47.4f * 21.4f, $"{hall.Area:0} m²");
        Assert.Contains(m.Furniture, f => f.Kind == piece && f.Room == hall.Id);
        // the street door opens into it; the docks stay shut
        Assert.Equal(hall.Id, m.Plan!.Sections.Single().Entrances.Single().Room);
        Assert.DoesNotContain(m.Entrances, e => e.Id.Contains("dock"));
        if (year > 1945) Assert.Contains(s.Openings, o => o.Kind == "roller");
    }

    [Fact]
    public void The_staffs_rooms_have_a_low_ceiling_and_the_hall_carries_on_over_them()
    {
        var (_, s, m) = Make(Req("warehouse", 48, 22, 1970));
        Assert.True(s.StoreyHeight > 6);
        foreach (var kind in new[] { "toilet", "office", "changing" })
        {
            var r = Assert.Single(m.Rooms, x => x.Kind == kind);
            // a slab over the room at 3 m, and nothing solid between it and the roof
            var slabs = m.Colliders.Where(c => MathF.Abs(c.AxisY.Y) > 0.99f && MathF.Abs(c.Centre.X - r.Centre.X) < MathF.Abs(c.AxisX.X) * c.Half.X + MathF.Abs(c.AxisX.Z) * c.Half.X + 0.01f).ToList();
            Assert.Contains(slabs, c => MathF.Abs(c.Centre.Y - c.Half.Y - (s.Datum + 3f)) < 0.01f);
            Assert.DoesNotContain(m.Furniture, f => f.Room == r.Id && f.Height > 3f);
        }
        // the hall's frame reaches its roof; racks use the height
        Assert.True(m.Materials.ContainsKey("steel"));
        Assert.Contains(m.Furniture, f => f.Kind == "pallet_rack" && f.Height > 4f);
    }

    [Fact]
    public void A_wide_hall_stands_on_columns_and_nothing_stands_in_them()
    {
        var (_, _, m) = Make(Req("warehouse", 90, 50, 2010));
        Assert.NotEmpty(m.KeepOut);
        foreach (var f in m.Furniture)
            foreach (var (st, min, max) in m.KeepOut)
                Assert.False(st == 0 && f.Min.X < max.X && f.Max.X > min.X && f.Min.Y < max.Y && f.Max.Y > min.Y, $"{f.Id} stands in a column");
        Assert.True(m.Furniture.Count(f => f.Kind == "pallet_rack") > 40);
        Assert.Empty(Make(Req("warehouse", 40, 14, 2010)).M.KeepOut);   // a short span needs none
    }

    [Fact]
    public void Works_of_two_storeys_have_a_staircase_and_a_hall_on_each()
    {
        var (_, _, m) = Make(Req("factory", 36, 15, 1925, levels: 2));
        Assert.Equal(2, m.Levels);
        Assert.Equal(2, m.Rooms.Count(r => r.Kind == "stair"));
        Assert.Equal(2, m.Rooms.Count(r => r.Kind == "workshop"));
        Assert.Contains(m.Furniture, f => m.Rooms.Any(r => r.Id == f.Room && r.Storey == 1 && r.Kind == "workshop"));
    }

    [Fact]
    public void The_door_never_goes_missing_among_the_docks()
    {
        // no street: the door and the docks want the same wall, and the docks used to win
        for (ulong seed = 1; seed <= 12; seed++)
            foreach (int year in new[] { 1970, 2010 })
            {
                var b = BuildingGenerator.Generate(Req("warehouse", 48, 24, year, seed, street: false));
                var door = Assert.Single(b.Markers, k => k.Kind == "entrance");
                Assert.Contains(b.Markers, k => k.Kind == "loading_dock");
                Assert.All(b.Markers.Where(k => k.Kind == "loading_dock" && Vector3.Dot(k.Direction, door.Direction) > 0.9f),
                    k => Assert.True(Vector3.Distance(k.Position, door.Position) > 2f, $"seed {seed}: a door in a dock"));
            }
    }

    [Fact]
    public void A_metal_halls_door_isnt_behind_its_plinth()
    {
        var b = BuildingGenerator.Generate(Req("warehouse", 48, 24, 2010));
        var door = b.Markers.Single(k => k.Kind == "entrance").Position;
        foreach (var m in b.Modules.Where(x => x.Type == "wall"))
            if (m.Mesh.Groups.TryGetValue("plinth", out var idx))
                for (int t = 0; t + 2 < idx.Count; t += 3)
                {
                    var p = new[] { m.Mesh.Positions[idx[t]], m.Mesh.Positions[idx[t + 1]], m.Mesh.Positions[idx[t + 2]] };
                    if (p.Any(q => MathF.Abs(q.Z - door.Z) > 0.2f) || p.Max(q => q.Y) < door.Y + 0.1f) continue;
                    Assert.False(p.Min(q => q.X) < door.X && p.Max(q => q.X) > door.X, "the plinth runs across the door");
                }
    }

    [Fact]
    public void Halls_of_all_sizes_hold_together()
    {
        foreach (float w in new[] { 6f, 12f, 25f, 60f })
            foreach (float d in new[] { 6f, 11f, 18f, 40f })
                foreach (int year in new[] { 1910, 1970, 2010 })
                    foreach (int levels in new[] { 1, 2 })
                        foreach (var type in new[] { "warehouse", "industrial" })
                        {
                            string what = $"{type} {w} x {d}, {year}, {levels} storeys";
                            var b = BuildingGenerator.Generate(Req(type, w, d, year, (ulong)(w * 100 + d), levels));
                            var s = Shell.Of(b);
                            Assert.True(s != null, $"{what}: no shell");
                            var m = InteriorGenerator.Generate(s!, out var why);
                            Assert.True(m != null, $"{what}: {why}");
                            Assert.True(!m!.Report.HasErrors, $"{what}: {string.Join("; ", m.Report.Issues.Select(i => i.Message))}");
                            var check = InteriorGenerator.Check(s!, m.Plan!);
                            Assert.True(!check.HasErrors, $"{what}: {string.Join("; ", check.Issues.Select(i => i.Message))}");
                        }
    }
}
