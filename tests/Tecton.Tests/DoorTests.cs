using System.Numerics;
using Tecton.Model;
using Tecton.Procedural;

namespace Tecton.Tests;

public class DoorTests
{
    private static (Project P, BuildingNode B) House()
    {
        var b = Make.Building("b_1", 10, 8);
        b.Facts.Type = "house";
        b.Generator.Style = "house";
        b.Facts.Levels = 2;
        b.Interior = new InteriorSettings();
        return (new Project { Nodes = [b] }, b);
    }

    private const string Id = "tecton:b_1/interior/s0/";

    [Fact]
    public void EveryDoorBecomesALeafThatSwings()
    {
        var (p, b) = House();
        var m = Scene.Build(p, b, "");
        var front = Assert.Single(m.Leaves, l => l.Front);
        Assert.Equal(0, front.Default);   // shut
        Assert.Equal(m.Plan!.Doors.Count, m.Leaves.Count(l => !l.Front));   // a house's doorways all have doors
        Assert.All(m.Leaves.Where(l => !l.Front), l => Assert.Equal(90, l.Default));   // standing open, as BadBuilding draws them
        Assert.Equal(m.Leaves.Count, m.Plan.Swings.Count);

        // shut, an inside door fills its doorway; open, it stands clear of it
        foreach (var l in m.Leaves.Where(l => !l.Front))
        {
            var door = m.Plan.Doors.MinBy(d => Vector2.Distance(d.Position, new Vector2(l.Middle(0).X, l.Middle(0).Z)))!;
            Assert.True(Vector2.Distance(door.Position, new Vector2(l.Middle(0).X, l.Middle(0).Z)) < 0.15f);
            Assert.True(Vector2.Distance(door.Position, new Vector2(l.Middle(90).X, l.Middle(90).Z)) > 0.4f);
        }
        // a leaf is a closed box: 6 faces, 2 triangles each
        var v = new List<float>();
        front.Append(v, 45);
        Assert.Equal(36 * 9, v.Count);
    }

    [Fact]
    public void ThePanelsAreTakenOutOfTheBakedMeshes()
    {
        var (p, b) = House();
        var m = Scene.Build(p, b, "");
        var f = m.Leaves.Single(l => l.Front);
        // nothing of the exterior is left where the shut front door stands (the frame's sides are at its edges)
        var mid = f.Middle(0);
        var v = m.Vertices;
        for (var i = 0; i < v.Length; i += 27)
        {
            var c = new Vector3(v[i] + v[i + 9] + v[i + 18], v[i + 1] + v[i + 10] + v[i + 19], v[i + 2] + v[i + 11] + v[i + 20]) / 3;
            Assert.False(Vector3.Distance(c, mid) < 0.3f, $"an exterior triangle at {c} is in the doorway");
        }
    }

    [Fact]
    public void ADoorCanBeTakenOutOrSwungTheOtherWay()
    {
        var (p, b) = House();
        var before = Scene.Build(p, b, "");
        var living = before.Plan!.Doors.Single(d => d.To == Id + "living0");
        Vector2 Swing(SceneMesh m) => m.Leaves.Where(l => !l.Front).MinBy(l => Vector2.Distance(new Vector2(l.Middle(0).X, l.Middle(0).Z), living.Position))!.Open;
        var open = Swing(before);

        string? Edit(Func<BadBuilding.Interior.AuthoredPlan, Interiors.PlanContext, string?> e)
        {
            var why = Interiors.EditPlan(p, b, e, out var plan);
            if (why == null) { b.Interior!.Mode = InteriorMode.Authored; b.Interior.Plan = plan; }
            return why;
        }
        Assert.Null(Edit((pl, ctx) => PlanEdits.SwapSwing(pl, Id + "hall0", Id + "living0", ctx.ToFrame(living.Position))));
        Assert.True(Vector2.Dot(Swing(Scene.Build(p, b, "")), open) < -0.99f);   // into the hall now

        Assert.Null(Edit((pl, ctx) => PlanEdits.SetLeaf(pl, Id + "hall0", Id + "living0", ctx.ToFrame(living.Position), false)));
        var after = Scene.Build(p, b, "");
        Assert.Equal(before.Leaves.Count - 1, after.Leaves.Count);
        Assert.Contains("no door leaf", Edit((pl, _) => PlanEdits.SwapSwing(pl, Id + "hall0", Id + "living0", null)));
    }

    [Fact]
    public void AWalkerOpensTheDoorAheadAndShutDoorsAreSolid()
    {
        var (p, b) = House();
        var m = Scene.Build(p, b, "");
        var world = WalkWorld.From(p, [m]);
        var angles = new Dictionary<string, float>();
        world.AngleOf = l => angles.TryGetValue(l.Id, out var a) ? a : l.Default;
        // in the hall, facing the living room's doorway
        var door = m.Plan!.Doors.Single(d => d.To == Id + "living0");
        var w = new Walker();
        var inHall = door.Position + door.Normal * (Vector2.Dot(new Vector2(0, 0) - door.Position, door.Normal) > 0 ? 1.2f : -1.2f);
        w.Place(world, inHall, m.Plan.FloorOf(0) + 1);
        w.Face(door.Position - inHall);
        var leaf = w.DoorAhead(world);
        Assert.NotNull(leaf);
        // shut it: walking at it stops at it
        angles[leaf!.Id] = 0;
        for (var t = 0; t < 180; t++) w.Step(world, new Vector2(0, 1), 1 / 60f, false);
        // still on the hall's side of the doorway (the shut leaf stands at the living room's face of the wall)
        Assert.True(Vector2.Dot(new Vector2(w.Feet.X, w.Feet.Z) - door.Position, inHall - door.Position) > 0.1f, $"walked through a shut door to {w.Feet}");
        Assert.Same(leaf, w.DoorInTheWay(world));
    }

    [Fact]
    public void ExportsGiveGamesDoorsOfTheirOwn()
    {
        var (p, b) = House();
        b.Name = "Dom";
        var dir = Directory.CreateTempSubdirectory("tecton-doors").FullName;
        Exporter.Export(p, dir);
        static System.Text.Json.JsonElement Nodes(string glb)
        {
            var bytes = File.ReadAllBytes(glb);
            var len = BitConverter.ToInt32(bytes, 12);
            return System.Text.Json.JsonDocument.Parse(bytes.AsMemory(20, len)).RootElement.GetProperty("nodes");
        }
        static System.Text.Json.JsonElement? Door(System.Text.Json.JsonElement node) =>
            node.TryGetProperty("extras", out var e) && e.GetProperty("noor").GetProperty("props").TryGetProperty("door", out var d) ? d : null;
        var outside = Nodes(Path.Combine(dir, "Dom", "Dom.glb")).EnumerateArray().Select(Door).OfType<System.Text.Json.JsonElement>().ToList();
        var inside = Nodes(Path.Combine(dir, "Dom", "Dom.interior.glb")).EnumerateArray().Select(Door).OfType<System.Text.Json.JsonElement>().ToList();
        var front = Assert.Single(outside);
        Assert.True(front.GetProperty("front").GetBoolean());
        Assert.Equal(0, front.GetProperty("angle").GetSingle());   // shut
        var m = Scene.Build(p, b, "");
        Assert.Equal(m.Leaves.Count(l => !l.Front), inside.Count);
        Assert.All(inside, d =>
        {
            Assert.Equal(90, d.GetProperty("angle").GetSingle());   // standing open, as built
            Assert.Contains(d.GetProperty("open_sign").GetInt32(), new[] { -1, 1 });
            Assert.True(d.GetProperty("width").GetSingle() > 0.9f && d.GetProperty("height").GetSingle() > 2);
            Assert.StartsWith("tecton:b_1/interior/", d.GetProperty("to").GetString());
        });
        // the plan file lists them all, by storey
        using var plan = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "Dom", "Dom.interior.json")));
        var doors = plan.RootElement.GetProperty("doors").EnumerateArray().ToList();
        Assert.Equal(m.Leaves.Count, doors.Count);
        Assert.Contains(doors, d => d.GetProperty("storey").GetInt32() == 1);
        // opening by the sign turns the shut direction onto the open one: check one against the scene's own leaf
        var leaf = m.Leaves.First(l => !l.Front);
        var sign = leaf.OpenSign;
        var turned = Vector3.TransformNormal(new Vector3(leaf.Closed.X, 0, leaf.Closed.Y), Matrix4x4.CreateRotationY(sign * MathF.PI / 2));
        Assert.True(Vector2.Dot(new Vector2(turned.X, turned.Z), leaf.Open) > 0.99f);
    }
}
