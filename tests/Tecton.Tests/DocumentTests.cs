using Tecton.App;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Serialization;

namespace Tecton.Tests;

/// <summary>The desktop app's document: everything but the pixels.</summary>
public class DocumentTests
{
    [Fact]
    public void EditsMarkDirtyAndSaveClearsIt()
    {
        var d = new Document(new Project { Name = "T" });
        var changes = 0;
        d.Changed += () => changes++;
        Assert.False(d.Dirty);
        Assert.Null(d.Execute(new AddNode(Make.Building("b_1"))));
        Assert.True(d.Dirty);
        Assert.Equal(1, changes);
        Assert.EndsWith("•", d.Title);

        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.tct");
        d.Save(path);
        Assert.False(d.Dirty);
        Assert.Equal("b_1", ProjectFile.Load(path).Nodes[0].Id);
    }

    [Fact]
    public void RefusalsComeBackAsMessages()
    {
        var d = new Document(new Project());
        d.Execute(new AddNode(Make.Building("b_1")));
        var msg = d.Execute(new SetProperty("b_1", "levels", "zero"));
        Assert.Contains("levels", msg);
    }

    [Fact]
    public void DeletingTheSelectionClearsIt()
    {
        var d = new Document(new Project());
        d.Execute(new AddNode(Make.Building("b_1")));
        d.Select("b_1");
        Assert.Equal("b_1", d.Selected!.Id);
        d.Execute(new RemoveNode("b_1"));
        Assert.Null(d.SelectedId);
        d.Undo();
        Assert.NotNull(d.Project.Find("b_1"));
    }

    [Fact]
    public void ReplaceStartsClean()
    {
        var d = new Document(new Project());
        d.Execute(new AddNode(Make.Building("b_1")));
        d.Replace(new Project { Name = "Other" }, null);
        Assert.False(d.Dirty);
        Assert.False(d.History.CanUndo);
        Assert.Equal("Other", d.Title);
    }

    [Fact]
    public void AutosaveGoesBesideTheFileAndOnlyWhenDirty()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "p.tct");
        var d = new Document(new Project());
        d.Save(path);
        Autosave.Write(d);
        Assert.False(File.Exists(d.AutosavePath));     // nothing unsaved
        d.Execute(new AddNode(Make.Building("b_1")));
        Autosave.Write(d);
        Assert.Equal(Path.Combine(dir, ".p.tct.autosave"), d.AutosavePath);
        Assert.True(File.Exists(d.AutosavePath));
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));
        Assert.Equal(d.AutosavePath, Autosave.Newer(path));
        d.Save();
        Assert.False(File.Exists(d.AutosavePath));     // saving discards it
    }
}
