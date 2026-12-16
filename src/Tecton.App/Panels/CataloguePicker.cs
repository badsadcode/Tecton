using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tecton.Catalogue;

namespace Tecton.App.Panels;

/// <summary>
/// Picks a piece of furniture from the catalogue (DECISIONS T27): a search box, the items by category with their
/// Polish names and sizes, and a small drawing of the one under the cursor. Returns "library/item", or null.
/// </summary>
public static class CataloguePicker
{
    public static async Task<string?> Choose(Window owner, Tecton.Catalogue.Catalogue catalogue)
    {
        string? result = null;
        var all = catalogue.Items.OrderBy(x => x.Item.Category, StringComparer.Ordinal).ThenBy(x => x.Item.Name, StringComparer.Ordinal).ToList();
        var search = new TextBox { PlaceholderText = "Search: sofa, szafa, piano…" };
        var list = new ListBox { Height = 340 };
        var preview = new ItemPreview { Width = 230, Height = 200 };
        var about = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Width = 230, Foreground = PropertiesPanel.Res("GreyBrush") };
        var ok = new Button { Content = "Add", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = false };
        ok.Classes.Add("accent");
        var cancel = new Button { Content = "Cancel", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };

        void Fill()
        {
            var q = (search.Text ?? "").Trim();
            var hits = all.Where(x => q.Length == 0 || x.Id.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Item.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (x.Item.NamePl?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) || x.Item.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
            var rows = new List<Control>();
            foreach (var g in hits.GroupBy(x => x.Item.Category))
            {
                rows.Add(new TextBlock { Text = g.Key.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Foreground = PropertiesPanel.Res("GreenBrush"), Margin = new Thickness(0, 6, 0, 0), IsHitTestVisible = false, Tag = null });
                foreach (var (id, item) in g)
                    rows.Add(new TextBlock { Text = item.NamePl != null ? $"{item.Name}  ·  {item.NamePl}" : item.Name, Tag = id });
            }
            list.ItemsSource = rows;
            if (rows.FirstOrDefault(r => r.Tag != null) is { } first) list.SelectedItem = first;
        }
        list.SelectionChanged += (_, _) =>
        {
            // category headings aren't items: skip to the next real one
            if (list.SelectedItem is Control { Tag: null } && list.ItemsSource is List<Control> rows)
            {
                var i = rows.IndexOf((Control)list.SelectedItem);
                list.SelectedItem = rows.Skip(i + 1).FirstOrDefault(r => r.Tag != null);
                return;
            }
            var id = (list.SelectedItem as Control)?.Tag as string;
            var item = id == null ? null : catalogue.Find(id);
            preview.Item = item;
            ok.IsEnabled = item != null;
            about.Text = item == null ? "" : $"{id}\n{item.Width:0.##} × {item.Depth:0.##} m, {item.Height:0.##} m tall{(item.AgainstWall ? ", stands against a wall" : ", free-standing")}";
        };
        search.TextChanged += (_, _) => Fill();
        Fill();

        var problems = catalogue.Problems.Count == 0 ? null : new TextBlock
        {
            Text = "Couldn't read: " + string.Join("; ", catalogue.Problems), TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Foreground = PropertiesPanel.Res("YellowBrush"),
        };
        var dlg = new Window
        {
            Title = "Add furniture", Width = 600, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var body = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        body.Children.Add(new TextBlock { Text = "Add furniture", FontSize = 16, FontWeight = FontWeight.SemiBold });
        body.Children.Add(new TextBlock
        {
            Text = $"{all.Count} pieces from {catalogue.Libraries.Count} catalogue(s). It goes in the middle of the picked room; drag it where it belongs.",
            TextWrapping = TextWrapping.Wrap, Foreground = PropertiesPanel.Res("GreyBrush"), FontSize = 12,
        });
        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 14 };
        columns.Children.Add(new StackPanel { Spacing = 6, Children = { search, list } });
        var side = new StackPanel { Spacing = 8, Children = { new Border { Background = PropertiesPanel.Res("Bg0Brush"), CornerRadius = new CornerRadius(4), Child = preview }, about }, [Grid.ColumnProperty] = 1 };
        columns.Children.Add(side);
        body.Children.Add(columns);
        if (problems != null) body.Children.Add(problems);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } });
        dlg.Content = body;

        void Accept() { if ((list.SelectedItem as Control)?.Tag is string id) { result = id; dlg.Close(); } }
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => dlg.Close();
        list.DoubleTapped += (_, _) => Accept();
        dlg.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
            else if (e.Key == Key.Escape) { dlg.Close(); e.Handled = true; }
        };
        dlg.Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => search.Focus(), Avalonia.Threading.DispatcherPriority.Input);
        await dlg.ShowDialog(owner);
        return result;
    }
}

/// <summary>A catalogue item drawn from its boxes, in a three-quarter view from the front-right (back boxes first).</summary>
public sealed class ItemPreview : Control
{
    private Item? _item;
    public Item? Item { get => _item; set { _item = value; InvalidateVisual(); } }

    public override void Render(DrawingContext dc)
    {
        if (_item is not { } item || item.Parts.Count == 0) return;
        // oblique: width to the right, height up, depth going up-right (half length) from front to back
        const float k = 0.5f;
        var (c, s) = (MathF.Cos(0.6f) * k, MathF.Sin(0.6f) * k);
        float w = item.Width, d = item.Depth, h = item.Height;
        var spanX = w + d * c; var spanY = h + d * s;
        var scale = Math.Min((Bounds.Width - 30) / spanX, (Bounds.Height - 30) / spanY);
        var ox = (Bounds.Width - spanX * scale) / 2; var oy = Bounds.Height - (Bounds.Height - spanY * scale) / 2;
        // a = across (0 left … w right), y up, b = depth (0 back … d front): the front is nearest
        Point P(float a, float y, float b) { var back = d - b; return new Point(ox + (a + back * c) * scale, oy - (y + back * s) * scale); }
        dc.DrawLine(new Pen(PropertiesPanel.Res("Bg3Brush"), 1), P(0, 0, d), P(w, 0, d));
        foreach (var part in item.Parts.OrderBy(p => p.Box[3]).ThenBy(p => p.Box[4]).ThenBy(p => p.Box[0]))
        {
            float a0 = part.Box[0], a1 = part.Box[1], b0 = part.Box[2], b1 = part.Box[3], y0 = part.Box[4], y1 = part.Box[5];
            var col = Color.Parse(Tecton.Catalogue.Catalogue.ColorOf(part));
            IBrush Shade(double f) => new SolidColorBrush(Color.FromRgb((byte)(col.R * f), (byte)(col.G * f), (byte)(col.B * f)));
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), 0.8);
            Face(dc, Shade(1.0), edge, P(a0, y1, b1), P(a1, y1, b1), P(a1, y1, b0), P(a0, y1, b0));   // top
            Face(dc, Shade(0.68), edge, P(a1, y0, b1), P(a1, y0, b0), P(a1, y1, b0), P(a1, y1, b1));  // right side
            Face(dc, Shade(0.84), edge, P(a0, y0, b1), P(a1, y0, b1), P(a1, y1, b1), P(a0, y1, b1));  // front
        }
    }

    private static void Face(DrawingContext dc, IBrush fill, Pen edge, params Point[] q)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open()) { ctx.BeginFigure(q[0], true); foreach (var p in q.Skip(1)) ctx.LineTo(p); ctx.EndFigure(true); }
        dc.DrawGeometry(fill, edge, g);
    }
}
