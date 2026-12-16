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
    private string? _roomId, _itemId, _pending;
    private PlanRoom? _picked => _plan?.Rooms.FirstOrDefault(r => r.Id == _roomId);
    private PlanItem? _item => _plan?.Furniture.FirstOrDefault(f => f.Id == _itemId);
    private Func<Point, Vector2>? _fromScreen;
    private Vector2? _dragFrom;
    private Vector2 _drag;

    /// <summary>A room or a piece was picked (or nothing): the editor beside the plan follows.</summary>
    public event Action<PlanRoom?, PlanItem?>? Picked;
    /// <summary>A piece was dragged: its id and the move, in project space.</summary>
    public event Action<string, Vector2>? Moved;
    /// <summary>R or Delete on a picked piece.</summary>
    public event Action<string, bool>? TurnOrRemove;
    /// <summary>A wall was dragged (T29): the wall, and how far it moved towards its room B (metres).</summary>
    public event Action<PlanWall, float>? WallMoved;
    /// <summary>Delete on a picked doorway.</summary>
    public event Action<PlanDoor>? DoorRemoved;
    /// <summary>Double-click: walk from there (T34), on the storey shown.</summary>
    public event Action<Vector2, int>? WalkHere;
    private (Vector2 At, Vector2 Forward, int Storey)? _walker;
    /// <summary>Someone walking in this building: where, looking which way, on which storey (null: nobody).</summary>
    public (Vector2 At, Vector2 Forward, int Storey)? Walker { get => _walker; set { _walker = value; InvalidateVisual(); } }

    /// <summary>A staircase was dragged (T33): it, and the move in project space.</summary>
    public event Action<PlanStair, Vector2>? StairMoved;
    private int? _stairIndex;
    private bool _stairDrag;
    /// <summary>The staircase picked, if any.</summary>
    public PlanStair? PickedStair => _stairIndex is { } i ? _plan?.Stairs.FirstOrDefault(s => s.Index == i) : null;

    /// <summary>How a staircase may move: a block's slides along its section's front wall only (across the way it
    /// climbs in from it: a courtyard wing's front is the yard wall, D53).</summary>
    private static Vector2 StairDrag(PlanStair s, Vector2 drag)
    {
        if (s.Kind != "dogleg") return drag;
        var along = new Vector2(-s.Up.Y, s.Up.X);
        return along * MathF.Round(Vector2.Dot(drag, along) / 0.05f) * 0.05f;
    }

    /// <summary>Set by the panel: where a dragged piece would land (it may snap to a wall, T31), or null: just moved.</summary>
    public Func<PlanItem, Vector2, bool, Vector2[]?>? Landing { get; set; }
    /// <summary>The last drag was made with Alt held: no snapping.</summary>
    public bool FreeDrag { get; private set; }
    private bool _alt;

    private PlanWall? _wallHover, _wallDrag;
    private float _wallDelta;
    private PlanDoor? _door;
    /// <summary>The doorway picked (clicked), if any.</summary>
    public PlanDoor? PickedDoor => _door;
    private Func<Vector2, Point>? _toScreen;

    public PlanRoom? PickedRoom => _picked;
    public PlanItem? PickedItem => _item;
    public int Storey => _storey;

    /// <summary>Picks a piece by id, now or as soon as a regenerated plan has it (a piece just added).</summary>
    public void Pick(string itemId)
    {
        _pending = itemId;
        Resolve();
        Picked?.Invoke(_picked, _item);
        InvalidateVisual();
    }

    private void Resolve()
    {
        if (_pending == null || _plan?.Furniture.FirstOrDefault(f => f.Id == _pending) is not { } f) return;
        _itemId = f.Id; _roomId = f.Room; _pending = null;
    }

    public FloorPlanView() { Focusable = true; }

    /// <summary>Everforest-ish fills by room kind; anything else gets the last one.</summary>
    private static readonly Dictionary<string, string> Fills = new()
    {
        ["stair"] = "#56635f", ["hall"] = "#4f585e", ["living"] = "#5a6d4f", ["kitchen"] = "#6d6449", ["bedroom"] = "#4d6363",
        ["bathroom"] = "#4b5a6b", ["loggia"] = "#5c5462", ["corridor"] = "#4f585e", ["storage"] = "#4d5248",
        ["office"] = "#556352", ["meeting"] = "#62604a", ["toilet"] = "#4b5a6b",
        ["classroom"] = "#5d6a4c", ["playroom"] = "#6b5f4a", ["garage"] = "#55575a",
        ["shop"] = "#6a5a50", ["backroom"] = "#4d5248",
        ["workshop"] = "#5a5f58", ["warehouse"] = "#5f5a4e", ["changing"] = "#4b5a6b",
        ["nave"] = "#665c48", ["porch"] = "#4f585e", ["sacristy"] = "#5c5462", ["sanctuary"] = "#6e5a3c", ["prayer_hall"] = "#4c6352",
        ["barn"] = "#6b5a3e", ["stable"] = "#5f5a44", ["greenhouse"] = "#4f6b45", ["hut"] = "#6b5f4a", ["ward"] = "#506468",
    };

    public void Show(InteriorPlan? plan, int storey, string? why = null)
    {
        _plan = plan;
        // keep the selection across regenerations (ids are stable); drop what's gone
        if (_roomId != null && _picked == null) _roomId = null;
        if (_itemId != null && _item == null) _itemId = null;
        // a doorway keeps being picked while it is still there (doorways have no ids: its rooms and where it is)
        if (_door is { } d) _door = plan?.Doors.FirstOrDefault(x => x.From == d.From && x.To == d.To && Vector2.Distance(x.Position, d.Position) < 0.05f);
        _wallHover = null;
        if (_stairIndex is { } si && plan?.Stairs.Any(s => s.Index == si) != true) _stairIndex = null;
        Resolve();
        _storey = plan == null ? 0 : Math.Clamp(storey, 0, plan.Levels - 1);
        _message = why ?? "Select a building with an interior (Properties › Interior: generated) to see its plan.";
        InvalidateVisual();
    }

    private static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    private static string Pretty(string kind) => kind switch { "stair" => "staircase", "living" => "living room", "meeting" => "meeting room", "playroom" => "playroom", "backroom" => "back room", "changing" => "changing room", _ => kind.Replace('_', ' ') };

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
        _toScreen = S;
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
        {
            var picked = f.Id == _itemId;
            var quad = picked && _dragFrom != null ? Landing?.Invoke(f, _drag, _alt) ?? f.Quad.Select(q => q + _drag).ToArray() : f.Quad;
            // generated pieces grey, edited green, added from the catalogue blue, the picked one yellow
            dc.DrawGeometry(B(picked ? "#66dbbc7f" : f.Added ? "#557fbbb3" : f.Edited ? "#55a7c080" : "#33d3c6aa"),
                new Pen(B(picked ? "#dbbc7f" : f.Added ? "#7fbbb3" : f.Edited ? "#a7c080" : "#9da9a0"), picked ? 2 : 1), Poly(quad));
            if (picked)
            {
                // which way it faces
                var c = quad.Aggregate(Vector2.Zero, (a, b) => a + b) / 4;
                dc.DrawLine(new Pen(B("#dbbc7f"), 2), S(c), S(c + f.Facing * 0.5f));
            }
        }
        foreach (var d in _plan.Doors.Where(d => d.Storey == _storey))
        {
            // a doorway: a light bar across the wall, as wide as the opening (white when picked)
            var along = new Vector2(-d.Normal.Y, d.Normal.X) * d.Width / 2;
            dc.DrawLine(new Pen(B(ReferenceEquals(d, _door) ? "#fdf6e3" : "#dbbc7f"), Math.Max(ReferenceEquals(d, _door) ? 4 : 2, 0.18 * scale)), S(d.Position - along), S(d.Position + along));
        }
        // staircases: a house's flight with its steps and an arrow up; a block's core outlined (T33)
        foreach (var st in _plan.Stairs.Where(x => x.Storeys.Contains(_storey)))
        {
            var picked = st.Index == _stairIndex;
            var off = picked && _stairDrag ? StairDrag(st, _drag) : Vector2.Zero;
            var q = st.Quad.Select(v => v + off).ToArray();
            var pen = new Pen(B(picked ? "#dbbc7f" : "#a89f87"), picked ? 2 : 1.2);
            dc.DrawGeometry(B(picked ? "#33dbbc7f" : "#22d3c6aa"), pen, Poly(q));
            if (st.Kind == "straight" && st.Steps > 0)
            {
                // the flight rises along Up: one line a step, across it
                var c = q.Aggregate(Vector2.Zero, (a, b) => a + b) / 4;
                var len = q.Max(v => Vector2.Dot(v - c, st.Up)) - q.Min(v => Vector2.Dot(v - c, st.Up));
                var side = new Vector2(-st.Up.Y, st.Up.X);
                var half = q.Max(v => Vector2.Dot(v - c, side));
                for (var k = 1; k < st.Steps; k++)
                {
                    var at = c + st.Up * (-len / 2 + len * k / st.Steps);
                    dc.DrawLine(new Pen(B("#8a7d63"), 1), S(at - side * half), S(at + side * half));
                }
                dc.DrawLine(new Pen(B("#dbbc7f"), 1.5), S(c - st.Up * len * 0.35f), S(c + st.Up * len * 0.35f));
                var tip = c + st.Up * len * 0.35f;
                dc.DrawLine(new Pen(B("#dbbc7f"), 1.5), S(tip), S(tip - st.Up * 0.25f + side * 0.15f));
                dc.DrawLine(new Pen(B("#dbbc7f"), 1.5), S(tip), S(tip - st.Up * 0.25f - side * 0.15f));
            }
        }
        // door leaves the architect's way: the leaf standing open, a quarter circle from where it shuts
        foreach (var sw in _plan.Swings.Where(x => x.Storey == _storey))
        {
            var pen = new Pen(B("#c6b08a"), 1);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(S(sw.Hinge + sw.Closed * sw.Width), false);
                for (var k = 1; k <= 12; k++)
                {
                    var a = k / 12f * MathF.PI / 2;
                    c.LineTo(S(sw.Hinge + Vector2.Normalize(sw.Closed * MathF.Cos(a) + sw.Open * MathF.Sin(a)) * sw.Width));
                }
                c.EndFigure(false);
            }
            dc.DrawGeometry(null, new Pen(B("#8a7d63"), 1, new DashStyle([3, 3], 0)), g);
            dc.DrawLine(new Pen(B("#c6b08a"), 2), S(sw.Hinge), S(sw.Hinge + sw.Open * sw.Width));
        }
        // the wall under the pointer, or being dragged (where it will go)
        if ((_wallDrag ?? _wallHover) is { } hw && hw.Storey == _storey)
        {
            var off = _wallDrag != null ? hw.TowardsB * _wallDelta : Vector2.Zero;
            dc.DrawLine(new Pen(B("#e69875"), 4), S(hw.P0 + off), S(hw.P1 + off));
            if (_wallDrag != null && MathF.Abs(_wallDelta) > 0.001f)
                Text(dc, $"{MathF.Abs(_wallDelta):0.00} m", S((hw.P0 + hw.P1) / 2 + off) + new Point(8, -18), 11.5, "#e69875", 80);
        }
        dc.DrawGeometry(null, new Pen(B("#859289"), 1.5), Poly(pts));
        foreach (var r in rooms)
        {
            var label = r.Name != null ? $"{r.Name}\n{Pretty(r.Kind)} · {r.Area:0.#} m²" : $"{Pretty(r.Kind)}\n{r.Area:0.#} m²";
            var size = Math.Clamp(scale * 0.42, 8.5, 12);
            var ft = Format(label, size, r.Name != null ? "#dbbc7f" : "#d3c6aa");
            var c = S(r.Centre);
            // the room's width on screen (its biggest rectangle, however the building is turned); shrink to fit
            var w = r.Quads.Max(q => q.Max(v => S(v).X) - q.Min(v => S(v).X)) * 0.8;
            if (ft.Width > w) ft = Format(label, Math.Max(7, size * w / ft.Width), r.Name != null ? "#dbbc7f" : "#d3c6aa");
            if (ft.Width <= w * 1.15) dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));
        }

        // the walker (T34): a dot and what it sees
        if (_walker is { } wk && wk.Storey == _storey)
        {
            var f = wk.Forward;
            Vector2 Turn(float deg) { var a = deg * MathF.PI / 180; return new Vector2(f.X * MathF.Cos(a) - f.Y * MathF.Sin(a), f.X * MathF.Sin(a) + f.Y * MathF.Cos(a)); }
            var cone = new StreamGeometry();
            using (var c = cone.Open())
            {
                c.BeginFigure(S(wk.At), true);
                c.LineTo(S(wk.At + Turn(-30) * 1.8f));
                c.LineTo(S(wk.At + Turn(30) * 1.8f));
                c.EndFigure(true);
            }
            dc.DrawGeometry(B("#40e69875"), null, cone);
            dc.DrawEllipse(B("#e69875"), new Pen(B("#2d353b"), 1.5), S(wk.At), Math.Max(4, 0.25 * scale), Math.Max(4, 0.25 * scale));
        }

        // caption, scale bar
        var flats = rooms.Select(r => r.Flat).OfType<string>().Distinct().Count();
        var caption = $"Storey {_storey} of {_plan.Levels}{(_storey == 0 ? " (ground floor)" : "")} · {rooms.Count} rooms{(flats > 0 ? $", {flats} flats" : "")}";
        if (_wallDrag != null) caption += "  ·  moving a wall";
        else if (PickedStair is { } ps) caption += ps.Kind == "dogleg" ? "  ·  the staircase: drag it along its front wall" : "  ·  the stairs: drag them";
        else if (_item != null) caption += $"  ·  {_item.Kind.Replace('_', ' ')}: drag to move, R to turn, Delete to remove";
        else if (_door != null) caption += "  ·  a doorway: Delete removes it";
        else if (_wallHover != null) caption += "  ·  drag the wall to move it";
        else if (_picked != null) caption += $"  ·  {_picked.Name ?? Pretty(_picked.Kind)}, {_picked.Area:0.#} m²{(_picked.Flat != null ? $", flat {string.Join('/', _picked.Flat.Split('/').TakeLast(2))}" : "")}";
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
        Focus();
        if (_plan == null || _fromScreen == null) return;
        var at = _fromScreen(e.GetPosition(this));
        if (e.ClickCount == 2 && _plan.Rooms.Any(r => r.Storey == _storey && r.Quads.Any(q => Tecton.Geometry.Plan.Contains(q, at))))
        {
            // a double-click in a room: walk from there
            _dragFrom = null; _stairDrag = false; _wallDrag = null;
            e.Pointer.Capture(null);
            WalkHere?.Invoke(at, _storey);
            return;
        }
        // furniture first (it sits in rooms), smallest first (a lamp on a table)
        var item = _plan.Furniture.Where(f => f.Storey == _storey && Tecton.Geometry.Plan.Contains(f.Quad, at))
            .OrderBy(f => Tecton.Geometry.Plan.Area(f.Quad)).FirstOrDefault();
        var screen = e.GetPosition(this);
        // a staircase, before the room it stands in (T33)
        var stair = item == null ? _plan.Stairs.Where(s => s.Storeys.Contains(_storey) && Tecton.Geometry.Plan.Contains(s.Quad, at)).OrderBy(s => Tecton.Geometry.Plan.Area(s.Quad)).FirstOrDefault() : null;
        _stairIndex = stair?.Index;
        if (stair != null)
        {
            _itemId = null; _roomId = null; _door = null; _pending = null;
            _stairDrag = true; _dragFrom = at; _drag = Vector2.Zero;
            e.Pointer.Capture(this);
            Picked?.Invoke(null, null);
            InvalidateVisual();
            return;
        }
        // a doorway or a wall, by a few pixels, before the room they border
        _door = item == null ? DoorAt(screen) : null;
        if (item == null && _door == null && WallAt(screen) is { } wall)
        {
            _wallDrag = wall; _wallDelta = 0; _dragFrom = at;
            _itemId = null;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }
        _itemId = item?.Id;
        _pending = null;
        if (_door != null) { _roomId = null; Picked?.Invoke(null, null); InvalidateVisual(); return; }
        _roomId = item == null ? _plan.Rooms.Where(r => r.Storey == _storey).FirstOrDefault(r => r.Quads.Any(q => Tecton.Geometry.Plan.Contains(q, at)))?.Id : item.Room;
        if (item != null) { _dragFrom = at; _drag = Vector2.Zero; e.Pointer.Capture(this); }
        Picked?.Invoke(_picked, _item);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from || _fromScreen == null)
        {
            // which wall the pointer is over (to show it can be dragged)
            var hover = _plan != null && _itemId == null ? WallAt(e.GetPosition(this)) : null;
            if (hover != _wallHover) { _wallHover = hover; Cursor = hover != null ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default; InvalidateVisual(); }
            return;
        }
        if (_wallDrag is { } wd)
        {
            var moved = Vector2.Dot(_fromScreen(e.GetPosition(this)) - from, wd.TowardsB);
            _wallDelta = MathF.Round(moved / 0.05f) * 0.05f;   // 5 cm steps
            InvalidateVisual();
            return;
        }
        _alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var d = _fromScreen(e.GetPosition(this)) - from;
        _drag = new Vector2(MathF.Round(d.X / 0.05f) * 0.05f, MathF.Round(d.Y / 0.05f) * 0.05f);   // 5 cm steps
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (_stairDrag)
        {
            _stairDrag = false;
            var move = PickedStair is { } ps ? StairDrag(ps, _drag) : Vector2.Zero;
            _dragFrom = null; _drag = Vector2.Zero;
            if (PickedStair is { } s2 && move.Length() >= 0.05f) StairMoved?.Invoke(s2, move);
            InvalidateVisual();
            return;
        }
        if (_wallDrag is { } wd)
        {
            var delta = _wallDelta;
            _wallDrag = null; _dragFrom = null; _wallDelta = 0;
            if (MathF.Abs(delta) >= 0.05f) WallMoved?.Invoke(wd, delta);
            InvalidateVisual();
            return;
        }
        FreeDrag = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (_dragFrom != null && _itemId != null && _drag.Length() >= 0.05f) Moved?.Invoke(_itemId, _drag);
        _dragFrom = null;
        _drag = Vector2.Zero;
        InvalidateVisual();
    }

    /// <summary>The doorway within a few pixels of a screen point.</summary>
    private PlanDoor? DoorAt(Point p)
    {
        if (_plan == null || _toScreen == null) return null;
        foreach (var d in _plan.Doors.Where(d => d.Storey == _storey))
        {
            var along = new Vector2(-d.Normal.Y, d.Normal.X) * d.Width / 2;
            if (Distance(p, _toScreen(d.Position - along), _toScreen(d.Position + along)) < 5) return d;
        }
        return null;
    }

    /// <summary>The wall between two rooms within a few pixels of a screen point.</summary>
    private PlanWall? WallAt(Point p)
    {
        if (_plan == null || _toScreen == null) return null;
        return _plan.Walls.Where(w => w.Storey == _storey)
            .Select(w => (w, d: Distance(p, _toScreen(w.P0), _toScreen(w.P1)))).Where(x => x.d < 5).OrderBy(x => x.d).Select(x => x.w).FirstOrDefault();
    }

    private static double Distance(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy;
        var t = l < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l, 0, 1);
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_door != null && e.Key is Key.Delete or Key.Back) { var d = _door; _door = null; DoorRemoved?.Invoke(d); e.Handled = true; return; }
        if (_itemId == null) return;
        if (e.Key == Key.R) { TurnOrRemove?.Invoke(_itemId, false); e.Handled = true; }
        else if (e.Key is Key.Delete or Key.Back) { TurnOrRemove?.Invoke(_itemId, true); _itemId = null; Picked?.Invoke(_picked, null); e.Handled = true; }
    }
}

/// <summary>
/// The floor plan with its editor (DECISIONS T26): pick a room to rename it or make it another kind (it is furnished
/// again for that kind), pick a piece to move, turn or remove it. Every change is one undoable edit of the building's
/// interior settings, made by the window through <see cref="Edit"/>.
/// </summary>
public sealed class FloorPlanPanel : DockPanel
{
    private readonly FloorPlanView _view = new();
    private readonly StackPanel _editor = new() { Width = 230, Margin = new Thickness(10, 6, 4, 6), Spacing = 6 };
    private Tecton.Model.BuildingNode? _building;
    private float _rotation;
    private InteriorPlan? _plan;
    private Func<Vector2, Vector2>? _toBuilding;
    private Tecton.Catalogue.Catalogue? _catalogue;
    private Tecton.Model.Project? _project;
    /// <summary>How near a wall a dropped piece's back must be to snap to it (metres).</summary>
    private const float SnapWithin = 0.4f;

    private Tecton.Catalogue.Item? ItemOf(Tecton.Model.AddedPiece a) => (_catalogue ?? Tecton.Catalogue.Catalogue.For(null)).Find(a.Item);

    /// <summary>Where a dragged added piece would land: moved by the drag, then against a wall if it snaps; its footprint
    /// in project space (null: not an added piece, the view just moves the outline).</summary>
    private Vector2[]? Landing(PlanItem it, Vector2 drag, bool free)
    {
        if (_building is not { } b || _project == null || _plan == null || Added(it.Id) is not { } a || ItemOf(a) is not { } item) return null;
        var copy = new Tecton.Model.AddedPiece { Id = a.Id, Item = a.Item, Storey = a.Storey, Angle = a.Angle,
            Position = a.Position + Tecton.Geometry.Plan.Inverse(new Tecton.Model.Transform { Rotation = _rotation }, drag) };
        if (free || !Interiors.SnapToWall(_project, b, _plan, copy, item, SnapWithin)) return null;
        // the footprint: its centre, front and side in project space
        var toProject = _project.ToProjectSpace(b);
        var c = toProject(copy.Position);
        var th = copy.Angle * MathF.PI / 180;
        var front = toProject(copy.Position + new Vector2(MathF.Sin(th), MathF.Cos(th))) - c;
        var side = new Vector2(-front.Y, front.X);
        float w = item.Width / 2, d = item.Depth / 2;
        return [c + side * w + front * d, c - side * w + front * d, c - side * w - front * d, c + side * w - front * d];
    }

    /// <summary>Set by the window: walk from a spot (project space) on a storey, looking a way (T34).</summary>
    public Action<Vector2, int, Vector2>? WalkFrom { get; set; }

    /// <summary>Someone walking in the shown building (or nobody): the plan marks them.</summary>
    public void ShowWalker((Vector2 At, Vector2 Forward, int Storey)? walker) => _view.Walker = walker;

    /// <summary>Which way to look, starting at a spot in a room: towards its middle, or along its longer side when
    /// standing in the middle already.</summary>
    private Vector2 FaceFrom(Vector2 at, int storey)
    {
        var room = _plan?.Rooms.FirstOrDefault(r => r.Storey == storey && r.Quads.Any(q => Tecton.Geometry.Plan.Contains(q, at)));
        if (room == null || _plan == null) return new Vector2(0, -1);
        var to = room.Centre - at;
        if (to.Length() > 0.6f) return Vector2.Normalize(to);
        var q = room.FrameRects.OrderByDescending(r => (r.Max.X - r.Min.X) * (r.Max.Y - r.Min.Y)).FirstOrDefault();
        return q.Max.X - q.Min.X >= q.Max.Y - q.Min.Y ? _plan.FrameU : _plan.FrameIn;
    }

    /// <summary>Set by the window: edits the building's drawn plan (T29) as one undo step; returns why not, or null.</summary>
    public Func<Tecton.Model.BuildingNode, Func<BadBuilding.Interior.AuthoredPlan, Interiors.PlanContext, string?>, string, string?>? EditPlan { get; set; }
    private string? _refused;

    /// <summary>Set by the window: asks the author for a catalogue item (null when they change their mind).</summary>
    public Func<Tecton.Catalogue.Catalogue, Task<string?>>? ChooseItem { get; set; }

    /// <summary>Set by the window: applies a change to a copy of the building's interior settings as one undo step.</summary>
    public Action<Tecton.Model.BuildingNode, Action<Tecton.Model.InteriorSettings>, string>? Edit { get; set; }

    public FloorPlanPanel()
    {
        SetDock(_editor, Dock.Right);
        Children.Add(new ScrollViewer { Content = _editor, [DockPanel.DockProperty] = Dock.Right });
        Children.Add(_view);
        _view.Picked += (_, _) => BuildEditor();
        _view.Moved += (id, d) =>
        {
            if (_building == null) return;
            // project-space move → the building's own plan (edits stay right when the building turns)
            var local = Tecton.Geometry.Plan.Inverse(new Tecton.Model.Transform { Rotation = _rotation }, d);
            if (Added(id) != null)
            {
                var free = _view.FreeDrag;
                Edit?.Invoke(_building, s =>
                {
                    if (Added(s, id) is not { } a) return;
                    a.Position += local;
                    // a piece that stands against walls goes back to one when it's dropped near it (T31); Alt: as dropped
                    if (!free && _project != null && _plan != null && ItemOf(a) is { } item) Interiors.SnapToWall(_project, _building, _plan, a, item, SnapWithin);
                }, "move furniture");
            }
            else Edit?.Invoke(_building, s => Piece(s, id).Offset += local, "move furniture");
        };
        _view.TurnOrRemove += (id, remove) =>
        {
            if (_building == null) return;
            if (Added(id) != null) { if (remove) RemoveAdded(_building, id); else TurnAdded(_building, id, 90); return; }
            Edit?.Invoke(_building, s => { var p = Piece(s, id); if (remove) p.Removed = true; else p.Turns = (p.Turns + 1) % 4; }, remove ? "remove furniture" : "turn furniture");
        };
        _view.Landing = Landing;
        _view.WalkHere += (at, storey) => WalkFrom?.Invoke(at, storey, FaceFrom(at, storey));
        _view.StairMoved += (s, d) =>
        {
            if (_plan == null) return;
            var by = new Vector2(Vector2.Dot(d, _plan.FrameU), Vector2.Dot(d, _plan.FrameIn));
            Plan(pl => PlanEdits.MoveStairs(pl, s.Index, by), "move the stairs");
        };
        _view.WallMoved += (w, by) => Plan(pl => PlanEdits.MoveWall(pl, w.A, w.B, by), "move a wall");
        _view.DoorRemoved += d => Plan(pl => PlanEdits.RemoveDoor(pl, d.From, d.To, null), "remove a doorway", (pl, ctx) =>
        {
            // the doorway nearest where it was clicked, when two rooms have more than one
            var at = ctx.ToFrame(d.Position);
            var ds = PlanEdits.Find(pl, d.From)?.Storey.Doors.Where(x => x.From == d.From && x.To == d.To || x.From == d.To && x.To == d.From).ToList();
            var near = ds?.MinBy(x => MathF.Abs((x.AlongU ? at.X : at.Y) - x.At));
            return near == null ? "that doorway is gone" : PlanEdits.RemoveDoor(pl, d.From, d.To, near.At);
        });
    }

    /// <summary>A plan edit through the window; a refusal is shown in the editor until the next change.</summary>
    private void Plan(Func<BadBuilding.Interior.AuthoredPlan, string?> edit, string what,
        Func<BadBuilding.Interior.AuthoredPlan, Interiors.PlanContext, string?>? full = null)
    {
        if (_building == null || EditPlan == null) return;
        _refused = EditPlan(_building, full ?? ((pl, _) => edit(pl)), what);
        BuildEditor();
    }

    /// <summary>The piece the author added with this plan id ("added/a3"), in the given (or current) settings.</summary>
    private Tecton.Model.AddedPiece? Added(string id) => _building?.Interior is { } s ? Added(s, id) : null;
    private static Tecton.Model.AddedPiece? Added(Tecton.Model.InteriorSettings s, string id) =>
        id.StartsWith(Interiors.AddedPrefix, StringComparison.Ordinal) ? s.Added.FirstOrDefault(a => a.Id == id[Interiors.AddedPrefix.Length..]) : null;

    private void TurnAdded(Tecton.Model.BuildingNode b, string id, float degrees) =>
        Edit?.Invoke(b, s => { if (Added(s, id) is { } a) a.Angle = ((a.Angle + degrees) % 360 + 360) % 360; }, "turn furniture");

    private void RemoveAdded(Tecton.Model.BuildingNode b, string id) =>
        Edit?.Invoke(b, s => s.Added.RemoveAll(a => Interiors.AddedPrefix + a.Id == id), "remove added furniture");

    /// <summary>Asks for an item and puts it in the middle of the picked room (else the storey's biggest), squared up
    /// with the walls; then picks it, ready to drag.</summary>
    private async Task AddFromCatalogue()
    {
        if (_building is not { } b || _plan is not { } plan || _toBuilding == null || ChooseItem == null) return;
        var catalogue = _catalogue ?? Tecton.Catalogue.Catalogue.For(null);
        if (await ChooseItem(catalogue) is not { } item || _building != b) return;
        var storey = _view.Storey;
        var room = _view.PickedRoom is { } r && r.Storey == storey && r.Kind != "stair" ? r
            : plan.Rooms.Where(x => x.Storey == storey && x.Kind != "stair")
                .OrderBy(x => x.Kind is "hall" or "corridor" ? 1 : 0).ThenByDescending(x => x.Area).FirstOrDefault();   // a proper room before a hall
        var at = room?.Centre ?? plan.Outline.Aggregate(Vector2.Zero, (x, y) => x + y) / Math.Max(1, plan.Outline.Count);
        string? id = null;
        Edit?.Invoke(b, s =>
        {
            var piece = Interiors.NewPiece(s, item, storey, _toBuilding(at), null, plan);
            // things that belong against a wall start against the room's nearest one (T31)
            if (_project != null && ItemOf(piece) is { } it) Interiors.SnapToWall(_project, b, plan, piece, it, null);
            s.Added.Add(piece);
            id = Interiors.AddedPrefix + piece.Id;
        }, "add furniture");
        if (id != null) _view.Pick(id);
    }

    private static Tecton.Model.FurnitureEdit Piece(Tecton.Model.InteriorSettings s, string id)
    {
        var p = s.Furniture.FirstOrDefault(f => f.Id == id);
        if (p == null) s.Furniture.Add(p = new Tecton.Model.FurnitureEdit { Id = id });
        return p;
    }

    private static Tecton.Model.RoomEdit Room(Tecton.Model.InteriorSettings s, string id)
    {
        var r = s.Rooms.FirstOrDefault(x => x.Id == id);
        if (r == null) s.Rooms.Add(r = new Tecton.Model.RoomEdit { Id = id });
        return r;
    }

    public void Show(InteriorPlan? plan, int storey, string? why, Tecton.Model.BuildingNode? building, float rotation,
        Func<Vector2, Vector2>? toBuilding = null, Tecton.Catalogue.Catalogue? catalogue = null, Tecton.Model.Project? project = null)
    {
        _project = project;
        _building = building;
        _rotation = rotation;
        if (!ReferenceEquals(plan, _plan)) _refused = null;   // a new plan: the last refusal is old news
        _plan = plan;
        _toBuilding = toBuilding;
        _catalogue = catalogue;
        _view.Show(plan, storey, why);
        BuildEditor();
    }

    private void BuildEditor()
    {
        _editor.Children.Clear();
        var settings = _building?.Interior;
        _editor.IsVisible = settings != null;
        if (settings == null || _building == null) return;
        var b = _building;
        TextBlock Head(string t) => new() { Text = t, FontWeight = FontWeight.SemiBold, Foreground = PropertiesPanel.Res("GreenBrush"), Margin = new Thickness(0, 4, 0, 0) };
        TextBlock Note(string t) => new() { Text = t, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = PropertiesPanel.Res("GreyBrush") };
        Button Btn(string t, Action a, string? icon = null) { var x = new Button { Content = icon == null ? t : Controls.Icon.With(icon, t, 16), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center }; x.Click += (_, _) => a(); return x; }

        if (_view.PickedItem is { } added && Added(added.Id) is { } piece)
        {
            var cat = (_catalogue ?? Tecton.Catalogue.Catalogue.For(null)).Find(piece.Item);
            _editor.Children.Add(Head(cat?.Name ?? piece.Item));
            _editor.Children.Add(Note($"Added from the catalogue ({piece.Item}{(cat?.NamePl != null ? $", {cat.NamePl}" : "")}). Drag it in the plan{(cat is { AgainstWall: true } ? " (near a wall it snaps to it; hold Alt not to)" : "")}; R turns it, Delete removes it."));
            var turns = new Avalonia.Controls.Primitives.UniformGrid { Columns = 3 };
            turns.Children.Add(Btn("15°", () => TurnAdded(b, added.Id, 15), "turn-left-15"));
            turns.Children.Add(Btn("90°", () => TurnAdded(b, added.Id, 90), "turn-90"));
            turns.Children.Add(Btn("15°", () => TurnAdded(b, added.Id, -15), "turn-right-15"));
            _editor.Children.Add(turns);
            if (cat is { AgainstWall: true })
                _editor.Children.Add(Btn("Against the wall", () => Edit?.Invoke(b, s =>
                {
                    if (Added(s, added.Id) is { } a && _project != null && _plan != null) Interiors.SnapToWall(_project, b, _plan, a, cat, null);
                }, "put furniture against the wall"), "against-wall"));
            _editor.Children.Add(Btn("Remove", () => RemoveAdded(b, added.Id), "remove"));
        }
        else if (_view.PickedItem is { } item)
        {
            _editor.Children.Add(Head(item.Kind.Replace('_', ' ')));
            _editor.Children.Add(Note("Drag it in the plan. R turns it, Delete removes it."));
            var row = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
            row.Children.Add(Btn("Turn", () => Edit?.Invoke(b, s => Piece(s, item.Id).Turns = (Piece(s, item.Id).Turns + 1) % 4, "turn furniture"), "turn-90"));
            row.Children.Add(Btn("Remove", () => Edit?.Invoke(b, s => Piece(s, item.Id).Removed = true, "remove furniture"), "remove"));
            _editor.Children.Add(row);
            if (settings.Furniture.Any(f => f.Id == item.Id))
                _editor.Children.Add(Btn("Put it back as generated", () => Edit?.Invoke(b, s => s.Furniture.RemoveAll(f => f.Id == item.Id), "reset furniture"), "put-back"));
        }
        else if (_view.PickedStair is { } stairs)
        {
            _editor.Children.Add(Head(stairs.Kind == "dogleg" ? "Staircase" : "Stairs"));
            _editor.Children.Add(Note(stairs.Kind == "dogleg"
                ? "Drag it along its front wall: its walls move with it on every storey. It stays behind its door from the street (or the yard)."
                : "Drag the flight anywhere in its room: it moves on every storey and keeps its back to the nearer wall."));
            if (stairs.Kind == "straight")
            {
                var row = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
                row.Children.Add(Btn("Turn round", () => Plan(pl => PlanEdits.TurnStairs(pl, stairs.Index), "turn the stairs round"), "stairs-turn-round"));
                row.Children.Add(Btn("Quarter turn", () => Plan(pl => PlanEdits.QuarterTurn(pl, stairs.Index), "turn the stairs a quarter"), "stairs-quarter-turn"));
                _editor.Children.Add(row);
            }
        }
        else if (_view.PickedDoor is { } door)
        {
            _editor.Children.Add(Head("Doorway"));
            string NameOf(string id) => _plan?.Rooms.FirstOrDefault(r => r.Id == id) is { } r ? r.Name ?? Pretty(r.Kind) : id;
            _editor.Children.Add(Note($"Between the {NameOf(door.From)} and the {NameOf(door.To)}, {door.Width:0.0} m wide. Delete removes it."));
            _editor.Children.Add(Btn("Remove doorway", () => Plan(pl => PlanEdits.RemoveDoor(pl, door.From, door.To, null), "remove a doorway"), "remove-doorway"));
            // the leaf (T30): one swings in this doorway if a swing starts at its ends
            var along = new Vector2(-door.Normal.Y, door.Normal.X) * door.Width / 2;
            var hasLeaf = _plan?.Swings.Any(s => s.Storey == door.Storey && !s.Front && MathF.Min(Vector2.Distance(s.Hinge, door.Position + along), Vector2.Distance(s.Hinge, door.Position - along)) < 0.3f) == true;
            var row = new Avalonia.Controls.Primitives.UniformGrid { Columns = 1 };
            row.Children.Add(Btn(hasLeaf ? "Open doorway (no door)" : "Put a door in it", () => Plan(null!, hasLeaf ? "take the door out" : "put a door in",
                (pl, ctx) => PlanEdits.SetLeaf(pl, door.From, door.To, ctx.ToFrame(door.Position), !hasLeaf)), "door"));
            if (hasLeaf)
                row.Children.Add(Btn("Swing into the other room", () => Plan(null!, "swing a door the other way",
                    (pl, ctx) => PlanEdits.SwapSwing(pl, door.From, door.To, ctx.ToFrame(door.Position))), "door-swing"));
            _editor.Children.Add(row);
        }
        else if (_view.PickedRoom is { } room && room.Kind != "stair")
        {
            _editor.Children.Add(Head(room.Name ?? Pretty(room.Kind)));
            var name = new TextBox { Text = room.Name ?? "", PlaceholderText = "a name (optional)" };
            void SetName() { var t = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim(); if (t != room.Name) Edit?.Invoke(b, s => { Room(s, room.Id).Name = t; Tidy(s); }, "rename a room"); }
            name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SetName(); e.Handled = true; } };
            name.LostFocus += (_, _) => SetName();
            _editor.Children.Add(name);
            var kinds = Interiors.FurnishedKinds.Concat([room.Kind]).Distinct().ToList();
            var kind = new ComboBox { ItemsSource = kinds, SelectedItem = room.Kind, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            kind.SelectionChanged += (_, _) =>
            {
                if (kind.SelectedItem is string k && k != room.Kind)
                    Edit?.Invoke(b, s => { Room(s, room.Id).Kind = k == room.GeneratedKind ? null : k; Tidy(s); }, $"make a room a {Pretty(k)}");
            };
            _editor.Children.Add(kind);
            _editor.Children.Add(Note(room.GeneratedKind != null ? $"Planned as a {Pretty(room.GeneratedKind)}. Changing the kind furnishes it again." : "Changing the kind furnishes the room again for it."));
            if (settings.Rooms.Any(r => r.Id == room.Id))
                _editor.Children.Add(Btn("Room as generated", () => Edit?.Invoke(b, s => s.Rooms.RemoveAll(r => r.Id == room.Id), "reset a room"), "put-back"));
            if (WalkFrom != null)
                _editor.Children.Add(Btn("Walk from here", () => WalkFrom(room.Centre, room.Storey, FaceFrom(room.Centre, room.Storey)), "walk-here"));
            if (_plan != null && EditPlan != null) AddWallTools(room);
        }
        else _editor.Children.Add(Note("Click a room to rename it or change its kind; click a piece of furniture to move, turn or remove it. Double-click to walk from there."));

        if (_refused != null)
            _editor.Children.Add(new TextBlock { Text = "Can't: " + _refused, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = PropertiesPanel.Res("RedBrush"), Margin = new Thickness(0, 4, 0, 0) });
        if (_plan is { Drawn: true })
        {
            _editor.Children.Add(Note("These rooms follow your drawn plan."));
            _editor.Children.Add(Btn("Back to the generated rooms", () => Edit?.Invoke(b, s => { s.Mode = Tecton.Model.InteriorMode.Generated; s.Plan = null; }, "go back to the generated rooms"), "reset-plan"));
        }
        else if (_plan != null && EditPlan != null && _view.PickedRoom == null && _view.PickedItem == null && _view.PickedDoor == null)
            _editor.Children.Add(Note("Drag a wall between two rooms to move it."));

        if (_plan != null && ChooseItem != null)
        {
            var add = Btn("Add furniture…", () => _ = AddFromCatalogue(), "add-furniture");
            add.Classes.Add("accent");
            add.Margin = new Thickness(0, 6, 0, 0);
            _editor.Children.Add(add);
        }

        var edits = settings.Rooms.Count + settings.Furniture.Count + settings.Added.Count;
        _editor.Children.Add(new Border { Height = 1, Background = PropertiesPanel.Res("Bg3Brush"), Margin = new Thickness(0, 6) });
        _editor.Children.Add(Note(edits == 0 ? "No edits: the plan is as generated."
            : $"{settings.Rooms.Count} room edit(s), {settings.Furniture.Count} furniture edit(s){(settings.Added.Count > 0 ? $", {settings.Added.Count} added piece(s)" : "")}."));
        var removed = settings.Furniture.Count(f => f.Removed);
        if (removed > 0) _editor.Children.Add(Btn($"Bring back {removed} removed piece(s)", () => Edit?.Invoke(b, s => { foreach (var f in s.Furniture) f.Removed = false; Tidy(s); }, "restore furniture"), "put-back"));
        if (edits > 0) _editor.Children.Add(Btn("Reset plan edits", () => Edit?.Invoke(b, s => { s.Rooms.Clear(); s.Furniture.Clear(); s.Added.Clear(); }, "reset the floor plan"), "reset-plan"));
    }

    /// <summary>The walls of a picked room (T29): split it, merge it with a neighbour, a doorway to a neighbour.</summary>
    private void AddWallTools(PlanRoom room)
    {
        var neighbours = _plan!.Walls.Where(w => w.Storey == room.Storey && (w.A == room.Id || w.B == room.Id))
            .Select(w => w.A == room.Id ? w.B : w.A).Distinct()
            .Select(id => _plan.Rooms.First(r => r.Id == id)).Where(r => r.Kind != "stair").ToList();
        string Label(PlanRoom r) => $"{r.Name ?? Pretty(r.Kind)} ({r.Area:0.#} m²)";
        Button Btn(string t, Action a, string? icon = null) { var x = new Button { Content = icon == null ? t : Controls.Icon.With(icon, t, 16), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center }; x.Click += (_, _) => a(); return x; }
        _editor.Children.Add(new TextBlock { Text = "Walls", FontWeight = FontWeight.SemiBold, Foreground = PropertiesPanel.Res("GreenBrush"), Margin = new Thickness(0, 8, 0, 0) });
        var split = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
        // across the longer side first: two squarer rooms
        var across = Btn("Split", () => Split(room, longer: true), "split-across");
        var along = Btn("Split", () => Split(room, longer: false), "split-along");
        ToolTip.SetTip(across, "Split across its longer side: two squarer rooms");
        ToolTip.SetTip(along, "Split along its longer side: two long rooms");
        split.Children.Add(across);
        split.Children.Add(along);
        _editor.Children.Add(split);
        if (neighbours.Count == 0) return;
        ComboBox Pick() => new() { ItemsSource = neighbours.Select(Label).ToList(), SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var with = Pick();
        _editor.Children.Add(with);
        var row = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
        PlanRoom Other() => neighbours[Math.Max(0, with.SelectedIndex)];
        row.Children.Add(Btn("Merge", () => Plan(pl => PlanEdits.Merge(pl, room.Id, Other().Id), "merge two rooms"), "merge"));
        row.Children.Add(Btn("Doorway", () => Plan(pl => PlanEdits.AddDoor(pl, room.Id, Other().Id, null), "add a doorway"), "add-doorway"));
        _editor.Children.Add(row);
    }

    private void Split(PlanRoom room, bool longer)
    {
        if (_building == null || EditPlan == null) return;
        _refused = EditPlan(_building, (pl, ctx) =>
        {
            var q = PlanEdits.Find(pl, room.Id)?.Room.Rects.OrderByDescending(x => (x.U1 - x.U0) * (x.V1 - x.V0)).FirstOrDefault();
            if (q == null) return "that room is gone";
            var deep = q.V1 - q.V0 > q.U1 - q.U0;
            return PlanEdits.Split(pl, room.Id, alongU: deep == longer, 0.5f, ctx.Ways, out _);
        }, "split a room");
        BuildEditor();
    }

    /// <summary>Edits that change nothing are dropped, so "as generated" really is.</summary>
    private static void Tidy(Tecton.Model.InteriorSettings s)
    {
        s.Rooms.RemoveAll(r => r.Kind == null && r.Name == null);
        s.Furniture.RemoveAll(f => f.Offset == Vector2.Zero && f.Turns == 0 && !f.Removed);
    }

    private static string Pretty(string kind) => kind switch { "stair" => "staircase", "living" => "living room", "meeting" => "meeting room", "playroom" => "playroom", "backroom" => "back room", "changing" => "changing room", _ => kind.Replace('_', ' ') };
}
