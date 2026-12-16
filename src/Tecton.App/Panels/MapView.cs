using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Tecton.Geo;

namespace Tecton.App.Panels;

/// <summary>
/// Map tiles, fetched politely (OSM tile usage policy): identified as Tecton, kept on disk for a week so the same
/// area isn't fetched twice, a few at a time, only what is on screen, never prefetched. The server can be changed with
/// <c>TECTON_TILE_URL</c> (a template with {z}, {x} and {y}), e.g. for a company tile server.
/// </summary>
public static class Tiles
{
    public static string Template => Environment.GetEnvironmentVariable("TECTON_TILE_URL") ?? "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<(int, int, int), Bitmap?> Memory = new();
    private static readonly ConcurrentDictionary<(int, int, int), Task> Loading = new();
    private static readonly SemaphoreSlim Gate = new(4);
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tecton", "tiles");
    /// <summary>Set when the tile server can't be reached, for the map to say so.</summary>
    public static string? Problem { get; private set; }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"Tecton/{typeof(Tiles).Assembly.GetName().Version?.ToString(3) ?? "0"} (architectural authoring studio)");
        return c;
    }

    /// <summary>The tile if it's ready; otherwise starts loading it and calls <paramref name="ready"/> when it is.</summary>
    public static Bitmap? Get(int z, int x, int y, Action ready)
    {
        var key = (z, x, y);
        if (Memory.TryGetValue(key, out var bmp)) return bmp;
        Loading.GetOrAdd(key, k => Task.Run(async () =>
        {
            Bitmap? loaded = null;
            var file = Path.Combine(Folder, $"{z}", $"{x}", $"{y}.png");
            try
            {
                if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(7))
                    loaded = new Bitmap(file);
                else
                {
                    await Gate.WaitAsync();
                    try
                    {
                        var url = Template.Replace("{z}", $"{z}").Replace("{x}", $"{x}").Replace("{y}", $"{y}");
                        var bytes = await Http.GetByteArrayAsync(url);
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        await File.WriteAllBytesAsync(file, bytes);
                        loaded = new Bitmap(new MemoryStream(bytes));
                        Problem = null;
                    }
                    finally { Gate.Release(); }
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or ArgumentException or UnauthorizedAccessException)
            {
                Problem = $"Map tiles can't be loaded ({e.Message.Split('\n')[0]}). You can still type the coordinates.";
            }
            Memory[key] = loaded;
            Loading.TryRemove(key, out _);
            Dispatcher.UIThread.Post(ready);
        }));
        return null;
    }
}

/// <summary>Finds places by name with Nominatim (OSM's geocoder; one request at a time, as its policy asks).</summary>
public static class PlaceSearch
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd($"Tecton/{typeof(PlaceSearch).Assembly.GetName().Version?.ToString(3) ?? "0"} (architectural authoring studio)");
        return c;
    }

    public sealed record Place(string Name, double Lat, double Lon);

    public static async Task<List<Place>> Find(string query)
    {
        var url = $"https://nominatim.openstreetmap.org/search?format=json&limit=5&q={Uri.EscapeDataString(query)}";
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        return doc.RootElement.EnumerateArray().Select(e => new Place(
            e.GetProperty("display_name").GetString() ?? "",
            double.Parse(e.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture),
            double.Parse(e.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture))).ToList();
    }
}

/// <summary>
/// A slippy map to pick an import area: drag to pan, wheel to zoom, click to choose the centre. Shows the radius that
/// would be imported and the areas the project already has.
/// </summary>
public sealed class MapView : Control
{
    private double _lat = 52.2297, _lon = 21.0122;   // Warsaw, until told otherwise
    private int _zoom = 15;
    private Point _press, _last;
    private bool _dragging;

    public (double Lat, double Lon)? Selected { get; private set; }
    public double Radius { get; set; } = 150;
    /// <summary>Areas already imported, drawn as outlines.</summary>
    public List<GeoBox> Existing { get; } = [];
    public event Action? SelectedChanged;

    public MapView() { ClipToBounds = true; Focusable = true; }

    public void Show(double lat, double lon, int? zoom = null, bool select = false)
    {
        (_lat, _lon) = (lat, lon);
        if (zoom != null) _zoom = Math.Clamp(zoom.Value, 2, 19);
        if (select) { Selected = (lat, lon); SelectedChanged?.Invoke(); }
        InvalidateVisual();
    }

    // Web Mercator in pixels at the current zoom
    private double World => 256 * Math.Pow(2, _zoom);
    private (double X, double Y) ToPixel(double lat, double lon)
    {
        var s = Math.Sin(Math.Clamp(lat, -85.05, 85.05) * Math.PI / 180);
        return ((lon + 180) / 360 * World, (0.5 - Math.Log((1 + s) / (1 - s)) / (4 * Math.PI)) * World);
    }
    private (double Lat, double Lon) FromPixel(double x, double y)
    {
        var lon = x / World * 360 - 180;
        var n = Math.PI - 2 * Math.PI * y / World;
        return (180 / Math.PI * Math.Atan(Math.Sinh(n)), lon);
    }
    private Point Screen(double lat, double lon)
    {
        var (cx, cy) = ToPixel(_lat, _lon);
        var (x, y) = ToPixel(lat, lon);
        return new Point(x - cx + Bounds.Width / 2, y - cy + Bounds.Height / 2);
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(new SolidColorBrush(Color.Parse("#232a2e")), new Rect(Bounds.Size));
        var (cx, cy) = ToPixel(_lat, _lon);
        // whole pixels: tiles drawn at fractional positions show seams between them
        double left = Math.Floor(cx - Bounds.Width / 2), top = Math.Floor(cy - Bounds.Height / 2);
        var n = 1 << _zoom;
        for (var ty = (int)Math.Floor(top / 256); ty <= (int)Math.Floor((top + Bounds.Height) / 256); ty++)
        {
            if (ty < 0 || ty >= n) continue;
            for (var tx = (int)Math.Floor(left / 256); tx <= (int)Math.Floor((left + Bounds.Width) / 256); tx++)
            {
                var rect = new Rect(tx * 256 - left, ty * 256 - top, 256, 256);
                var bmp = Tiles.Get(_zoom, ((tx % n) + n) % n, ty, InvalidateVisual);
                if (bmp != null) dc.DrawImage(bmp, rect);
                else dc.DrawRectangle(new Pen(new SolidColorBrush(Color.Parse("#3d484d")), 1), rect);
            }
        }
        // a dark veil keeps the map calm under the overlays, in Everforest's mood
        dc.FillRectangle(new SolidColorBrush(Color.Parse("#30232a2e")), new Rect(Bounds.Size));

        var green = new SolidColorBrush(Color.Parse("#a7c080"));
        foreach (var b in Existing)
        {
            var a = Screen(b.MaxLat, b.MinLon); var c = Screen(b.MinLat, b.MaxLon);
            dc.DrawRectangle(new SolidColorBrush(Color.Parse("#337fbbb3")), new Pen(new SolidColorBrush(Color.Parse("#7fbbb3")), 2), new Rect(a, c));
        }
        if (Selected is { } s)
        {
            var p = Screen(s.Lat, s.Lon);
            var metresPerPixel = 156543.03392 * Math.Cos(s.Lat * Math.PI / 180) / Math.Pow(2, _zoom);
            var r = Radius / metresPerPixel;
            // what gets imported is a square around the point (GeoBox.Around)
            var square = new Rect(p.X - r, p.Y - r, 2 * r, 2 * r);
            // a dark line under a green dashed one: readable on any map colour
            dc.DrawRectangle(new SolidColorBrush(Color.Parse("#4da7c080")), new Pen(new SolidColorBrush(Color.Parse("#cc232a2e")), 4.5), square);
            dc.DrawRectangle(null, new Pen(green, 2.5, new DashStyle([3, 2], 0)), square);
            var label = new FormattedText(string.Create(CultureInfo.InvariantCulture, $"{2 * Radius:0} m"), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, green);
            dc.FillRectangle(new SolidColorBrush(Color.Parse("#cc232a2e")), new Rect(square.Right - label.Width - 8, square.Bottom + 3, label.Width + 6, label.Height + 2));
            dc.DrawText(label, new Point(square.Right - label.Width - 5, square.Bottom + 4));
            dc.DrawEllipse(green, new Pen(new SolidColorBrush(Color.Parse("#2d353b")), 2), p, 6, 6);
        }

        var text = new FormattedText("© OpenStreetMap contributors", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, new SolidColorBrush(Color.Parse("#d3c6aa")));
        var box = new Rect(Bounds.Width - text.Width - 12, Bounds.Height - text.Height - 6, text.Width + 10, text.Height + 4);
        dc.FillRectangle(new SolidColorBrush(Color.Parse("#cc232a2e")), box);
        dc.DrawText(text, new Point(box.X + 5, box.Y + 2));
        if (Tiles.Problem is { } problem)
        {
            var t = new FormattedText(problem, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, new SolidColorBrush(Color.Parse("#e69875"))) { MaxTextWidth = Bounds.Width - 40 };
            dc.DrawText(t, new Point(20, Bounds.Height / 2 - t.Height / 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        _press = _last = e.GetPosition(this);
        _dragging = false;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured != this) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _press.X) + Math.Abs(p.Y - _press.Y) > 4) _dragging = true;
        if (!_dragging) return;
        var (cx, cy) = ToPixel(_lat, _lon);
        (_lat, _lon) = FromPixel(cx - (p.X - _last.X), cy - (p.Y - _last.Y));
        _last = p;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (_dragging) return;
        var p = e.GetPosition(this);
        var (cx, cy) = ToPixel(_lat, _lon);
        Selected = FromPixel(cx + p.X - Bounds.Width / 2, cy + p.Y - Bounds.Height / 2);
        SelectedChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // zoom about the cursor: the place under it stays under it
        var p = e.GetPosition(this);
        var (cx, cy) = ToPixel(_lat, _lon);
        var under = FromPixel(cx + p.X - Bounds.Width / 2, cy + p.Y - Bounds.Height / 2);
        _zoom = Math.Clamp(_zoom + (e.Delta.Y > 0 ? 1 : -1), 2, 19);
        var (ux, uy) = ToPixel(under.Lat, under.Lon);
        (_lat, _lon) = FromPixel(ux - (p.X - Bounds.Width / 2), uy - (p.Y - Bounds.Height / 2));
        InvalidateVisual();
        e.Handled = true;
    }
}
