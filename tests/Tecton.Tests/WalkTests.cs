using System.Numerics;
using Tecton.Model;
using Tecton.Procedural;

namespace Tecton.Tests;

public class WalkTests
{
    private static (Project P, BuildingNode B) House(int levels = 2)
    {
        var b = Make.Building("b_1", 10, 8);
        b.Facts.Type = "house";
        b.Generator.Style = "house";
        b.Facts.Levels = levels;
        b.Interior = new InteriorSettings();
        return (new Project { Nodes = [b] }, b);
    }

    private static WalkWorld World(Project p) => WalkWorld.From(p, Bridge.Buildings(p).Select(b => Scene.Build(p, b, "")).ToList());

    private static void Walk(Walker w, WalkWorld world, float seconds, Vector2? move = null)
    {
        for (var t = 0f; t < seconds; t += 1 / 60f) w.Step(world, move ?? new Vector2(0, 1), 1 / 60f, false);
    }

    [Fact]
    public void InThroughTheFrontDoor()
    {
        var (p, _) = House();
        var world = World(p);
        var (door, @out, _, main) = Assert.Single(world.Doors);
        Assert.True(main);
        var w = new Walker();
        w.AtDoor(world, door, @out);
        Assert.True(Vector2.Dot(new Vector2(w.Feet.X - door.X, w.Feet.Z - door.Z), @out) > 2);   // outside, facing the door
        Assert.True(Vector2.Dot(w.Forward, @out) < -0.99f);
        // the front door is shut (T30): up the steps and no further
        var front = Assert.Single(world.Leaves, l => l.Front);
        Walk(w, world, 4);
        Assert.True(Vector2.Dot(new Vector2(w.Feet.X - door.X, w.Feet.Z - door.Z), @out) > 0, "walked through a shut door");
        Assert.Same(front, w.DoorInTheWay(world) ?? w.DoorAhead(world));
        // opened, it lets you in
        world.AngleOf = l => l == front ? 90 : l.Default;
        Walk(w, world, 4);
        // up the front steps and in: inside the outline, on the ground floor
        Assert.True(Geometry.Plan.Contains(new[] { new Vector2(-5, -4), new Vector2(5, -4), new Vector2(5, 4), new Vector2(-5, 4) }, new Vector2(w.Feet.X, w.Feet.Z)));
        Assert.Equal(door.Y, w.Feet.Y, 2);
    }

    [Fact]
    public void IntoAShopFromTheStreetAndByItsServiceDoor()
    {
        // BadBuilding D64: the customers' door comes first; the service door in the back wall lets you in too
        var b = Make.Building("b_1", 14, 10);
        b.Facts.Type = "retail";
        b.Generator.Style = "shop";
        b.Facts.Levels = 1;
        b.Interior = new InteriorSettings();
        var world = World(new Project { Nodes = [b] });
        Assert.Equal(2, world.Doors.Count);
        Assert.True(world.Doors[0].Main);
        Assert.False(world.Doors[1].Main);
        Assert.True(Vector2.Dot(world.Doors[0].Out, world.Doors[1].Out) < -0.9f);
        world.AngleOf = l => l.Front ? 90 : l.Default;
        foreach (var (door, @out, _, _) in world.Doors.ToList())
        {
            var w = new Walker();
            w.AtDoor(world, door, @out);
            Walk(w, world, 5);
            Assert.True(Vector2.Dot(new Vector2(w.Feet.X - door.X, w.Feet.Z - door.Z), @out) < -0.6f, $"stopped at {w.Feet}, door {door}");
            Assert.Equal(door.Y, w.Feet.Y, 2);
        }
    }

    [Fact]
    public void IntoAWarehouseAndAcrossItsFloor()
    {
        // BadBuilding D65: a metal hall, whose plinth used to run across the door
        var b = Make.Building("b_1", 48, 22);
        b.Facts.Type = "warehouse";
        b.Facts.StartYear = 2010;
        b.Facts.Levels = 1;
        b.Interior = new InteriorSettings();
        var world = World(new Project { Nodes = [b] });
        var (door, @out, _, _) = Assert.Single(world.Doors);
        world.AngleOf = l => l.Front ? 90 : l.Default;
        var w = new Walker();
        w.AtDoor(world, door, @out);
        Walk(w, world, 5);
        Assert.True(Vector2.Dot(new Vector2(w.Feet.X - door.X, w.Feet.Z - door.Z), @out) < -0.6f, $"at {w.Feet}, door {door}");
        Assert.Equal(door.Y, w.Feet.Y, 2);
    }

    [Fact]
    public void UpTheAisleOfAChurch()
    {
        // BadBuilding D66: five bays wide, so the street door, the porch's and the aisle are in line
        var b = Make.Building("b_1", 40, 21);
        b.Generator.Style = "church";
        b.Facts.Type = "church";
        b.Facts.Material = "brick";
        b.Interior = new InteriorSettings();
        var world = World(new Project { Nodes = [b] });
        var (door, @out, _, _) = Assert.Single(world.Doors);
        world.AngleOf = _ => 90;
        var w = new Walker();
        w.AtDoor(world, door, @out);
        Walk(w, world, 16);
        Assert.True(Vector2.Dot(new Vector2(w.Feet.X - door.X, w.Feet.Z - door.Z), @out) < -12f, $"at {w.Feet}, door {door}");
    }

    [Fact]
    public void BigDoorsOpenAndABarnIsWalkedThrough()
    {
        // BadBuilding D67: a barn's board doors, a garage's and a farm hall's are leaves that shut, and let you in open
        var through = false;
        foreach (var (style, type, w, d, seed) in new[] { ("farm", "barn", 20f, 10f, 1ul), ("farm", "barn", 20f, 10f, 2ul), ("farm", "barn", 20f, 10f, 3ul), ("farm", "barn", 20f, 10f, 4ul), ("farm", "farm_auxiliary", 40f, 18f, 1ul), ("garages", "garages", 18f, 6f, 1ul) })
        {
            var b = Make.Building("b_1", w, d);
            b.Generator.Style = style;
            b.Generator.Seed = seed;
            b.Facts.Type = type;
            b.Interior = new InteriorSettings();
            var world = World(new Project { Nodes = [b] });
            Assert.NotEmpty(world.Doors);
            Assert.True(world.Leaves.Count(l => l.Front) == world.Doors.Count, $"{type} {seed}: {world.Leaves.Count(l => l.Front)} leaves for {world.Doors.Count} doors");
            var (door, @out, _, _) = world.Doors[0];
            float In(Walker x) => -Vector2.Dot(new Vector2(x.Feet.X - door.X, x.Feet.Z - door.Z), @out);
            var shut = new Walker();
            shut.AtDoor(world, door, @out);
            Walk(shut, world, 5);
            Assert.True(In(shut) < 0.2f, $"{type} {seed}: walked through a shut door, to {In(shut)}");
            world.AngleOf = l => l.Front ? 90 : l.Default;
            var open = new Walker();
            open.AtDoor(world, door, @out);
            Walk(open, world, type == "barn" ? 14 : 5);
            Assert.True(In(open) > 0.6f, $"{type} {seed}: stopped at {In(open)}");
            Assert.True(type != "barn" || world.Doors.Count == 1 || In(open) > d, $"{type} {seed}: not through, stopped at {In(open)}");
            through |= type == "barn" && In(open) > d;
        }
        Assert.True(through, "no barn to walk through");
    }

    [Fact]
    public void WallsStopYouAndStairsTakeYouUp()
    {
        var (p, _) = House();
        var world = World(p);
        var flight = world.Boxes.Where(b => !b.Upright).MaxBy(b => b.Centre.Y);   // the house's stairs, not the front steps
        var up = new Vector2(flight.Z.X, flight.Z.Z);
        if (flight.Z.Y < 0) up = -up;   // the way the flight rises
        var foot = new Vector2(flight.Centre.X, flight.Centre.Z) - up * (flight.Half.Z + 1);
        var w = new Walker();
        w.Place(world, foot, flight.Centre.Y);
        var ground = w.Feet.Y;
        w.Face(up);
        Walk(w, world, 8);
        Assert.True(w.Feet.Y > ground + 2.5f, $"climbed to {w.Feet.Y} from {ground}");
        // and on up there it walks into the wall at the end and stops a radius short of it
        var stopped = w.Feet;
        Walk(w, world, 1);
        Assert.Equal(stopped, w.Feet);
    }

    [Fact]
    public void FurnitureIsInTheWayAndMovesWithItsEdits()
    {
        var (p, b) = House(1);
        var model = Interiors.Generate(b, Bridge.Generate(p, b).Building).Model!;
        var bed = model.Furniture.First(f => f.Kind.StartsWith("bed"));
        var box = Interiors.ColliderOf(model, bed);
        Assert.Contains(model.Colliders, c => Vector3.Distance(c.Centre, box.Centre) < 1e-3f);

        // moved: its box goes with it and none is left behind
        b.Interior!.Furniture.Add(new FurnitureEdit { Id = bed.Id, Offset = new Vector2(0.5f, 0) });
        var moved = Interiors.Generate(b, Bridge.Generate(p, b).Building).Model!;
        Assert.DoesNotContain(moved.Colliders, c => Vector3.Distance(c.Centre, box.Centre) < 1e-3f);
        Assert.Contains(moved.Colliders, c => Vector3.Distance(c.Centre, box.Centre + new Vector3(0.5f, 0, 0)) < 1e-3f);
        Assert.Equal(model.Colliders.Count, moved.Colliders.Count);

        // removed: gone; added: there
        b.Interior.Furniture[0].Removed = true;
        b.Interior.Added.Add(new AddedPiece { Id = "a1", Item = "tecton/piano", Position = new Vector2(2, 1) });
        var after = Interiors.Generate(b, Bridge.Generate(p, b).Building).Model!;
        Assert.DoesNotContain(after.Colliders, c => Vector3.Distance(c.Centre, box.Centre) < 1e-3f);
        var piano = after.Furniture.Single(f => f.Id == "added/a1");
        Assert.Contains(after.Colliders, c => Vector3.Distance(c.Centre, Interiors.ColliderOf(after, piano).Centre) < 1e-3f);
        Assert.Equal(model.Colliders.Count, after.Colliders.Count);   // one out, one in

        // and a walker can't go through the piano
        var world = WalkWorld.From(p, [Scene.Build(p, b, "")]);
        var w = new Walker();
        var pianoCentre = new Vector2(2, 1);
        w.Place(world, pianoCentre + new Vector2(0, 1.5f), 1e5f);
        w.Face(new Vector2(0, -1));
        Walk(w, world, 2);
        Assert.True(w.Feet.Z > 1 + 0.15f, $"stopped at {w.Feet}");
    }

    [Fact]
    public void BuildingsWithoutAnInteriorAreSolidAndYouFallToTheGround()
    {
        var b = Make.Building("b_1", 10, 8);
        var p = new Project { Nodes = [b] };
        var world = World(p);
        Assert.Empty(world.Doors);
        Assert.Single(world.Blocks);
        var w = new Walker();
        w.Place(world, new Vector2(0, 8));
        Assert.Equal(0, w.Feet.Y, 3);
        w.Face(new Vector2(0, -1));
        Walk(w, world, 5);
        Assert.Equal(4 + Walker.Radius, w.Feet.Z, 2);   // stopped at the south wall

        w.Feet = new Vector3(0, 6, 9);   // dropped from a height: lands on the ground
        Walk(w, world, 2, Vector2.Zero);
        Assert.Equal(0, w.Feet.Y, 3);
    }

    [Fact]
    public void TheCameraLooksOutOfTheWalkersEyes()
    {
        var w = new Walker { Feet = new Vector3(1, 2, 3), Heading = 90, LookUp = 10 };
        var c = new Camera();
        w.Aim(c);
        Assert.True(Vector3.Distance(c.Eye, w.Eye) < 1e-4f);
        var look = Vector3.Normalize(c.Target - c.Eye);
        Assert.True(look.X < -0.9f && look.Y > 0.1f);   // heading 90 looks west, a little up
    }

    [Fact]
    public void FromASpotInThePlanYouStandOnThatStoreysFloor()
    {
        var (p, _) = House();
        var m = Bridge.Buildings(p).Select(b => Scene.Build(p, b, "")).Single();
        var world = WalkWorld.From(p, [m]);
        var plan = m.Plan!;
        foreach (var storey in new[] { 0, 1 })
        {
            var room = plan.Rooms.First(r => r.Storey == storey && r.Kind == "bedroom");
            var w = new Walker();
            w.Place(world, room.Centre, plan.FloorOf(storey) + 0.1f);
            Assert.Equal(plan.FloorOf(storey), w.Feet.Y, 1);
        }
        // a spot on a bed: on the floor beside it, not on the bed (the first step pushes you off it)
        var bed = plan.Furniture.First(f => f.Storey == 0 && f.Kind.StartsWith("bed"));
        var at = bed.Quad.Aggregate(Vector2.Zero, (a, c) => a + c) / 4;
        var w2 = new Walker();
        w2.Place(world, at, plan.FloorOf(0) + 0.1f);
        Assert.Equal(plan.FloorOf(0), w2.Feet.Y, 1);
        w2.Step(world, Vector2.Zero, 1 / 60f, false);
        Assert.False(Tecton.Geometry.Plan.Contains(bed.Quad, new Vector2(w2.Feet.X, w2.Feet.Z)), "standing inside the bed");
    }

    [Fact]
    public void ThroughTheBramaIntoTheYardAndNotThroughTheClosedWing()
    {
        // a courtyard tenement (BadBuilding D52): its front house has an interior, its wings are too thin for
        // staircases (5 and 4 m, D53) and stay closed
        var b = Make.Building("b_1", 28, 30);
        b.Generator.Style = "kamienica";
        b.Facts.Levels = 5;
        b.Footprint.Holes = [[new(-9, -2), new(9, -2), new(9, 11), new(-9, 11)]];
        b.Interior = new InteriorSettings();
        var p = new Project { Nodes = [b, Make.Building("b_2", 20, 30, x: -24), Make.Building("b_3", 20, 30, x: 24), new StreetNode { Id = "t_1", Points = [new(-60, -21), new(60, -21)] }] };
        var m = Scene.Build(p, b, "");
        var world = WalkWorld.From(p, Bridge.Buildings(p).Select(x => Scene.Build(p, x, "")).ToList());
        var shell = BadBuilding.Interior.Shell.Of(Bridge.Generate(p, b).Building)!;
        var pw = Assert.Single(shell.Passages);
        var toProject = p.ToProjectSpace(b);
        Vector2 P(System.Numerics.Vector3 v) => toProject(new Vector2(v.X, v.Z));
        Vector2 street = P(pw.Street), yard = P(pw.Yard);
        var inward = Vector2.Normalize(yard - street);
        var w = new Walker();
        w.Place(world, street - inward * 2, 0.5f);
        w.Face(inward);
        Walk(w, world, 17 / Walker.Speed);   // from 2 m out, through the 13 m brama and 2 m into the yard
        var hole = b.Footprint.Holes[0].Select(toProject).ToArray();
        Assert.True(Tecton.Geometry.Plan.Contains(hole, new Vector2(w.Feet.X, w.Feet.Z)), $"not in the yard: {w.Feet}");
        // on across the yard: the closed rear wing stops you
        Walk(w, world, 20 / Walker.Speed);
        Assert.True(Tecton.Geometry.Plan.Contains(hole, new Vector2(w.Feet.X, w.Feet.Z)), $"walked into the closed wing: {w.Feet}");
    }

    [Fact]
    public void ThroughThePokojBerlinskiFromTheFrontHouseIntoTheWing()
    {
        // BadBuilding D54: upstairs, a front-house flat reaches round the corner into the side wing's end room
        var b = Make.Building("b_1", 28, 30);
        b.Generator.Style = "kamienica";
        b.Facts.Levels = 5;
        b.Footprint.Holes = [[new(-7, -2), new(7, -2), new(7, 8), new(-7, 8)]];
        b.Interior = new InteriorSettings();
        var p = new Project { Nodes = [b, Make.Building("b_2", 20, 30, x: -24), Make.Building("b_3", 20, 30, x: 24), new StreetNode { Id = "t_1", Points = [new(-60, -21), new(60, -21)] }] };
        var m = Scene.Build(p, b, "");
        var world = WalkWorld.From(p, Bridge.Buildings(p).Select(x => Scene.Build(p, x, "")).ToList());
        var model = BadBuilding.Interior.InteriorGenerator.Generate(BadBuilding.Interior.Shell.Of(Bridge.Generate(p, b).Building)!)!;
        var front = model.Plan!.Sections[0].Storeys.SelectMany(x => x.Rooms).Select(r => r.Id).ToHashSet();
        var door = model.Doors.First(d => front.Contains(d.From) != front.Contains(d.To) && model.Rooms.First(r => r.Id == d.From).Storey == 2);
        var toProject = p.ToProjectSpace(b);
        Vector2 P(System.Numerics.Vector3 v) => toProject(new Vector2(v.X, v.Z));
        var at = P(door.Position);
        var frontRoom = model.Rooms.First(r => r.Id == (front.Contains(door.From) ? door.From : door.To));
        var into = Vector2.Normalize(at - P(frontRoom.Centre));
        into = MathF.Abs(into.X) > MathF.Abs(into.Y) ? new Vector2(MathF.Sign(into.X), 0) : new Vector2(0, MathF.Sign(into.Y));   // square to the wall
        var w = new Walker();
        w.Place(world, at - into * 1.5f, door.Position.Y + 0.5f);
        var floor = w.Feet.Y;
        w.Face(into);
        Walk(w, world, 3 / Walker.Speed);
        var feet = new Vector2(w.Feet.X, w.Feet.Z);
        Assert.True(Vector2.Dot(feet - at, into) > 1f, $"stopped at the doorway: {feet}, the doorway at {at}");
        Assert.Equal(floor, w.Feet.Y, 1);   // on the same floor, not down a hole
        Assert.Contains(m.Plan!.Rooms, r => r.Storey == 2 && r.Kind == "living" && r.Quads.Any(q => Tecton.Geometry.Plan.Contains(q, feet)));
    }

    [Fact]
    public void FromTheYardIntoASideWingsStaircase()
    {
        // thicker wings (7 m, BadBuilding D53): each has its own staircase, its door on the yard
        var b = Make.Building("b_1", 28, 30);
        b.Generator.Style = "kamienica";
        b.Facts.Levels = 5;
        b.Footprint.Holes = [[new(-7, -2), new(7, -2), new(7, 8), new(-7, 8)]];
        b.Interior = new InteriorSettings();
        var p = new Project { Nodes = [b, Make.Building("b_2", 20, 30, x: -24), Make.Building("b_3", 20, 30, x: 24), new StreetNode { Id = "t_1", Points = [new(-60, -21), new(60, -21)] }] };
        var m = Scene.Build(p, b, "");
        var world = WalkWorld.From(p, Bridge.Buildings(p).Select(x => Scene.Build(p, x, "")).ToList());
        var g = Bridge.Generate(p, b).Building;
        var shell = BadBuilding.Interior.Shell.Of(g)!;
        var model = BadBuilding.Interior.InteriorGenerator.Generate(shell)!;
        var wing = model.Plan!.Sections.First(x => x.Turn == 1);
        var door = shell.Entrances.Single(e => e.Id == wing.Entrances[0].Door);
        var toProject = p.ToProjectSpace(b);
        Vector2 P(System.Numerics.Vector3 v) => toProject(new Vector2(v.X, v.Z));
        Vector2 at = P(door.Position), outward = Vector2.Normalize(P(door.Position + door.Out) - at);
        // from 2 m out in the yard, through the door (opened, T30) and 2 m on: on the staircase's landing, in the wing
        Assert.Contains(world.Leaves, l => l.Front && Vector2.Distance(new Vector2(l.Hinge.X, l.Hinge.Z), at) < 1f);
        world.AngleOf = l => l.Front ? 90 : l.Default;
        var w = new Walker();
        w.Place(world, at + outward * 2, 0.5f);
        w.Face(-outward);
        Walk(w, world, 4 / Walker.Speed);
        var feet = new Vector2(w.Feet.X, w.Feet.Z);
        Assert.False(Tecton.Geometry.Plan.Contains(b.Footprint.Holes[0].Select(toProject).ToArray(), feet), $"still in the yard: {feet}");
        Assert.Contains(m.Plan!.Stairs, s => Tecton.Geometry.Plan.Contains(s.Quad, feet));
    }
}
