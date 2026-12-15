using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tecton.Model;
using Tecton.Procedural;
using Tecton.Serialization;

namespace Tecton.App.Viewport;

public enum Tool { Select, DrawFootprint }

/// <summary>
/// The 3D view: generates the project's buildings in the background, draws them, and turns the mouse into camera
/// moves, picks and footprint drawing. Left drag orbits, right or middle drag pans, the wheel zooms; F frames the
/// selection. In the footprint tool, clicks place corners (snapped to the grid, to existing corners, and with Shift
/// to 15° steps), and clicking the first corner, double-clicking or Enter closes the outline.
/// </summary>
public sealed class ViewportControl : Panel
{
    private readonly GlViewport _gl = new() { IsHitTestVisible = false };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _label = new() { Background = new SolidColorBrush(Color.Parse("#e6232a2e")), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3), IsVisible = false };
    private readonly TextBlock _labelText = new() { Foreground = new SolidColorBrush(Color.Parse("#d3c6aa")), FontSize = 12 };
    private readonly TextBlock _hint = new() { Foreground = new SolidColorBrush(Color.Parse("#9da9a0")), FontSize = 12, Margin = new Thickness(12, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };

    private Project? _project;
    private string? _selected;
    private readonly Dictionary<string, SceneMesh> _cache = [];
    private int _generation;
    private Point _press, _last;
    private bool _dragging;
    private PointerUpdateKind _button;
    private readonly List<Vector2> _draft = [];
    private Vector2? _cursor;
    private bool _cursorClosing;

    public Tool Tool { get; private set; }
    public float GridStep { get; set; } = 0.5f;
    public bool Snap { get; set; } = true;
    public Camera Camera => _gl.Camera;
    public string? GlInfo => _gl.GlInfo;
    public IReadOnlyDictionary<string, SceneMesh> Meshes => _cache;
    public bool Busy { get; private set; }

    /// <summary>A building (or nothing) was clicked.</summary>
    public event Action<string?>? Picked;
    /// <summary>A footprint was drawn: its corners in project space.</summary>
    public event Action<List<Vector2>>? FootprintDrawn;
    /// <summary>Generation started or finished, or the tool changed: the status bar refreshes.</summary>
    public event Action? StatusChanged;

    public ViewportControl()
    {
        Focusable = true;
        Background = Brushes.Transparent;   // so the panel gets the pointer everywhere
        ClipToBounds = true;
        _label.Child = _labelText;
        _overlay.Children.Add(_label);
        Children.Add(_gl);
        Children.Add(_overlay);
        Children.Add(_hint);
        Children.Add(_noGl);
        UpdateHint();
        // If OpenGL never comes up, say so instead of showing an empty panel.
        DispatcherTimer.RunOnce(() =>
        {
            if (_gl.GlInfo != null && _gl.Error == null) return;
            _noGl.Text = _gl.Error != null
                ? $"The 3D view couldn't start its renderer:\n{_gl.Error}"
                : "The 3D view needs OpenGL, and this computer didn't offer it.\nUpdate the graphics driver, or on a machine without a GPU start Tecton with TECTON_SOFTWARE_GL=1.";
            _noGl.IsVisible = true;
        }, TimeSpan.FromSeconds(3));
    }

    private readonly TextBlock _noGl = new()
    {
        IsVisible = false, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(40),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(Color.Parse("#e69875")),
    };

    // ----- scene -----

    /// <summary>Brings the view up to date with the project: regenerates only buildings whose inputs changed.</summary>
    public void Refresh(Project project, string? selected)
    {
        _project = project;
        _selected = selected;
        var wanted = new Dictionary<string, string>();
        foreach (var b in Procedural.Bridge.Buildings(project))
            if (b.Footprint.Outer.Count >= 3) wanted[b.Id] = Scene.Key(project, b);
        foreach (var id in _cache.Keys.Where(k => !wanted.ContainsKey(k)).ToList()) _cache.Remove(id);
        var stale = wanted.Where(kv => !_cache.TryGetValue(kv.Key, out var m) || m.Key != kv.Value).ToList();
        Publish();
        if (stale.Count == 0) { Busy = false; StatusChanged?.Invoke(); return; }

        // Generate from a snapshot, off the UI thread; a newer refresh makes older results stale.
        var gen = ++_generation;
        var snapshot = ProjectFile.FromJson(ProjectFile.ToJson(project));
        Busy = true;
        StatusChanged?.Invoke();
        Task.Run(() =>
        {
            var built = new List<SceneMesh>();
            foreach (var (id, key) in stale)
                if (snapshot.Find(id) is BuildingNode b)
                {
                    SceneMesh m;
                    try { m = Scene.Build(snapshot, b, key); }
                    catch (Exception e) { m = new SceneMesh { NodeId = id, Key = key, Vertices = [], Summary = "generator crashed: " + e.Message, Issues = [new(Validation.Severity.Error, "generate.crashed", id, e.Message)] }; }
                    built.Add(m);
                }
            Dispatcher.UIThread.Post(() =>
            {
                if (gen != _generation) return;
                foreach (var m in built) _cache[m.NodeId] = m;
                Busy = false;
                Publish();
                StatusChanged?.Invoke();
            });
        });
    }

    public void SetSelection(string? id)
    {
        _selected = id;
        Publish();
    }

    private void Publish()
    {
        _gl.SetMeshes(_cache.Values.ToList());
        _gl.SetHighlight(Highlighted());
        RebuildLines();
    }

    private IEnumerable<string> Highlighted()
    {
        if (_project == null || _selected == null || _project.Find(_selected) is not { } n) return [];
        return new Project { Nodes = [n] }.Walk().Select(e => e.Node.Id);
    }

    // ----- camera -----

    public void FrameAll()
    {
        if (_cache.Count == 0) { Camera.Target = new(0, 4, 0); Camera.Distance = 90; }
        else Camera.Frame(_cache.Values.Where(m => m.Vertices.Length > 0).Select(m => m.Min).DefaultIfEmpty().Aggregate(Vector3.Min),
                          _cache.Values.Where(m => m.Vertices.Length > 0).Select(m => m.Max).DefaultIfEmpty().Aggregate(Vector3.Max));
        RebuildLines();
        _gl.Redraw();
    }

    public void FrameSelection()
    {
        var ids = Highlighted().ToHashSet();
        var ms = _cache.Values.Where(m => ids.Contains(m.NodeId) && m.Vertices.Length > 0).ToList();
        if (ms.Count == 0) { FrameAll(); return; }
        Camera.Frame(ms.Select(m => m.Min).Aggregate(Vector3.Min), ms.Select(m => m.Max).Aggregate(Vector3.Max));
        RebuildLines();
        _gl.Redraw();
    }

    public void SetTopView(bool top)
    {
        Camera.Pitch = top ? 90 : 30;
        Camera.Orthographic = top;
        if (top) Camera.Yaw = 0;
        RebuildLines();
        _gl.Redraw();
    }

    public void SetOrthographic(bool on) { Camera.Orthographic = on; _gl.Redraw(); }

    // ----- tools -----

    public void SetTool(Tool t)
    {
        Tool = t;
        _draft.Clear();
        _cursor = null;
        _label.IsVisible = false;
        Cursor = t == Tool.DrawFootprint ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        UpdateHint();
        RebuildLines();
        StatusChanged?.Invoke();
    }

    private void UpdateHint() => _hint.Text = Tool switch
    {
        Tool.DrawFootprint => _draft.Count == 0
            ? "Footprint: click to place the first corner · Shift: 15° steps · Esc: cancel"
            : "Click to add corners · click the first corner, double-click or Enter to finish · Backspace: undo corner · Esc: cancel",
        _ => "Left drag: orbit · right drag: pan · wheel: zoom · click: select · F: frame selection",
    };

    private void Finish()
    {
        if (_draft.Count >= 3)
        {
            var pts = _draft.ToList();
            SetTool(Tool.Select);
            FootprintDrawn?.Invoke(pts);
        }
    }

    // ----- input -----

    private (Vector3 O, Vector3 D) RayAt(Point p)
    {
        var w = (float)Math.Max(1, Bounds.Width); var h = (float)Math.Max(1, Bounds.Height);
        return Camera.Ray((float)(p.X / w), (float)(p.Y / h), w / h);
    }

    private static Vector2? Ground((Vector3 O, Vector3 D) r, float y = 0)
    {
        if (MathF.Abs(r.D.Y) < 1e-6f) return null;
        var t = (y - r.O.Y) / r.D.Y;
        if (t < 0) return null;
        var p = r.O + r.D * t;
        return new Vector2(p.X, p.Z);
    }

    /// <summary>The snapped plan point under the mouse, and whether it closes the outline.</summary>
    private (Vector2 P, bool Closing)? SnapAt(Point screen, bool angle)
    {
        if (Ground(RayAt(screen)) is not { } p) return null;
        var radius = MathF.Max(0.3f, Camera.Distance * 0.012f);
        if (_draft.Count >= 3 && Vector2.Distance(p, _draft[0]) < radius) return (_draft[0], true);
        if (angle && _draft.Count > 0)
        {
            var from = _draft[^1];
            var d = p - from;
            var a = MathF.Round(MathF.Atan2(d.Y, d.X) / (MathF.PI / 12)) * (MathF.PI / 12);
            var len = d.Length();
            if (Snap) len = MathF.Max(GridStep, MathF.Round(len / GridStep) * GridStep);
            return (from + new Vector2(MathF.Cos(a), MathF.Sin(a)) * len, false);
        }
        if (_project != null)
        {
            Vector2? best = null; var bestD = radius;
            foreach (var (n, _) in _project.Walk())
                if (n is BuildingNode b)
                    foreach (var q in b.Footprint.Outer.Select(_project.ToProjectSpace(b)))
                        if (Vector2.Distance(q, p) < bestD) { best = q; bestD = Vector2.Distance(q, p); }
            if (best is { } v) return (v, false);
        }
        if (Snap) p = new Vector2(MathF.Round(p.X / GridStep) * GridStep, MathF.Round(p.Y / GridStep) * GridStep);
        return (p, false);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetCurrentPoint(this);
        _press = _last = pt.Position;
        _button = pt.Properties.PointerUpdateKind;
        _dragging = false;
        e.Pointer.Capture(this);
        if (Tool == Tool.DrawFootprint && _button == PointerUpdateKind.LeftButtonPressed)
        {
            if (e.ClickCount == 2) { Finish(); e.Handled = true; return; }
            if (SnapAt(pt.Position, e.KeyModifiers.HasFlag(KeyModifiers.Shift)) is { } s)
            {
                if (s.Closing) { Finish(); e.Handled = true; return; }
                if (_draft.Count == 0 || Vector2.Distance(_draft[^1], s.P) > 0.01f) _draft.Add(s.P);
                UpdateHint();
                RebuildLines();
            }
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var delta = p - _last;
        _last = p;
        if (e.Pointer.Captured == this && (Math.Abs(p.X - _press.X) + Math.Abs(p.Y - _press.Y) > 3)) _dragging = true;
        var w = (float)Math.Max(1, Bounds.Width); var h = (float)Math.Max(1, Bounds.Height);
        if (_dragging && e.Pointer.Captured == this)
        {
            var leftDrag = _button == PointerUpdateKind.LeftButtonPressed && Tool == Tool.Select;
            if (leftDrag && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && !Camera.Orthographic) Camera.Orbit(-(float)delta.X * 0.4f, (float)delta.Y * 0.3f);
            else if (_button is PointerUpdateKind.RightButtonPressed or PointerUpdateKind.MiddleButtonPressed || leftDrag)
                Camera.Pan((float)delta.X / w, (float)delta.Y / h, w / h);
            RebuildLines();
            _gl.Redraw();
        }
        if (Tool == Tool.DrawFootprint && SnapAt(p, e.KeyModifiers.HasFlag(KeyModifiers.Shift)) is { } s)
        {
            _cursor = s.P;
            _cursorClosing = s.Closing;
            if (_draft.Count > 0)
            {
                var len = Vector2.Distance(_draft[^1], s.P);
                var d = s.P - _draft[^1];
                var ang = (MathF.Atan2(-d.Y, d.X) * 180 / MathF.PI + 360) % 360;   // compass-free: 0° east, counter-clockwise
                _labelText.Text = s.Closing ? "close outline" : string.Create(CultureInfo.InvariantCulture, $"{len:0.00} m  ·  {ang:0}°");
            }
            else _labelText.Text = string.Create(CultureInfo.InvariantCulture, $"{s.P.X:0.##}, {s.P.Y:0.##}");
            _label.IsVisible = true;
            Canvas.SetLeft(_label, p.X + 16);
            Canvas.SetTop(_label, p.Y + 14);
            RebuildLines();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (!_dragging && Tool == Tool.Select && _button == PointerUpdateKind.LeftButtonPressed)
            Picked?.Invoke(Pick(e.GetPosition(this)));
        _dragging = false;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Camera.Zoom(MathF.Pow(0.88f, (float)e.Delta.Y));
        RebuildLines();
        _gl.Redraw();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _label.IsVisible = false;
        _cursor = null;
        RebuildLines();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Tool == Tool.DrawFootprint)
        {
            switch (e.Key)
            {
                case Key.Escape: SetTool(Tool.Select); e.Handled = true; return;
                case Key.Enter: Finish(); e.Handled = true; return;
                case Key.Back when _draft.Count > 0: _draft.RemoveAt(_draft.Count - 1); UpdateHint(); RebuildLines(); e.Handled = true; return;
            }
        }
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.None) { FrameSelection(); e.Handled = true; }
    }

    /// <summary>The nearest building under a screen point (ray against its triangles).</summary>
    public string? Pick(Point p)
    {
        var (o, d) = RayAt(p);
        string? best = null; var bestT = float.MaxValue;
        foreach (var m in _cache.Values)
        {
            if (m.Vertices.Length == 0 || !HitsBox(o, d, m.Min, m.Max)) continue;
            var v = m.Vertices;
            for (var i = 0; i + 26 < v.Length; i += 27)
            {
                var t = RayTriangle(o, d, new(v[i], v[i + 1], v[i + 2]), new(v[i + 9], v[i + 10], v[i + 11]), new(v[i + 18], v[i + 19], v[i + 20]));
                if (t > 0 && t < bestT) { bestT = t; best = m.NodeId; }
            }
        }
        return best;
    }

    private static bool HitsBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max)
    {
        float t0 = 0, t1 = float.MaxValue;
        for (var a = 0; a < 3; a++)
        {
            var inv = 1 / d[a];
            var tn = (min[a] - o[a]) * inv; var tf = (max[a] - o[a]) * inv;
            if (tn > tf) (tn, tf) = (tf, tn);
            t0 = MathF.Max(t0, tn); t1 = MathF.Min(t1, tf);
            if (t0 > t1) return false;
        }
        return true;
    }

    private static float RayTriangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a; var e2 = c - a;
        var pv = Vector3.Cross(d, e2);
        var det = Vector3.Dot(e1, pv);
        if (MathF.Abs(det) < 1e-9f) return -1;
        var inv = 1 / det;
        var tv = o - a;
        var u = Vector3.Dot(tv, pv) * inv;
        if (u < 0 || u > 1) return -1;
        var qv = Vector3.Cross(tv, e1);
        var v = Vector3.Dot(d, qv) * inv;
        if (v < 0 || u + v > 1) return -1;
        return Vector3.Dot(e2, qv) * inv;
    }

    // ----- lines: grid, outlines, the draft -----

    private static readonly Vector3 Minor = Rgb("#3a4449"), Major = Rgb("#4f5b5d"), AxisX = Rgb("#8f5a5c"), AxisZ = Rgb("#557b79"),
        Outline = Rgb("#859289"), Selected = Rgb("#a7c080"), Draft = Rgb("#dbbc7f"), Closing = Rgb("#a7c080");

    private static Vector3 Rgb(string hex)
    {
        var c = Color.Parse(hex);
        return new Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
    }

    private void RebuildLines()
    {
        var lines = new List<Line>();
        // Grid around the camera target, coarser when far away.
        var step = Camera.Distance < 60 ? 1f : Camera.Distance < 300 ? 5f : 25f;
        var extent = MathF.Ceiling(Camera.Distance * 1.6f / (step * 10)) * step * 10;
        float cx = MathF.Round(Camera.Target.X / (step * 10)) * step * 10, cz = MathF.Round(Camera.Target.Z / (step * 10)) * step * 10;
        var n = (int)(extent / step);
        for (var i = -n; i <= n; i++)
        {
            var x = cx + i * step; var z = cz + i * step;
            var cxCol = MathF.Abs(x) < 1e-3f ? AxisZ : (Math.Abs(Math.Round(x / step)) % 10 == 0 ? Major : Minor);
            var czCol = MathF.Abs(z) < 1e-3f ? AxisX : (Math.Abs(Math.Round(z / step)) % 10 == 0 ? Major : Minor);
            lines.Add(new(new(x, 0, cz - extent), new(x, 0, cz + extent), cxCol));
            lines.Add(new(new(cx - extent, 0, z), new(cx + extent, 0, z), czCol));
        }

        if (_project != null)
        {
            var hl = Highlighted().ToHashSet();
            foreach (var b in Procedural.Bridge.Buildings(_project))
            {
                var pts = b.Footprint.Outer.Select(_project.ToProjectSpace(b)).ToList();
                var y = _project.BaseHeight(b) + 0.03f;
                var col = hl.Contains(b.Id) ? Selected : Outline;
                for (var i = 0; i < pts.Count; i++)
                {
                    var a = pts[i]; var c = pts[(i + 1) % pts.Count];
                    lines.Add(new(new(a.X, y, a.Y), new(c.X, y, c.Y), col));
                }
            }
        }

        if (Tool == Tool.DrawFootprint)
        {
            const float y = 0.06f;
            for (var i = 0; i + 1 < _draft.Count; i++) lines.Add(new(new(_draft[i].X, y, _draft[i].Y), new(_draft[i + 1].X, y, _draft[i + 1].Y), Draft));
            if (_cursor is { } c)
            {
                if (_draft.Count > 0) lines.Add(new(new(_draft[^1].X, y, _draft[^1].Y), new(c.X, y, c.Y), _cursorClosing ? Closing : Draft));
                if (_draft.Count >= 2 && !_cursorClosing) lines.Add(new(new(c.X, y, c.Y), new(_draft[0].X, y, _draft[0].Y), Minor * 1.6f));
                var s = MathF.Max(0.25f, Camera.Distance * 0.01f);
                lines.Add(new(new(c.X - s, y, c.Y), new(c.X + s, y, c.Y), Draft));
                lines.Add(new(new(c.X, y, c.Y - s), new(c.X, y, c.Y + s), Draft));
                lines.Add(new(new(c.X, y, c.Y), new(c.X, y + s * 2, c.Y), Draft));
            }
            foreach (var p in _draft)
            {
                var s = MathF.Max(0.15f, Camera.Distance * 0.005f);
                lines.Add(new(new(p.X - s, y, p.Y - s), new(p.X + s, y, p.Y + s), Draft));
                lines.Add(new(new(p.X - s, y, p.Y + s), new(p.X + s, y, p.Y - s), Draft));
            }
        }
        _gl.SetLines(lines.ToArray());
    }
}
