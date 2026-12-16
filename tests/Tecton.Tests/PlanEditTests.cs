using System.Numerics;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;

namespace Tecton.Tests;

public class PlanEditTests
{
    private static (Project P, BuildingNode B) House()
    {
        var b = Make.Building("b_1", 10, 8);
        b.Facts.Type = "house";
        b.Generator.Style = "house";
        b.Facts.Levels = 1;
        b.Interior = new InteriorSettings();
        return (new Project { Nodes = [b] }, b);
    }

    private static InteriorPlan PlanOf(Project p, BuildingNode b) => Scene.Build(p, b, "").Plan!;

    [Fact]
    public void ARoomOfAnotherKindIsFurnishedForIt()
    {
        var (p, b) = House();
        var plan = PlanOf(p, b);
        var bedroom = plan.Rooms.First(r => r.Kind == "bedroom");
        Assert.Contains(plan.Furniture, f => f.Room == bedroom.Id && f.Kind.StartsWith("bed"));
        b.Interior!.Rooms.Add(new RoomEdit { Id = bedroom.Id, Kind = "kitchen", Name = "Kuchnia letnia" });
        var after = PlanOf(p, b);
        var room = after.Rooms.Single(r => r.Id == bedroom.Id);
        Assert.Equal("kitchen", room.Kind);
        Assert.Equal("Kuchnia letnia", room.Name);
        Assert.Equal("bedroom", room.GeneratedKind);
        Assert.DoesNotContain(after.Furniture, f => f.Room == bedroom.Id && f.Kind.StartsWith("bed"));
        Assert.Contains(after.Furniture, f => f.Room == bedroom.Id && f.Kind is "counter" or "fridge");
    }

    [Fact]
    public void FurnitureMovesTurnsAndGoes()
    {
        var (p, b) = House();
        var plan = PlanOf(p, b);
        var piece = plan.Furniture.First(f => f.Kind != "coat_rack");
        var gone = plan.Furniture.First(f => f.Id != piece.Id);
        var centre = piece.Quad.Aggregate(Vector2.Zero, (a, c) => a + c) / 4;
        b.Interior!.Furniture.Add(new FurnitureEdit { Id = piece.Id, Offset = new Vector2(0.5f, 0), Turns = 1 });
        b.Interior.Furniture.Add(new FurnitureEdit { Id = gone.Id, Removed = true });
        var after = PlanOf(p, b);
        var moved = after.Furniture.Single(f => f.Id == piece.Id);
        var newCentre = moved.Quad.Aggregate(Vector2.Zero, (a, c) => a + c) / 4;
        Assert.True(Vector2.Distance(newCentre, centre + new Vector2(0.5f, 0)) < 0.01f);
        Assert.True(moved.Edited);
        // a quarter turn swaps its width and depth
        float W(PlanItem f) => f.Quad.Max(v => v.X) - f.Quad.Min(v => v.X);
        float D(PlanItem f) => f.Quad.Max(v => v.Y) - f.Quad.Min(v => v.Y);
        Assert.Equal(W(piece), D(moved), 2);
        Assert.Equal(D(piece), W(moved), 2);
        Assert.DoesNotContain(after.Furniture, f => f.Id == gone.Id);
    }

    [Fact]
    public void StaleEditsAreKeptAndReported()
    {
        var (p, b) = House();
        b.Interior!.Rooms.Add(new RoomEdit { Id = "no/such/room", Kind = "kitchen" });
        b.Interior.Furniture.Add(new FurnitureEdit { Id = "no/such/piece", Removed = true });
        var m = Scene.Build(p, b, "");
        Assert.Equal(2, m.Issues.Count(i => i.Code == "interior.stale_edit"));
        Assert.NotNull(m.Plan);
        Assert.Equal(2, b.Interior.Rooms.Count + b.Interior.Furniture.Count);   // nothing dropped
    }

    [Fact]
    public void EditsAreOneUndoStepAndSurviveTheFile()
    {
        var (p, b) = House();
        var h = new History(p);
        var s = b.Interior!.Clone();
        s.Rooms.Add(new RoomEdit { Id = "r", Name = "Pracownia" });
        s.Furniture.Add(new FurnitureEdit { Id = "f", Offset = new Vector2(1, 2), Turns = 3 });
        h.Execute(new SetInterior(b.Id, s));
        s.Rooms.Clear();                                    // the operation kept its own copy
        Assert.Single(b.Interior!.Rooms);
        var back = (BuildingNode)ProjectFile.FromJson(ProjectFile.ToJson(p)).Nodes[0];
        Assert.Equal("Pracownia", back.Interior!.Rooms[0].Name);
        Assert.Equal(new Vector2(1, 2), back.Interior.Furniture[0].Offset);
        h.Undo();
        Assert.Empty(b.Interior!.Rooms);
        // switching the interior off and on again keeps the edits (the seed too)
        h.Redo();
        h.Execute(new SetProperty(b.Id, "interior", "generated"));
        Assert.Single(b.Interior!.Rooms);
    }

    [Fact]
    public void ExportNamesRooms()
    {
        var (p, b) = House();
        b.Name = "Dom";
        var plan = PlanOf(p, b);
        b.Interior!.Rooms.Add(new RoomEdit { Id = plan.Rooms.First(r => r.Kind == "living").Id, Name = "Salon" });
        var dir = Directory.CreateTempSubdirectory().FullName;
        Exporter.Export(p, dir);
        Assert.Contains("\"name\": \"Salon\"", File.ReadAllText(Path.Combine(dir, "Dom", "Dom.interior.json")));
    }
}
