using Tecton.Model;
using Tecton.Operations;
using Tecton.Serialization;

namespace Tecton.App;

/// <summary>
/// The open project: the model, its undo history, where it lives on disk, whether it has unsaved changes and what is
/// selected. Every edit goes through <see cref="Execute"/>, i.e. the same operations as the CLI (T6).
/// </summary>
public sealed class Document
{
    public Project Project { get; private set; }
    public History History { get; private set; }
    public string? Path { get; private set; }
    /// <summary>Unsaved changes: the history isn't where it was when saved (undoing back to it counts as clean), or the
    /// work was recovered from an autosave.</summary>
    public bool Dirty => History.Position != _savedAt || _recovered;
    private long _savedAt;
    private bool _recovered;
    private List<string> _selection = [];

    /// <summary>Everything selected, in the order it was picked.</summary>
    public IReadOnlyList<string> SelectedIds => _selection;
    /// <summary>The primary selection: the one picked last. Handles and single-node panels follow it.</summary>
    public string? SelectedId => _selection.Count > 0 ? _selection[^1] : null;
    public Node? Selected => SelectedId == null ? null : Project.Find(SelectedId);
    public List<Node> SelectedNodes => _selection.Select(Project.Find).OfType<Node>().ToList();
    public string? Folder => Path == null ? null : System.IO.Path.GetDirectoryName(Path);

    /// <summary>The model changed (an edit, undo, redo, or a whole new project).</summary>
    public event Action? Changed;
    public event Action? SelectionChanged;
    /// <summary>Path, dirty flag or title changed.</summary>
    public event Action? StateChanged;

    public Document(Project project, string? path = null)
    {
        Project = project;
        History = new History(project);
        History.Changed += OnHistoryChanged;
        Path = path;
    }

    public string Title => (Path == null ? Project.Name : System.IO.Path.GetFileName(Path)) + (Dirty ? " •" : "");

    private void OnHistoryChanged()
    {
        var alive = _selection.Where(id => Project.Find(id) != null).ToList();
        if (alive.Count != _selection.Count) { _selection = alive; SelectionChanged?.Invoke(); }
        Changed?.Invoke();
        StateChanged?.Invoke();
    }

    /// <summary>Runs an operation; returns the refusal message, or null when it worked.</summary>
    public string? Execute(IOperation op)
    {
        try { History.Execute(op); return null; }
        catch (OperationException e) { return e.Message; }
    }

    public void Undo() => History.Undo();
    public void Redo() => History.Redo();

    /// <summary>Selects one node (or nothing).</summary>
    public void Select(string? id) => SelectMany(id == null ? [] : [id]);

    public void SelectMany(IEnumerable<string> ids)
    {
        var next = ids.Distinct().Where(id => Project.Find(id) != null).ToList();
        if (next.SequenceEqual(_selection)) return;
        _selection = next;
        SelectionChanged?.Invoke();
    }

    /// <summary>Adds a node to the selection, or takes it out if it's already in (Ctrl+click).</summary>
    public void Toggle(string id) => SelectMany(_selection.Contains(id) ? _selection.Where(x => x != id) : [.. _selection, id]);

    /// <summary>Replaces the whole document (new or opened project).</summary>
    public void Replace(Project p, string? path)
    {
        History.Changed -= OnHistoryChanged;
        Project = p;
        History = new History(p);
        History.Changed += OnHistoryChanged;
        Path = path;
        _savedAt = 0;
        _recovered = false;
        _selection = [];
        Changed?.Invoke();
        SelectionChanged?.Invoke();
        StateChanged?.Invoke();
    }

    /// <summary>Marks recovered work as unsaved.</summary>
    public void MarkDirty() { _recovered = true; StateChanged?.Invoke(); }

    public void Save(string? path = null)
    {
        path ??= Path ?? throw new InvalidOperationException("no path yet: use Save As");
        ProjectFile.Save(Project, path);
        Path = path;
        _savedAt = History.Position;
        _recovered = false;
        Autosave.Discard(this);
        StateChanged?.Invoke();
    }

    /// <summary>Where this document's autosave goes: beside the file, or in the user's data folder when untitled.</summary>
    public string AutosavePath => Path != null
        ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, "." + System.IO.Path.GetFileName(Path) + ".autosave")
        : System.IO.Path.Combine(Autosave.Folder, $"untitled-{Project.Id:N}.tct");
}

/// <summary>Autosave and recovery: a copy of unsaved work every half minute, offered back on the next open.</summary>
public static class Autosave
{
    public static string Folder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tecton", "autosave");

    public static void Write(Document d)
    {
        if (!d.Dirty) return;
        try { ProjectFile.Save(d.Project, d.AutosavePath); }
        catch (IOException) { }               // autosave must never interrupt work
        catch (UnauthorizedAccessException) { }
    }

    public static void Discard(Document d)
    {
        try { File.Delete(d.AutosavePath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>An autosave newer than the file, if there is one.</summary>
    public static string? Newer(string projectPath)
    {
        var a = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(projectPath))!, "." + System.IO.Path.GetFileName(projectPath) + ".autosave");
        return File.Exists(a) && File.GetLastWriteTimeUtc(a) > File.GetLastWriteTimeUtc(projectPath) ? a : null;
    }

    /// <summary>Untitled projects that were never saved before Tecton closed.</summary>
    public static IEnumerable<string> Orphans() =>
        Directory.Exists(Folder) ? Directory.EnumerateFiles(Folder, "untitled-*.tct").OrderByDescending(File.GetLastWriteTimeUtc) : [];
}
