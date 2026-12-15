using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tecton.App.Viewport;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;

namespace Tecton.App.Panels;

/// <summary>
/// The properties of the selected node, built from the property table (T6): the same keys, types and text formats
/// as <c>tecton set</c>. A value is committed with Enter, by leaving the field, or at once for toggles and lists;
/// every commit is one undoable operation. A refused value shows why under the field and changes nothing.
/// </summary>
public sealed class PropertiesPanel : UserControl
{
    private readonly StackPanel _root = new() { Margin = new Thickness(14, 0, 14, 16) };
    private Document? _doc;
    private string? _shownId;
    private readonly List<(PropertyDef Def, Control Editor, TextBlock Error)> _rows = [];
    private TextBlock? _summary;
    /// <summary>True while editors are being updated from the model: their change events are not edits.</summary>
    private bool _refreshing;
    private StackPanel? _issues;

    private static readonly string[] Groups = ["General", "Generation", "Facts"];
    private static readonly HashSet<string> GenerationKeys = ["style", "preset", "seed", "footprint", "holes"];
    private static readonly HashSet<string> GeneralKeys = ["name", "visible", "locked", "position", "rotation", "origin"];
    private static readonly string[] RoofShapes = ["flat", "gabled", "hipped", "pyramidal", "skillion", "gambrel", "mansard", "half-hipped"];

    public PropertiesPanel()
    {
        Content = new ScrollViewer { Content = _root, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    /// <summary>Shows the selection. Rebuilt when the selection changes; otherwise only values are refreshed, so typing
    /// in one field isn't interrupted by changes elsewhere.</summary>
    public void Show(Document doc, IReadOnlyDictionary<string, SceneMesh> meshes)
    {
        _doc = doc;
        var node = doc.Selected;
        if (node?.Id != _shownId || node == null) Build(node, doc);
        else
        {
            _refreshing = true;
            try { foreach (var (def, editor, _) in _rows) if (!editor.IsKeyboardFocusWithin) SetValue(editor, def, def.Get(node)); }
            finally { _refreshing = false; }
        }
        ShowGenerated(node, meshes);
    }

    private void Build(Node? node, Document doc)
    {
        _root.Children.Clear();
        _rows.Clear();
        _shownId = node?.Id;
        _summary = null; _issues = null;
        if (node == null)
        {
            var p = doc.Project;
            _root.Children.Add(Title(p.Name, "project"));
            var counts = p.Walk().GroupBy(e => e.Node.Kind).Select(g => $"{g.Count()} {g.Key}{(g.Count() == 1 ? "" : "s")}");
            _root.Children.Add(Muted(string.Join(" · ", counts.DefaultIfEmpty("empty"))));
            if (p.Geo?.Projection is { } proj) _root.Children.Add(Muted($"Geo: {proj}"));
            _root.Children.Add(new TextBlock
            {
                Text = "Select something in the tree or the viewport to edit it.\n\nPress B to draw a building's footprint, or use Add › Building to drop a rectangle where you're looking.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 18, 0, 0), Foreground = Res("GreyBrush"),
            });
            return;
        }

        _root.Children.Add(Title(node.Name.Length > 0 ? node.Name : node.Id, $"{node.Kind} · {node.Id}"));
        foreach (var group in Groups)
        {
            var defs = Properties.For(node).Where(d => GroupOf(d) == group).ToList();
            if (defs.Count == 0) continue;
            _root.Children.Add(new TextBlock { Text = group, Classes = { "section" } });
            if (group == "Facts") _root.Children.Add(Muted("Empty means \"let the generator decide\"."));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("112,*"), RowSpacing = 4 };
            foreach (var def in defs)
            {
                var r = grid.RowDefinitions.Count;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var label = new TextBlock { Text = Label(def.Key), Classes = { "label" } };
                ToolTip.SetTip(label, $"{def.Description}\n({def.Type})");
                Grid.SetRow(label, r);
                var error = new TextBlock { Classes = { "error" }, IsVisible = false };
                Grid.SetRow(error, r + 1); Grid.SetColumn(error, 1);
                var editor = Editor(node, def, error);
                Grid.SetRow(editor, r); Grid.SetColumn(editor, 1);
                grid.Children.Add(label); grid.Children.Add(editor); grid.Children.Add(error);
                _rows.Add((def, editor, error));
            }
            _root.Children.Add(grid);
        }
        if (node is BuildingNode)
        {
            _root.Children.Add(new TextBlock { Text = "Result", Classes = { "section" } });
            _summary = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("FgBrush") };
            _issues = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
            _root.Children.Add(_summary);
            _root.Children.Add(_issues);
        }
    }

    private void ShowGenerated(Node? node, IReadOnlyDictionary<string, SceneMesh> meshes)
    {
        if (_summary == null || _issues == null || node == null) return;
        _issues.Children.Clear();
        if (!meshes.TryGetValue(node.Id, out var m)) { _summary.Text = "Generating…"; return; }
        _summary.Text = m.Summary;
        foreach (var i in m.Issues.Where(i => i.Severity != Validation.Severity.Info))
            _issues.Children.Add(new TextBlock
            {
                Text = (i.Severity == Validation.Severity.Error ? "✖ " : "⚠ ") + i.Message.Split(": ", 2).Last(),
                TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Foreground = Res(i.Severity == Validation.Severity.Error ? "RedBrush" : "YellowBrush"),
            });
    }

    private static string GroupOf(PropertyDef d) => GeneralKeys.Contains(d.Key) ? "General" : GenerationKeys.Contains(d.Key) ? "Generation" : "Facts";

    private static string Label(string key) => key switch
    {
        "min_height" => "Starts at (m)",
        "roof_height" => "Roof height (m)",
        "height" => "Height (m)",
        "start_year" => "Year built",
        "house_number" => "House number",
        "position" => "Position (x,y,z)",
        "rotation" => "Rotation (°)",
        "levels" => "Storeys",
        _ => char.ToUpperInvariant(key[0]) + key[1..].Replace('_', ' '),
    };

    private Control Editor(Node node, PropertyDef def, TextBlock error)
    {
        var value = def.Get(node);
        if (def.Type == "bool")
        {
            // Heritage is a fact like the others: unknown (null) is a third state, not "no".
            var cb = new CheckBox { IsThreeState = def.Key == "heritage" };
            cb.IsChecked = value switch { "true" => true, "false" => false, _ => cb.IsThreeState ? null : false };
            cb.IsCheckedChanged += (_, _) => Commit(def, cb.IsChecked switch { true => "true", false => "false", _ => null }, error);
            return cb;
        }
        IEnumerable<string>? choices = def.Key switch
        {
            "style" => StyleCatalog.All.Select(s => s.Name),
            "roof" => RoofShapes,
            "origin" => Enum.GetNames<Origin>().Select(s => s.ToLowerInvariant()),
            _ => null,
        };
        if (choices != null)
        {
            var auto = def.Key != "origin";
            var items = (auto ? new[] { "(auto)" } : []).Concat(choices).ToList();
            if (value != null && !items.Contains(value)) items.Add(value);
            var combo = new ComboBox { ItemsSource = items, SelectedItem = value ?? "(auto)", HorizontalAlignment = HorizontalAlignment.Stretch };
            if (def.Key == "style")
                ToolTip.SetTip(combo, string.Join("\n", StyleCatalog.All.Select(s => $"{s.Name}: {s.Description}")));
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is string s && s != (def.Get(_doc!.Selected!) ?? "(auto)")) Commit(def, s == "(auto)" ? null : s, error);
            };
            return combo;
        }
        var multiline = def.Key is "footprint" or "holes";
        var tb = new TextBox
        {
            Text = value ?? "", PlaceholderText = def.Key is "name" ? "" : "auto",
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, AcceptsReturn = false,
            MaxHeight = multiline ? 90 : double.PositiveInfinity,
        };
        ToolTip.SetTip(tb, def.Description);
        void Apply() { if (_doc?.Selected is { } n && (tb.Text ?? "") != (def.Get(n) ?? "")) Commit(def, tb.Text, error); }
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Apply(); e.Handled = true; }
            if (e.Key == Key.Escape) { tb.Text = _doc?.Selected is { } n ? def.Get(n) ?? "" : ""; error.IsVisible = false; e.Handled = true; }
        };
        tb.LostFocus += (_, _) => Apply();
        if (def.Key != "seed") return tb;

        var reroll = new Button { Content = "🎲", Padding = new Thickness(8, 2), Margin = new Thickness(4, 0, 0, 0) };
        ToolTip.SetTip(reroll, "Reroll: a new seed, a new variation of the same building (Ctrl+R)");
        reroll.Click += (_, _) => Commit(def, Random.Shared.Next(1, int.MaxValue).ToString(), error);
        var dock = new DockPanel();
        DockPanel.SetDock(reroll, Dock.Right);
        dock.Children.Add(reroll);
        dock.Children.Add(tb);
        return dock;
    }

    private void Commit(PropertyDef def, string? text, TextBlock error)
    {
        if (_refreshing || _doc?.Selected is not { } node) return;
        if (string.IsNullOrWhiteSpace(text)) text = null;
        if (text == def.Get(node)) { error.IsVisible = false; return; }   // nothing changed: no undo step
        var refused = _doc.Execute(new SetProperty(node.Id, def.Key, string.IsNullOrWhiteSpace(text) ? null : text));
        error.Text = refused ?? "";
        error.IsVisible = refused != null;
    }

    private static void SetValue(Control editor, PropertyDef def, string? value)
    {
        switch (editor)
        {
            case CheckBox cb: cb.IsChecked = value switch { "true" => true, "false" => false, _ => null }; break;
            case ComboBox combo:
                if (combo.ItemsSource is List<string> items && value != null && !items.Contains(value)) items.Add(value);
                combo.SelectedItem = value ?? "(auto)"; break;
            case TextBox tb: tb.Text = value ?? ""; break;
            case DockPanel dp when dp.Children.OfType<TextBox>().FirstOrDefault() is { } t: t.Text = value ?? ""; break;
        }
    }

    private static Control Title(string text, string sub) => new StackPanel
    {
        Margin = new Thickness(0, 4, 0, 2),
        Children =
        {
            new TextBlock { Text = text, FontSize = 17, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = sub, FontSize = 11.5, Foreground = Res("GreyBrush") },
        },
    };

    private static TextBlock Muted(string text) => new() { Text = text, FontSize = 12, Foreground = Res("GreyBrush"), TextWrapping = TextWrapping.Wrap };

    internal static IBrush Res(string key) =>
        Application.Current!.TryGetResource(key, null, out var v) && v is IBrush b ? b : Brushes.Gray;
}
