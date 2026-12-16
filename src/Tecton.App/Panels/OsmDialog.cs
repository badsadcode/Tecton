using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Tecton.Geo;
using Tecton.Model;
using Tecton.Operations;

namespace Tecton.App.Panels;

/// <summary>
/// File › Import from OpenStreetMap: download an area around a point, or read an .osm file; choose the projection
/// when the project has none yet. Returns the import operation (not yet applied) and its report.
/// </summary>
public sealed class OsmDialog : Window
{
    private readonly Project _project;
    private readonly RadioButton _download = new() { Content = "Download an area", IsChecked = true, GroupName = "src" };
    private readonly RadioButton _file = new() { Content = "Open an .osm file", GroupName = "src" };
    private readonly TextBox _latlon = new() { PlaceholderText = "52.2368, 21.0040" };
    private readonly TextBox _radius = new() { Text = "150", Width = 80 };
    private readonly ComboBox _server = new() { ItemsSource = new[] { "OpenStreetMap API", "Overpass" }, SelectedIndex = 0, Width = 180 };
    private readonly TextBox _path = new() { PlaceholderText = "map.osm" };
    private readonly TextBox _name = new() { PlaceholderText = "named after the place" };
    private readonly ComboBox _projection = new() { ItemsSource = new[] { "Local, centred on this site", "Baltic Drive (Lambert conformal conic)", "Custom PROJ string" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _custom = new() { PlaceholderText = "+proj=tmerc +lat_0=… +lon_0=… +ellps=WGS84", IsVisible = false };
    private readonly CheckBox _streets = new() { Content = "Streets too (buildings face them; not exported)", IsChecked = true };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = PropertiesPanel.Res("GreyBrush") };
    private readonly Button _go = new() { Content = "Import", MinWidth = 100, Classes = { "accent" }, HorizontalContentAlignment = HorizontalAlignment.Center };

    public (IOperation Op, OsmImportReport Report)? Result { get; private set; }

    public OsmDialog(Project project, (double Lat, double Lon)? lookingAt)
    {
        _project = project;
        Title = "Import from OpenStreetMap";
        Width = 520; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        if (lookingAt is { } ll) _latlon.Text = string.Create(CultureInfo.InvariantCulture, $"{ll.Lat:0.######}, {ll.Lon:0.######}");

        var browse = new Button { Content = "Browse…" };
        browse.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "OpenStreetMap data", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("OpenStreetMap XML") { Patterns = ["*.osm", "*.xml"] }],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } p) { _path.Text = p; _file.IsChecked = true; }
        };
        _projection.SelectionChanged += (_, _) => _custom.IsVisible = _projection.SelectedIndex == 2;
        _go.Click += async (_, _) => await Run();
        var cancel = new Button { Content = "Cancel", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        cancel.Click += (_, _) => Close();

        var hasGeo = project.Geo?.Projection != null && project.Geo.Latitude != null;
        Content = new StackPanel
        {
            Margin = new Thickness(22), Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Import from OpenStreetMap", FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Real buildings, with their heights, roofs, addresses and parts, ready to improve. Each keeps its OpenStreetMap identity, so a game can swap its own building for yours and a later refresh keeps your edits.", TextWrapping = TextWrapping.Wrap, Foreground = PropertiesPanel.Res("GreyBrush"), FontSize = 12.5 },
                _download,
                Row("Centre (lat, lon)", _latlon),
                Row("Radius (m)", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _radius, _server } }),
                _file,
                Row("File", new DockPanel { Children = { Docked(browse), _path } }),
                new Border { Height = 1, Background = PropertiesPanel.Res("Bg3Brush"), Margin = new Thickness(0, 6) },
                Row("Site name", _name),
                hasGeo
                    ? new TextBlock { Text = $"Placed with the project's projection: {project.Geo!.Projection}", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = PropertiesPanel.Res("GreyBrush") }
                    : Row("Projection", _projection),
                _custom,
                _streets,
                _status,
                new TextBlock { Text = OsmImport.Attribution + ". Downloads ask the OpenStreetMap servers directly.", FontSize = 11, Foreground = PropertiesPanel.Res("GreyBrush"), TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { _go, cancel } },
            },
        };
    }

    private static Control Docked(Control c) { DockPanel.SetDock(c, Dock.Right); c.Margin = new Thickness(8, 0, 0, 0); return c; }

    private static Control Row(string label, Control editor)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") };
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = PropertiesPanel.Res("GreyBrush") });
        Grid.SetColumn(editor, 1);
        g.Children.Add(editor);
        return g;
    }

    private void Say(string text, bool error = false)
    {
        _status.Text = text;
        _status.Foreground = PropertiesPanel.Res(error ? "RedBrush" : "GreyBrush");
    }

    private async Task Run()
    {
        _go.IsEnabled = false;
        try
        {
            string? projection = _projection.SelectedIndex switch { 1 => Projection.BalticDrive, 2 => _custom.Text?.Trim(), _ => null };
            if (projection != null) Projection.Parse(projection);   // refuse a bad one before downloading
            GeoBox? box = null;
            OsmData data;
            if (_download.IsChecked == true)
            {
                var parts = (_latlon.Text ?? "").Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                    !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180)
                    throw new FormatException("the centre should be latitude, longitude, e.g. 52.2368, 21.0040 (right-click a spot on openstreetmap.org to copy one)");
                if (!double.TryParse(_radius.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) || r <= 0 || r > OsmDownload.MaxRadius)
                    throw new FormatException($"the radius should be 1 to {OsmDownload.MaxRadius} metres");
                box = GeoBox.Around(lat, lon, r);
                Say("Downloading from OpenStreetMap…");
                var server = _server.SelectedIndex == 1 ? "overpass" : "osm";
                data = await OsmDownload.FetchAsync(box.Value, server);
            }
            else
            {
                var path = _path.Text?.Trim();
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FormatException("choose an .osm file");
                Say("Reading…");
                data = await Task.Run(() => OsmData.Read(path));
            }
            Say("Importing…");
            var opts = new OsmImportOptions { Name = string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text.Trim(), Area = box, Projection = projection, Streets = _streets.IsChecked == true };
            var result = await Task.Run(() => OsmImport.Import(_project, data, opts));
            if (result.Report.Buildings == 0 && result.Report.Parts == 0) { Say("No buildings in that area. Try a bigger radius or another spot.", true); return; }
            Result = result;
            Close();
        }
        catch (Exception e) when (e is FormatException or HttpRequestException or TaskCanceledException or IOException or OperationException)
        {
            Say(e.Message, error: true);
        }
        finally { _go.IsEnabled = true; }
    }
}

/// <summary>Shows what a refresh would do before doing it.</summary>
public static class OsmRefreshDialog
{
    public static async Task<bool> Confirm(Window owner, OsmRefreshReport r)
    {
        var lines = new List<(string Text, string Brush)>();
        lines.AddRange(r.Changes.Select(c => ($"↻  {c}", "FgBrush")));
        lines.AddRange(r.Conflicts.Select(c => ($"⚠  {c}", "YellowBrush")));
        lines.AddRange(r.Missing.Select(c => ($"✖  {c}", "RedBrush")));
        lines.AddRange(r.NewInOsm.Select(c => ($"＋ new in OpenStreetMap: {c}", "AquaBrush")));
        if (lines.Count == 0) lines.Add(("Everything is up to date.", "GreenBrush"));
        var list = new StackPanel { Spacing = 3 };
        foreach (var (t, b) in lines) list.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = PropertiesPanel.Res(b) });
        var apply = false;
        var dlg = new Window
        {
            Title = "Refresh from OpenStreetMap", Width = 620, Height = 480, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        var ok = new Button { Content = r.Changes.Count + r.NewInOsm.Count > 0 ? "Apply" : "Close", Classes = { "accent" }, MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsVisible = r.Changes.Count + r.NewInOsm.Count > 0 };
        ok.Click += (_, _) => { apply = r.Changes.Count + r.NewInOsm.Count > 0; dlg.Close(); };
        cancel.Click += (_, _) => dlg.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { ok, cancel } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var head = new StackPanel
        {
            Spacing = 4, Margin = new Thickness(0, 0, 0, 10),
            Children =
            {
                new TextBlock { Text = "Refresh from OpenStreetMap", FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = $"{r.Checked} building(s) checked: {r.Changes.Count} change(s) to apply, {r.Conflicts.Count} conflict(s) where your edits win, {r.Missing.Count} gone from the map (kept), {r.NewInOsm.Count} new.", TextWrapping = TextWrapping.Wrap, Foreground = PropertiesPanel.Res("GreyBrush"), FontSize = 12.5 },
            },
        };
        DockPanel.SetDock(head, Dock.Top);
        dlg.Content = new DockPanel { Margin = new Thickness(22), Children = { head, buttons, new ScrollViewer { Content = list } } };
        await dlg.ShowDialog(owner);
        return apply;
    }
}
