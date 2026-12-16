using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace Tecton.App.Controls;

/// <summary>
/// One of the app's icons (T45, docs/ICONS.md): an SVG from <c>Assets/icons</c> (or <c>Assets/app</c>), drawn
/// natively. The icons are outlines in <c>currentColor</c>, which is the control's inherited foreground, so they take
/// the button's colour (grey, green when a tool is on, the theme's); fixed colours (the app's logo) stay as drawn.
/// Only what the icon set uses is read: path, circle, rect (rounded) and groups with a transform; fill, stroke and
/// stroke-width, inherited down the tree. Loaded once per name, shared by every control showing it.
/// </summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<string> NameOfIconProperty = AvaloniaProperty.Register<Icon, string>(nameof(NameOfIcon), "");
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    /// <summary>The icon's file name without ".svg" (<c>walk</c>), or <c>app/tecton-app</c> for the logo.</summary>
    public string NameOfIcon { get => GetValue(NameOfIconProperty); set => SetValue(NameOfIconProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    static Icon() => AffectsRender<Icon>(NameOfIconProperty, ForegroundProperty);

    public Icon()
    {
        Width = 18;
        Height = 18;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public Icon(string name, double size = 18) : this()
    {
        NameOfIcon = name;
        Width = size;
        Height = size;
    }

    /// <summary>An icon and a label side by side: a button's content.</summary>
    public static Control With(string name, string? text, double size = 18)
    {
        var icon = new Icon(name, size);
        if (string.IsNullOrEmpty(text)) return icon;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    public override void Render(DrawingContext ctx)
    {
        var drawing = Load(NameOfIcon);
        if (drawing == null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        double k = Math.Min(Bounds.Width / drawing.Size.Width, Bounds.Height / drawing.Size.Height);
        var offset = new Vector((Bounds.Width - drawing.Size.Width * k) / 2, (Bounds.Height - drawing.Size.Height * k) / 2);
        using (ctx.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation(offset)))
        {
            var current = Foreground ?? Brushes.Gray;
            foreach (var p in drawing.Parts)
            {
                IBrush? fill = p.Fill is { } f ? (f.Current ? current : new SolidColorBrush(f.Color)) : null;
                IPen? pen = p.Stroke is { } s ? new Pen(s.Current ? current : new SolidColorBrush(s.Color), p.StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round) : null;
                ctx.DrawGeometry(fill, pen, p.Geometry);
            }
        }
    }

    // ---- reading the SVGs -------------------------------------------------------------------------------------------

    private readonly record struct Paint(bool Current, Color Color);
    private sealed record Part(Avalonia.Media.Geometry Geometry, Paint? Fill, Paint? Stroke, double StrokeWidth);
    private sealed record Drawing(Size Size, List<Part> Parts);

    private static readonly Dictionary<string, Drawing?> Cache = new();

    /// <summary>The names of the icons the app has (for its tests and the docs).</summary>
    public static IEnumerable<string> Known() =>
        AssetLoader.GetAssets(new Uri("avares://TectonStudio/Assets/icons/"), null)
            .Where(u => u.AbsolutePath.EndsWith(".svg", StringComparison.Ordinal))
            .Select(u => Path.GetFileNameWithoutExtension(u.AbsolutePath));

    /// <summary>The icon's drawing, or null (and nothing drawn) for a name the app doesn't have.</summary>
    private static Drawing? Load(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(name, out var d)) return d;
            var uri = new Uri(name.Contains('/') ? $"avares://TectonStudio/Assets/{name}.svg" : $"avares://TectonStudio/Assets/icons/{name}.svg");
            d = AssetLoader.Exists(uri) ? Read(XDocument.Load(AssetLoader.Open(uri))) : null;
            Cache[name] = d;
            return d;
        }
    }

    private static double Num(string? s, double def = 0) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;

    private static Drawing Read(XDocument doc)
    {
        var root = doc.Root!;
        var vb = (root.Attribute("viewBox")?.Value ?? "0 0 24 24").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(x => Num(x)).ToArray();
        var parts = new List<Part>();
        Walk(root, Matrix.CreateTranslation(-vb[0], -vb[1]), null, null, 1, parts, isRoot: true);
        return new Drawing(new Size(vb[2], vb[3]), parts);
    }

    private static Paint? PaintOf(string? v, Paint? inherited) => v switch
    {
        null => inherited,
        "none" => null,
        "currentColor" => new Paint(true, default),
        _ => Color.TryParse(v, out var c) ? new Paint(false, c) : inherited,
    };

    private static void Walk(XElement e, Matrix m, Paint? fill, Paint? stroke, double width, List<Part> parts, bool isRoot = false)
    {
        // the root's own fill defaults to black in SVG; the icon set always says (fill="none"), the logo per shape
        fill = PaintOf(e.Attribute("fill")?.Value, isRoot ? new Paint(false, Colors.Black) : fill);
        stroke = PaintOf(e.Attribute("stroke")?.Value, stroke);
        width = e.Attribute("stroke-width") is { } sw ? Num(sw.Value, width) : width;
        if (e.Attribute("transform")?.Value is { } t) m = Transform(t) * m;
        Avalonia.Media.Geometry? g = e.Name.LocalName switch
        {
            "path" => StreamGeometry.Parse(e.Attribute("d")?.Value ?? ""),
            "circle" => new EllipseGeometry(new Rect(Num(e.Attribute("cx")?.Value) - Num(e.Attribute("r")?.Value), Num(e.Attribute("cy")?.Value) - Num(e.Attribute("r")?.Value),
                2 * Num(e.Attribute("r")?.Value), 2 * Num(e.Attribute("r")?.Value))),
            "rect" => new RectangleGeometry(new Rect(Num(e.Attribute("x")?.Value), Num(e.Attribute("y")?.Value), Num(e.Attribute("width")?.Value), Num(e.Attribute("height")?.Value)),
                Num(e.Attribute("rx")?.Value ?? e.Attribute("ry")?.Value), Num(e.Attribute("ry")?.Value ?? e.Attribute("rx")?.Value)),
            _ => null,
        };
        if (g != null)
        {
            g.Transform = new MatrixTransform(m);
            parts.Add(new Part(g, fill, stroke, width));
        }
        foreach (var c in e.Elements()) Walk(c, m, fill, stroke, width, parts);
    }

    /// <summary>An SVG transform list: translate, scale, rotate and matrix (the icons use translate and scale).</summary>
    private static Matrix Transform(string t)
    {
        var m = Matrix.Identity;
        foreach (var part in t.Split(')', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = part.Split('(');
            if (bits.Length != 2) continue;
            var a = bits[1].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(x => Num(x)).ToArray();
            var step = bits[0].Trim() switch
            {
                "translate" => Matrix.CreateTranslation(a[0], a.Length > 1 ? a[1] : 0),
                "scale" => Matrix.CreateScale(a[0], a.Length > 1 ? a[1] : a[0]),
                "rotate" => Matrix.CreateRotation(a[0] * Math.PI / 180),
                "matrix" when a.Length == 6 => new Matrix(a[0], a[1], a[2], a[3], a[4], a[5]),
                _ => Matrix.Identity,
            };
            m = step * m;   // the list applies right to left: the last one first
        }
        return m;
    }
}
