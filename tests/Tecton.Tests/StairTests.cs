using System.Numerics;
using Tecton.Model;
using Tecton.Procedural;

namespace Tecton.Tests;

public class StairTests
{
    private static (Project P, BuildingNode B) Building(string style, float w, float d, int levels)
    {
        var b = Make.Building("b_1", w, d);
        b.Generator.Style = style;
        if (style == "house") b.Facts.Type = "house";
        b.Facts.Levels = levels;
        b.Interior = new InteriorSettings();
        return (new Project { Nodes = [b] }, b);
    }

    private static string? Edit(Project p, BuildingNode b, Func<BadBuilding.Interior.AuthoredPlan, Interiors.PlanContext, string?> e)
    {
        var why = Interiors.EditPlan(p, b, e, out var plan);
        if (why == null) { b.Interior!.Mode = InteriorMode.Authored; b.Interior.Plan = plan; }
        return why;
    }

    private static Vector2 Mid(Vector2[] q) => q.Aggregate(Vector2.Zero, (a, c) => a + c) / q.Length;

    [Fact]
    public void AHouseFlightMovesAndStillClimbs()
    {
        var (p, b) = Building("house", 10, 8, 2);
        var before = Scene.Build(p, b, "").Plan!;
        var stair = Assert.Single(before.Stairs);
        Assert.Equal("straight", stair.Kind);
        // half a metre further back (the way it rises, away from the living room's doorway), and a little off its
        // wall: it snaps back to the wall
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.MoveStairs(pl, 0, new Vector2(0.2f, 0.5f))));
        var m = Scene.Build(p, b, "");
        Assert.DoesNotContain(m.Issues, i => i.Code == "interior.unavailable");
        var moved = Assert.Single(m.Plan!.Stairs);
        var d = Mid(moved.Quad) - Mid(stair.Quad);
        Assert.Equal(0.5f, d.Length(), 2);   // only along its rise: the sideways bit snapped back to the wall
        // walk up it
        var world = WalkWorld.From(p, [m]);
        var w = new Walker();
        var foot = Mid(moved.Quad) - moved.Up * 2.6f;
        w.Place(world, foot, m.Plan.FloorOf(0) + 0.5f);
        var ground = w.Feet.Y;
        w.Face(moved.Up);
        for (var t = 0; t < 480; t++) w.Step(world, new Vector2(0, 1), 1 / 60f, false);
        Assert.True(w.Feet.Y > ground + 2.5f, $"climbed only to {w.Feet.Y} from {ground}");
    }

    [Fact]
    public void AFlightAgainstTheOtherWallMustNotBlockDoorways()
    {
        var (p, b) = Building("house", 10, 8, 2);
        // towards the front: the living room's doorway would open onto its side
        Assert.Contains("flight", Edit(p, b, (pl, _) => PlanEdits.MoveStairs(pl, 0, new Vector2(0, -0.5f))));
        // across the hall to its other wall: the bedrooms' doorways open onto its side, so BadBuilding says no
        var why = Edit(p, b, (pl, _) => PlanEdits.MoveStairs(pl, 0, new Vector2(1.35f, 0)));
        Assert.NotNull(why);
        Assert.Contains("flight", why);
        // into the middle of the hall: no wall to stand against
        Assert.Contains("against a wall", Edit(p, b, (pl, _) => PlanEdits.MoveStairs(pl, 0, new Vector2(0.7f, 0))));
    }

    [Fact]
    public void ABlocksStaircaseSlidesWithItsWalls()
    {
        var (p, b) = Building("prl_block", 40, 12, 5);
        var before = Scene.Build(p, b, "").Plan!;
        var stair = before.Stairs.First(s => s.Kind == "dogleg");
        var rooms = before.Rooms.Where(r => r.Kind == "stair" && Tecton.Geometry.Plan.Contains(stair.Quad, r.Centre)).ToList();
        Assert.Equal(5, rooms.Count);   // one stair room a storey
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.MoveStairs(pl, stair.Index, new Vector2(0.5f, 0))));
        var after = Scene.Build(p, b, "").Plan!;
        var moved = after.Stairs.Single(s => s.Index == stair.Index);
        Assert.Equal(0.5f, Vector2.Distance(Mid(moved.Quad), Mid(stair.Quad)), 2);
        // every storey's stair room went with it, the same size
        foreach (var r in rooms)
        {
            var now = after.Rooms.Single(x => x.Id == r.Id);
            Assert.Equal(0.5f, Vector2.Distance(now.Centre, r.Centre), 2);
            Assert.Equal(r.Area, now.Area, 1);
        }
    }

    [Fact]
    public void ACourtyardWingsStaircaseClimbsAwayFromTheYardAndSlidesAlongIt()
    {
        // BadBuilding D53: the wings round a tenement's yard face it; a side wing's staircase is turned a quarter
        var (p, b) = Building("kamienica", 28, 30, 5);
        b.Footprint.Holes = [[new(-7, -2), new(7, -2), new(7, 8), new(-7, 8)]];
        p.Nodes.Add(Make.Building("b_2", 20, 30, x: -24));
        p.Nodes.Add(Make.Building("b_3", 20, 30, x: 24));
        p.Nodes.Add(new StreetNode { Id = "t_1", Points = [new(-60, -21), new(60, -21)] });
        var before = Scene.Build(p, b, "").Plan!;
        Assert.Equal(4, before.Stairs.Count);   // the front house's and one a wing
        var yard = new Vector2(0, 3);
        foreach (var s in before.Stairs.Skip(1))
            Assert.True(Vector2.Dot(Mid(s.Quad) - yard, s.Up) > 0, $"staircase {s.Index} climbs towards the yard");
        // the west wing's: it climbs west, so it slides along z (the frame's v here)
        var west = before.Stairs.Single(s => Mid(s.Quad).X < -7);
        Assert.True(MathF.Abs(west.Up.X) > 0.99f);
        var rooms = before.Rooms.Where(r => r.Kind == "stair" && Tecton.Geometry.Plan.Contains(west.Quad, r.Centre)).ToList();
        Assert.Equal(5, rooms.Count);
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.MoveStairs(pl, west.Index, new Vector2(0, 0.5f))));
        var after = Scene.Build(p, b, "").Plan!;
        var moved = after.Stairs.Single(s => s.Index == west.Index);
        var d = Mid(moved.Quad) - Mid(west.Quad);
        Assert.Equal(0.5f, d.Length(), 2);
        Assert.True(MathF.Abs(d.Y) > 0.49f, $"moved {d}, not along the wing");
        foreach (var r in rooms)
            Assert.Equal(r.Area, after.Rooms.Single(x => x.Id == r.Id).Area, 1);
    }

    [Fact]
    public void AFlightTurnedRoundClimbsTheOtherWay()
    {
        var (p, b) = Building("house", 10, 8, 2);
        var before = Assert.Single(Scene.Build(p, b, "").Plan!.Stairs);
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.TurnStairs(pl, 0)));
        var m = Scene.Build(p, b, "");
        var turned = Assert.Single(m.Plan!.Stairs);
        Assert.True(Vector2.Dot(turned.Up, before.Up) < -0.99f);
        Assert.Equal(Mid(before.Quad), Mid(turned.Quad));   // same place
        // up it from its new foot
        var world = WalkWorld.From(p, [m]);
        var w = new Walker();
        w.Place(world, Mid(turned.Quad) - turned.Up * 2.6f, m.Plan.FloorOf(0) + 0.5f);
        var ground = w.Feet.Y;
        w.Face(turned.Up);
        for (var t = 0; t < 480; t++) w.Step(world, new Vector2(0, 1), 1 / 60f, false);
        Assert.True(w.Feet.Y > ground + 2.5f, $"climbed only to {w.Feet.Y} from {ground}");
        // a block's staircase can't be turned
        var (p2, b2) = Building("prl_block", 40, 12, 5);
        Assert.Contains("street door", Edit(p2, b2, (pl, _) => PlanEdits.TurnStairs(pl, 0)));
    }

    [Fact]
    public void AQuarterTurnWantsABigRoomAndThenClimbsAcross()
    {
        var (p, b) = Building("house", 10, 8, 2);
        // in the 2.4 m hall a 4 m flight doesn't fit across: refused, with what to do
        Assert.Contains("merge", Edit(p, b, (pl, _) => PlanEdits.QuarterTurn(pl, 0)));
        // the hall merged with the rooms on the flight's side, on both storeys: now it fits
        const string s0 = "tecton:b_1/interior/s0/", s1 = "tecton:b_1/interior/s1/";
        foreach (var (hall, room) in new[] { (s0 + "hall0", s0 + "living0"), (s0 + "hall0", s0 + "kitchen0"), (s1 + "hall0", s1 + "bathroom0"), (s1 + "hall0", s1 + "bedroom0") })
            Assert.Null(Edit(p, b, (pl, _) => PlanEdits.Merge(pl, hall, room)));
        var before = Assert.Single(Scene.Build(p, b, "").Plan!.Stairs);
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.QuarterTurn(pl, 0)));
        var m = Scene.Build(p, b, "");
        Assert.DoesNotContain(m.Issues, i => i.Code == "interior.unavailable");
        var turned = Assert.Single(m.Plan!.Stairs);
        Assert.True(MathF.Abs(Vector2.Dot(turned.Up, before.Up)) < 0.01f, "not a quarter turn");
        // and it climbs
        var world = WalkWorld.From(p, [m]);
        var w = new Walker();
        w.Place(world, Mid(turned.Quad) - turned.Up * 2.6f, m.Plan.FloorOf(0) + 0.5f);
        var ground = w.Feet.Y;
        w.Face(turned.Up);
        for (var t = 0; t < 480; t++) w.Step(world, new Vector2(0, 1), 1 / 60f, false);
        Assert.True(w.Feet.Y > ground + 2.5f, $"climbed only to {w.Feet.Y} from {ground}");
    }
}
