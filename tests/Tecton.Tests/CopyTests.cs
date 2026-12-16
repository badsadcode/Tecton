using System.Numerics;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Serialization;
using Tecton.Validation;

namespace Tecton.Tests;

public class CopyTests
{
    [Fact]
    public void ClonesGetNewIdsEverywhere()
    {
        var site = new SiteNode { Id = "s_1", Name = "Plot", Children = { Make.Building("b_1"), Make.Building("b_2", x: 30) } };
        var p = new Project { Nodes = [site] };
        var c = Copies.Clone(site, id => p.Find(id) != null);
        var ids = new Project { Nodes = [c] }.Walk().Select(e => e.Node.Id).ToList();
        Assert.Equal(3, ids.Count);
        Assert.DoesNotContain("s_1", ids);
        Assert.DoesNotContain("b_1", ids);
        Assert.Equal(42ul, ((BuildingNode)c.Children[0]).Generator.Seed);   // an exact copy keeps its look
    }

    [Fact]
    public void VariantsGetNewSeeds()
    {
        var b = Make.Building("b_1");
        b.Generator.StageSeeds["facade"] = 5;
        var c = (BuildingNode)Copies.Clone(b, _ => false, newSeeds: true);
        Assert.NotEqual(42ul, c.Generator.Seed);
        Assert.Empty(c.Generator.StageSeeds);
    }

    [Fact]
    public void CopiesOfOsmBuildingsStopClaimingTheFeature()
    {
        var b = Make.Building("b_1");
        b.Source = new Provenance { Origin = Origin.Osm, Osm = new OsmRef { Type = "way", Id = 99 } };
        var c = Copies.Clone(b, _ => false);
        Assert.Null(c.Source.Osm);
        Assert.Equal(Origin.Handcrafted, c.Source.Origin);
        Assert.Contains("way/99", c.Source.Note);
    }

    [Fact]
    public void DuplicateSitsBesideTheOriginalAndUndoes()
    {
        var p = new Project { Nodes = [new SiteNode { Id = "s", Children = { Make.Building("b_1", name: "Dom"), Make.Building("b_2") } }] };
        var h = new History(p);
        var b1 = p.Find("b_1")!;
        h.Execute(Copies.Duplicate(p, [b1, p.Find("s")!], new Vector2(25, 0), false, out var copies));
        // the site was selected too, so only the site is copied (with its houses inside)
        var copy = Assert.Single(copies);
        Assert.Equal("site", copy.Kind);
        Assert.Equal(2, p.Nodes.Count);
        Assert.Equal(new Vector3(25, 0, 0), copy.Transform.Position);
        h.Undo();
        Assert.Single(p.Nodes);

        h.Execute(Copies.Duplicate(p, [b1], new Vector2(25, 0), false, out copies));
        Assert.Equal("Dom copy", copies[0].Name);
        Assert.Equal(1, p.Find("s")!.Children.IndexOf(copies[0]));   // right after the original
        h.Execute(Copies.Duplicate(p, [b1], new Vector2(50, 0), false, out copies));
        Assert.Equal("Dom copy 2", copies[0].Name);
    }

    [Fact]
    public void ClipboardRoundTrips()
    {
        var p = new Project { Nodes = [Make.Building("b_1", name: "Dom")] };
        var text = Copies.ToClipboard(p, p.Nodes);
        Assert.Contains("tecton.clipboard", text);
        var back = Copies.FromClipboard(text);
        Assert.Equal("Dom", Assert.Single(back!).Name);
        Assert.Null(Copies.FromClipboard("hello"));
        Assert.Null(Copies.FromClipboard("{ \"format\": \"tecton.clipboard\", broken"));
    }

    [Fact]
    public void HistoryKnowsWhenItIsBackWhereItWasSaved()
    {
        var p = new Project();
        var h = new History(p);
        Assert.Equal(0, h.Position);
        h.Execute(new AddNode(Make.Building("b_1")));
        var saved = h.Position;
        h.Execute(new SetProperty("b_1", "levels", "3"));
        Assert.NotEqual(saved, h.Position);
        h.Undo();
        Assert.Equal(saved, h.Position);
        h.Redo(); h.Undo();
        Assert.Equal(saved, h.Position);
        h.Undo();
        h.Execute(new AddNode(Make.Building("b_9")));   // a different edit at the same depth is not the saved state
        Assert.NotEqual(saved, h.Position);
    }
}

public class ReferenceTests
{
    [Fact]
    public void ReferencesRoundTripAndAreNotBuildings()
    {
        var r = new ReferenceNode { Id = "r_1", Name = "Plan", Image = "plan.png", Width = 42, Opacity = 0.5f };
        var p = new Project { Nodes = [r, Make.Building("b_1")] };
        var back = ProjectFile.FromJson(ProjectFile.ToJson(p));
        var r2 = Assert.IsType<ReferenceNode>(back.Nodes[0]);
        Assert.Equal(42, r2.Width);
        Assert.False(r2.IsContainer);
        Assert.Equal(["b_1"], Procedural.Bridge.Buildings(back).Select(b => b.Id));
    }

    [Fact]
    public void MissingImagesAreReported()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var p = new Project { Nodes = [new ReferenceNode { Id = "r", Name = "Plan", Image = "nope.png" }, new ReferenceNode { Id = "r2", Name = "Empty" }] };
        var issues = Validator.Check(p, dir);
        Assert.Contains(issues, i => i.Code == "reference.missing_image");
        Assert.Contains(issues, i => i.Code == "reference.no_image");
        File.WriteAllBytes(Path.Combine(dir, "nope.png"), [1]);
        Assert.DoesNotContain(Validator.Check(p, dir), i => i.Code == "reference.missing_image");
    }

    [Fact]
    public void PropertiesEditReferences()
    {
        var p = new Project { Nodes = [new ReferenceNode { Id = "r", Image = "a.png" }] };
        var h = new History(p);
        h.Execute(new SetProperty("r", "width", "120"));
        h.Execute(new SetProperty("r", "opacity", "0.25"));
        Assert.Equal(120, ((ReferenceNode)p.Nodes[0]).Width);
        Assert.Throws<OperationException>(() => h.Execute(new SetProperty("r", "opacity", "3")));
        Assert.Throws<OperationException>(() => h.Execute(new SetProperty("r", "levels", "3")));
    }
}
