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
    };

    public void Show(InteriorPlan? plan, int storey, string? why = null)
    {
        _plan = plan;
        // keep the selection across regenerations (ids are stable); drop what's gone
        if (_roomId != null && _picked == null) _roomId = null;
        if (_itemId != null && _item == null) _itemId = null;
        Resolve();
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
        {
            var picked = f.Id == _itemId;
            var quad = picked && _dragFrom != null ? f.Quad.Select(q => q + _drag).ToArray() : f.Quad;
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
            // a doorway: a light bar across the wall, as wide as the opening
            var along = new Vector2(-d.Normal.Y, d.Normal.X) * d.Width / 2;
            dc.DrawLine(new Pen(B("#dbbc7f"), Math.Max(2, 0.18 * scale)), S(d.Position - along), S(d.Position + along));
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

        // caption, scale bar
        var flats = rooms.Select(r => r.Flat).OfType<string>().Distinct().Count();
        var caption = $"Storey {_storey} of {_plan.Levels}{(_storey == 0 ? " (ground floor)" : "")} · {rooms.Count} rooms{(flats > 0 ? $", {flats} flats" : "")}";
        if (_item != null) caption += $"  ·  {_item.Kind.Replace('_', ' ')}: drag to move, R to turn, Delete to remove";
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
        // furniture first (it sits in rooms), smallest first (a lamp on a table)
        var item = _plan.Furniture.Where(f => f.Storey == _storey && Tecton.Geometry.Plan.Contains(f.Quad, at))
            .OrderBy(f => Tecton.Geometry.Plan.Area(f.Quad)).FirstOrDefault();
        _itemId = item?.Id;
        _pending = null;
        _roomId = item == null ? _plan.Rooms.Where(r => r.Storey == _storey).FirstOrDefault(r => r.Quads.Any(q => Tecton.Geometry.Plan.Contains(q, at)))?.Id : item.Room;
        if (item != null) { _dragFrom = at; _drag = Vector2.Zero; e.Pointer.Capture(this); }
        Picked?.Invoke(_picked, _item);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from || _fromScreen == null) return;
        var d = _fromScreen(e.GetPosition(this)) - from;
        _drag = new Vector2(MathF.Round(d.X / 0.05f) * 0.05f, MathF.Round(d.Y / 0.05f) * 0.05f);   // 5 cm steps
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (_dragFrom != null && _itemId != null && _drag.Length() >= 0.05f) Moved?.Invoke(_itemId, _drag);
        _dragFrom = null;
        _drag = Vector2.Zero;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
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
            if (Added(id) != null) Edit?.Invoke(_building, s => { if (Added(s, id) is { } a) a.Position += local; }, "move furniture");
            else Edit?.Invoke(_building, s => Piece(s, id).Offset += local, "move furniture");
        };
        _view.TurnOrRemove += (id, remove) =>
        {
            if (_building == null) return;
            if (Added(id) != null) { if (remove) RemoveAdded(_building, id); else TurnAdded(_building, id, 90); return; }
            Edit?.Invoke(_building, s => { var p = Piece(s, id); if (remove) p.Removed = true; else p.Turns = (p.Turns + 1) % 4; }, remove ? "remove furniture" : "turn furniture");
        };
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
        Func<Vector2, Vector2>? toBuilding = null, Tecton.Catalogue.Catalogue? catalogue = null)
    {
        _building = building;
        _rotation = rotation;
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
        Button Btn(string t, Action a) { var x = new Button { Content = t, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center }; x.Click += (_, _) => a(); return x; }

        if (_view.PickedItem is { } added && Added(added.Id) is { } piece)
        {
            var cat = (_catalogue ?? Tecton.Catalogue.Catalogue.For(null)).Find(piece.Item);
            _editor.Children.Add(Head(cat?.Name ?? piece.Item));
            _editor.Children.Add(Note($"Added from the catalogue ({piece.Item}{(cat?.NamePl != null ? $", {cat.NamePl}" : "")}). Drag it in the plan; R turns it, Delete removes it."));
            var turns = new Avalonia.Controls.Primitives.UniformGrid { Columns = 3 };
            turns.Children.Add(Btn("↺ 15°", () => TurnAdded(b, added.Id, 15)));
            turns.Children.Add(Btn("⟲ 90°", () => TurnAdded(b, added.Id, 90)));
            turns.Children.Add(Btn("↻ 15°", () => TurnAdded(b, added.Id, -15)));
            _editor.Children.Add(turns);
            _editor.Children.Add(Btn("✕ Remove", () => RemoveAdded(b, added.Id)));
        }
        else if (_view.PickedItem is { } item)
        {
            _editor.Children.Add(Head(item.Kind.Replace('_', ' ')));
            _editor.Children.Add(Note("Drag it in the plan. R turns it, Delete removes it."));
            var row = new Avalonia.Controls.Primitives.UniformGrid { Columns = 2 };
            row.Children.Add(Btn("⟲ Turn", () => Edit?.Invoke(b, s => Piece(s, item.Id).Turns = (Piece(s, item.Id).Turns + 1) % 4, "turn furniture")));
            row.Children.Add(Btn("✕ Remove", () => Edit?.Invoke(b, s => Piece(s, item.Id).Removed = true, "remove furniture")));
            _editor.Children.Add(row);
            if (settings.Furniture.Any(f => f.Id == item.Id))
                _editor.Children.Add(Btn("Put it back as generated", () => Edit?.Invoke(b, s => s.Furniture.RemoveAll(f => f.Id == item.Id), "reset furniture")));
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
                _editor.Children.Add(Btn("Room as generated", () => Edit?.Invoke(b, s => s.Rooms.RemoveAll(r => r.Id == room.Id), "reset a room")));
        }
        else _editor.Children.Add(Note("Click a room to rename it or change its kind; click a piece of furniture to move, turn or remove it."));

        if (_plan != null && ChooseItem != null)
        {
            var add = Btn("＋ Add furniture…", () => _ = AddFromCatalogue());
            add.Classes.Add("accent");
            add.Margin = new Thickness(0, 6, 0, 0);
            _editor.Children.Add(add);
        }

        var edits = settings.Rooms.Count + settings.Furniture.Count + settings.Added.Count;
        _editor.Children.Add(new Border { Height = 1, Background = PropertiesPanel.Res("Bg3Brush"), Margin = new Thickness(0, 6) });
        _editor.Children.Add(Note(edits == 0 ? "No edits: the plan is as generated."
            : $"{settings.Rooms.Count} room edit(s), {settings.Furniture.Count} furniture edit(s){(settings.Added.Count > 0 ? $", {settings.Added.Count} added piece(s)" : "")}."));
        var removed = settings.Furniture.Count(f => f.Removed);
        if (removed > 0) _editor.Children.Add(Btn($"Bring back {removed} removed piece(s)", () => Edit?.Invoke(b, s => { foreach (var f in s.Furniture) f.Removed = false; Tidy(s); }, "restore furniture")));
        if (edits > 0) _editor.Children.Add(Btn("Reset plan edits", () => Edit?.Invoke(b, s => { s.Rooms.Clear(); s.Furniture.Clear(); s.Added.Clear(); }, "reset the floor plan")));
    }

    /// <summary>Edits that change nothing are dropped, so "as generated" really is.</summary>
    private static void Tidy(Tecton.Model.InteriorSettings s)
    {
        s.Rooms.RemoveAll(r => r.Kind == null && r.Name == null);
        s.Furniture.RemoveAll(f => f.Offset == Vector2.Zero && f.Turns == 0 && !f.Removed);
    }

    private static string Pretty(string kind) => kind switch { "stair" => "staircase", "living" => "living room", _ => kind.Replace('_', ' ') };
}
