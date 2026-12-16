using System.Numerics;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;

namespace Tecton.Tests;

public class DrawnPlanTests
{
    private static (Project P, BuildingNode B) House(int levels = 1)
    {
        var b = Make.Building("b_1", 10, 8);
        b.Facts.Type = "house";
        b.Generator.Style = "house";
        b.Facts.Levels = levels;
        b.Interior = new InteriorSettings();
        return (new Project { Nodes = [b] }, b);
    }

    private const string Id = "tecton:b_1/interior/s0/";

    /// <summary>Applies an edit the way the app and the CLI do: the plan goes on the building, authored.</summary>
    private static string? Edit(Project p, BuildingNode b, Func<BadBuilding.Interior.AuthoredPlan, Interiors.PlanContext, string?> edit)
    {
        var why = Interiors.EditPlan(p, b, edit, out var plan);
        if (why == null) { b.Interior!.Mode = InteriorMode.Authored; b.Interior.Plan = plan; }
        return why;
    }

    private static PlanRoom Room(InteriorPlan plan, string id) => plan.Rooms.Single(r => r.Id == Id + id);

    [Fact]
    public void MovingAWallResizesBothRoomsAndTheyAreBuilt()
    {
        var (p, b) = House();
        var before = Scene.Build(p, b, "").Plan!;
        Assert.False(before.Drawn);
        Assert.Contains(before.Walls, w => w.A == Id + "hall0" && w.B == Id + "living0" || w.A == Id + "living0" && w.B == Id + "hall0");
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.MoveWall(pl, Id + "hall0", Id + "living0", 0.5f)));
        var m = Scene.Build(p, b, "");
        Assert.DoesNotContain(m.Issues, i => i.Code == "interior.unavailable");
        var after = m.Plan!;
        Assert.True(after.Drawn);
        Assert.Equal(Room(before, "living0").Area - 0.5f * 3.7f, Room(after, "living0").Area, 1);
        Assert.Equal(Room(before, "kitchen0").Area - 0.5f * 3.7f, Room(after, "kitchen0").Area, 1);   // the whole straight wall moved
        Assert.True(Room(after, "hall0").Area > Room(before, "hall0").Area + 3);
        // the doorway in that wall moved with it and still joins the two rooms
        Assert.Contains(after.Doors, d => (d.From, d.To) == (Id + "hall0", Id + "living0"));
    }

    [Fact]
    public void OuterWallsAndImpossibleMovesAreRefusedWithAReason()
    {
        var (p, b) = House();
        Assert.Equal("the two rooms don't share a wall", Edit(p, b, (pl, _) => PlanEdits.MoveWall(pl, Id + "living0", Id + "bedroom0", 1)));
        // squeezing the living room to nothing: BadBuilding's check says no, and nothing changed
        var why = Edit(p, b, (pl, _) => PlanEdits.MoveWall(pl, Id + "hall0", Id + "living0", 3.4f));
        Assert.NotNull(why);
        Assert.DoesNotContain("tecton:", why);   // ids cut short for people
        Assert.Null(b.Interior!.Plan);
    }

    [Fact]
    public void SplitMergeAndDoorways()
    {
        var (p, b) = House();
        var before = Scene.Build(p, b, "").Plan!;
        // the kitchen (behind the living room, a doorway from the hall) in two, a third of the way back: the new wall
        // slides clear of the hall's doorway, which goes to the back part
        string newId = "";
        Assert.Null(Edit(p, b, (pl, ctx) => PlanEdits.Split(pl, Id + "kitchen0", alongU: true, 0.3f, ctx.Ways, out newId)));
        Assert.Equal(Id + "kitchen0+1", newId);
        var plan = Scene.Build(p, b, "").Plan!;
        var a = Room(plan, "kitchen0"); var c = Room(plan, "kitchen0+1");
        Assert.Equal(Room(before, "kitchen0").Area, a.Area + c.Area, 1);
        Assert.Contains(plan.Doors, d => (d.From, d.To) == (Id + "kitchen0", Id + "kitchen0+1"));
        Assert.Contains(plan.Doors, d => (d.From, d.To) == (Id + "hall0", Id + "kitchen0+1"));

        // the front part's only way in is through the back one: that doorway can't go
        Assert.Contains("can't be reached", Edit(p, b, (pl, _) => PlanEdits.RemoveDoor(pl, Id + "kitchen0", Id + "kitchen0+1")));
        // with a doorway from the living room it can
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.AddDoor(pl, Id + "living0", Id + "kitchen0", null)));
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.RemoveDoor(pl, Id + "kitchen0", Id + "kitchen0+1")));
        Assert.Contains(Scene.Build(p, b, "").Plan!.Doors, d => (d.From, d.To) == (Id + "living0", Id + "kitchen0"));

        // and back together: one room, no doorway to itself
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.Merge(pl, Id + "kitchen0", Id + "kitchen0+1")));
        plan = Scene.Build(p, b, "").Plan!;
        Assert.DoesNotContain(plan.Rooms, r => r.Id == Id + "kitchen0+1");
        Assert.DoesNotContain(plan.Doors, d => d.From == d.To);
        Assert.Equal(Room(before, "kitchen0").Area, Room(plan, "kitchen0").Area, 1);
    }

    [Fact]
    public void ASplitStaysClearOfDoorways()
    {
        var (p, b) = House();
        // the bedroom's doorway from the hall is right where its middle is: the new wall slides past it
        Assert.Null(Edit(p, b, (pl, ctx) => PlanEdits.Split(pl, Id + "bedroom0", alongU: true, 0.5f, ctx.Ways, out _)));
        var plan = Scene.Build(p, b, "").Plan!;
        Assert.Contains(plan.Doors, d => d.From == Id + "hall0" && d.To.StartsWith(Id + "bedroom0"));
    }

    [Fact]
    public void TheDrawnPlanIsKeptInTheFileUndoneAndDropped()
    {
        var (p, b) = House();
        var h = new History(p);
        var why = Interiors.EditPlan(p, b, (pl, _) => PlanEdits.MoveWall(pl, Id + "hall0", Id + "living0", 0.5f), out var json);
        Assert.Null(why);
        var s = b.Interior!.Clone();
        s.Mode = InteriorMode.Authored; s.Plan = json;
        h.Execute(new SetInterior(b.Id, s, "move a wall"));
        var text = ProjectFile.ToJson(p);
        Assert.Contains("\"mode\": \"authored\"", text);
        var back = (BuildingNode)ProjectFile.FromJson(text).Find(b.Id)!;
        Assert.Equal(json!.ToJsonString(), back.Interior!.Plan!.ToJsonString());
        h.Undo();
        Assert.Null(b.Interior!.Plan);
        h.Redo();
        Assert.NotNull(b.Interior!.Plan);
        // interior=generated: back to the generator's rooms
        h.Execute(new SetProperty(b.Id, "interior", "generated"));
        Assert.Null(b.Interior!.Plan);
        Assert.False(Scene.Build(p, b, "").Plan!.Drawn);
    }

    [Fact]
    public void AFlightAgainstAMovedWallGoesWithIt()
    {
        var (p, b) = House(2);
        // the house's flight stands in the hall against its wall to the living room (u = 3.8)
        Assert.Null(Edit(p, b, (pl, _) => PlanEdits.MoveWall(pl, Id + "hall0", Id + "living0", 0.3f)));
        var m = Scene.Build(p, b, "");
        Assert.NotNull(m.Plan);
        Assert.Equal(2, m.Plan!.Levels);
        Assert.Contains(m.Colliders, c => !c.Upright);   // the flight is still there
    }
}
