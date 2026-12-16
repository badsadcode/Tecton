using Tecton.Model;

namespace Tecton.Operations;

/// <summary>An operation was refused: the node is locked, missing, or the value is wrong. The project is unchanged.</summary>
public sealed class OperationException(string message) : Exception(message);

/// <summary>
/// Every change to a project is an operation (T6): the desktop app, the CLI and agents edit the same way, and every
/// change can be undone. <see cref="Apply"/> either changes the project completely or throws and changes nothing.
/// </summary>
public interface IOperation
{
    string Description { get; }
    void Apply(Project p);
    void Revert(Project p);
}

/// <summary>Adds a node (with its children) at the top level or under a container.</summary>
public sealed class AddNode(Node node, string? parentId = null, int? index = null) : IOperation
{
    public Node Node => node;
    public string Description => $"add {node.Kind} '{node.Name}'";

    public void Apply(Project p)
    {
        var ids = p.Walk().Select(e => e.Node.Id).ToHashSet();
        foreach (var (n, _) in new Project { Nodes = [node] }.Walk())
            if (!ids.Add(n.Id)) throw new OperationException($"a node with id '{n.Id}' already exists");
        Node? parent = null;
        if (parentId != null)
        {
            parent = p.Find(parentId) ?? throw new OperationException($"no node '{parentId}'");
            if (!parent.IsContainer) throw new OperationException($"a {parent.Kind} cannot hold other nodes");
            if (parent.Locked) throw new OperationException($"'{parent.Name}' is locked");
        }
        var list = p.SiblingsOf(parent);
        list.Insert(Math.Clamp(index ?? list.Count, 0, list.Count), node);
    }

    public void Revert(Project p) => p.SiblingsOf(p.ParentOf(node.Id)).Remove(node);
}

/// <summary>Removes a node and everything under it.</summary>
public sealed class RemoveNode(string id) : IOperation
{
    private Node? _node;
    private string? _parentId;
    private int _index;
    public string Description => $"remove '{_node?.Name ?? id}'";

    public void Apply(Project p)
    {
        var node = p.Find(id) ?? throw new OperationException($"no node '{id}'");
        var locked = new Project { Nodes = [node] }.Walk().FirstOrDefault(e => e.Node.Locked).Node;
        if (locked != null) throw new OperationException($"'{locked.Name}' ({locked.Id}) is locked");
        var parent = p.ParentOf(id);
        if (parent?.Locked == true) throw new OperationException($"'{parent.Name}' is locked");
        var list = p.SiblingsOf(parent);
        (_node, _parentId, _index) = (node, parent?.Id, list.IndexOf(node));
        list.RemoveAt(_index);
    }

    public void Revert(Project p)
    {
        var list = p.SiblingsOf(_parentId == null ? null : p.Find(_parentId));
        list.Insert(_index, _node!);
    }
}

/// <summary>Moves a node to another parent (or the top level), keeping its id and everything under it.</summary>
public sealed class MoveNode(string id, string? newParentId, int? index = null) : IOperation
{
    private string? _oldParentId;
    private int _oldIndex;
    public string Description => $"move '{id}'";

    public void Apply(Project p)
    {
        var node = p.Find(id) ?? throw new OperationException($"no node '{id}'");
        if (node.Locked) throw new OperationException($"'{node.Name}' is locked");
        Node? target = null;
        if (newParentId != null)
        {
            target = p.Find(newParentId) ?? throw new OperationException($"no node '{newParentId}'");
            if (!target.IsContainer) throw new OperationException($"a {target.Kind} cannot hold other nodes");
            if (target.Locked) throw new OperationException($"'{target.Name}' is locked");
            if (new Project { Nodes = [node] }.Find(target.Id) != null) throw new OperationException("a node cannot move into itself");
        }
        var oldParent = p.ParentOf(id);
        if (oldParent?.Locked == true) throw new OperationException($"'{oldParent.Name}' is locked");
        var from = p.SiblingsOf(oldParent);
        (_oldParentId, _oldIndex) = (oldParent?.Id, from.IndexOf(node));
        from.RemoveAt(_oldIndex);
        var to = p.SiblingsOf(target);
        to.Insert(Math.Clamp(index ?? to.Count, 0, to.Count), node);
    }

    public void Revert(Project p)
    {
        var node = p.Find(id)!;
        p.SiblingsOf(p.ParentOf(id)).Remove(node);
        p.SiblingsOf(_oldParentId == null ? null : p.Find(_oldParentId)).Insert(_oldIndex, node);
    }
}

/// <summary>Sets one property from text (see <see cref="Properties"/>); null or "" unsets an optional value.</summary>
public sealed class SetProperty(string id, string key, string? value) : IOperation
{
    private string? _old;
    public string Description => $"set {key} of '{id}'";

    public void Apply(Project p)
    {
        var node = p.Find(id) ?? throw new OperationException($"no node '{id}'");
        var def = Properties.Find(key) ?? throw new OperationException($"no property '{key}' (see tecton properties)");
        if (!def.AppliesTo(node)) throw new OperationException($"a {node.Kind} has no property '{def.Key}'");
        if (node.Locked && def.Key != "locked") throw new OperationException($"'{node.Name}' is locked (set locked=false first)");
        _old = def.Get(node);
        try { def.Set(node, value); }
        catch (Exception e) when (e is FormatException or OverflowException)
        {
            def.Set(node, _old);   // a failed parse may have half-applied nothing, but make sure
            throw new OperationException($"{def.Key}: {e.Message}");
        }
    }

    public void Revert(Project p)
    {
        var node = p.Find(id)!;
        Properties.Find(key)!.Set(node, _old);
    }
}

/// <summary>Replaces a building's interior settings, edits included: one undo step per change to the plan.</summary>
public sealed class SetInterior(string id, InteriorSettings? settings, string description = "edit the interior") : IOperation
{
    // a copy taken now: the caller may go on changing its own object, and a redo must replay what was asked
    private readonly InteriorSettings? _new = settings?.Clone();
    private InteriorSettings? _old;
    public string Description => description;
    public void Apply(Project p)
    {
        if (p.Find(id) is not BuildingNode b) throw new OperationException($"no building '{id}'");
        if (b.Locked) throw new OperationException($"'{b.Name}' is locked");
        _old = b.Interior;
        b.Interior = _new?.Clone();
    }
    public void Revert(Project p) => ((BuildingNode)p.Find(id)!).Interior = _old;
}

/// <summary>Sets (or clears) the project's geographic placement: done by OSM imports, undoable like any edit.</summary>
public sealed class SetGeo(GeoReference? geo) : IOperation
{
    private GeoReference? _old;
    public string Description => "set the geographic placement";
    public void Apply(Project p) { _old = p.Geo; p.Geo = geo; }
    public void Revert(Project p) => p.Geo = _old;
}

/// <summary>Replaces what a node knows about its OSM feature (a refresh brought new tags or geometry).</summary>
public sealed class SetOsmRef(string id, OsmRef? osm) : IOperation
{
    private OsmRef? _old;
    public string Description => $"update the OpenStreetMap data of '{id}'";
    public void Apply(Project p)
    {
        var n = p.Find(id) ?? throw new OperationException($"no node '{id}'");
        if (n.Locked) throw new OperationException($"'{n.Name}' is locked");
        _old = n.Source.Osm;
        n.Source.Osm = osm;
    }
    public void Revert(Project p) => p.Find(id)!.Source.Osm = _old;
}

/// <summary>Several operations as one step: all apply or none do, and one undo reverts them all.</summary>
public sealed class Batch(string description, IReadOnlyList<IOperation> ops) : IOperation
{
    public string Description => description;

    public void Apply(Project p)
    {
        var done = 0;
        try
        {
            foreach (var op in ops) { op.Apply(p); done++; }
        }
        catch
        {
            for (var i = done - 1; i >= 0; i--) ops[i].Revert(p);
            throw;
        }
    }

    public void Revert(Project p)
    {
        for (var i = ops.Count - 1; i >= 0; i--) ops[i].Revert(p);
    }
}

/// <summary>Undo and redo over a project.</summary>
public sealed class History(Project project)
{
    private readonly Stack<(IOperation Op, long Id)> _undo = new(), _redo = new();
    private long _next = 1;
    public Project Project => project;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? NextUndo => _undo.TryPeek(out var e) ? e.Op.Description : null;
    public string? NextRedo => _redo.TryPeek(out var e) ? e.Op.Description : null;
    /// <summary>Identifies the project's state: the same value means the same edits applied (0 = none). A document
    /// remembers it when saving, so undoing back to the saved state counts as "no unsaved changes".</summary>
    public long Position => _undo.TryPeek(out var e) ? e.Id : 0;
    /// <summary>Raised after every change, undo and redo: views refresh from it.</summary>
    public event Action? Changed;

    public void Execute(IOperation op)
    {
        op.Apply(project);
        _undo.Push((op, _next++));
        _redo.Clear();
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (!_undo.TryPop(out var e)) return false;
        e.Op.Revert(project);
        _redo.Push(e);
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (!_redo.TryPop(out var e)) return false;
        e.Op.Apply(project);
        _undo.Push(e);
        Changed?.Invoke();
        return true;
    }
}
