using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Tecton.Procedural;

namespace Tecton.App.Panels;

/// <summary>
/// The selected building's floor plan, one storey at a time (concept §4): rooms coloured by kind with their names
/// and sizes, doorways, furniture and the outline, north up like the top view. Click a room to see what it is.
/// </summary>
public sealed class FloorPlanView : Control
{
    private InteriorPlan? _plan;
    private int _storey;
    private string _message = "Select a building with an interior (Properties › Interior: generated) to see its plan.";
    private PlanRoom? _picked;
    private Func<Point, Vector2>? _fromScreen;

    /// <summary>Everforest-ish fills by room kind; anything else gets the last one.</summary>
    private static readonly Dictionary<string, string> Fills = new()
    {
        ["stair"] = "#56635f", ["hall"] = "#4f585e", ["living"] = "#5a6d4f", ["kitchen"] = "#6d6449", ["bedroom"] = "#4d6363",
        ["bathroom"] = "#4b5a6b", ["loggia"] = "#5c5462", ["corridor"] = "#4f585e", ["storage"] = "#4d5248",
    };

    public void Show(InteriorPlan? plan, int storey, string? why = null)
    {
        if (!ReferenceEquals(plan, _plan)) _picked = null;
        _plan = plan;
        _storey = plan == null ? 0 : Math.Clamp(storey, 0, plan.Levels - 1);
        _message = why ?? "Select a building with an interior (Properties › Interior: generated) to see its plan.";
        InvalidateVisual();
    }

    private static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    private static string Pretty(string kind) => kind switch { "stair" => "staircase", "living" => "living room", _ => kind.Replace('_', ' ') };

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(B("#2d353b"), new Rect(Bounds.Size));
        if (_plan == null) { Text(dc, _message, new Point(14, 12), 12.5, "#9da9a0", Bounds.Width - 28); return; }

        // fit the outline, north up (x right, z down), with room for the caption
        var pts = _plan.Outline;
        Vector2 min = pts.Aggregate(Vector2.Min), max = pts.Aggregate(Vector2.Max);
        const double margin = 26, top = 30;
        var scale = Math.Min((Bounds.Width - 2 * margin) / Math.Max(1, max.X - min.X), (Bounds.Height - top - margin) / Math.Max(1, max.Y - min.Y));
        var ox = (Bounds.Width - (max.X - min.X) * scale) / 2; var oy = top + (Bounds.Height - top - margin - (max.Y - min.Y) * scale) / 2;
        Point S(Vector2 v) => new(ox + (v.X - min.X) * scale, oy + (v.Y - min.Y) * scale);
        _fromScreen = p => new Vector2((float)((p.X - ox) / scale + min.X), (float)((p.Y - oy) / scale + min.Y));
        Avalonia.Media.Geometry Poly(IReadOnlyList<Vector2> q)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(S(q[0]), true); foreach (var v in q.Skip(1)) c.LineTo(S(v)); c.EndFigure(true); }
            return g;
        }

        var rooms = _plan.Rooms.Where(r => r.Storey == _storey).ToList();
        dc.DrawGeometry(B("#232a2e"), null, Poly(pts));   // the walls show as the dark between rooms
        foreach (var r in rooms)
            foreach (var q in r.Quads)
                dc.DrawGeometry(B(Fills.GetValueOrDefault(r.Kind, "#4d5248")), ReferenceEquals(r, _picked) ? new Pen(B("#a7c080"), 2.5) : null, Poly(q));
        foreach (var f in _plan.Furniture.Where(f => f.Storey == _storey))
            dc.DrawGeometry(B("#33d3c6aa"), new Pen(B("#9da9a0"), 1), Poly(f.Quad));
        foreach (var d in _plan.Doors.Where(d => d.Storey == _storey))
        {
            // a doorway: a light bar across the wall, as wide as the opening
            var along = new Vector2(-d.Normal.Y, d.Normal.X) * d.Width / 2;
            dc.DrawLine(new Pen(B("#dbbc7f"), Math.Max(2, 0.18 * scale)), S(d.Position - along), S(d.Position + along));
        }
        dc.DrawGeometry(null, new Pen(B("#859289"), 1.5), Poly(pts));
        foreach (var r in rooms)
        {
            var label = $"{Pretty(r.Kind)}\n{r.Area:0.#} m²";
            var ft = Format(label, Math.Clamp(scale * 0.42, 8.5, 12), "#d3c6aa");
            var c = S(r.Centre);
            var w = r.Quads.Max(q => Math.Abs(S(q[2]).X - S(q[0]).X));
            if (ft.Width < w * 0.95) dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
        }

        // caption, scale bar
        var flats = rooms.Select(r => r.Flat).OfType<string>().Distinct().Count();
        var caption = $"Storey {_storey} of {_plan.Levels}{(_storey == 0 ? " (ground floor)" : "")} · {rooms.Count} rooms{(flats > 0 ? $", {flats} flats" : "")}";
        if (_picked != null) caption += $"  ·  {Pretty(_picked.Kind)}, {_picked.Area:0.#} m²{(_picked.Flat != null ? $", flat {string.Join('/', _picked.Flat.Split('/').TakeLast(2))}" : "")}";
        Text(dc, caption, new Point(12, 8), 12, "#9da9a0", Bounds.Width - 24);
        var bar = new[] { 1, 2, 5, 10, 20 }.LastOrDefault(m => m * scale < Bounds.Width / 5, 1);
        var y = Bounds.Height - 12;
        dc.DrawLine(new Pen(B("#d3c6aa"), 2), new Point(12, y), new Point(12 + bar * scale, y));
        Text(dc, $"{bar} m", new Point(16 + bar * scale, y - 8), 11, "#d3c6aa", 60);
    }

    private static FormattedText Format(string s, double size, string color) =>
        new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, B(color)) { TextAlignment = TextAlignment.Center };

    private static void Text(DrawingContext dc, string s, Point at, double size, string color, double maxWidth)
    {
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, B(color)) { MaxTextWidth = Math.Max(10, maxWidth) };
        dc.DrawText(ft, at);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_plan == null || _fromScreen == null) return;
        var at = _fromScreen(e.GetPosition(this));
        _picked = _plan.Rooms.Where(r => r.Storey == _storey).FirstOrDefault(r => r.Quads.Any(q => Tecton.Geometry.Plan.Contains(q, at)));
        InvalidateVisual();
    }
}
