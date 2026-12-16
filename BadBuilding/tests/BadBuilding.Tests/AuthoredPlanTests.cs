using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>Authored floor plans (D48): generate, hand the plan out, edit it, build it back; broken plans fail.</summary>
public class AuthoredPlanTests
{
    private static Ring Rect(float x0, float z0, float x1, float z1) => new([new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)]);
    private static readonly StreetLine North = new([new(-60, -20), new(60, -20)]);

    private static BuildingRequest Slab(ulong seed = 7, int levels = 5) => new()
    {
        Id = $"test:slab{seed}", Seed = seed, Outer = Rect(-30, -6, 30, 6), Type = "apartments", Levels = levels, StartYear = 1975,
        Streets = [new StreetLine([new(-60, 20), new(60, 20)])],
    };

    private static BuildingRequest Deep(ulong seed = 3) => new()
    {
        Id = $"test:deep{seed}", Seed = seed, Outer = Rect(-20, -8, 20, 8), Type = "apartments", Levels = 4, StartYear = 2010,
        Streets = [new StreetLine([new(-60, 20), new(60, 20)])],
    };

    private static BuildingRequest LBlock(ulong seed = 4) => new()
    {
        Id = $"test:l{seed}", Seed = seed, Outer = new([new(0, 0), new(40, 0), new(40, 12), new(12, 12), new(12, 40), new(0, 40)]),
        Type = "apartments", Levels = 5, StartYear = 1970, Streets = [new StreetLine([new(-10, -10), new(60, -10)])],
    };

    private static BuildingRequest House(ulong seed = 9, int levels = 2, float decay = 0, float w = 12, float d = 10) => new()
    {
        Id = $"test:house{seed}", Seed = seed, Outer = Rect(-w / 2, -d / 2, w / 2, d / 2), Type = "house", Levels = levels, FromOsm = false, Decay = decay,
        Streets = [new StreetLine([new(-40, -d / 2 - 6), new(40, -d / 2 - 6)])],
    };

    /// <summary>A courtyard tenement whose wings are deep enough for staircases (D53): 28 x 30 m round a 14 x 10 m yard.</summary>
    private static BuildingRequest Wings(ulong seed = 1) => new()
    {
        Id = $"test:wings{seed}", Seed = seed, Outer = Rect(-14, -30, 14, 0), Holes = [Rect(-7, -23, 7, -13)], Type = "apartments", Levels = 5,
        StartYear = 1905, Neighbours = [Rect(-34, -30, -14, 0), Rect(14, -30, 34, 0)], Streets = [new StreetLine([new(-60, 8), new(60, 8)])],
    };

    private static Shell ShellOf(BuildingRequest r)
    {
        var s = Shell.Of(BuildingGenerator.Generate(r));
        Assert.NotNull(s);
        return s!;
    }

    private static InteriorModel Build(Shell s, AuthoredPlan p)
    {
        var m = InteriorGenerator.Generate(s, p, out var why);
        Assert.True(m != null, $"plan refused: {why}");
        Assert.DoesNotContain(m!.Report.Issues, i => i.Severity == Severity.Error);
        return m;
    }

    private static void SameMesh(Mesh a, Mesh b)
    {
        Assert.Equal(a.Groups.Keys, b.Groups.Keys);
        foreach (var (role, idx) in a.Groups) Assert.Equal(idx, b.Groups[role]);
        Assert.Equal(a.Positions, b.Positions);   // exact: float for float
        Assert.Equal(a.Normals, b.Normals);
        Assert.Equal(a.Uvs, b.Uvs);
    }

    private static void SameModel(InteriorModel a, InteriorModel b)
    {
        SameMesh(a.Mesh, b.Mesh);
        Assert.Equal(a.Colliders, b.Colliders);
        Assert.Equal(a.Rooms.Select(r => (r.Id, r.Kind, r.Storey, r.Flat, r.Floor, r.Centre)), b.Rooms.Select(r => (r.Id, r.Kind, r.Storey, r.Flat, r.Floor, r.Centre)));
        Assert.Equal(a.Rooms.SelectMany(r => r.Rects), b.Rooms.SelectMany(r => r.Rects));
        Assert.Equal(a.Doors, b.Doors);
        Assert.Equal(a.Markers.Select(m => (m.Id, m.Kind, m.Position)), b.Markers.Select(m => (m.Id, m.Kind, m.Position)));
        Assert.Equal(a.Furniture.Count, b.Furniture.Count);
        for (int i = 0; i < a.Furniture.Count; i++)
        {
            Assert.Equal((a.Furniture[i].Id, a.Furniture[i].Min, a.Furniture[i].Max), (b.Furniture[i].Id, b.Furniture[i].Min, b.Furniture[i].Max));
            SameMesh(a.Furniture[i].Shape, b.Furniture[i].Shape);
        }
        Assert.Equal(a.Apertures, b.Apertures);
        Assert.Equal(a.KeepOut, b.KeepOut);
        Assert.Equal(a.Entrances, b.Entrances);
        Assert.Equal(a.Sealed, b.Sealed);
        Assert.Equal(a.Balconies, b.Balconies);
    }

    public static IEnumerable<object[]> Buildings() =>
    [
        [Slab()], [Slab(seed: 11, levels: 4)], [Deep()], [LBlock()], [House()], [House(seed: 4, levels: 1)], [House(seed: 6, decay: 0.8f)], [Wings()], [Wings(2)],
    ];

    [Theory]
    [MemberData(nameof(Buildings))]
    public void Generate_then_plan_then_generate_gives_the_same_interior_byte_for_byte(BuildingRequest r)
    {
        var s = ShellOf(r);
        var m1 = InteriorGenerator.Generate(s, out var why);
        Assert.True(m1 != null, why);
        // through JSON, as Tecton keeps it in its project file
        var plan = AuthoredPlan.FromJson(m1!.ToAuthoredPlan().ToJson());
        var m2 = Build(s, plan);
        SameModel(m1, m2);
        Assert.Equal(m1.Report.Metrics, m2.Report.Metrics);
    }

    [Fact]
    public void The_plan_reads_back_exactly_from_json()
    {
        var p = InteriorGenerator.Plan(ShellOf(Slab()), out _)!;
        string json = p.ToJson();
        Assert.Equal(json, AuthoredPlan.FromJson(json).ToJson());
        Assert.Equal(json, p.Clone().ToJson());
        Assert.Contains("\"archetype\":\"block\"", json);
        Assert.Equal(p.ToJson(), InteriorGenerator.Generate(ShellOf(Slab()))!.ToAuthoredPlan().ToJson());
    }

    [Fact]
    public void Generated_plans_pass_the_check()
    {
        for (ulong seed = 1; seed <= 8; seed++)
            foreach (var r in new[] { Slab(seed, 3 + (int)(seed % 4)), Deep(seed), LBlock(seed), House(seed, 1 + (int)(seed % 2), w: 8 + seed, d: 7 + seed % 5) })
            {
                var s = Shell.Of(BuildingGenerator.Generate(r));
                if (s == null) continue;
                var p = InteriorGenerator.Plan(s, out _);
                if (p == null) continue;
                var rep = InteriorGenerator.Check(s, p);
                Assert.False(rep.HasErrors, $"{r.Id}: {string.Join("; ", rep.Issues.Select(i => i.Code + " " + i.Message))}");
            }
    }

    // ---- edits ---------------------------------------------------------------------------------------------------

    private static AuthoredStorey StoreyOf(AuthoredPlan p, int st) => p.Sections[0].Storeys.First(x => x.Storey == st);
    private static AuthoredRoom RoomOf(AuthoredStorey s, string name) => s.Rooms.First(r => r.Id.EndsWith("/" + name, StringComparison.Ordinal));

    [Fact]
    public void A_house_flight_turned_round_climbs_the_other_way()
    {
        // D50: the same flight with Reverse climbs towards -v: its foot at V1, its top (and the arrival upstairs) at V0
        var s = ShellOf(House());
        var p = InteriorGenerator.Plan(s, out _)!;
        var stair = p.Sections[0].Stairs.Single(x => x.Kind == "straight");
        var fl = stair.Flight!;
        stair.Reverse = true;
        var back = AuthoredPlan.FromJson(p.ToJson());
        Assert.True(back.Sections[0].Stairs.Single(x => x.Kind == "straight").Reverse);
        var m = Build(s, back);
        var f = m.Frame;
        // the steps: the highest tread is at the V0 end now, the lowest at V1
        var treads = m.Mesh.Groups["stair"].Select(i => m.Mesh.Positions[i]).Where(q => q.Y < m.Floor + m.StoreyHeight + 0.01f).ToList();
        var top = treads.MaxBy(q => q.Y); var low = treads.Where(q => q.Y > m.Floor + 0.05f).MinBy(q => q.Y);
        Assert.True(f.Local(new Vector2(top.X, top.Z)).V < f.Local(new Vector2(low.X, low.Z)).V, "the flight still rises towards +v");
        Assert.True(MathF.Abs(f.Local(new Vector2(top.X, top.Z)).V - fl.V0) < 0.5f);
        // the walk up rises the same way
        var ramp = m.Colliders.Single(c => c.AxisY.Y < 0.999f && MathF.Abs(f.Local(new Vector2(c.Centre.X, c.Centre.Z)).U - (fl.U0 + fl.U1) / 2) < 0.3f);
        var along = Vector3.Cross(ramp.AxisX, ramp.AxisY);
        var risesTowardsV = Vector3.Dot(along, new Vector3(f.In.X, 0, f.In.Y)) * along.Y;
        Assert.True(risesTowardsV < 0, "the ramp rises towards +v");
    }

    [Fact]
    public void A_house_flight_turned_a_quarter_climbs_along_u()
    {
        // D51: merge the hall with the rooms on one side (both storeys) and lay the flight along the back wall, climbing
        // along u; the steps, the walk-up and the check follow it
        var s = ShellOf(House());
        var p = InteriorGenerator.Plan(s, out _)!;
        var sec = p.Sections[0];
        var stair = sec.Stairs.Single(x => x.Kind == "straight");
        var old = stair.Flight!;
        float run = old.V1 - old.V0, width = old.U1 - old.U0;
        float uLeft = float.MaxValue, vBack = sec.Box.V1 - 0.3f;
        foreach (var sto in sec.Storeys)
        {
            var hall = RoomOf(sto, "hall0");
            var h = hall.Rects[0];
            var left = sto.Rooms.Where(r => r != hall && r.Rects.All(q => MathF.Abs(q.U1 - h.U0) < 0.01f)).ToList();
            foreach (var l in left)
            {
                hall.Rects.AddRange(l.Rects);
                sto.Rooms.Remove(l);
                sto.Doors.RemoveAll(d => d.From == l.Id || d.To == l.Id);
                uLeft = MathF.Min(uLeft, l.Rects.Min(q => q.U0));
            }
            sto.Doors.RemoveAll(d => d.From == d.To);
        }
        stair.AlongU = true;
        stair.WallAtU0 = false;   // its closed side against the back wall (V1)
        stair.Flight = new PlanRect(uLeft + 0.2f, vBack - width, uLeft + 0.2f + run, vBack);
        var report = InteriorGenerator.Check(s, p);
        Assert.False(report.HasErrors, string.Join("; ", report.Issues.Where(i => i.Severity == Severity.Error).Select(i => i.Message)));
        var m = Build(s, p);
        var f = m.Frame;
        var treads = m.Mesh.Groups["stair"].Select(i => m.Mesh.Positions[i]).Where(q => q.Y < m.Floor + m.StoreyHeight + 0.01f).ToList();
        var top = treads.MaxBy(q => q.Y); var low = treads.Where(q => q.Y > m.Floor + 0.05f).MinBy(q => q.Y);
        Assert.True(f.Local(new Vector2(top.X, top.Z)).U > f.Local(new Vector2(low.X, low.Z)).U + run * 0.8f, "the flight doesn't rise along +u");
        // every tread spans the flight's width across (v), not its run
        Assert.All(treads, q => Assert.InRange(f.Local(new Vector2(q.X, q.Z)).V, vBack - width - 0.01f, vBack + 0.01f));
        var ramp = m.Colliders.Single(c => c.AxisY.Y < 0.999f && f.Local(new Vector2(c.Centre.X, c.Centre.Z)).V > vBack - width - 0.1f);
        var along = Vector3.Cross(ramp.AxisX, ramp.AxisY);
        Assert.True(Vector3.Dot(along, new Vector3(f.U.X, 0, f.U.Y)) * along.Y > 0, "the ramp doesn't rise along +u");
        // and it reads back from JSON
        Assert.True(AuthoredPlan.FromJson(p.ToJson()).Sections[0].Stairs.Single(x => x.Kind == "straight").AlongU);
    }

    [Fact]
    public void Two_rooms_merged_into_one()
    {
        var s = ShellOf(House());
        var p = InteriorGenerator.Plan(s, out _)!;
        var up = StoreyOf(p, 1);
        var a = RoomOf(up, "bedroom0"); var b = RoomOf(up, "bedroom1");
        Assert.Equal(a.Rects[0].U0, b.Rects[0].U0);
        a.Rects[0] = new PlanRect(a.Rects[0].U0, MathF.Min(a.Rects[0].V0, b.Rects[0].V0), a.Rects[0].U1, MathF.Max(a.Rects[0].V1, b.Rects[0].V1));
        up.Rooms.Remove(b);
        up.Doors.RemoveAll(d => (d.From == a.Id || d.To == a.Id) && (d.From == b.Id || d.To == b.Id));
        foreach (var d in up.Doors) { if (d.From == b.Id) d.From = a.Id; if (d.To == b.Id) d.To = a.Id; }
        var m = Build(s, p);
        Assert.Equal(4, m.Rooms.Count(r => r.Storey == 1));
        var big = m.Rooms.First(r => r.Id == a.Id);
        Assert.True(big.Area > 50f, $"merged room {big.Area:0.0} m²");
        Assert.Contains(m.Furniture, x => x.Room == a.Id && x.Kind.StartsWith("bed_", StringComparison.Ordinal));
    }

    [Fact]
    public void A_room_split_in_two_with_a_door_between()
    {
        var s = ShellOf(House());
        var p = InteriorGenerator.Plan(s, out _)!;
        var g = StoreyOf(p, 0);
        var living = RoomOf(g, "living0");
        var q = living.Rects[0];
        float cut = q.U0 + 3f;
        living.Rects[0] = new PlanRect(cut, q.V0, q.U1, q.V1);
        var store = new AuthoredRoom { Id = $"{s.Id}/interior/s0/storage7", Kind = "storage", Flat = living.Flat, Rects = [new PlanRect(q.U0, q.V0, cut, q.V1)] };
        g.Rooms.Add(store);
        // the kitchen's door into the living room straddled the cut: move it along into what's left of the room
        var kd = g.Doors.First(d => d.To == living.Id || d.From == living.Id);
        kd.At = (cut + q.U1) * 0.5f;
        g.Doors.Add(new AuthoredDoor { From = living.Id, To = store.Id, AlongU = false, Line = cut, At = (q.V0 + q.V1) * 0.5f, Width = 1.1f });
        var m = Build(s, p);
        Assert.Contains(m.Rooms, r => r.Id == store.Id && r.Kind == "storage");
        Assert.Contains(m.Doors, d => d.To == store.Id);
        Assert.Contains(m.Furniture, x => x.Room == store.Id && x.Kind == "shelves");
    }

    [Fact]
    public void A_door_added_and_a_wall_moved()
    {
        var s = ShellOf(House());
        var p = InteriorGenerator.Plan(s, out _)!;
        var g = StoreyOf(p, 0);
        var bath = RoomOf(g, "bathroom0"); var bed = RoomOf(g, "bedroom0");
        // the wall between them moves a metre toward the front
        float line = bath.Rects[0].V1 - 1f;
        bath.Rects[0] = new PlanRect(bath.Rects[0].U0, bath.Rects[0].V0, bath.Rects[0].U1, line);
        bed.Rects[0] = new PlanRect(bed.Rects[0].U0, line, bed.Rects[0].U1, bed.Rects[0].V1);
        g.Doors.Add(new AuthoredDoor { From = bed.Id, To = bath.Id, AlongU = true, Line = line, At = (bath.Rects[0].U0 + bath.Rects[0].U1) * 0.5f, Width = 1.1f });
        var before = Build(s, InteriorGenerator.Plan(s, out _)!);
        var m = Build(s, p);
        Assert.True(m.Rooms.First(r => r.Id == bath.Id).Area < before.Rooms.First(r => r.Id == bath.Id).Area - 2f);
        Assert.Equal(before.Doors.Count + 1, m.Doors.Count);
        Assert.Contains(m.Doors, d => d.From == bed.Id && d.To == bath.Id);
    }

    [Fact]
    public void A_kind_changed_on_the_model_comes_back_in_its_plan_and_is_furnished_for()
    {
        var s = ShellOf(House());
        var m1 = InteriorGenerator.Generate(s)!;
        var kitchen = m1.Rooms.First(r => r.Storey == 0 && r.Kind == "kitchen");
        m1.Rooms[m1.Rooms.IndexOf(kitchen)] = kitchen with { Kind = "bedroom" };
        var p = m1.ToAuthoredPlan();
        Assert.Equal("bedroom", p.Sections[0].Storeys[0].Rooms.First(r => r.Id == kitchen.Id).Kind);
        var m2 = Build(s, p);
        Assert.Contains(m2.Furniture, x => x.Room == kitchen.Id && x.Kind.StartsWith("bed_", StringComparison.Ordinal));
        Assert.DoesNotContain(m2.Furniture, x => x.Room == kitchen.Id && x.Kind == "counter");
    }

    [Fact]
    public void A_block_flat_reshaped()
    {
        // merge two neighbouring far rooms of one flat, as a tool would
        var s = ShellOf(Slab());
        var p = InteriorGenerator.Plan(s, out _)!;
        var st = p.Sections[0].Storeys[1];
        var pair = st.Rooms.Where(r => r.Kind is "living" or "bedroom").GroupBy(r => r.Flat)
            .Select(gr => gr.OrderBy(r => r.Rects[0].U0).ToList())
            .SelectMany(l => l.Zip(l.Skip(1)))
            .First(t => MathF.Abs(t.First.Rects[0].U1 - t.Second.Rects[0].U0) < 1e-3f && t.First.Rects[0].V0 == t.Second.Rects[0].V0 && t.First.Rects[0].V1 == t.Second.Rects[0].V1);
        var (a, b) = pair;
        a.Rects[0] = new PlanRect(a.Rects[0].U0, a.Rects[0].V0, b.Rects[0].U1, a.Rects[0].V1);
        st.Rooms.Remove(b);
        st.Doors.RemoveAll(d => (d.From == a.Id || d.To == a.Id) && (d.From == b.Id || d.To == b.Id));
        foreach (var d in st.Doors) { if (d.From == b.Id) d.From = a.Id; if (d.To == b.Id) d.To = a.Id; }
        // two doors from the hall now open into the same room: keep the first
        var dup = st.Doors.Where(d => d.To == a.Id).Skip(1).ToList();
        foreach (var d in dup) st.Doors.Remove(d);
        var m = Build(s, p);
        Assert.DoesNotContain(m.Rooms, r => r.Id == b.Id);
        Assert.Equal(InteriorGenerator.Generate(s)!.Rooms.Count - 1, m.Rooms.Count);
    }

    // ---- broken plans ----------------------------------------------------------------------------------------------

    private static void Refused(Shell s, AuthoredPlan p, string code)
    {
        var rep = InteriorGenerator.Check(s, p);
        Assert.Contains(rep.Issues, i => i.Severity == Severity.Error && i.Code == code);
        var m = InteriorGenerator.Generate(s, p, out var why);
        Assert.Null(m);
        Assert.Contains(code, why);
    }

    [Fact]
    public void Broken_house_plans_are_refused_with_a_reason()
    {
        var s = ShellOf(House());
        AuthoredPlan Fresh() => InteriorGenerator.Plan(s, out _)!;
        AuthoredStorey G(AuthoredPlan p) => StoreyOf(p, 0);

        var p = Fresh(); RoomOf(G(p), "living0").Rects[0].U0 = -1f; Refused(s, p, "plan.outside");
        p = Fresh(); RoomOf(G(p), "bathroom0").Rects[0].V1 = 6f; Refused(s, p, "plan.overlap");
        p = Fresh(); G(p).Doors.RemoveAll(d => d.To.EndsWith("bathroom0", StringComparison.Ordinal)); Refused(s, p, "plan.unreachable");
        p = Fresh(); G(p).Doors[0].Width = 0.8f; Refused(s, p, "plan.door_size");
        p = Fresh(); G(p).Doors[0].Line += 0.6f; Refused(s, p, "plan.door_wall");
        p = Fresh(); G(p).Doors[0].To = "nowhere"; Refused(s, p, "plan.door_rooms");
        p = Fresh(); p.Sections[0].Entrances[0].Door = "nope"; Refused(s, p, "plan.entrance");
        p = Fresh(); p.Sections[0].Entrances[0].Room = RoomOf(G(p), "living0").Id; Refused(s, p, "plan.entrance");
        p = Fresh(); p.Sections[0].Stairs[0].Flight!.U0 -= 1.5f; Refused(s, p, "plan.stair");
        p = Fresh(); p.Levels = 5; Refused(s, p, "plan.levels");
        p = Fresh(); p.Frame.UX = 3; Refused(s, p, "plan.frame");
        p = Fresh(); p.Archetype = "castle"; Refused(s, p, "plan.archetype");
        p = Fresh(); p.Sections[0].Storeys.RemoveAt(1); Refused(s, p, "plan.storeys");
        p = Fresh(); p.Sections[0].Box.U1 += 3f; Refused(s, p, "plan.outside");
        p = Fresh(); RoomOf(G(p), "living0").Id = RoomOf(G(p), "kitchen0").Id; Refused(s, p, "plan.room_id");
        // a doorway onto the flight's side
        p = Fresh();
        var fl = p.Sections[0].Stairs[0].Flight!;
        var hall = RoomOf(G(p), "hall0"); var kitchen = RoomOf(G(p), "kitchen0");
        G(p).Doors.Add(new AuthoredDoor { From = hall.Id, To = kitchen.Id, AlongU = false, Line = fl.U0, At = fl.V1 - 0.42f });
        Refused(s, p, "plan.door_stair");
        // nonsense numbers don't throw
        p = Fresh(); RoomOf(G(p), "living0").Rects[0].U1 = float.NaN; Refused(s, p, "plan.room_rect");
    }

    [Fact]
    public void Broken_block_plans_are_refused_with_a_reason()
    {
        var s = ShellOf(Slab());
        AuthoredPlan Fresh() => InteriorGenerator.Plan(s, out _)!;
        // a flat's door off the landing, into the flights
        var p = Fresh();
        var d = p.Sections[0].Storeys[2].Doors.First(x => p.Sections[0].Storeys[2].Rooms.Any(r => r.Id == x.From && r.Kind == "stair"));
        d.At += 2.5f;
        Refused(s, p, "plan.door_stair");
        // a staircase without its room on one storey
        p = Fresh();
        p.Sections[0].Storeys[3].Rooms.First(r => r.Kind == "stair").Kind = "hall";
        Refused(s, p, "plan.stair");
        // staircases of different sizes in one section
        p = Fresh();
        if (p.Sections[0].Stairs.Count > 1) { p.Sections[0].Stairs[1].Landing += 0.2f; Refused(s, p, "plan.stair"); }
    }

    [Fact]
    public void Walls_into_windows_are_a_warning()
    {
        var s = ShellOf(House());
        var p = InteriorGenerator.Plan(s, out _)!;
        var g = StoreyOf(p, 0);
        // find a front window, and run the wall between two front rooms into its middle
        var (mid, room) = s.Openings.Select(o => (O: o, A: InteriorModelFrame(p).Local(o.A), B: InteriorModelFrame(p).Local(o.B)))
            .Where(x => x.O.Kind == "glass" && x.A.V < 0.5f && x.O.Y0 < s.Datum + 2f)
            .Select(x => (Mid: (x.A.U + x.B.U) * 0.5f, x))
            .Select(x => (x.Mid, Room: g.Rooms.FirstOrDefault(r => r.Rects[0].V0 < 0.5f && r.Rects[0].U0 < x.Mid - 1.2f && r.Rects[0].U1 > x.Mid + 1.2f)))
            .First(x => x.Room != null);
        var q = room!.Rects[0];
        room.Rects[0] = new PlanRect(q.U0, q.V0, mid, q.V1);
        var other = new AuthoredRoom { Id = room!.Id + "b", Kind = "storage", Flat = room.Flat, Rects = [new PlanRect(mid, q.V0, q.U1, q.V1)] };
        g.Rooms.Add(other);
        foreach (var dd in g.Doors.Where(x => x.From == room.Id || x.To == room.Id).ToList())
        {
            // a door from the room now in the new part goes with it
            float at = dd.AlongU ? dd.At : float.NaN;
            if (!float.IsNaN(at) && at > mid) { if (dd.From == room.Id) dd.From = other.Id; else dd.To = other.Id; }
            else if (!dd.AlongU && MathF.Abs(dd.Line - q.U1) < 0.01f) { if (dd.From == room.Id) dd.From = other.Id; else dd.To = other.Id; }
        }
        g.Doors.Add(new AuthoredDoor { From = room.Id, To = other.Id, AlongU = false, Line = mid, At = q.V1 - 0.9f, Width = 1.1f });
        var rep = InteriorGenerator.Check(s, p);
        Assert.Contains(rep.Issues, i => i.Code == "plan.window_blocked" && i.Severity == Severity.Warn);
        Assert.False(rep.HasErrors, string.Join("; ", rep.Issues.Select(i => i.Code + " " + i.Message)));
        Assert.NotNull(InteriorGenerator.Generate(s, p, out _));
    }

    private static Frame InteriorModelFrame(AuthoredPlan p)
    {
        var d = new Vector2(p.Frame.UX, p.Frame.UZ);
        return new Frame(new Vector2(p.Frame.OriginX, p.Frame.OriginZ), d, new Vector2(d.Y, -d.X));
    }
}
