using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Schools, kindergartens and fire stations (D61).</summary>
public class CivicInteriorTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);
    private static readonly StreetLine Street = new([new(-120, 14), new(120, 14)], 6f);

    private static BuildingRequest Req(string type, float w, float d, ulong seed, int? levels = null) => new()
    {
        Id = $"test:{type}{seed}", Seed = seed, Outer = Rect(w, d), Type = type, Levels = levels, Streets = [Street],
    };

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        Assert.Equal("civic", b.Plan!.Style);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.DoesNotContain(m!.Report.Issues, i => i.Severity == Severity.Error);
        var check = InteriorGenerator.Check(s!, m.Plan!);
        Assert.False(check.HasErrors, string.Join("; ", check.Issues.Select(i => i.Message)));
        Assert.Equal("civic", m.Plan!.Archetype);
        return (b, s!, m);
    }

    private static bool Joined(InteriorModel m, Room a, Room b) => m.Doors.Any(d => d.From == a.Id && d.To == b.Id || d.From == b.Id && d.To == a.Id);

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void A_school_is_a_corridor_of_classrooms_with_desks_facing_the_board(ulong seed)
    {
        var (_, _, m) = Make(Req("school", 40, 14, seed, 2));
        for (int st = 0; st < m.Levels; st++)
        {
            var rooms = m.Rooms.Where(r => r.Storey == st).ToList();
            var corridor = Assert.Single(rooms, r => r.Kind == "corridor");
            var classes = rooms.Where(r => r.Kind == "classroom").ToList();
            Assert.True(classes.Count >= 3, $"storey {st}: {classes.Count} classrooms");
            foreach (var c in classes) Assert.True(Joined(m, corridor, c), $"{c.Id} doesn't open onto the corridor");
            Assert.Contains(rooms, r => r.Kind == "toilet");
            Assert.DoesNotContain(rooms, r => r.Kind is "kitchen" or "bedroom" or "living" or "meeting");
        }
        // the staff room on the ground floor; blackboards, and desks in the classrooms
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind == "office");
        var classIds = m.Rooms.Where(r => r.Kind == "classroom").Select(r => r.Id).ToHashSet();
        Assert.Contains(m.Furniture, f => f.Kind == "blackboard" && classIds.Contains(f.Room));
        var board = m.Furniture.First(f => f.Kind == "blackboard");
        var desks = m.Furniture.Where(f => f.Kind == "desk" && f.Room == board.Room).ToList();
        Assert.True(desks.Count >= 6, $"{desks.Count} desks in {board.Room}");
        // the pupils face the board: most desks face the way the board does (it faces into the room)
        Assert.True(desks.Count(d => Vector2.Dot(d.Facing, board.Facing) > 0.9f) >= desks.Count - 1);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(4UL)]
    public void A_kindergarten_of_one_storey_has_an_entrance_hall_not_a_staircase(ulong seed)
    {
        var (_, s, m) = Make(Req("kindergarten", 26, 12, seed, 1));
        Assert.Equal(1, s.Levels);
        Assert.Empty(m.Plan!.Sections.SelectMany(x => x.Stairs));
        Assert.DoesNotContain(m.Rooms, r => r.Kind == "stair");
        var hall = Assert.Single(m.Rooms, r => r.Kind == "hall");
        Assert.Contains(m.Plan.Sections[0].Entrances, e => e.Room == hall.Id);
        Assert.True(m.Rooms.Count(r => r.Kind == "playroom") >= 2);
        Assert.Contains(m.Rooms, r => r.Kind == "kitchen");
        Assert.Contains(m.Rooms, r => r.Kind == "toilet");
        Assert.Contains(m.Furniture, f => f.Kind == "kitchen_table" && m.Rooms.Any(r => r.Id == f.Room && r.Kind == "playroom"));
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    [InlineData(5UL)]
    public void A_fire_station_keeps_its_engines_behind_the_vehicle_doors(ulong seed)
    {
        var (_, s, m) = Make(Req("fire_station", 22, 12, seed, 2));
        var garage = Assert.Single(m.Rooms, r => r.Kind == "garage");
        Assert.Equal(0, garage.Storey);
        // every vehicle door opens on the garage, shut; the staff door onto the staircase
        var rollers = s.Openings.Where(o => o.Kind == "roller").ToList();
        Assert.NotEmpty(rollers);
        foreach (var o in rollers)
        {
            var (u, v) = m.Frame.Local((o.A + o.B) * 0.5f);
            Assert.Contains(garage.Rects, q => u > q.Min.X && u < q.Max.X && MathF.Abs(v - q.Min.Y) < 0.5f);
        }
        Assert.Contains(m.Apertures, a => a.Storey == 0 && a.Kind == "shut");
        var stair = m.Rooms.Single(r => r.Storey == 0 && r.Kind == "stair");
        Assert.True(Joined(m, stair, garage));
        Assert.Equal(stair.Id, Assert.Single(m.Plan!.Sections[0].Entrances).Room);
        Assert.Equal(rollers.Count, m.Sealed.Count);
        Assert.Contains(m.Furniture, f => f.Kind == "fire_engine" && f.Room == garage.Id);
        Assert.Contains(m.Rooms, r => r.Storey == 0 && r.Kind == "toilet");
        // upstairs over the garage the hall, with its tables
        var hall = Assert.Single(m.Rooms, r => r.Storey == 1 && r.Kind == "meeting");
        Assert.True(hall.Area > 60f);
        Assert.Contains(m.Furniture, f => f.Kind == "dining_table" && f.Room == hall.Id);
    }

    [Fact]
    public void A_fire_stations_hose_tower_stands_in_no_room()
    {
        int towers = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var r = Req("fire_station", 22, 12, seed, 2);
            var s = Shell.Of(BuildingGenerator.Generate(r))!;
            if (s.Shafts.Count == 0) continue;
            towers++;
            var (_, _, m) = Make(r);
            var (min, max) = s.Shafts[0];
            foreach (var room in m.Rooms)
                foreach (var q in room.Rects)
                    foreach (var p in new[] { (min + max) * 0.5f })
                    {
                        var (u, v) = m.Frame.Local(p);
                        Assert.False(u > q.Min.X && u < q.Max.X && v > q.Min.Y && v < q.Max.Y, $"seed {seed}: the tower stands in {room.Id}");
                    }
        }
        Assert.True(towers >= 3, $"{towers} towers");
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    public void A_village_fire_station_of_one_storey_squeezes_its_hall_beside_the_doors(ulong seed)
    {
        // 12 m of front: two vehicle doors and the staff door leave 2 m or so for the way in
        var (_, s, m) = Make(Req("fire_station", 12, 9, seed, 1));
        Assert.Equal(1, s.Levels);
        var hall = Assert.Single(m.Rooms, r => r.Kind == "hall");
        Assert.Contains(m.Rooms, r => r.Kind == "garage");
        Assert.True(Joined(m, hall, m.Rooms.Single(r => r.Kind == "garage")));
    }

    [Fact]
    public void A_fire_station_with_no_staff_door_says_so()
    {
        // 16 m of front is three vehicle doors and no room for the staff door
        var s = Shell.Of(BuildingGenerator.Generate(Req("fire_station", 16, 10, 1, 2)))!;
        Assert.Null(InteriorGenerator.Generate(s, out var why));
        Assert.Contains("staff door", why);
    }
}
