using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Tests;

/// <summary>The kamienica's interior (D49): a street-front tenement, its staircase, enfilade flats and shops.</summary>
public class KamienicaInteriorTests
{
    private static Ring Rect(float x0, float z0, float x1, float z1) => new([new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)]);

    /// <summary>A tenement in a frontage: party walls both sides, the street to the south (z = 8), the front at z = 0.</summary>
    private static BuildingRequest Tenement(ulong seed, float w = 20, float d = 14, int levels = 5, bool? shops = null) => new()
    {
        Id = $"test:kam{seed}", Seed = seed, Outer = Rect(-w / 2, -d, w / 2, 0), Type = shops == true ? "commercial" : "apartments", Levels = levels,
        StartYear = 1905, ShopOnBuilding = shops == true,
        Neighbours = [Rect(-w / 2 - 20, -d, -w / 2, 0), Rect(w / 2, -d, w / 2 + 20, 0)],
        Streets = [new StreetLine([new(-60, 8), new(60, 8)])],
    };

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        Assert.Equal("kamienica", b.Plan!.Style);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, $"no interior: {why}");
        return (b, s!, m!);
    }

    private static bool IsStreetRoom(InteriorModel m, Room r) => r.Rects[0].Min.Y < m.Plan!.Sections[0].Box.V0 + 0.4f;

    [Fact]
    public void A_street_front_tenement_gets_a_staircase_and_flats_on_every_storey()
    {
        var (b, s, m) = Make(Tenement(2));
        Assert.Equal("kamienica", m.Plan!.Archetype);
        Assert.Equal(s.Levels, m.Rooms.Count(r => r.Kind == "stair"));
        for (int st = 1; st < s.Levels; st++)
            foreach (var kind in new[] { "hall", "living", "kitchen", "bathroom" })
                Assert.Contains(m.Rooms, r => r.Storey == st && r.Kind == kind);
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        // tall rooms: the storeys are the kamienica's (3.5 m), the ceilings follow
        Assert.Equal(b.Plan!.StoreyHeight, m.StoreyHeight);
        Assert.True(m.StoreyHeight >= 3.4f);
        Assert.True(m.Furniture.Count > 50, $"furniture {m.Furniture.Count}");
    }

    [Fact]
    public void Street_rooms_form_an_enfilade_and_kitchens_and_bathrooms_face_the_yard()
    {
        var (_, _, m) = Make(Tenement(3, w: 23, d: 13.5f, levels: 4));
        var up = m.Rooms.Where(r => r.Storey == 2).ToList();
        // the living rooms and bedrooms on the street, the kitchens and bathrooms toward the yard
        Assert.All(up.Where(r => r.Kind == "living"), r => Assert.True(IsStreetRoom(m, r), $"{r.Id} not on the street"));
        Assert.All(up.Where(r => r.Kind is "kitchen" or "bathroom"), r => Assert.False(IsStreetRoom(m, r), $"{r.Id} on the street"));
        // an enfilade: a doorway straight from one street room to the next
        var street = up.Where(r => IsStreetRoom(m, r) && r.Kind is "living" or "bedroom").Select(r => r.Id).ToHashSet();
        Assert.Contains(m.Doors, d => street.Contains(d.From) && street.Contains(d.To));
    }

    [Fact]
    public void No_flat_is_entered_through_another_and_every_room_is_reached()
    {
        for (ulong seed = 0; seed < 6; seed++)
        {
            var (_, _, m) = Make(Tenement(seed, w: 14 + seed % 4 * 3, d: 11 + seed % 3 * 2.5f, levels: 3 + (int)(seed % 4)));
            Assert.DoesNotContain(m.Report.Issues, i => i.Code == "interior.unreachable");
            var byId = m.Rooms.ToDictionary(r => r.Id);
            foreach (var d in m.Doors)
            {
                var a = byId[d.From]; var b = byId[d.To];
                // within one flat (or shop), or from the staircase into one
                Assert.True(a.Flat == b.Flat || a.Kind == "stair" || b.Flat != null && a.Flat != null && (b.Flat.StartsWith(a.Flat + "/") || a.Flat.StartsWith(b.Flat + "/")),
                    $"{d.From} -> {d.To}");
            }
        }
    }

    [Fact]
    public void Shops_on_the_ground_floor_have_back_rooms_and_open_onto_the_street()
    {
        int shopsSeen = 0;
        for (ulong seed = 0; seed < 8; seed++)
        {
            var (_, s, m) = Make(Tenement(seed, shops: true));
            var shops = m.Rooms.Where(r => r.Kind == "shop").ToList();
            if (shops.Count == 0) continue;
            shopsSeen += shops.Count;
            Assert.All(shops, r => Assert.Equal(0, r.Storey));
            Assert.All(shops, r => Assert.Contains(m.Rooms, b => b.Kind == "backroom" && b.Flat == r.Flat || r.Rects[0].Max.Y - r.Rects[0].Min.Y > 8f));
            // the shop doors the plan uses are ways in, and their doorways are open: no wall in the physics there
            var used = m.Entrances.Where(e => s.ShopDoors.Contains(e)).ToList();
            Assert.NotEmpty(used);
            foreach (var e in used)
            {
                var inside = e.Position - e.Out * 0.15f + Vector3.UnitY * 1.2f;
                Assert.DoesNotContain(m.Colliders, c => Inside(c, inside));
                Assert.Equal("shop", m.RoomAt(e.Position - e.Out * 0.6f + Vector3.UnitY * 0.2f)?.Kind);
            }
            Assert.Contains(m.Furniture, f => f.Kind == "shop_counter");
        }
        Assert.True(shopsSeen >= 6, $"shops {shopsSeen}");
    }

    [Fact]
    public void Party_walls_stay_blind_and_no_wall_runs_into_a_window()
    {
        for (ulong seed = 0; seed < 6; seed++)
        {
            var (b, s, m) = Make(Tenement(seed, w: 17 + seed, d: 12 + seed % 3, levels: 4));
            // the facade made no openings in the party walls (D4); the interior's openings are all on the street and yard
            Assert.All(m.Apertures, a => Assert.True(a.AlongU, "an opening on a side wall"));
            var rep = InteriorGenerator.Check(s, m.ToAuthoredPlan());
            Assert.DoesNotContain(rep.Issues, i => i.Code == "plan.window_blocked");
            Assert.False(rep.HasErrors);
        }
    }

    [Fact]
    public void Its_plan_is_authorable_and_builds_back_the_same()
    {
        var (_, s, m) = Make(Tenement(5, shops: true));
        var p = AuthoredPlan.FromJson(m.ToAuthoredPlan().ToJson());
        Assert.Equal("kamienica", p.Archetype);
        var m2 = InteriorGenerator.Generate(s, p, out var why);
        Assert.True(m2 != null, why);
        Assert.Equal(m.Mesh.Positions, m2!.Mesh.Positions);
        Assert.Equal(m.Colliders, m2.Colliders);
        Assert.Equal(m.Doors, m2.Doors);
        Assert.Equal(m.Furniture.Count, m2.Furniture.Count);
        // and the same building plans the same way every time
        Assert.Equal(InteriorGenerator.Plan(s, out _)!.ToJson(), p.ToJson());
    }

    [Fact]
    public void Narrow_and_shallow_tenements_still_plan_and_what_cannot_says_why()
    {
        var (_, _, narrow) = Make(Tenement(1, w: 12, d: 10, levels: 3));
        Assert.Contains(narrow.Rooms, r => r.Kind == "stair");
        Assert.DoesNotContain(narrow.Report.Issues, i => i.Severity == Severity.Error);
        // a courtyard tenement (D52): its front house gets an interior, or, as here with the yard only 8 m behind the
        // street (too shallow for a front house with flats), none and why; the oficyny come later
        var court = Tenement(1, w: 26, d: 26) with { Holes = [Rect(-6, -20, 6, -8)] };
        var b = BuildingGenerator.Generate(court);
        var cs = Shell.Of(b);
        Assert.NotNull(cs);
        Assert.True(InteriorGenerator.Generate(cs!, out var cwhy) != null || !string.IsNullOrEmpty(cwhy));
        // too deep for one section (over 20 m with no yard): planned 13 m in, the rest solid (D68)
        var deep = BuildingGenerator.Generate(Tenement(1, w: 16, d: 26));
        if (deep.Plan!.Style == "kamienica" && Shell.Of(deep) is { } ds)
        {
            var part = InteriorGenerator.Generate(ds, out var why);
            Assert.True(part != null, why);
            Assert.All(part!.Plan!.Sections, x => Assert.True(x.Box.V1 - x.Box.V0 <= 13.01f));
        }
    }

    private static bool Inside(Collider c, Vector3 p)
    {
        var d = p - c.Centre;
        var z = Vector3.Cross(c.AxisX, c.AxisY);
        return MathF.Abs(Vector3.Dot(d, c.AxisX)) < c.Half.X && MathF.Abs(Vector3.Dot(d, c.AxisY)) < c.Half.Y && MathF.Abs(Vector3.Dot(d, z)) < c.Half.Z;
    }

    /// <summary>A courtyard tenement (D52): 28 x 30 m round an 18 x 11 m yard, between neighbours, the street to the south.</summary>
    private static BuildingRequest Courtyard(ulong seed) => new()
    {
        Id = $"test:yard{seed}", Seed = seed, Outer = Rect(-14, -30, 14, 0), Holes = [Rect(-9, -24, 9, -13)], Type = "apartments", Levels = 5,
        StartYear = 1905, Neighbours = [Rect(-34, -30, -14, 0), Rect(14, -30, 34, 0)], Streets = [new StreetLine([new(-60, 8), new(60, 8)])],
    };

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void A_courtyard_tenements_front_house_gets_its_interior_round_the_brama(ulong seed)
    {
        var (b, s, m) = Make(Courtyard(seed));
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        Assert.Single(s.Yards);
        var pw = Assert.Single(s.Passages);
        // the front house ends at the yard; behind the yard the rear wing (D53); the side wings, 5 m, are too thin
        // for a staircase and stay closed
        // (and the closed wings beside the yard opened off its flats, D69)
        Assert.Equal(2, m.Plan!.Sections.Count(x => x.Entrances.Count > 0));
        var box = m.Plan.Sections[0].Box;
        Assert.Equal(13f, box.V1 - box.V0, 1);
        Assert.Equal(24f, m.Plan.Sections[1].Box.V0, 1);
        // the passage is clear on the ground floor: no room stands in it, and upstairs rooms run over it
        var (pu, _) = m.Frame.Local(new Vector2(pw.Street.X, pw.Street.Z));
        bool Over(Room r) => r.Rects.Any(q => q.Min.X < pu + pw.Width / 2 - 0.05f && q.Max.X > pu - pw.Width / 2 + 0.05f && q.Max.Y <= box.V1);
        Assert.DoesNotContain(m.Rooms, r => r.Storey == 0 && Over(r));
        Assert.Contains(m.Rooms, r => r.Storey == 2 && Over(r));
        // and it's open at both ends: no physics across it on the ground floor
        var streetEnd = new Vector3(pw.Street.X, m.Floor + 1, pw.Street.Z) - new Vector3(m.Frame.In.X, 0, m.Frame.In.Y) * 0.15f;
        Assert.DoesNotContain(m.Colliders, c => Inside(c, streetEnd));
        // nor under it: its floor is the street's, not the ground floor's slab (a step you couldn't walk up)
        var under = new Vector3(pw.Street.X, m.Floor - 0.1f, pw.Street.Z) + new Vector3(m.Frame.In.X, 0, m.Frame.In.Y) * 3f;
        Assert.DoesNotContain(m.Colliders, c => Inside(c, under));
        // flats upstairs, as in a street-front tenement
        Assert.Contains(m.Rooms, r => r.Storey == 2 && r.Kind == "kitchen");
    }

    /// <summary>The same with wings deep enough for staircases (D53): the yard 14 x 10 m, the side wings 7 m deep.</summary>
    private static BuildingRequest Wings(ulong seed) => Courtyard(seed) with { Id = $"test:wings{seed}", Holes = [Rect(-7, -23, 7, -13)] };

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void The_wings_round_the_yard_get_flats_off_staircases_of_their_own(ulong seed)
    {
        var (_, s, m) = Make(Wings(seed));
        Assert.DoesNotContain(m.Report.Issues, i => i.Severity == Severity.Error);
        Assert.False(InteriorGenerator.Check(s, m.Plan!).HasErrors);
        // the front house, the rear wing facing the yard as it does, the side wings facing it sideways
        var secs = m.Plan!.Sections;
        Assert.Equal([0, 0, 1, 3], secs.Select(x => x.Turn));
        foreach (var sec in secs.Skip(1))
        {
            // each wing's way in is a door on the yard (from inside: the yard is in front of it)
            var en = Assert.Single(sec.Entrances);
            var door = s.Entrances.Single(e => e.Id == en.Door);
            var outside = new Vector2(door.Position.X, door.Position.Z) + new Vector2(door.Out.X, door.Out.Z) * 1.5f;
            Assert.True(BadBuilding.Geometry.Polygon.Contains(s.Yards[0], outside), $"{door.Id} doesn't open onto the yard");
            // and it's open: no physics just inside it
            var inside = door.Position - door.Out * 0.15f + Vector3.UnitY;
            Assert.DoesNotContain(m.Colliders, c => Inside(c, inside));
            // a staircase in it up every storey, with a flat beside it
            var core = sec.Core(Assert.Single(sec.Stairs));
            for (int st = 0; st < m.Levels; st++)
            {
                Assert.Contains(m.Rooms, r => r.Storey == st && r.Kind == "stair" && r.Rects[0].Min.X == core.U0 && r.Rects[0].Max.Y == core.V1);
                Assert.Contains(m.Rooms, r => r.Storey == st && r.Flat != null && InBox(sec.Box, r));
            }
        }
        // every room of a wing has a window: one room deep, all on the yard
        foreach (var r in m.Rooms.Where(r => r.Kind is not ("stair" or "bathroom" or "storage") && secs.Skip(1).Any(x => InBox(x.Box, r))))
            Assert.True(m.Apertures.Any(a => a.Storey == r.Storey && a.Kind == "glass" && r.Rects.Any(q => Touches(q, a))), $"{r.Id} has no window");
        // furnished like the front house's
        Assert.Contains(m.Furniture, f => m.Rooms.First(r => r.Id == f.Room) is var r && secs.Skip(2).Any(x => InBox(x.Box, r)));

        static bool InBox(PlanRect b, Room r) => r.Rects.All(q => q.Min.X >= b.U0 && q.Max.X <= b.U1 && q.Min.Y >= b.V0 && q.Max.Y <= b.V1);
        static bool Touches((Vector2 Min, Vector2 Max) q, Aperture a) => a.AlongU
            ? (MathF.Abs(q.Min.Y - a.Line) < 0.02f || MathF.Abs(q.Max.Y - a.Line) < 0.02f) && a.A1 > q.Min.X && a.A0 < q.Max.X
            : (MathF.Abs(q.Min.X - a.Line) < 0.02f || MathF.Abs(q.Max.X - a.Line) < 0.02f) && a.A1 > q.Min.Y && a.A0 < q.Max.Y;
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void A_side_wing_joins_the_front_house_by_a_pokoj_berlinski(ulong seed)
    {
        var (_, s, m) = Make(Wings(seed));
        var secs = m.Plan!.Sections;
        var home = new Dictionary<string, int>();
        for (int i = 0; i < secs.Count; i++) foreach (var r in secs[i].Storeys.SelectMany(x => x.Rooms)) home[r.Id] = i;
        var rooms = m.Rooms.ToDictionary(r => r.Id);
        var through = m.Doors.Where(d => home.TryGetValue(d.From, out var a) && home.TryGetValue(d.To, out var b) && a != b).ToList();
        Assert.NotEmpty(through);
        foreach (var d in through)
        {
            // from a side wing's end room into the front house, the two one flat
            var (w, f) = secs[home[d.From]].Turn != 0 ? (rooms[d.From], rooms[d.To]) : (rooms[d.To], rooms[d.From]);
            Assert.Equal(0, home[f.Id]);
            Assert.Contains(secs[home[w.Id]].Turn, new[] { 1, 3 });
            Assert.Equal("living", w.Kind);
            Assert.NotNull(f.Flat);
            Assert.Equal(f.Flat, w.Flat);
            // the wing's own flat goes no further than its landing: the pokój's only other door is the back stairs
            Assert.All(m.Doors.Where(o => o != d && (o.From == w.Id || o.To == w.Id)), o => Assert.Equal("stair", rooms[o.From == w.Id ? o.To : o.From].Kind));
            // and the doorway is open, with a floor through the two walls
            Assert.DoesNotContain(m.Colliders, c => Inside(c, d.Position + Vector3.UnitY));
            Assert.Contains(m.Colliders, c => Inside(c, d.Position - Vector3.UnitY * 0.1f));
        }
        // not into the rear wing, nor on a ground floor of shops
        Assert.DoesNotContain(through, d => secs[home[d.From]].Turn == 0 && home[d.From] != 0 || secs[home[d.To]].Turn == 0 && home[d.To] != 0);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void The_wings_flats_share_a_WC_off_the_landing(ulong seed)
    {
        var (_, s, m) = Make(Wings(seed));
        Assert.False(InteriorGenerator.Check(s, m.Plan!).HasErrors);
        var rooms = m.Rooms.ToDictionary(r => r.Id);
        foreach (var sec in m.Plan!.Sections.Skip(1))
            foreach (var sto in sec.Storeys)
            {
                var stair = sto.Rooms.Single(r => r.Kind == "stair");
                // one WC a landing, nobody's own: its only door is onto the landing
                var wcs = sto.Rooms.Where(r => r.Kind == "bathroom" && r.Flat == null).ToList();
                var wc = Assert.Single(wcs);
                var doors = m.Doors.Where(d => d.From == wc.Id || d.To == wc.Id).ToList();
                Assert.Equal(stair.Id, Assert.Single(doors) is var d && d.From == wc.Id ? d.To : d.From);
                Assert.True(rooms[wc.Id].Area >= 2.0f);
                // its walls miss the windows of the walls they meet
                var q = rooms[wc.Id].Rects[0];
                foreach (var a in m.Apertures.Where(a => a.Storey == sto.Storey && a.Kind == "glass"))
                    foreach (float x in a.AlongU ? new[] { q.Min.X, q.Max.X } : new[] { q.Min.Y, q.Max.Y })
                    {
                        bool meets = a.AlongU ? MathF.Abs(q.Min.Y - a.Line) < 0.02f || MathF.Abs(q.Max.Y - a.Line) < 0.02f
                                              : MathF.Abs(q.Min.X - a.Line) < 0.02f || MathF.Abs(q.Max.X - a.Line) < 0.02f;
                        Assert.False(meets && x > a.A0 + 0.05f && x < a.A1 - 0.05f, $"{wc.Id}'s wall at {x} runs into a window");
                    }
                // and the wing's flats have no bathrooms of their own
                Assert.DoesNotContain(sto.Rooms, r => r.Kind == "bathroom" && r.Flat != null);
            }
    }

    [Fact]
    public void A_doorway_between_sections_stands_on_their_shared_line_and_has_no_leaf()
    {
        var (_, s, m) = Make(Wings(1));
        var p = m.ToAuthoredPlan();
        var d = p.Sections.SelectMany(x => x.Storeys).SelectMany(x => x.Doors).First(d => p.Sections.All(x => x.Storeys.All(st => !(st.Rooms.Any(r => r.Id == d.From) && st.Rooms.Any(r => r.Id == d.To)))));
        d.Leaf = true;
        Assert.Contains(InteriorGenerator.Check(s, p).Issues, i => i.Code == "plan.door_leaf");
        d.Leaf = false;
        d.Line += 0.3f;
        Assert.Contains(InteriorGenerator.Check(s, p).Issues, i => i.Code == "plan.door_wall");
    }

    [Fact]
    public void A_wing_turned_the_wrong_way_is_refused()
    {
        var (_, s, m) = Make(Wings(1));
        var p = m.ToAuthoredPlan();
        p.Sections[2].Turn = 3;   // the left wing, facing the neighbour instead of the yard
        Assert.Contains(InteriorGenerator.Check(s, p).Issues, i => i.Code == "plan.entrance");
        p.Sections[2].Turn = 5;
        Assert.Contains(InteriorGenerator.Check(s, p).Issues, i => i.Code == "plan.turn");
    }

    [Fact]
    public void Other_blocks_round_a_courtyard_get_interiors_too()
    {
        var r = Courtyard(1) with { Id = "test:yardblock", Type = "apartments", StartYear = 1975 };
        var b = BuildingGenerator.Generate(r);
        // (as tenements do, since D68)
        Assert.NotEqual("kamienica", b.Plan!.Style);
        Assert.NotNull(InteriorGenerator.Generate(Shell.Of(b)!, out _));
    }
}
