using System.Numerics;
using Tecton.Model;
using Tecton.Procedural;
using Cat = Tecton.Catalogue.Catalogue;

namespace Tecton.Tests;

public class WallSnapTests
{
    private static (Project P, BuildingNode B, InteriorPlan Plan) House(float rotation = 0)
    {
        var b = Make.Building("b_1", 10, 8);
        b.Facts.Type = "house";
        b.Generator.Style = "house";
        b.Facts.Levels = 1;
        b.Interior = new InteriorSettings();
        b.Transform.Rotation = rotation;
        var p = new Project { Nodes = [b] };
        return (p, b, Scene.Build(p, b, "").Plan!);
    }

    private const string Id = "tecton:b_1/interior/s0/";

    [Theory]
    [InlineData(0f)]
    [InlineData(30f)]
    public void AWardrobeGoesBackToTheNearestWall(float rotation)
    {
        var (p, b, plan) = House(rotation);
        var item = Cat.For(null).Find("tecton/wardrobe")!;
        var bedroom = plan.Rooms.Single(r => r.Id == Id + "bedroom0");
        // near one of the bedroom's walls, at an odd angle
        var face = WallSnap.Faces(plan, bedroom).OrderBy(f => f.To - f.From).Last();
        var nearUv = (face.AlongU ? new Vector2((face.From + face.To) / 2, face.Line) : new Vector2(face.Line, (face.From + face.To) / 2)) + face.Inward * 0.6f;
        var piece = new AddedPiece { Id = "a1", Item = "tecton/wardrobe", Position = Interiors.ToBuilding(p, b, plan.FromFrame(nearUv)), Angle = 17 };
        Assert.True(Interiors.SnapToWall(p, b, plan, piece, item, null));
        b.Interior!.Added.Add(piece);
        var built = Scene.Build(p, b, "").Plan!.Furniture.Single(f => f.Id == "added/a1");
        // its back on the wall's face, its front into the room
        var quad = built.Quad.Select(plan.ToFrame).ToList();
        var back = face.AlongU ? (face.Inward.Y > 0 ? quad.Min(q => q.Y) : quad.Max(q => q.Y)) : (face.Inward.X > 0 ? quad.Min(q => q.X) : quad.Max(q => q.X));
        Assert.Equal(face.Line, back, 2);
        var facing = new Vector2(Vector2.Dot(built.Facing, plan.FrameU), Vector2.Dot(built.Facing, plan.FrameIn));
        Assert.True(Vector2.Dot(facing, face.Inward) > 0.99f);
        // and inside the room
        Assert.All(quad, q => Assert.True(bedroom.FrameRects.Any(r => q.X >= r.Min.X - 0.01f && q.X <= r.Max.X + 0.01f && q.Y >= r.Min.Y - 0.01f && q.Y <= r.Max.Y + 0.01f)));
    }

    [Fact]
    public void ItSlidesClearOfADoorway()
    {
        var (p, b, plan) = House();
        var item = Cat.For(null).Find("tecton/chest_of_drawers")!;
        // right in front of the bedroom's doorway from the hall, against that wall
        var door = plan.Doors.Single(d => d.To == Id + "bedroom0" || d.From == Id + "bedroom0");
        var bedroom = plan.Rooms.Single(r => r.Id == Id + "bedroom0");
        var intoRoom = Vector2.Dot(bedroom.Centre - door.Position, door.Normal) > 0 ? door.Normal : -door.Normal;
        var piece = new AddedPiece { Id = "a1", Item = "tecton/chest_of_drawers", Position = Interiors.ToBuilding(p, b, door.Position + intoRoom * 0.4f) };
        Assert.True(Interiors.SnapToWall(p, b, plan, piece, item, 0.5f));
        var centre = p.ToProjectSpace(b)(piece.Position);
        var along = new Vector2(-door.Normal.Y, door.Normal.X);
        Assert.True(MathF.Abs(Vector2.Dot(centre - door.Position, along)) >= door.Width / 2 + item.Width / 2 + 0.09f, "stands in the doorway");
    }

    [Fact]
    public void ItDoesntStandInOtherFurniture()
    {
        var (p, b, plan) = House();
        var cat = Cat.For(null);
        // a piano against the bedroom's wall, then a wardrobe wanted in the same spot: it goes beside the piano
        var bedroom = plan.Rooms.Single(r => r.Id == Id + "bedroom0");
        var piano = new AddedPiece { Id = "a1", Item = "tecton/piano", Position = Interiors.ToBuilding(p, b, bedroom.Centre) };
        Assert.True(Interiors.SnapToWall(p, b, plan, piano, cat.Find("tecton/piano")!, null));
        b.Interior!.Added.Add(piano);
        plan = Scene.Build(p, b, "").Plan!;
        var wardrobe = new AddedPiece { Id = "a2", Item = "tecton/wardrobe", Position = piano.Position };
        Assert.True(Interiors.SnapToWall(p, b, plan, wardrobe, cat.Find("tecton/wardrobe")!, null));
        b.Interior.Added.Add(wardrobe);
        var built = Scene.Build(p, b, "").Plan!.Furniture;
        var q1 = built.Single(f => f.Id == "added/a1").Quad; var q2 = built.Single(f => f.Id == "added/a2").Quad;
        // their footprints don't overlap (a hair of give)
        var o1 = q1.Select(plan.ToFrame).ToList(); var o2 = q2.Select(plan.ToFrame).ToList();
        var overlapU = MathF.Min(o1.Max(v => v.X), o2.Max(v => v.X)) - MathF.Max(o1.Min(v => v.X), o2.Min(v => v.X));
        var overlapV = MathF.Min(o1.Max(v => v.Y), o2.Max(v => v.Y)) - MathF.Max(o1.Min(v => v.Y), o2.Min(v => v.Y));
        Assert.False(overlapU > 0.01f && overlapV > 0.01f, "the wardrobe stands in the piano");
    }

    [Fact]
    public void DraggingOnlySnapsNearAWallAndTablesNever()
    {
        var (p, b, plan) = House();
        var bedroom = plan.Rooms.Single(r => r.Id == Id + "bedroom0");
        var middle = new AddedPiece { Id = "a1", Item = "tecton/wardrobe", Position = Interiors.ToBuilding(p, b, bedroom.Centre) };
        Assert.False(Interiors.SnapToWall(p, b, plan, middle, Cat.For(null).Find("tecton/wardrobe")!, 0.35f));   // far from every wall
        Assert.True(Interiors.SnapToWall(p, b, plan, middle, Cat.For(null).Find("tecton/wardrobe")!, null));     // the button: nearest wall
        var table = new AddedPiece { Id = "a2", Item = "tecton/dining_table", Position = Interiors.ToBuilding(p, b, bedroom.Centre) };
        Assert.False(Interiors.SnapToWall(p, b, plan, table, Cat.For(null).Find("tecton/dining_table")!, null));
    }
}
