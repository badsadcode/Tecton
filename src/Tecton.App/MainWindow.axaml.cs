using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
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
            _doc.Select((Tree.SelectedItem as TreeItem)?.Id);
        };
        Problems.SelectionChanged += (_, _) => { if (Problems.SelectedItem is ProblemItem p && p.Issue.NodeId != null) _doc.Select(p.Issue.NodeId); };

        _doc.Changed += OnModelChanged;
        _doc.SelectionChanged += OnSelectionChanged;
        _doc.StateChanged += UpdateTitle;
        View.Picked += id => _doc.Select(id);
        View.FootprintDrawn += AddDrawnBuilding;
        View.StatusChanged += () => { UpdateStatus(); RefreshProblems(); Props.Show(_doc, View.Meshes); ToolSelect.IsChecked = View.Tool == Tool.Select; ToolDraw.IsChecked = View.Tool == Tool.DrawFootprint; };

        GridBox.ItemsSource = new[] { "0.1 m", "0.25 m", "0.5 m", "1 m", "5 m" };
        GridBox.SelectedItem = "0.5 m";
        GridBox.SelectionChanged += (_, _) => View.GridStep = float.Parse(((string)GridBox.SelectedItem!).Split(' ')[0], CultureInfo.InvariantCulture);
        SnapBox.IsCheckedChanged += (_, _) => View.Snap = SnapBox.IsChecked == true;

        Wire();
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
        MenuQuit.Click += (_, _) => Close();
        MenuUndo.Click += (_, _) => _doc.Undo();
        MenuRedo.Click += (_, _) => _doc.Redo();
        MenuDelete.Click += (_, _) => Delete();
        MenuReroll.Click += (_, _) => Reroll();
        MenuDraw.Click += (_, _) => View.SetTool(Tool.DrawFootprint);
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
        BtnAddRect.Click += (_, _) => AddRectangle();
        BtnUndo.Click += (_, _) => _doc.Undo();
        BtnRedo.Click += (_, _) => _doc.Redo();
        BtnDelete.Click += (_, _) => Delete();
        BtnReroll.Click += (_, _) => Reroll();
        ViewPersp.Click += (_, _) => SetView(top: false);
        ViewTop.Click += (_, _) => SetView(top: true);
        BtnFrame.Click += (_, _) => View.FrameSelection();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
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
            (true, false, Key.Q) => Close,
            (true, false, Key.R) => Reroll,
            (true, false, Key.Z) when !typing => _doc.Undo,
            (true, true, Key.Z) when !typing => _doc.Redo,
            (true, false, Key.Y) when !typing => _doc.Redo,
            (false, false, Key.Delete) when !typing => Delete,
            (false, false, Key.B) when !typing => () => View.SetTool(Tool.DrawFootprint),
            (false, false, Key.T) when !typing => () => SetView(top: true),
            (false, false, Key.P) when !typing => () => SetView(top: false),
            (false, false, Key.F) when !typing => View.FrameSelection,
            (false, false, Key.Home) when !typing => View.FrameAll,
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
        View.Refresh(_doc.Project, _doc.SelectedId);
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
        SelectInTree(_doc.SelectedId);
        View.SetSelection(_doc.SelectedId);
        Props.Show(_doc, View.Meshes);
        var sel = _doc.Selected;
        BtnDelete.IsEnabled = MenuDelete.IsEnabled = sel != null;
        BtnReroll.IsEnabled = MenuReroll.IsEnabled = sel is BuildingNode;
        UpdateStatus();
    }

    private void UpdateTitle() => Title = $"{_doc.Title} — Tecton";

    private void UpdateStatus()
    {
        var buildings = Bridge.Buildings(_doc.Project).Count();
        var tris = View.Meshes.Values.Sum(m => m.TriangleCount);
        StatusLeft.Text = View.Busy ? "Generating…" : _message;
        StatusRight.Text = $"{buildings} building{(buildings == 1 ? "" : "s")} · {tris:N0} triangles · {(_doc.Path ?? "not saved yet")}";
    }

    private void Say(string message) { _message = message; UpdateStatus(); }

    private void RebuildTree()
    {
        TreeItem Item(Node n)
        {
            var detail = n switch
            {
                BuildingNode b => $"{b.Generator.Style ?? "auto"}{(b.Facts.Levels is { } l ? $" · {l} fl" : "")}",
                _ => $"{n.Children.Count}",
            };
            return new TreeItem(n.Id, n.Kind, n.Name.Length > 0 ? n.Name : n.Id, detail, !n.Visible, n.Children.Select(Item).ToList());
        }
        _syncingTree = true;
        Tree.ItemsSource = _doc.Project.Nodes.Select(Item).ToList();
        _syncingTree = false;
        SelectInTree(_doc.SelectedId);
    }

    private void SelectInTree(string? id)
    {
        static TreeItem? Find(IEnumerable<TreeItem> items, string id)
        {
            foreach (var i in items)
            {
                if (i.Id == id) return i;
                if (Find(i.Children, id) is { } f) return f;
            }
            return null;
        }
        _syncingTree = true;
        Tree.SelectedItem = id != null && Tree.ItemsSource is IEnumerable<TreeItem> items ? Find(items, id) : null;
        _syncingTree = false;
    }

    private static Control TreeRow(TreeItem item)
    {
        var icon = item.Kind switch { "site" => "◫", "group" => "▤", _ => "⌂" };
        var row = new DockPanel { LastChildFill = true };
        var detail = new TextBlock { Text = item.Detail, FontSize = 11.5, Foreground = PropertiesPanel.Res("GreyBrush"), Margin = new Thickness(8, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(detail, Dock.Right);
        row.Children.Add(detail);
        row.Children.Add(new TextBlock
        {
            Text = $"{icon}  {item.Label}", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Opacity = item.Hidden ? 0.45 : 1,
            Foreground = item.Kind == "building" ? PropertiesPanel.Res("FgBrush") : PropertiesPanel.Res("AquaBrush"),
        });
        return row;
    }

    private void RefreshProblems()
    {
        var issues = Validator.Check(_doc.Project);
        issues.AddRange(View.Meshes.Values.SelectMany(m => m.Issues));
        var shown = issues.Where(i => i.Severity != Severity.Info).OrderByDescending(i => i.Severity).Select(i => new ProblemItem(i)).ToList();
        Problems.ItemsSource = shown;
        int e = shown.Count(p => p.Issue.Severity == Severity.Error), w = shown.Count - e;
        ProblemsTitle.Text = shown.Count == 0 ? "PROBLEMS · none" : $"PROBLEMS · {e} error{(e == 1 ? "" : "s")}, {w} warning{(w == 1 ? "" : "s")}";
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

    private void Delete()
    {
        if (_doc.Selected is not { } n) return;
        Run(new RemoveNode(n.Id), $"Deleted {n.Name}. Ctrl+Z brings it back.");
    }

    private void Reroll()
    {
        if (_doc.Selected is not BuildingNode b) { Say("Select a building to reroll."); return; }
        Run(new SetProperty(b.Id, "seed", Random.Shared.Next(1, int.MaxValue).ToString(CultureInfo.InvariantCulture)), $"Rerolled {b.Name}.");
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
            Say($"Exported {assets.Count - failed} building(s) to {dir}{(failed > 0 ? $"; {failed} failed" : "")}. Manifest: {Path.GetFileName(manifest)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Export failed: {e.Message}"); }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !_doc.Dirty) { Autosave.Discard(_doc); return; }
        e.Cancel = true;
        if (await ConfirmDiscard()) { _closeConfirmed = true; Close(); }
    }

    /// <summary>--select &lt;node&gt;, --view top|perspective, --tool draw: for scripted screenshots and quick starts.</summary>
    private void ApplyStartupOptions()
    {
        var args = Environment.GetCommandLineArgs();
        string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (Opt("--select") is { } s && _doc.Project.Resolve(s, out _) is { } n) _doc.Select(n.Id);
        if (Opt("--view") == "top") SetView(top: true);
        if (Opt("--tool") == "draw") View.SetTool(Tool.DrawFootprint);
        if (Opt("--orbit") is { } o && float.TryParse(o, NumberStyles.Float, CultureInfo.InvariantCulture, out var yaw)) { View.Camera.Yaw = yaw; View.FrameAll(); }
    }
}
