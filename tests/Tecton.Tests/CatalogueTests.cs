using System.Numerics;
using System.Text.Json;
using Tecton.Catalogue;
using Tecton.Cli;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;
using Cat = Tecton.Catalogue.Catalogue;

namespace Tecton.Tests;

public class CatalogueTests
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

    [Fact]
    public void TheBuiltInLibraryIsSound()
    {
        var lib = Cat.BuiltIn();
        Assert.Equal("tecton", lib.Name);
        Assert.True(lib.Items.Count >= 30);
        Assert.Equal(lib.Items.Count, lib.Items.Select(i => i.Id).Distinct().Count());
        foreach (var i in lib.Items)
        {
            Assert.Matches("^[a-z0-9_]+$", i.Id);   // plain ids: they end up in exports and game code
            Assert.NotEmpty(i.Parts);
            foreach (var p in i.Parts)
            {
                // every box inside the piece's own size; handles and knobs may stick out up to 5 cm
                Assert.True(p.Box[0] >= -0.05f && p.Box[1] <= i.Width + 0.05f && p.Box[0] < p.Box[1], $"{i.Id} width");
                Assert.True(p.Box[2] >= -0.05f && p.Box[3] <= i.Depth + 0.05f && p.Box[2] < p.Box[3], $"{i.Id} depth");
                Assert.True(p.Box[4] >= -0.001f && p.Box[5] <= i.Height + 0.001f && p.Box[4] < p.Box[5], $"{i.Id} height");
                if (p.Color != null) Assert.Matches("^#[0-9a-fA-F]{6}$", p.Color);
            }
        }
        Assert.NotNull(Cat.For(null).Find("tecton/frania"));
    }

    [Fact]
    public void BadLibrariesAreRefusedWithAReason()
    {
        Assert.Throws<FormatException>(() => Cat.Read("""{"format":"something.else","name":"x","items":[]}"""));
        Assert.Throws<FormatException>(() => Cat.Read("""{"format":"tecton.catalogue","name":"","items":[]}"""));
        Assert.Throws<FormatException>(() => Cat.Read("""{"format":"tecton.catalogue","name":"x","items":[{"id":"a","size":[1,1]}]}"""));
        Assert.Throws<FormatException>(() => Cat.Read("""{"format":"tecton.catalogue","name":"x","items":[{"id":"a","size":[1,1,1],"parts":[{"box":[0,1]}]}]}"""));
    }

    [Fact]
    public void AProjectBringsItsOwnCatalogue()
    {
        var dir = Directory.CreateTempSubdirectory("tecton-cat").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "catalogues"));
        File.WriteAllText(Path.Combine(dir, "catalogues", "bar.json"), """
            {"format":"tecton.catalogue","format_version":1,"name":"bar","items":[
              {"id":"jukebox","name":"Jukebox","category":"leisure","size":[0.8,0.6,1.5],"parts":[{"role":"jukebox_red","color":"#c03028","box":[0,0.8,0,0.6,0,1.5]}]}]}
            """);
        File.WriteAllText(Path.Combine(dir, "catalogues", "broken.json"), "{ not json");
        var c = Cat.For(dir);
        Assert.NotNull(c.Find("bar/jukebox"));
        Assert.NotNull(c.Find("tecton/piano"));
        Assert.Single(c.Problems);   // the broken one is reported, the rest still load
    }

    [Fact]
    public void AnAddedPieceStandsWhereItWasPut()
    {
        var (p, b) = House();
        var before = Scene.Build(p, b, "").Plan!;
        var living = before.Rooms.First(r => r.Kind == "living");
        b.Interior!.Added.Add(new AddedPiece { Id = "a1", Item = "tecton/piano", Storey = 0, Position = living.Centre, Angle = 0 });
        var m = Scene.Build(p, b, "");
        var piece = m.Plan!.Furniture.Single(f => f.Id == "added/a1");
        Assert.True(piece.Added);
        Assert.Equal("piano", piece.Kind);
        Assert.Equal(living.Id, piece.Room);
        var centre = piece.Quad.Aggregate(Vector2.Zero, (a, c) => a + c) / 4;
        Assert.True(Vector2.Distance(centre, living.Centre) < 0.01f);
        // angle 0: its width along x, its depth along z, the front towards +z
        var item = Cat.For(null).Find("tecton/piano")!;
        Assert.Equal(item.Width, piece.Quad.Max(v => v.X) - piece.Quad.Min(v => v.X), 2);
        Assert.Equal(item.Depth, piece.Quad.Max(v => v.Y) - piece.Quad.Min(v => v.Y), 2);
        Assert.True(piece.Facing.Y > 0.99f);
        Assert.Equal(before.Furniture.Count + 1, m.Plan.Furniture.Count);
        Assert.True(m.Interior.Length > 0);
        Assert.DoesNotContain(m.Issues, i => i.Code == "interior.stale_edit");

        // a quarter turn (counter-clockwise from above) swaps width and depth and faces it east (+x)
        b.Interior.Added[0].Angle = 90;
        var turned = Scene.Build(p, b, "").Plan!.Furniture.Single(f => f.Id == "added/a1");
        Assert.Equal(item.Depth, turned.Quad.Max(v => v.X) - turned.Quad.Min(v => v.X), 2);
        Assert.True(turned.Facing.X > 0.99f);
    }

    [Fact]
    public void AMissingItemIsAWarningAndTheEditIsKept()
    {
        var (p, b) = House();
        b.Interior!.Added.Add(new AddedPiece { Id = "a1", Item = "nowhere/teleporter", Position = Vector2.Zero });
        var m = Scene.Build(p, b, "");
        Assert.NotNull(m.Plan);
        Assert.Contains(m.Issues, i => i.Code == "interior.stale_edit" && i.Message.Contains("nowhere/teleporter"));
        Assert.Single(b.Interior.Added);
    }

    [Fact]
    public void AddedPiecesSurviveTheFileAndUndo()
    {
        var (p, b) = House();
        var h = new History(p);
        var s = b.Interior!.Clone();
        var piece = Interiors.NewPiece(s, "tecton/christmas_tree", 0, new Vector2(1, 2), 30, null);
        Assert.Equal("a1", piece.Id);
        s.Added.Add(piece);
        Assert.Equal("a2", Interiors.NewPiece(s, "tecton/rug", 0, Vector2.Zero, null, null).Id);
        h.Execute(new SetInterior(b.Id, s, "add"));
        var back = (BuildingNode)ProjectFile.FromJson(ProjectFile.ToJson(p)).Find(b.Id)!;
        var a = Assert.Single(back.Interior!.Added);
        Assert.Equal(("a1", "tecton/christmas_tree", new Vector2(1, 2), 30f), (a.Id, a.Item, a.Position, a.Angle));
        h.Undo();
        Assert.Empty(b.Interior!.Added);
        h.Redo();
        Assert.Single(b.Interior!.Added);
    }

    [Fact]
    public void TheCommandLineAddsTurnsAndRemoves()
    {
        var dir = Directory.CreateTempSubdirectory("tecton-cat-cli").FullName;
        var f = Path.Combine(dir, "p.tct");
        (int Code, string Out) Run(params string[] args) { var o = new StringWriter(); var code = Cli.Cli.Run(args, o, new StringWriter()); return (code, o.ToString()); }
        JsonElement J(params string[] args) => JsonDocument.Parse(Run([.. args, "--json"]).Out).RootElement;

        Assert.Contains(J("catalogue").GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetString() == "tecton/kredens");
        Run("new", f);
        Run("add", "building", f, "--rect", "10x8", "--name", "Dom", "--type", "house", "--style", "house", "--levels", "1", "--interior", "generated");
        Assert.Equal(Exit.Ok, Run("plan", f, "Dom", "add", "kredens", "--at", "1,1").Code);   // the library may be left out
        Assert.Equal(Exit.Ok, Run("plan", f, "Dom", "add", "tecton/piano", "--at", "-2,1", "--angle", "90").Code);
        Assert.Equal(Exit.NotFound, Run("plan", f, "Dom", "add", "tecton/hovercraft", "--at", "0,0").Code);
        Assert.Equal(Exit.Usage, Run("plan", f, "Dom", "add", "tecton/rug").Code);   // where?
        var added = J("interior", f, "Dom").GetProperty("storeys")[0].GetProperty("furniture").EnumerateArray().Where(x => x.GetProperty("added").GetBoolean()).ToList();
        Assert.Equal(["added/a1", "added/a2"], added.Select(x => x.GetProperty("id").GetString()));
        Assert.Equal(Exit.Ok, Run("plan", f, "Dom", "furniture", "added/a2", "--turn", "1", "--move", "0.5,0").Code);
        var a2 = ((BuildingNode)ProjectFile.Load(f).Resolve("Dom", out _)!).Interior!.Added.Single(x => x.Id == "a2");
        Assert.Equal(180, a2.Angle);
        Assert.Equal(new Vector2(-1.5f, 1), a2.Position);
        Assert.Equal(Exit.Ok, Run("plan", f, "Dom", "furniture", "added/a1", "--remove").Code);
        Assert.Single(((BuildingNode)ProjectFile.Load(f).Resolve("Dom", out _)!).Interior!.Added);
    }
}
