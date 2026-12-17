using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Tecton.App.Panels;
using Tecton.App.Viewport;
using Tecton.Geometry;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;
using Tecton.Validation;

namespace Tecton.App;

/// <summary>A row of the project tree.</summary>
public sealed record TreeItem(string Id, string Kind, string Label, string Detail, bool Hidden, List<TreeItem> Children);

/// <summary>A row of the problems list.</summary>
public sealed record ProblemItem(Issue Issue)
{
    public override string ToString() => $"{(Issue.Severity == Severity.Error ? "✖" : "⚠")}  {Issue.Message}";
}

/// <summary>
/// The main window: project tree, viewport, problems and properties around one <see cref="Document"/>. Wiring only:
/// edits are operations, geometry comes from the viewport's generator, every view refreshes from the document's events.
/// </summary>
public partial class MainWindow : Window
{
    private readonly Document _doc = new(new Project { Name = "Untitled" });
    private bool _syncingTree, _closeConfirmed;
    private string _message = "Ready.";
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromSeconds(30) };
    private static readonly FilePickerFileType TctType = new("Tecton project") { Patterns = ["*.tct"] };

    public MainWindow() : this(null) { }

    public MainWindow(string? openPath)
    {
        InitializeComponent();
        Tree.Styles.Add(new Style(x => x.OfType<TreeViewItem>()) { Setters = { new Setter(TreeViewItem.IsExpandedProperty, true) } });
        Tree.ItemTemplate = new FuncTreeDataTemplate<TreeItem>((item, _) => TreeRow(item), item => item.Children);
        Tree.SelectionChanged += (_, _) =>
        {
            if (_syncingTree) return;
            _doc.SelectMany(Tree.SelectedItems.OfType<TreeItem>().Select(i => i.Id));
        };
        Problems.SelectionChanged += (_, _) => { if (Problems.SelectedItem is ProblemItem p && p.Issue.NodeId != null) _doc.Select(p.Issue.NodeId); };

        _doc.Changed += OnModelChanged;
        _doc.SelectionChanged += OnSelectionChanged;
        _doc.StateChanged += UpdateTitle;
        View.Picked += (id, toggle) => { if (toggle && id != null) _doc.Toggle(id); else if (!toggle) _doc.Select(id); };
        View.Edit += (op, message) => Run(op, message);
        View.FootprintDrawn += AddDrawnBuilding;
        View.FenceDrawn += AddFence;
        View.StatusChanged += () => { UpdateStatus(); RefreshProblems(); Props.Show(_doc, View.Meshes); ToolSelect.IsChecked = View.Tool == Tool.Select; ToolDraw.IsChecked = View.Tool == Tool.DrawFootprint; ToolFence.IsChecked = View.Tool == Tool.DrawFence; RefreshStoreys(); };

        GridBox.ItemsSource = new[] { "0.1 m", "0.25 m", "0.5 m", "1 m", "5 m" };
        GridBox.SelectedItem = "0.5 m";
        GridBox.SelectionChanged += (_, _) => View.GridStep = float.Parse(((string)GridBox.SelectedItem!).Split(' ')[0], CultureInfo.InvariantCulture);
        SnapBox.IsCheckedChanged += (_, _) => View.Snap = SnapBox.IsChecked == true;

        Wire();
        FloorPlan.Edit = (b, change, what) =>
        {
            var settings = b.Interior?.Clone() ?? new InteriorSettings();
            change(settings);
            Run(new SetInterior(b.Id, settings, what), $"{b.Name}: {what}.");
        };
        FloorPlan.ChooseItem = catalogue => CataloguePicker.Choose(this, catalogue);
        FloorPlan.EditPlan = (b, edit, what) =>
        {
            // the drawn plan (T29): BadBuilding checks it first, and a plan that wouldn't build changes nothing
            if (Interiors.EditPlan(_doc.Project, b, edit, out var json) is { } why) { Say($"{b.Name}: can't {what}: {why}."); return why; }
            var settings = b.Interior!.Clone();
            settings.Mode = InteriorMode.Authored;
            settings.Plan = json;
            Run(new SetInterior(b.Id, settings, what), $"{b.Name}: {what}.");
            return null;
        };
        View.CatalogueSource = () => Tecton.Catalogue.Catalogue.For(_doc.Folder);
        _autosave.Tick += (_, _) => Autosave.Write(_doc);
        _autosave.Start();
        Closing += OnClosing;
        Opened += async (_, _) =>
        {
            if (openPath != null) await Open(openPath);
            else await OfferOrphan();
            ApplyStartupOptions();
        };
        OnModelChanged();
        UpdateTitle();
    }

    // ----- wiring -----

    private void Wire()
    {
        MenuNew.Click += async (_, _) => { if (await ConfirmDiscard()) { _doc.Replace(new Project { Name = "Untitled" }, null); View.FrameAll(); } };
        MenuOpen.Click += async (_, _) => await OpenDialog();
        MenuSave.Click += async (_, _) => await Save();
        MenuSaveAs.Click += async (_, _) => await SaveAs();
        MenuExport.Click += async (_, _) => await Export();
        MenuOsm.Click += async (_, _) => await ImportOsm();
        MenuOsmRefresh.Click += async (_, _) => await RefreshOsm();
        MenuQuit.Click += (_, _) => Close();
        MenuUndo.Click += (_, _) => _doc.Undo();
        MenuRedo.Click += (_, _) => _doc.Redo();
        MenuDelete.Click += (_, _) => Delete();
        MenuCut.Click += async (_, _) => await Cut();
        MenuCopy.Click += async (_, _) => await Copy();
        MenuPaste.Click += async (_, _) => await Paste();
        MenuDuplicate.Click += (_, _) => Duplicate(variants: false);
        MenuVariants.Click += (_, _) => Duplicate(variants: true);
        MenuSelectAll.Click += (_, _) => SelectAll();
        MenuAddReference.Click += async (_, _) => await AddReference();
        MenuAddTerrain.Click += async (_, _) => await AddTerrain();
        BtnDuplicate.Click += (_, _) => Duplicate(variants: false);
        MenuReroll.Click += (_, _) => Reroll();
        MenuDraw.Click += (_, _) => View.SetTool(Tool.DrawFootprint);
        MenuFence.Click += (_, _) => View.SetTool(Tool.DrawFence);
        MenuAddRect.Click += (_, _) => AddRectangle();
        MenuAddSite.Click += (_, _) => AddContainer(new SiteNode { Id = NewId("site"), Name = $"Site {Count("site") + 1}" });
        MenuAddGroup.Click += (_, _) => AddContainer(new GroupNode { Id = NewId("group"), Name = $"Group {Count("group") + 1}" });
        MenuPersp.Click += (_, _) => SetView(top: false);
        MenuTop.Click += (_, _) => SetView(top: true);
        MenuFrame.Click += (_, _) => View.FrameSelection();
        MenuFrameAll.Click += (_, _) => View.FrameAll();
        MenuAbout.Click += async (_, _) => await Dialogs.Ask(this, "Tecton",
            $"Tecton {Exporter.Version}: an architectural authoring studio for game worlds.\nBuildings by BadBuilding {BadBuilding.Generation.BuildingGenerator.Version}.\n\nA Bad Ideas Works tool. Renderer: {View.GlInfo ?? "starting"}", "OK");

        ToolSelect.Click += (_, _) => View.SetTool(Tool.Select);
        ToolDraw.Click += (_, _) => View.SetTool(Tool.DrawFootprint);
        ToolFence.Click += (_, _) => View.SetTool(Tool.DrawFence);
        BtnAddRect.Click += (_, _) => AddRectangle();
        BtnUndo.Click += (_, _) => _doc.Undo();
        BtnRedo.Click += (_, _) => _doc.Redo();
        BtnDelete.Click += (_, _) => Delete();
        BtnReroll.Click += (_, _) => Reroll();
        ViewPersp.Click += (_, _) => SetView(top: false);
        ViewTop.Click += (_, _) => SetView(top: true);
        BtnFrame.Click += (_, _) => View.FrameSelection();
        ViewCut.Click += (_, _) => SetCutaway(ViewCut.IsChecked == true);
        MenuCutaway.Click += (_, _) => SetCutaway(View.Cutaway == null);
        ViewWalk.Click += (_, _) => ToggleWalk();
        MenuWalk.Click += (_, _) => ToggleWalk();
        View.WalkingChanged += () =>
        {
            ViewWalk.IsChecked = View.Walking;
            if (!View.Walking) FloorPlan.ShowWalker(null);
            UpdateStatus();
        };
        // walking from the floor plan (T34), and the plan following the walk: the walker on it, its storey
        FloorPlan.WalkFrom = (at, storey, face) =>
        {
            if (_doc.Selected is not BuildingNode b || !View.Meshes.TryGetValue(b.Id, out var m) || m.Plan is not { } plan) return;
            if (View.Tool != Tool.Select) View.SetTool(Tool.Select);
            View.WalkFrom(at, plan.FloorOf(storey), face);
            ViewWalk.IsChecked = View.Walking;
        };
        View.WalkMoved += (feet, forward) =>
        {
            if (_doc.Selected is not BuildingNode b || !View.Meshes.TryGetValue(b.Id, out var m) || m.Plan is not { } plan
                || !Plan.Contains(b.Footprint.Outer.Select(_doc.Project.ToProjectSpace(b)).ToList(), new Vector2(feet.X, feet.Z)))
            { FloorPlan.ShowWalker(null); return; }
            var storey = Enumerable.Range(0, plan.Levels).LastOrDefault(s => plan.FloorOf(s) <= feet.Y + 0.3f, 0);
            if (storey != _storey) { _storey = storey; RefreshStoreys(); }
            FloorPlan.ShowWalker((new Vector2(feet.X, feet.Z), forward, storey));
        };
        StoreyBox.SelectionChanged += (_, _) =>
        {
            if (_fillingStoreys || StoreyBox.SelectedIndex < 0) return;
            _storey = StoreyBox.SelectedIndex;
            if (View.Cutaway != null) View.SetCutaway(_storey);
            RefreshPlan();
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (View.Walking) { if (e.Key == Key.Escape) { View.StopWalk(); e.Handled = true; } return; }
        var typing = FocusManager?.GetFocusedElement() is TextBox;
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        Action? act = (ctrl, shift, e.Key) switch
        {
            (true, false, Key.N) => () => MenuNew.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)),
            (true, false, Key.O) => async () => await OpenDialog(),
            (true, false, Key.S) => async () => await Save(),
            (true, true, Key.S) => async () => await SaveAs(),
            (true, false, Key.E) => async () => await Export(),
            (true, false, Key.I) => async () => await ImportOsm(),
            (true, false, Key.Q) => Close,
            (true, false, Key.R) => Reroll,
            (true, false, Key.D) => () => Duplicate(variants: false),
            (true, true, Key.D) => () => Duplicate(variants: true),
            (true, false, Key.C) when !typing => async () => await Copy(),
            (true, false, Key.X) when !typing => async () => await Cut(),
            (true, false, Key.V) when !typing => async () => await Paste(),
            (true, false, Key.A) when !typing => SelectAll,
            (true, false, Key.Z) when !typing => _doc.Undo,
            (true, true, Key.Z) when !typing => _doc.Redo,
            (true, false, Key.Y) when !typing => _doc.Redo,
            (false, false, Key.Delete) when !typing => Delete,
            (false, false, Key.B) when !typing => () => View.SetTool(Tool.DrawFootprint),
            (false, false, Key.N) when !typing => () => View.SetTool(Tool.DrawFence),
            (false, false, Key.T) when !typing => () => SetView(top: true),
            (false, false, Key.P) when !typing => () => SetView(top: false),
            (false, false, Key.F) when !typing => View.FrameSelection,
            (false, false, Key.Home) when !typing => View.FrameAll,
            (false, false, Key.C) when !typing => () => SetCutaway(View.Cutaway == null),
            (false, false, Key.G) when !typing => ToggleWalk,
            (false, false, Key.PageUp) when !typing => () => StepStorey(+1),
            (false, false, Key.PageDown) when !typing => () => StepStorey(-1),
            (false, false, Key.Escape) when !typing => () => { if (View.Tool != Tool.Select) View.SetTool(Tool.Select); else _doc.Select(null); },
            _ => null,
        };
        if (act == null) return;
        act();
        e.Handled = true;
    }

    // ----- refresh -----

    private void OnModelChanged()
    {
        RebuildTree();
        View.Refresh(_doc.Project, _doc.SelectedIds, _doc.Folder);
        Props.Show(_doc, View.Meshes);
        RefreshProblems();
        UpdateStatus();
        BtnUndo.IsEnabled = MenuUndo.IsEnabled = _doc.History.CanUndo;
        BtnRedo.IsEnabled = MenuRedo.IsEnabled = _doc.History.CanRedo;
        ToolTip.SetTip(BtnUndo, _doc.History.NextUndo is { } u ? $"Undo {u} (Ctrl+Z)" : "Nothing to undo");
        ToolTip.SetTip(BtnRedo, _doc.History.NextRedo is { } r ? $"Redo {r} (Ctrl+Y)" : "Nothing to redo");
    }

    private void OnSelectionChanged()
    {
        SelectInTree(_doc.SelectedIds);
        View.SetSelection(_doc.SelectedIds);
        Props.Show(_doc, View.Meshes);
        RefreshStoreys();
        var any = _doc.SelectedIds.Count > 0;
        BtnDelete.IsEnabled = MenuDelete.IsEnabled = MenuCut.IsEnabled = MenuCopy.IsEnabled = any;
        BtnDuplicate.IsEnabled = MenuDuplicate.IsEnabled = MenuVariants.IsEnabled = any;
        BtnReroll.IsEnabled = MenuReroll.IsEnabled = _doc.SelectedNodes.Any(n => n is BuildingNode or FenceNode);
        UpdateStatus();
    }

    // ----- interiors: cutaway and floor plan -----

    private int _storey;
    private bool _fillingStoreys;

    /// <summary>The most storeys among the buildings that have an interior plan (the selected one first).</summary>
    private int PlanLevels()
    {
        if (_doc.SelectedId is { } id && View.Meshes.TryGetValue(id, out var m) && m.Plan is { } p) return p.Levels;
        return View.Meshes.Values.Select(x => x.Plan?.Levels ?? 0).DefaultIfEmpty(0).Max();
    }

    private void SetCutaway(bool on)
    {
        ViewCut.IsChecked = on;
        StoreyBox.IsVisible = on;
        if (on && PlanLevels() == 0) Say("No building has an interior yet: select one, then Properties › Interior › generated.");
        View.SetCutaway(on ? _storey : null);
        if (on) BottomTabs.SelectedItem = PlanTab;
        RefreshStoreys();
    }

    private void StepStorey(int d)
    {
        var levels = PlanLevels();
        if (levels == 0) return;
        _storey = Math.Clamp(_storey + d, 0, levels - 1);
        if (View.Cutaway != null) View.SetCutaway(_storey);
        RefreshStoreys();
    }

    private void RefreshStoreys()
    {
        var levels = Math.Max(1, PlanLevels());
        _storey = Math.Clamp(_storey, 0, levels - 1);
        _fillingStoreys = true;
        var items = Enumerable.Range(0, levels).Select(i => i == 0 ? "Ground floor" : $"Storey {i}").ToList();
        if (StoreyBox.ItemsSource is not List<string> old || !old.SequenceEqual(items)) StoreyBox.ItemsSource = items;
        StoreyBox.SelectedIndex = _storey;
        _fillingStoreys = false;
        RefreshPlan();
    }

    /// <summary>Walks from the selected building's front door (or the nearest one), or stops walking (T28).</summary>
    private void ToggleWalk()
    {
        if (View.Walking) { View.StopWalk(); return; }
        if (View.Tool != Tool.Select) View.SetTool(Tool.Select);
        View.StartWalk(_doc.Selected is BuildingNode b ? b.Id : null);
        ViewWalk.IsChecked = View.Walking;
    }

    private void RefreshPlan()
    {
        if (_doc.Selected is BuildingNode b && View.Meshes.TryGetValue(b.Id, out var m))
        {
            var why = b.Interior == null
                ? $"{b.Name} is an exterior only. Properties › Interior › generated gives it rooms, doors and furniture."
                : m.Issues.FirstOrDefault(i => i.Code == "interior.unavailable")?.Message;
            var project = _doc.Project;
            FloorPlan.Show(m.Plan, _storey, why, b.Interior != null ? b : null, project.TotalRotation(b),
                v => Interiors.ToBuilding(project, b, v), Tecton.Catalogue.Catalogue.For(_doc.Folder), project);
        }
        else FloorPlan.Show(null, 0, _doc.Selected is BuildingNode ? "Generating…" : null, null, 0);
    }

    private void UpdateTitle() => Title = $"{_doc.Title} — Tecton";

    private void UpdateStatus()
    {
        var buildings = Bridge.Buildings(_doc.Project).Count();
        var tris = View.Meshes.Values.Sum(m => m.TriangleCount);
        StatusLeft.Text = View.Busy ? "Generating…" : View.Walking ? $"Walking · {View.WalkWhere}" : _message;
        var sel = _doc.SelectedIds.Count > 1 ? $"{_doc.SelectedIds.Count} selected · " : "";
        var fences = Bridge.Fences(_doc.Project).Count();
        StatusRight.Text = $"{sel}{buildings} building{(buildings == 1 ? "" : "s")}{(fences > 0 ? $" · {fences} fence{(fences == 1 ? "" : "s")}" : "")} · {tris:N0} triangles · {(_doc.Path ?? "not saved yet")}";
    }

    private void Say(string message) { _message = message; UpdateStatus(); }

    private void RebuildTree()
    {
        TreeItem Item(Node n)
        {
            var detail = n switch
            {
                BuildingNode b => $"{b.Generator.Style ?? "auto"}{(b.Facts.Levels is { } l ? $" · {l} fl" : "")}",
                ReferenceNode r => $"{r.Width:0.#} m",
                StreetNode st => $"{st.HalfWidth * 2:0.#} m",
                FenceNode fn => fn.Style.Replace('_', ' '),
                GroupNode g when g.Children.Count > 0 && g.Children.All(c => c is StreetNode) => $"{g.Children.Count}",
                _ => $"{n.Children.Count}",
            };
            // a group of streets is one row: a hundred street names would bury the buildings
            var streetsOnly = n is GroupNode && n.Children.Count > 0 && n.Children.All(c => c is StreetNode);
            return new TreeItem(n.Id, streetsOnly ? "streets" : n.Kind, n.Name.Length > 0 ? n.Name : n.Id, detail, !n.Visible, streetsOnly ? [] : n.Children.Select(Item).ToList());
        }
        _syncingTree = true;
        Tree.ItemsSource = _doc.Project.Nodes.Select(Item).ToList();
        _syncingTree = false;
        SelectInTree(_doc.SelectedIds);
    }

    private void SelectInTree(IReadOnlyList<string> ids)
    {
        static IEnumerable<TreeItem> All(IEnumerable<TreeItem> items) => items.SelectMany(i => All(i.Children).Prepend(i));
        _syncingTree = true;
        Tree.SelectedItems.Clear();
        if (Tree.ItemsSource is IEnumerable<TreeItem> items)
        {
            var byId = All(items).ToDictionary(i => i.Id);
            foreach (var id in ids) if (byId.TryGetValue(id, out var item)) Tree.SelectedItems.Add(item);
        }
        _syncingTree = false;
    }

    private static Control TreeRow(TreeItem item)
    {
        // what kind of thing it is, as an icon (T45)
        var icon = item.Kind switch
        {
            "site" => "node-site", "group" => "node-group", "reference" => "node-reference", "streets" or "street" => "node-street",
            "terrain" => "node-terrain", "fence" => "node-fence", _ => "node-building",
        };
        var colour = item.Kind switch { "building" => PropertiesPanel.Res("FgBrush"), "reference" or "streets" or "street" => PropertiesPanel.Res("GreyBrush"), _ => PropertiesPanel.Res("AquaBrush") };
        var row = new DockPanel { LastChildFill = true };
        var detail = new TextBlock { Text = item.Detail, FontSize = 11.5, Foreground = PropertiesPanel.Res("GreyBrush"), Margin = new Thickness(8, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(detail, Dock.Right);
        row.Children.Add(detail);
        var glyph = new Controls.Icon(icon, 15) { Foreground = colour, Opacity = item.Hidden ? 0.45 : 1, Margin = new Thickness(0, 0, 7, 0) };
        DockPanel.SetDock(glyph, Dock.Left);
        row.Children.Add(glyph);
        row.Children.Add(new TextBlock
        {
            Text = item.Label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = item.Hidden ? 0.45 : 1, Foreground = colour,
        });
        return row;
    }

    private void RefreshProblems()
    {
        var issues = Validator.Check(_doc.Project, _doc.Folder);
        issues.AddRange(View.Meshes.Values.SelectMany(m => m.Issues));
        var shown = issues.Where(i => i.Severity != Severity.Info).OrderByDescending(i => i.Severity).Select(i => new ProblemItem(i)).ToList();
        Problems.ItemsSource = shown;
        int e = shown.Count(p => p.Issue.Severity == Severity.Error), w = shown.Count - e;
        ProblemsTab.Header = shown.Count == 0 ? "Problems" : $"Problems · {e + w}";
    }

    // ----- editing -----

    private string NewId(string kind) => Ids.New(kind, id => _doc.Project.Find(id) != null);
    private int Count(string kind) => _doc.Project.Walk().Count(e => e.Node.Kind == kind);

    /// <summary>Where new things go: into the selected site or group, or beside the selected building.</summary>
    private Node? InsertionParent()
    {
        var sel = _doc.Selected;
        if (sel == null) return null;
        return sel.IsContainer ? sel : _doc.Project.ParentOf(sel.Id);
    }

    private void AddContainer(Node n)
    {
        Run(new AddNode(n, InsertionParent()?.Id), $"Added {n.Name}.");
        _doc.Select(n.Id);
    }

    private void AddRectangle()
    {
        var t = View.Camera.Target;
        var centre = new Vector2(MathF.Round(t.X), MathF.Round(t.Z));
        AddBuilding(Plan.Rectangle(12, 10).Select(p => p + centre).ToList(), "rectangle");
    }

    private void AddDrawnBuilding(List<Vector2> projectSpace) => AddBuilding(projectSpace, "drawn footprint");

    /// <summary>Adds a drawn fence (T57): its line around its own origin, chain link to start with, as most are.</summary>
    private void AddFence(List<Vector2> line, bool closed)
    {
        var parent = InsertionParent();
        var local = parent == null ? line : line.Select(_doc.Project.ToNodeSpace(parent)).ToList();
        var start = new Vector2(MathF.Round(local[0].X, 2), MathF.Round(local[0].Y, 2));
        var id = NewId("fence");
        var f = new FenceNode
        {
            Id = id, Name = $"Fence {Count("fence") + 1}",
            Transform = new Model.Transform { Position = new Vector3(start.X, 0, start.Y) },
            Points = local.Select(p => p - start).ToList(),
            Closed = closed,
            Seed = Ids.SeedFor(id),
        };
        var length = f.Points.Zip(f.Points.Skip(1)).Sum(q => Vector2.Distance(q.First, q.Second)) + (closed ? Vector2.Distance(f.Points[^1], f.Points[0]) : 0);
        if (Run(new AddNode(f, parent?.Id), $"Added {f.Name} ({length:0.#} m{(closed ? ", round" : "")}): set its style, height and gates on the right."))
            _doc.Select(id);
    }

    /// <summary>Adds a building whose corners are given in project space, centred on its own origin.</summary>
    private void AddBuilding(List<Vector2> corners, string how)
    {
        var parent = InsertionParent();
        var local = parent == null ? corners : corners.Select(_doc.Project.ToNodeSpace(parent)).ToList();
        Vector2 min = local.Aggregate(Vector2.Min), max = local.Aggregate(Vector2.Max);
        var centre = new Vector2(MathF.Round((min.X + max.X) / 2, 2), MathF.Round((min.Y + max.Y) / 2, 2));
        var id = NewId("building");
        var b = new BuildingNode
        {
            Id = id, Name = $"Building {Count("building") + 1}",
            Transform = new Model.Transform { Position = new Vector3(centre.X, 0, centre.Y) },
            Footprint = new Footprint { Outer = local.Select(p => p - centre).ToList() },
            Generator = new GeneratorSettings { Seed = Ids.SeedFor(id) },
        };
        if (Run(new AddNode(b, parent?.Id), $"Added {b.Name} ({how}, {Plan.Area(b.Footprint.Outer):0} m²)."))
            _doc.Select(id);
    }

    private static string Describe(IReadOnlyList<Node> nodes) => nodes.Count == 1 ? nodes[0].Name : $"{nodes.Count} things";

    private void Delete()
    {
        var nodes = Copies.TopLevel(_doc.Project, _doc.SelectedNodes);
        if (nodes.Count == 0) return;
        Run(new Batch("delete", nodes.Select(n => (IOperation)new RemoveNode(n.Id)).ToList()), $"Deleted {Describe(nodes)}. Ctrl+Z brings it back.");
    }

    private void Reroll()
    {
        var bs = _doc.SelectedNodes.Where(n => n is BuildingNode or FenceNode).ToList();
        if (bs.Count == 0) { Say("Select a building or a fence to reroll."); return; }
        Run(new Batch("reroll", bs.Select(b => (IOperation)new SetProperty(b.Id, "seed", Random.Shared.Next(1, int.MaxValue).ToString(CultureInfo.InvariantCulture))).ToList()),
            $"Rerolled {Describe(bs)}.");
    }

    /// <summary>Everything at the top level (a selected site carries its buildings with it).</summary>
    private void SelectAll() => _doc.SelectMany(_doc.Project.Nodes.Select(n => n.Id));

    /// <summary>The selection's extent in project space, from its generated meshes and outlines.</summary>
    private (Vector2 Min, Vector2 Max)? SelectionBounds()
    {
        var p = _doc.Project;
        var under = new Project { Nodes = _doc.SelectedNodes }.Walk().Select(e => e.Node).ToList();
        var pts = new List<Vector2>();
        foreach (var n in under)
        {
            if (View.Meshes.TryGetValue(n.Id, out var m) && m.Vertices.Length > 0) { pts.Add(new(m.Min.X, m.Min.Z)); pts.Add(new(m.Max.X, m.Max.Z)); }
            else if (n is BuildingNode b) pts.AddRange(b.Footprint.Outer.Select(p.ToProjectSpace(b)));
            else if (n is ReferenceNode r) { var o = p.ToProjectSpace(r)(Vector2.Zero); pts.Add(o - new Vector2(r.Width / 2)); pts.Add(o + new Vector2(r.Width / 2)); }
        }
        return pts.Count == 0 ? null : (pts.Aggregate(Vector2.Min), pts.Aggregate(Vector2.Max));
    }

    private void Duplicate(bool variants)
    {
        var nodes = _doc.SelectedNodes;
        if (nodes.Count == 0) return;
        // beside the originals, to the east, with a 2 m gap
        var width = SelectionBounds() is { } bb ? bb.Max.X - bb.Min.X : 8;
        var offset = new Vector2(MathF.Ceiling((width + 2) * 2) / 2, 0);
        var parent = _doc.Project.ParentOf(nodes[0].Id);
        if (parent != null) offset = Plan.Inverse(new Model.Transform { Rotation = _doc.Project.TotalRotation(parent) }, offset);
        var op = Copies.Duplicate(_doc.Project, nodes, offset, variants, out var copies);
        if (Run(op, variants ? $"Made {copies.Count} variant(s) with new seeds." : $"Duplicated {Describe(nodes)}."))
            _doc.SelectMany(copies.Select(c => c.Id));
    }

    private async Task Copy()
    {
        if (_doc.SelectedNodes.Count == 0 || Clipboard is not { } cb) return;
        await cb.SetTextAsync(Copies.ToClipboard(_doc.Project, _doc.SelectedNodes));
        Say($"Copied {Describe(Copies.TopLevel(_doc.Project, _doc.SelectedNodes))}.");
    }

    private async Task Cut()
    {
        if (_doc.SelectedNodes.Count == 0) return;
        await Copy();
        Delete();
    }

    /// <summary>Pastes copies (new ids) into the current site or group, centred where the camera looks.</summary>
    private async Task Paste()
    {
        if (Clipboard is not { } cb) return;
        var nodes = Copies.FromClipboard(await cb.TryGetTextAsync());
        if (nodes == null || nodes.Count == 0) { Say("Nothing from Tecton on the clipboard."); return; }
        var parent = InsertionParent();
        var taken = new HashSet<string>(_doc.Project.Walk().Select(e => e.Node.Id));
        var copies = nodes.Select(n =>
        {
            var c = Copies.Clone(n, taken.Contains);
            foreach (var (x, _) in new Project { Nodes = [c] }.Walk()) taken.Add(x.Id);
            // pasting into the project it came from: "Dom" becomes "Dom copy", so names stay useful
            if (_doc.Project.Walk().Any(e => string.Equals(e.Node.Name, c.Name, StringComparison.OrdinalIgnoreCase))) c.Name = Copies.CopyName(_doc.Project, c.Name);
            return c;
        }).ToList();
        var centre = copies.Aggregate(Vector3.Zero, (a, c) => a + c.Transform.Position) / copies.Count;
        var t = View.Camera.Target;
        var target = parent == null ? new Vector2(t.X, t.Z) : _doc.Project.ToNodeSpace(parent)(new Vector2(t.X, t.Z));
        var shift = new Vector3(MathF.Round(target.X - centre.X), 0, MathF.Round(target.Y - centre.Z));
        foreach (var c in copies) c.Transform.Position += shift;
        if (Run(new Batch("paste", copies.Select(c => (IOperation)new AddNode(c, parent?.Id)).ToList()), $"Pasted {Describe(copies)}."))
            _doc.SelectMany(copies.Select(c => c.Id));
    }

    private async Task ImportOsm()
    {
        var p = _doc.Project;
        (double, double)? lookingAt = null;
        if (p.Geo?.Projection != null && p.Geo.Latitude != null)
        {
            var t = View.Camera.Target;
            lookingAt = Geo.OsmImport.ToGeo(p.Geo)(new Vector2(t.X, t.Z));
        }
        var dlg = new OsmDialog(p, lookingAt);
        await dlg.ShowDialog(this);
        if (dlg.Result is not { } result) return;
        var r = result.Report;
        if (Run(result.Op, $"Imported {r.Buildings} building(s), {r.Parts} part(s), {r.Streets} street(s) and {r.Fences} fence(s) from OpenStreetMap. {Geo.OsmImport.Attribution}."))
        {
            _doc.Select(null);
            View.FrameAll();
            if (dlg.WantTerrain) await AddTerrain();
        }
    }

    /// <summary>Downloads ground heights under everything in the project (a separate undo step from the import).</summary>
    private async Task AddTerrain()
    {
        var p = _doc.Project;
        if (Geo.Elevation.Extent(p) is not { } extent) { Say("Nothing to put terrain under yet."); return; }
        var old = p.Walk().Select(e => e.Node).OfType<TerrainNode>().ToList();
        try
        {
            var progress = new Progress<string>(m => Say($"Ground heights: {m}"));
            var (op, t) = await Geo.Elevation.DownloadAsync(p, extent.Min, extent.Max, 15, progress: progress);
            // a new terrain replaces the old one in the same step
            IOperation step = old.Count == 0 ? op : new Batch("replace terrain", [.. old.Select(o => (IOperation)new RemoveNode(o.Id)), op]);
            Run(step, string.Create(CultureInfo.InvariantCulture, $"Ground heights added: {t.Columns} × {t.Rows} every {t.Spacing:0.#} m, {t.Heights.Max() - t.Heights.Min():0.#} m from lowest to highest."));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationException or System.Text.Json.JsonException or KeyNotFoundException)
        {
            Say($"Couldn't get ground heights: {e.Message}");
        }
    }

    private async Task RefreshOsm()
    {
        var p = _doc.Project;
        var site = p.Walk().Select(e => e.Node).OfType<SiteNode>().FirstOrDefault(s => s.Tags.ContainsKey("osm:bbox"));
        Geo.OsmData data;
        try
        {
            if (site != null)
            {
                Say("Downloading the latest OpenStreetMap data…");
                data = await Geo.OsmDownload.FetchAsync(Geo.GeoBox.ParseBbox(site.Tags["osm:bbox"]));
            }
            else
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Newer OpenStreetMap data", AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("OpenStreetMap XML") { Patterns = ["*.osm", "*.xml"] }],
                });
                if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
                data = Geo.OsmData.Read(path);
            }
            var (op, report) = Geo.OsmRefresh.Refresh(p, data, addNew: true);
            if (await OsmRefreshDialog.Confirm(this, report))
                Run(op, $"Refreshed from OpenStreetMap: {report.Changes.Count} change(s), {report.NewInOsm.Count} new, {report.Conflicts.Count} conflict(s) kept as you had them.");
            else Say("Refresh not applied.");
        }
        catch (Exception e) when (e is FormatException or HttpRequestException or TaskCanceledException or IOException or OperationException)
        {
            Say($"Couldn't refresh: {e.Message}");
        }
    }

    private async Task AddReference()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture to trace over", AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Pictures") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        // Relative to the project when it lives beside it, so the project can move with its pictures.
        var image = _doc.Folder is { } folder && Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar)
            ? Path.GetRelativePath(folder, path) : Path.GetFullPath(path);
        var t = View.Camera.Target;
        var r = new ReferenceNode
        {
            Id = NewId("reference"), Name = Path.GetFileNameWithoutExtension(path), Image = image, Width = 100,
            Transform = new Model.Transform { Position = new Vector3(MathF.Round(t.X), 0, MathF.Round(t.Z)) },
        };
        if (Run(new AddNode(r, InsertionParent()?.Id), $"Added {r.Name}. Set its width to the real size it shows (properties), then trace over it."))
            _doc.Select(r.Id);
    }

    private bool Run(IOperation op, string done)
    {
        var refused = _doc.Execute(op);
        Say(refused == null ? done : $"Can't: {refused}");
        return refused == null;
    }

    private void SetView(bool top)
    {
        View.SetTopView(top);
        ViewTop.IsChecked = top;
        ViewPersp.IsChecked = !top;
    }

    // ----- files -----

    private async Task<bool> ConfirmDiscard()
    {
        if (!_doc.Dirty) return true;
        var answer = await Dialogs.Ask(this, "Unsaved changes", $"Save the changes to {_doc.Title.TrimEnd(' ', '•')} first?", "Save", "Don't save", "Cancel");
        return answer switch { "Save" => await Save(), "Don't save" => DiscardAutosave(), _ => false };
    }

    private bool DiscardAutosave() { Autosave.Discard(_doc); return true; }

    private async Task OpenDialog()
    {
        if (!await ConfirmDiscard()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open a Tecton project", FileTypeFilter = [TctType], AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await Open(path);
    }

    private async Task Open(string path)
    {
        try
        {
            var project = ProjectFile.Load(path);
            var recovered = false;
            if (Autosave.Newer(path) is { } auto &&
                await Dialogs.Ask(this, "Recover unsaved work?", $"Tecton found unsaved changes to {Path.GetFileName(path)} from {File.GetLastWriteTime(auto):g}. Recover them?", "Recover", "Discard") == "Recover")
            {
                project = ProjectFile.Load(auto);
                recovered = true;
            }
            _doc.Replace(project, Path.GetFullPath(path));
            if (recovered) _doc.MarkDirty();
            View.FrameAll();
            Say(recovered ? $"Recovered unsaved changes to {Path.GetFileName(path)}." : $"Opened {Path.GetFileName(path)}.");
        }
        catch (Exception e) when (e is ProjectFormatException or IOException or UnauthorizedAccessException)
        {
            await Dialogs.Ask(this, "Can't open the project", e.Message, "OK");
        }
    }

    private async Task OfferOrphan()
    {
        var orphan = Autosave.Orphans().FirstOrDefault();
        if (orphan == null) return;
        var answer = await Dialogs.Ask(this, "Recover unsaved work?", $"An untitled project wasn't saved when Tecton last closed ({File.GetLastWriteTime(orphan):g}). Recover it?", "Recover", "Discard");
        try
        {
            if (answer == "Recover") { _doc.Replace(ProjectFile.Load(orphan), null); _doc.MarkDirty(); View.FrameAll(); }
            File.Delete(orphan);
        }
        catch (Exception e) when (e is ProjectFormatException or IOException) { Say($"Couldn't recover: {e.Message}"); }
    }

    private async Task<bool> Save()
    {
        if (_doc.Path == null) return await SaveAs();
        return TrySave(_doc.Path);
    }

    private async Task<bool> SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the project", SuggestedFileName = Exporter.Slug(_doc.Project.Name, "project") + ".tct",
            DefaultExtension = "tct", FileTypeChoices = [TctType],
        });
        return file?.TryGetLocalPath() is { } path && TrySave(path);
    }

    private bool TrySave(string path)
    {
        try
        {
            if (_doc.Path == null && _doc.Project.Name == "Untitled") _doc.Project.Name = Path.GetFileNameWithoutExtension(path);
            var old = _doc.AutosavePath;
            _doc.Save(path);
            try { File.Delete(old); } catch (IOException) { }
            Say($"Saved {Path.GetFileName(path)}.");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Couldn't save: {e.Message}"); return false; }
    }

    private async Task Export()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Export game files into…", AllowMultiple = false });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } dir) return;
        var errors = Validator.Check(_doc.Project).Where(i => i.Severity == Severity.Error).ToList();
        if (errors.Count > 0) { Say($"Fix {errors.Count} problem(s) before exporting."); return; }
        var snapshot = ProjectFile.FromJson(ProjectFile.ToJson(_doc.Project));
        Say("Exporting…");
        try
        {
            var (manifest, assets, _) = await Task.Run(() => Exporter.Export(snapshot, dir));
            var failed = assets.Count(a => a.Status == "error");
            Say($"Exported {assets.Count - failed} building(s) and fence(s) to {dir}{(failed > 0 ? $"; {failed} failed" : "")}. Manifest: {Path.GetFileName(manifest)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Export failed: {e.Message}"); }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !_doc.Dirty) { Autosave.Discard(_doc); return; }
        e.Cancel = true;
        if (await ConfirmDiscard()) { _closeConfirmed = true; Close(); }
    }

    /// <summary>--select &lt;node&gt;, --frame &lt;node&gt;, --view top|perspective, --tool draw, --orbit &lt;deg&gt;, --pitch &lt;deg&gt;:
    /// for scripted screenshots and quick starts.</summary>
    private void ApplyStartupOptions()
    {
        var args = Environment.GetCommandLineArgs();
        string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (Opt("--select") is { } s && _doc.Project.Resolve(s, out _) is { } n) _doc.Select(n.Id);
        if (Opt("--view") == "top") SetView(top: true);
        if (Opt("--tool") == "draw") View.SetTool(Tool.DrawFootprint);
        if (Opt("--tool") == "fence") View.SetTool(Tool.DrawFence);
        if (Opt("--orbit") is { } o && float.TryParse(o, NumberStyles.Float, CultureInfo.InvariantCulture, out var yaw)) { View.Camera.Yaw = yaw; View.FrameAll(); }
        if (Opt("--pitch") is { } pt && float.TryParse(pt, NumberStyles.Float, CultureInfo.InvariantCulture, out var pitch)) View.Camera.Pitch = pitch;
        if (Opt("--frame") is { } fr && _doc.Project.Resolve(fr, out _) is { } fn) { _doc.Select(fn.Id); View.FrameSelection(); _doc.Select(null); }
        if (Opt("--walk") is { } walk)
        {
            // walk in once the buildings are generated, then follow a little route: "w2.5 t90 u-5 w3"
            // (w: walk forward for seconds, t: turn left by degrees, u: look up by degrees)
            void Go()
            {
                if (View.Busy || View.Meshes.Count == 0) { DispatcherTimer.RunOnce(Go, TimeSpan.FromMilliseconds(300)); return; }
                ToggleWalk();
                foreach (var step in walk.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (step.Length < 2 || !float.TryParse(step[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
                    switch (step[0])
                    {
                        case 'w': View.WalkFor(new Vector2(0, 1), v); break;
                        case 't': View.LookFor(v, 0); break;
                        case 'u': View.LookFor(0, v); break;
                    }
                }
            }
            Go();
        }
    }
}
