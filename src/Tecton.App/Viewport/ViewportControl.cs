using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tecton.Geometry;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;

namespace Tecton.App.Viewport;

/// <summary>DrawFootprint draws a building, DrawFence a fence's line (T57).</summary>
public enum Tool { Select, DrawFootprint, DrawFence }

/// <summary>
/// The 3D view: generates the project's buildings in the background, draws them with any reference pictures, and
/// turns the mouse into camera moves, picks and edits.
/// <list type="bullet">
/// <item>Empty space: left drag orbits, right or middle drag pans, the wheel zooms; a click selects, Ctrl+click adds.</item>
/// <item>A selected thing: drag it to move it; the round handle turns it (5° steps, 15° with Shift).</item>
/// <item>A selected building: drag a corner (square) to reshape it, drag an edge's middle (dot) to add a corner,
/// Alt+click a corner to remove it. Edge lengths show in the top view and while reshaping.</item>
/// <item>The footprint tool: clicks place corners (grid, existing corners, Shift for 15° steps); click the first corner,
/// double-click or Enter to finish.</item>
/// </list>
/// Nothing changes the project while the mouse moves: a drag shows a preview and becomes one operation (one undo
/// step) when the button is released (T6).
/// </summary>
public sealed class ViewportControl : Panel
{
    private readonly GlViewport _gl = new() { IsHitTestVisible = false };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _label = new() { Background = new SolidColorBrush(Color.Parse("#e6232a2e")), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3), IsVisible = false };
    private readonly TextBlock _labelText = new() { Foreground = new SolidColorBrush(Color.Parse("#d3c6aa")), FontSize = 12 };
    private readonly TextBlock _hint = new() { Foreground = new SolidColorBrush(Color.Parse("#9da9a0")), FontSize = 12, Margin = new Thickness(12, 0, 0, 10), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly TextBlock _noGl = new()
    {
        IsVisible = false, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(40),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Foreground = new SolidColorBrush(Color.Parse("#e69875")),
    };
    private readonly List<Control> _handleViews = [];
    private readonly List<Border> _dimViews = [];

    private Project? _project;
    private string? _folder;
    private List<string> _selection = [];
    private readonly Dictionary<string, SceneMesh> _cache = [];
    private readonly Dictionary<string, (float Aspect, bool Missing)> _refInfo = [];
    private int _generation;

    // pointer state
    private Point _press, _last;
    private bool _dragging;
    private PointerUpdateKind _button;
    private KeyModifiers _pressMods;
    private string? _pressHit;

    // drawing
    private readonly List<Vector2> _draft = [];
    private Vector2? _cursor;
    private bool _cursorClosing;

    // editing
    private enum Drag { None, Camera, Move, Corner, Rotate }
    private enum HandleKind { Corner, Mid, Rotate }
    private readonly record struct Handle(HandleKind Kind, int Index, Vector3 At);
    private Drag _drag;
    private Vector2 _moveFrom, _moveDelta;
    private int _corner;
    private List<Vector2>? _ring;          // the edited building's footprint, project space, during a corner drag
    private bool _cornerInserted, _cornerMoved;
    private float _rotFrom, _rotDelta;
    private Vector2 _rotCentre;

    public Tool Tool { get; private set; }
    public float GridStep { get; set; } = 0.5f;
    public bool Snap { get; set; } = true;
    public Camera Camera => _gl.Camera;
    public string? GlInfo => _gl.GlInfo;
    public IReadOnlyDictionary<string, SceneMesh> Meshes => _cache;
    public bool Busy { get; private set; }
    /// <summary>Where catalogue furniture comes from, asked before each generation (the project's folder can change).</summary>
    public Func<Tecton.Catalogue.Catalogue>? CatalogueSource { get; set; }

    /// <summary>Something (or nothing) was clicked; true when Ctrl was held (add to or take from the selection).</summary>
    public event Action<string?, bool>? Picked;
    /// <summary>A footprint was drawn: its corners in project space.</summary>
    public event Action<List<Vector2>>? FootprintDrawn;
    /// <summary>A fence's line drawn, in project space, and whether it was closed round.</summary>
    public event Action<List<Vector2>, bool>? FenceDrawn;
    /// <summary>A drag finished: the operation to run, and a sentence for the status bar.</summary>
    public event Action<IOperation, string>? Edit;
    /// <summary>Generation started or finished, or the tool changed: the status bar refreshes.</summary>
    public event Action? StatusChanged;

    public ViewportControl()
    {
        Focusable = true;
        Background = Brushes.Transparent;   // so the panel gets the pointer everywhere
        ClipToBounds = true;
        _label.Child = _labelText;
        Children.Add(_gl);
        Children.Add(_overlay);
        _overlay.Children.Add(_label);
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

    // ===================================================================== scene

    /// <summary>Brings the view up to date with the project: regenerates only buildings whose inputs changed.</summary>
    public void Refresh(Project project, IReadOnlyList<string> selection, string? folder)
    {
        _project = project;
        _folder = folder;
        _selection = [.. selection];
        RefreshReferences();
        _ground = project.GroundSampler();
        _terrainMeshes.Clear();
        foreach (var t in project.Walk().Select(e => e.Node).OfType<TerrainNode>().Where(project.IsShown))
            _terrainMeshes.Add(Scene.Terrain(project, t));
        _hasTerrain = _terrainMeshes.Count > 0;
        var wanted = new Dictionary<string, string>();
        foreach (var b in Bridge.Buildings(project))
            if (b.Footprint.Outer.Count >= 3) wanted[b.Id] = Scene.Key(project, b);
        foreach (var f in Bridge.Fences(project))
            if (f.Points.Count >= 2) wanted[f.Id] = Scene.Key(project, f);
        foreach (var id in _cache.Keys.Where(k => !wanted.ContainsKey(k)).ToList()) _cache.Remove(id);
        var stale = wanted.Where(kv => !_cache.TryGetValue(kv.Key, out var m) || m.Key != kv.Value).ToList();
        Publish();
        if (stale.Count == 0) { Busy = false; StatusChanged?.Invoke(); return; }

        // Generate from a snapshot, off the UI thread; a newer refresh makes older results stale.
        var gen = ++_generation;
        var snapshot = ProjectFile.FromJson(ProjectFile.ToJson(project));
        var catalogue = CatalogueSource?.Invoke();
        Busy = true;
        StatusChanged?.Invoke();
        Task.Run(() =>
        {
            var built = new List<SceneMesh>();
            foreach (var (id, key) in stale)
                if (snapshot.Find(id) is FenceNode f)
                {
                    SceneMesh m;
                    try { m = Scene.Build(snapshot, f, key); }
                    catch (Exception e) { m = new SceneMesh { NodeId = id, Key = key, Vertices = [], Summary = "generator crashed: " + e.Message, Issues = [new(Validation.Severity.Error, "generate.crashed", id, e.Message)] }; }
                    built.Add(m);
                }
                else if (snapshot.Find(id) is BuildingNode b)
                {
                    SceneMesh m;
                    try { m = Scene.Build(snapshot, b, key, catalogue); }
                    catch (Exception e) { m = new SceneMesh { NodeId = id, Key = key, Vertices = [], Summary = "generator crashed: " + e.Message, Issues = [new(Validation.Severity.Error, "generate.crashed", id, e.Message)] }; }
                    built.Add(m);
                }
            Dispatcher.UIThread.Post(() =>
            {
                if (gen != _generation) return;
                foreach (var m in built) _cache[m.NodeId] = m;
                Busy = false;
                if (Walking && _project != null) { _world = WalkWorld.From(_project, _cache.Values); _world.AngleOf = LeafAngle; }   // moved furniture is in the way now
                if (_frameWhenDone && !Walking) { _frameWhenDone = false; FrameAll(); }
                Publish();
                StatusChanged?.Invoke();
            });
        });
    }

    public void SetSelection(IReadOnlyList<string> ids)
    {
        _selection = [.. ids];
        _static = null;
        Publish();
    }

    private readonly List<SceneMesh> _terrainMeshes = [];

    private void Publish()
    {
        _static = null;
        _gl.SetMeshes(_cache.Values.Concat(_terrainMeshes).ToList());
        _gl.SetHighlight(Highlighted());
        RebuildLines();
    }

    /// <summary>The selected nodes and everything under them.</summary>
    private HashSet<string> Highlighted()
    {
        if (_project == null) return [];
        var nodes = _selection.Select(_project.Find).OfType<Node>().ToList();
        return new Project { Nodes = nodes }.Walk().Select(e => e.Node.Id).ToHashSet();
    }

    private string? FullPath(ReferenceNode r) =>
        string.IsNullOrWhiteSpace(r.Image) ? null : System.IO.Path.IsPathRooted(r.Image) ? r.Image : _folder != null ? System.IO.Path.Combine(_folder, r.Image) : null;

    private void RefreshReferences()
    {
        var refs = new List<RefImage>();
        _refInfo.Clear();
        if (_project != null)
            foreach (var (n, _) in _project.Walk())
            {
                if (n is not ReferenceNode r || !Bridge.Shown(_project, r)) continue;
                var img = FullPath(r) is { } path ? ReferenceImages.Load(path) : null;
                var aspect = img == null ? 1f : (float)img.Height / img.Width;
                _refInfo[r.Id] = (aspect, img == null);
                if (img != null) refs.Add(new RefImage(img.Key, img.Width, img.Height, img.Rgba, ReferenceCorners(r, aspect).ToArray(), r.Opacity));
            }
        _gl.SetReferences(refs);
    }

    /// <summary>A reference picture's corners in project space: top left, top right, bottom right, bottom left.</summary>
    private IEnumerable<Vector3> ReferenceCorners(ReferenceNode r, float aspect, Vector2 offset = default, float turn = 0, Vector2 pivot = default)
    {
        var p = _project!;
        float hw = r.Width / 2, hh = r.Width * aspect / 2, y = p.BaseHeight(r) + 0.02f;
        foreach (var c in new Vector2[] { new(-hw, -hh), new(hw, -hh), new(hw, hh), new(-hw, hh) })
        {
            var q = Turn(p.ToProjectSpace(r)(c), pivot, turn) + offset;
            yield return new Vector3(q.X, y, q.Y);
        }
    }

    // ===================================================================== camera

    /// <summary>Frames everything: by the generated meshes, or by the outlines while they're still being generated
    /// (and again once they're done, so a fresh import or an opened project ends up well framed).</summary>
    public void FrameAll()
    {
        if (Walking) return;
        var pts = _cache.Values.Where(m => m.Vertices.Length > 0).SelectMany(m => new[] { m.Min, m.Max }).ToList();
        if (_project != null && (Busy || pts.Count == 0))
        {
            _frameWhenDone = Busy;
            foreach (var b in Bridge.Buildings(_project))
            {
                var y = _project.BaseHeight(b);
                var top = y + (b.Facts.Height ?? (b.Facts.Levels ?? 3) * 3f);
                foreach (var q in b.Footprint.Outer.Select(_project.ToProjectSpace(b))) { pts.Add(new(q.X, y, q.Y)); pts.Add(new(q.X, top, q.Y)); }
            }
        }
        if (pts.Count == 0) { Camera.Target = new(0, 4, 0); Camera.Distance = 90; }
        else Camera.Frame(pts.Aggregate(Vector3.Min), pts.Aggregate(Vector3.Max));
        RebuildLines();
        _gl.Redraw();
    }

    private bool _frameWhenDone;

    public void FrameSelection()
    {
        if (Walking) return;
        _frameWhenDone = false;   // the user chose what to look at
        var ids = Highlighted();
        var pts = _cache.Values.Where(m => ids.Contains(m.NodeId) && m.Vertices.Length > 0).SelectMany(m => new[] { m.Min, m.Max }).ToList();
        if (_project != null)
            foreach (var id in ids)
                if (_project.Find(id) is ReferenceNode r) pts.AddRange(ReferenceCorners(r, _refInfo.GetValueOrDefault(r.Id).Aspect is > 0 and var a ? a : 1));
        if (pts.Count == 0 && _project != null)   // not generated yet: the outlines will do
            foreach (var id in ids)
                if (_project.Find(id) is BuildingNode b && Bridge.Shown(_project, b))
                {
                    var y = _project.BaseHeight(b);
                    var top = y + (b.Facts.Height ?? (b.Facts.Levels ?? 3) * 3f);
                    foreach (var q in b.Footprint.Outer.Select(_project.ToProjectSpace(b))) { pts.Add(new(q.X, y, q.Y)); pts.Add(new(q.X, top, q.Y)); }
                }
        if (pts.Count == 0) { FrameAll(); return; }
        Camera.Frame(pts.Aggregate(Vector3.Min), pts.Aggregate(Vector3.Max));
        RebuildLines();
        _gl.Redraw();
    }

    /// <summary>The storey a cutaway shows, or null: no cutaway.</summary>
    public int? Cutaway { get; private set; }

    public void SetCutaway(int? storey)
    {
        Cutaway = storey;
        if (!Walking) _gl.SetCutaway(storey);
        StatusChanged?.Invoke();
    }

    public void SetTopView(bool top)
    {
        StopWalk();
        Camera.Pitch = top ? 90 : 30;
        Camera.Orthographic = top;
        if (top) Camera.Yaw = 0;
        RebuildLines();
        _gl.Redraw();
    }

    // ===================================================================== tools

    public void SetTool(Tool t)
    {
        Tool = t;
        _draft.Clear();
        _cursor = null;
        _label.IsVisible = false;
        Cursor = t != Tool.Select ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        UpdateHint();
        RebuildLines();
        StatusChanged?.Invoke();
    }

    private void UpdateHint() => _hint.Text = Walking
        ? "Walking: W A S D to walk · ← → turn · drag to look around · E opens and shuts doors (or walk into one) · Shift: run · Esc: back"
        : Tool switch
    {
        Tool.DrawFootprint => _draft.Count == 0
            ? "Footprint: click to place the first corner · Shift: 15° steps · Esc: cancel"
            : "Click to add corners · click the first corner, double-click or Enter to finish · Backspace: undo corner · Esc: cancel",
        Tool.DrawFence => _draft.Count == 0
            ? "Fence: click where it starts · Shift: 15° steps · Esc: cancel"
            : "Click to add posts at the turns · double-click or Enter to finish · click the first point to close it round · Backspace: undo · Esc: cancel",
        _ when _selection.Count > 0 => "Drag the selection to move it · ○ turns it · corners: drag to reshape, Alt+click to remove · dots add corners · Ctrl+click: add to selection",
        _ => "Left drag: orbit · right drag: pan · wheel: zoom · click: select (Ctrl: add) · F: frame selection",
    };

    private void Finish(bool closing = false)
    {
        if (Tool == Tool.DrawFence)
        {
            if (_draft.Count < 2) return;
            var line = _draft.ToList();
            SetTool(Tool.Select);
            FenceDrawn?.Invoke(line, closing && line.Count >= 3);
            return;
        }
        if (_draft.Count < 3) return;
        var pts = _draft.ToList();
        SetTool(Tool.Select);
        FootprintDrawn?.Invoke(pts);
    }

    // ===================================================================== geometry helpers

    private (Vector3 O, Vector3 D) RayAt(Point p)
    {
        var w = (float)Math.Max(1, Bounds.Width); var h = (float)Math.Max(1, Bounds.Height);
        return Camera.Ray((float)(p.X / w), (float)(p.Y / h), w / h);
    }

    /// <summary>Where a ray meets the ground: the terrain if there is one (a few steps of ray against the height under
    /// the last guess: plenty for hills), else the plane y = 0.</summary>
    private Vector2? GroundHit((Vector3 O, Vector3 D) r)
    {
        var p = Ground(r, 0);
        if (!_hasTerrain || p == null) return p;
        for (var i = 0; i < 6 && p is { } q; i++)
        {
            var y = _ground(q) ?? 0;
            var next = Ground(r, y);
            if (next == null) break;
            if (Vector2.Distance(next.Value, q) < 0.01f) return next;
            p = next;
        }
        return p;
    }

    private static Vector2? Ground((Vector3 O, Vector3 D) r, float y = 0)
    {
        if (MathF.Abs(r.D.Y) < 1e-6f) return null;
        var t = (y - r.O.Y) / r.D.Y;
        if (t < 0) return null;
        var p = r.O + r.D * t;
        return new Vector2(p.X, p.Z);
    }

    /// <summary>Project space to the control's pixels, or null behind the camera.</summary>
    private Point? ToScreen(Vector3 p)
    {
        var w = Math.Max(1, Bounds.Width); var h = Math.Max(1, Bounds.Height);
        var q = Vector4.Transform(new Vector4(p, 1), Camera.View * Camera.Projection((float)(w / h)));
        if (q.W <= 1e-5f) return null;
        return new Point((q.X / q.W * 0.5 + 0.5) * w, (0.5 - q.Y / q.W * 0.5) * h);
    }

    private static Vector2 Turn(Vector2 p, Vector2 pivot, float degrees)
    {
        if (degrees == 0) return p;
        return Plan.Apply(new Model.Transform { Rotation = degrees }, p - pivot) + pivot;
    }

    private float SnapRadius => MathF.Max(0.3f, Camera.Distance * 0.012f);

    /// <summary>The snapped plan point under the mouse, and whether it closes the outline being drawn.</summary>
    private (Vector2 P, bool Closing)? SnapAt(Point screen, bool angle, Vector2? from, string? skipBuilding = null, int skipCorner = -1)
    {
        if (GroundHit(RayAt(screen)) is not { } p) return null;
        if (Tool != Tool.Select && _draft.Count >= 3 && Vector2.Distance(p, _draft[0]) < SnapRadius) return (_draft[0], true);
        if (angle && from is { } f)
        {
            var d = p - f;
            var a = MathF.Round(MathF.Atan2(d.Y, d.X) / (MathF.PI / 12)) * (MathF.PI / 12);
            var len = d.Length();
            if (Snap) len = MathF.Max(GridStep, MathF.Round(len / GridStep) * GridStep);
            return (f + new Vector2(MathF.Cos(a), MathF.Sin(a)) * len, false);
        }
        if (_project != null)
        {
            Vector2? best = null; var bestD = SnapRadius;
            foreach (var (n, _) in _project.Walk())
                if (n is BuildingNode b)
                {
                    var pts = b.Footprint.Outer.Select(_project.ToProjectSpace(b)).ToList();
                    for (var i = 0; i < pts.Count; i++)
                    {
                        if (b.Id == skipBuilding && i == skipCorner) continue;
                        var dd = Vector2.Distance(pts[i], p);
                        if (dd < bestD) { best = pts[i]; bestD = dd; }
                    }
                }
            if (best is { } v) return (v, false);
        }
        if (Snap) p = new Vector2(MathF.Round(p.X / GridStep) * GridStep, MathF.Round(p.Y / GridStep) * GridStep);
        return (p, false);
    }

    private Vector2 SnapDelta(Vector2 d) => Snap ? new Vector2(MathF.Round(d.X / GridStep) * GridStep, MathF.Round(d.Y / GridStep) * GridStep) : d;

    // ===================================================================== handles

    /// <summary>The node the handles belong to: the primary selection, when it can be edited.</summary>
    private Node? HandleNode => _project != null && Tool == Tool.Select && _selection.Count > 0 && _project.Find(_selection[^1]) is { Locked: false } n && Bridge.Shown(_project, n) ? n : null;

    private List<Handle> Handles()
    {
        var hs = new List<Handle>();
        if (HandleNode is not { } n || _project == null) return hs;
        var baseY = _project.BaseHeight(n);
        float extent = 10;
        if (n is BuildingNode b && b.Footprint.Outer.Count >= 3)
        {
            var ring = _ring ?? b.Footprint.Outer.Select(_project.ToProjectSpace(b)).ToList();
            for (var i = 0; i < ring.Count; i++)
            {
                hs.Add(new(HandleKind.Corner, i, new(ring[i].X, Gy(ring[i], baseY) + 0.05f, ring[i].Y)));
                var m = (ring[i] + ring[(i + 1) % ring.Count]) / 2;
                if (_drag != Drag.Corner) hs.Add(new(HandleKind.Mid, i, new(m.X, Gy(m, baseY) + 0.05f, m.Y)));
            }
            extent = b.Footprint.Outer.Max(q => q.Length());
        }
        else if (n is ReferenceNode r) extent = r.Width * MathF.Max(1, _refInfo.GetValueOrDefault(r.Id).Aspect) / 2;
        else
        {
            var under = new Project { Nodes = [n] }.Walk().Select(e => e.Node.Id).ToHashSet();
            var ms = _cache.Values.Where(m => under.Contains(m.NodeId) && m.Vertices.Length > 0).ToList();
            if (ms.Count > 0)
            {
                var o = _project.ToProjectSpace(n)(Vector2.Zero);
                extent = ms.SelectMany(m => new[] { new Vector2(m.Min.X, m.Min.Z), new Vector2(m.Max.X, m.Max.Z), new Vector2(m.Min.X, m.Max.Z), new Vector2(m.Max.X, m.Min.Z) }).Max(q => Vector2.Distance(q, o));
            }
        }
        if (_drag != Drag.Corner)
        {
            var at = _project.ToProjectSpace(n)(new Vector2(0, -(extent + 3)));
            if (_drag == Drag.Rotate) at = Turn(at, _rotCentre, _rotDelta);
            if (_drag == Drag.Move) at += _moveDelta;
            hs.Add(new(HandleKind.Rotate, 0, new(at.X, Gy(at, baseY) + 0.05f, at.Y)));
        }
        return hs;
    }

    private Handle? HandleAt(Point p)
    {
        Handle? best = null; var bestD = 9.0;
        foreach (var h in Handles())
        {
            if (ToScreen(h.At) is not { } s) continue;
            var d = Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Y - p.Y) * (s.Y - p.Y));
            var priority = h.Kind == HandleKind.Mid ? d + 2 : d;   // corners win over the dots next to them
            if (priority < bestD) { best = h; bestD = priority; }
        }
        return best;
    }

    // ===================================================================== input

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (Walking) { _last = e.GetPosition(this); e.Pointer.Capture(this); e.Handled = true; return; }
        var pt = e.GetCurrentPoint(this);
        _press = _last = pt.Position;
        _button = pt.Properties.PointerUpdateKind;
        _pressMods = e.KeyModifiers;
        _dragging = false;
        _drag = Drag.None;
        _pressHit = null;
        e.Pointer.Capture(this);
        if (_button != PointerUpdateKind.LeftButtonPressed) { _drag = Drag.Camera; return; }

        if (Tool != Tool.Select)
        {
            if (e.ClickCount == 2) { Finish(); e.Handled = true; return; }
            if (SnapAt(pt.Position, e.KeyModifiers.HasFlag(KeyModifiers.Shift), _draft.Count > 0 ? _draft[^1] : null) is { } s)
            {
                if (s.Closing) { Finish(closing: true); e.Handled = true; return; }
                if (_draft.Count == 0 || Vector2.Distance(_draft[^1], s.P) > 0.01f) _draft.Add(s.P);
                UpdateHint();
                RebuildLines();
            }
            e.Handled = true;
            return;
        }

        if (HandleAt(pt.Position) is { } h && HandleNode is { } node)
        {
            if (h.Kind == HandleKind.Rotate)
            {
                _drag = Drag.Rotate;
                _rotCentre = _project!.ToProjectSpace(node)(Vector2.Zero);
                _rotFrom = AngleAt(pt.Position, _rotCentre);
                _rotDelta = 0;
            }
            else if (node is BuildingNode b)
            {
                _ring = b.Footprint.Outer.Select(_project!.ToProjectSpace(b)).ToList();
                if (h.Kind == HandleKind.Corner && e.KeyModifiers.HasFlag(KeyModifiers.Alt))
                {
                    if (_ring.Count > 3)
                    {
                        _ring.RemoveAt(h.Index);
                        CommitRing(b, $"Removed a corner of {b.Name}.");
                    }
                    _ring = null;
                    RebuildLines();
                    e.Handled = true;
                    return;
                }
                _drag = Drag.Corner;
                _cornerInserted = h.Kind == HandleKind.Mid;
                _cornerMoved = false;
                _corner = h.Kind == HandleKind.Mid ? h.Index + 1 : h.Index;
                if (_cornerInserted) _ring.Insert(_corner, new Vector2(h.At.X, h.At.Z));
            }
            RebuildLines();
            e.Handled = true;
            return;
        }

        _pressHit = Pick(pt.Position);
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && _pressHit != null && SelectedTarget(_pressHit) is { Locked: false } &&
            GroundHit(RayAt(pt.Position)) is { } g)
        {
            _drag = Drag.Move;
            _moveFrom = g;
            _moveDelta = Vector2.Zero;
        }
        else _drag = Drag.Camera;
    }

    /// <summary>The selected node a hit belongs to: the hit itself, or a selected site or group around it.</summary>
    private Node? SelectedTarget(string hit)
    {
        if (_project == null) return null;
        for (Node? n = _project.Find(hit); n != null; n = _project.ParentOf(n.Id))
            if (_selection.Contains(n.Id)) return n;
        return null;
    }

    /// <summary>Degrees counter-clockwise seen from above, from east.</summary>
    private float AngleAt(Point screen, Vector2 centre) =>
        GroundHit(RayAt(screen)) is { } g ? MathF.Atan2(-(g.Y - centre.Y), g.X - centre.X) * 180 / MathF.PI : _rotFrom;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        var delta = p - _last;
        _last = p;
        var captured = e.Pointer.Captured == this;
        if (Walking)
        {
            // drag to look around
            if (captured && _walker != null) { _walker.Look(-(float)delta.X * 0.25f, -(float)delta.Y * 0.2f); AimWalker(); Moved(); }
            return;
        }
        if (captured && Math.Abs(p.X - _press.X) + Math.Abs(p.Y - _press.Y) > 3) _dragging = true;
        var w = (float)Math.Max(1, Bounds.Width); var h = (float)Math.Max(1, Bounds.Height);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (captured && _dragging)
        {
            switch (_drag)
            {
                case Drag.Camera:
                    _frameWhenDone = false;
                    var leftDrag = _button == PointerUpdateKind.LeftButtonPressed;
                    if (leftDrag && !shift && !Camera.Orthographic) Camera.Orbit(-(float)delta.X * 0.4f, (float)delta.Y * 0.3f);
                    else Camera.Pan((float)delta.X / w, (float)delta.Y / h, w / h);
                    _gl.Redraw();
                    break;
                case Drag.Move when GroundHit(RayAt(p)) is { } g:
                    _moveDelta = SnapDelta(g - _moveFrom);
                    ShowLabel(p, Fmt($"move {_moveDelta.X:0.##}, {_moveDelta.Y:0.##} m"));
                    break;
                case Drag.Rotate:
                    var raw = AngleAt(p, _rotCentre) - _rotFrom;
                    raw = (raw + 540) % 360 - 180;
                    var step = shift ? 15f : Snap ? 5f : 0f;
                    _rotDelta = step > 0 ? MathF.Round(raw / step) * step : raw;
                    ShowLabel(p, Fmt($"turn {_rotDelta:0.#}°"));
                    break;
                case Drag.Corner when _ring != null && HandleNode is BuildingNode b:
                    var prev = _ring[(_corner - 1 + _ring.Count) % _ring.Count];
                    if (SnapAt(p, shift, prev, b.Id, _cornerInserted ? -1 : _corner) is { } s)
                    {
                        _ring[_corner] = s.P;
                        _cornerMoved = true;
                        var next = _ring[(_corner + 1) % _ring.Count];
                        ShowLabel(p, Fmt($"{Vector2.Distance(prev, s.P):0.00} m · {Vector2.Distance(s.P, next):0.00} m"));
                    }
                    break;
            }
            RebuildLines();
        }

        if (Tool != Tool.Select && SnapAt(p, shift, _draft.Count > 0 ? _draft[^1] : null) is { } d)
        {
            _cursor = d.P;
            _cursorClosing = d.Closing;
            if (_draft.Count > 0)
            {
                var v = d.P - _draft[^1];
                var ang = (MathF.Atan2(-v.Y, v.X) * 180 / MathF.PI + 360) % 360;   // 0° east, counter-clockwise
                ShowLabel(p, d.Closing ? "close outline" : Fmt($"{v.Length():0.00} m  ·  {ang:0}°"));
            }
            else ShowLabel(p, Fmt($"{d.P.X:0.##}, {d.P.Y:0.##}"));
            RebuildLines();
        }
    }

    private static string Fmt(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    private void ShowLabel(Point at, string text)
    {
        _labelText.Text = text;
        _label.IsVisible = true;
        Canvas.SetLeft(_label, at.X + 16);
        Canvas.SetTop(_label, at.Y + 14);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        if (Walking) return;
        var drag = _drag;
        _drag = Drag.None;
        if (Tool == Tool.Select) _label.IsVisible = false;

        if (drag == Drag.Corner && _ring != null && HandleNode is BuildingNode b)
        {
            if (_cornerMoved) CommitRing(b, _cornerInserted ? $"Added a corner to {b.Name}." : $"Moved a corner of {b.Name}.");
            _ring = null;
        }
        else if (drag == Drag.Rotate && HandleNode is { } n && _dragging && _rotDelta != 0)
        {
            var turned = (n.Transform.Rotation + _rotDelta + 540) % 360 - 180;
            Edit?.Invoke(new SetProperty(n.Id, "rotation", Fmt($"{turned:0.###}")), Fmt($"Turned {n.Name} by {_rotDelta:0.#}°."));
        }
        else if (drag == Drag.Move && _dragging && _moveDelta != Vector2.Zero) CommitMove();
        else if (!_dragging && Tool == Tool.Select && _button == PointerUpdateKind.LeftButtonPressed && drag is Drag.Camera or Drag.Move)
            Picked?.Invoke(_pressHit ?? Pick(e.GetPosition(this)), _pressMods.HasFlag(KeyModifiers.Control));

        _moveDelta = Vector2.Zero;
        _rotDelta = 0;
        _dragging = false;
        RebuildLines();
    }

    private void CommitRing(BuildingNode b, string message)
    {
        var local = _ring!.Select(_project!.ToNodeSpace(b)).Select(q => new Vector2(MathF.Round(q.X, 3), MathF.Round(q.Y, 3))).ToList();
        Edit?.Invoke(new SetProperty(b.Id, "footprint", Properties.Ring(local)), message);
    }

    private void CommitMove()
    {
        var p = _project!;
        var nodes = Copies.TopLevel(p, _selection.Select(p.Find).OfType<Node>());
        var ops = new List<IOperation>();
        foreach (var n in nodes.Where(n => !n.Locked))
        {
            var parent = p.ParentOf(n.Id);
            var d = parent == null ? _moveDelta : Plan.Inverse(new Model.Transform { Rotation = p.TotalRotation(parent) }, _moveDelta);
            var to = n.Transform.Position + new Vector3(d.X, 0, d.Y);
            ops.Add(new SetProperty(n.Id, "position", Fmt($"{MathF.Round(to.X, 3)},{MathF.Round(to.Y, 3)},{MathF.Round(to.Z, 3)}")));
        }
        if (ops.Count == 0) return;
        var what = nodes.Count == 1 ? nodes[0].Name : $"{nodes.Count} things";
        Edit?.Invoke(new Batch("move", ops), Fmt($"Moved {what} by {_moveDelta.X:0.##}, {_moveDelta.Y:0.##} m."));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Walking) { e.Handled = true; return; }
        _frameWhenDone = false;
        Camera.Zoom(MathF.Pow(0.88f, (float)e.Delta.Y));
        RebuildLines();
        _gl.Redraw();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_drag != Drag.None) return;
        _label.IsVisible = false;
        _cursor = null;
        RebuildLines();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Walking)
        {
            if (e.Key == Key.Escape) StopWalk();
            else if (e.Key is Key.E or Key.Space) { if (_walker != null && _world != null && _walker.DoorAhead(_world) is { } door) Swing(door); }
            else _keys.Add(e.Key);
            _run = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            e.Handled = true;   // walking keys aren't the window's shortcuts
            return;
        }
        if (Tool != Tool.Select)
        {
            switch (e.Key)
            {
                case Key.Escape: SetTool(Tool.Select); e.Handled = true; return;
                case Key.Enter: Finish(); e.Handled = true; return;
                case Key.Back when _draft.Count > 0: _draft.RemoveAt(_draft.Count - 1); UpdateHint(); RebuildLines(); e.Handled = true; return;
            }
        }
        if (e.Key == Key.Escape && _drag is Drag.Move or Drag.Rotate or Drag.Corner)
        {
            // cancel the drag: nothing was committed yet
            _drag = Drag.None; _ring = null; _moveDelta = Vector2.Zero; _rotDelta = 0; _dragging = false; _label.IsVisible = false;
            RebuildLines();
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (!Walking) return;
        _keys.Remove(e.Key);
        _run = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Handled = true;
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _keys.Clear();   // a key let go somewhere else mustn't keep us walking
    }

    // ===================================================================== walking (T28)

    private Walker? _walker;
    private WalkWorld? _world;
    private readonly HashSet<Key> _keys = [];
    private bool _run;
    private DispatcherTimer? _walkTimer;
    private DateTime _walkLast;
    private (Vector3 Target, float Yaw, float Pitch, float Distance, bool Ortho) _before;
    private float _eyeY;
    // door leaves (T30): where each stands now and where it is swinging to, by id
    private readonly Dictionary<string, float> _leafAngle = [], _leafTarget = [];
    private float LeafAngle(DoorLeaf l) => _leafAngle.TryGetValue(l.Id, out var a) ? a : l.Default;

    /// <summary>Opens a shut door or shuts an open one (it swings there).</summary>
    private void Swing(DoorLeaf l, bool? open = null)
    {
        var now = LeafAngle(l);
        _leafTarget[l.Id] = (open ?? now < 45) ? 90 : 0;
    }

    public bool Walking => _walker != null;
    /// <summary>Where the walker is, in words: "Dacha · ground floor · living room", or "outside".</summary>
    public string WalkWhere { get; private set; } = "";
    /// <summary>Started or stopped walking: the window updates its toolbar.</summary>
    public event Action? WalkingChanged;

    /// <summary>Walks from a front door: the given building's, else the one nearest the view's centre; with no
    /// doors at all, from the middle of the view.</summary>
    public void StartWalk(string? buildingId)
    {
        if (_project == null || Walking) return;
        _before = (Camera.Target, Camera.Yaw, Camera.Pitch, Camera.Distance, Camera.Orthographic);
        _world = WalkWorld.From(_project, _cache.Values);
        _world.AngleOf = LeafAngle;
        _gl.LeafAngle = LeafAngle;
        var w = new Walker();
        var centre = new Vector2(Camera.Target.X, Camera.Target.Z);
        var doors = _world.Doors.Where(d => buildingId == null || d.Building == buildingId).ToList();
        if (doors.Count == 0) doors = _world.Doors;
        if (doors.Any(d => d.Main)) doors = doors.Where(d => d.Main).ToList();   // the front door, not a shop's
        if (doors.Count > 0)
        {
            var (at, o, _, _) = doors.MinBy(d => Vector2.Distance(new Vector2(d.Position.X, d.Position.Z), centre));
            w.AtDoor(_world, at, o);
        }
        else
        {
            w.Place(_world, centre);
            w.Heading = Camera.Yaw;
        }
        Begin(w);
    }

    /// <summary>Walks from a spot (the floor plan, T34): on the floor at <paramref name="floorY"/>, looking along
    /// <paramref name="face"/>. Already walking: just goes there.</summary>
    public void WalkFrom(Vector2 at, float floorY, Vector2 face)
    {
        if (_project == null) return;
        if (_walker != null && _world != null)
        {
            _walker.Place(_world, at, floorY + 0.1f);
            _walker.Face(face);
            _walker.LookUp = 0;
            _eyeY = _walker.Eye.Y;
            AimWalker();
            UpdateWhere();
            Moved();
            Dispatcher.UIThread.Post(() => Focus());   // the keyboard walks, not the plan that was double-clicked
            return;
        }
        _before = (Camera.Target, Camera.Yaw, Camera.Pitch, Camera.Distance, Camera.Orthographic);
        _world = WalkWorld.From(_project, _cache.Values);
        _world.AngleOf = LeafAngle;
        _gl.LeafAngle = LeafAngle;
        var w = new Walker();
        w.Place(_world, at, floorY + 0.1f);   // on that storey's floor, not on the bed someone stands on it
        w.Face(face);
        Begin(w);
    }

    /// <summary>The walker moved or turned: where it stands and which way it looks (project space).</summary>
    public event Action<Vector3, Vector2>? WalkMoved;
    private void Moved() { if (_walker != null) WalkMoved?.Invoke(_walker.Feet, _walker.Forward); }

    private void Begin(Walker w)
    {
        _walker = w;
        _eyeY = w.Eye.Y;
        _keys.Clear();
        _gl.Walking = true;
        _gl.WalkGround = _hasTerrain ? null : 0f;
        _gl.SetCutaway(null);
        Cursor = new Cursor(StandardCursorType.Hand);
        _label.IsVisible = false;
        _walkLast = DateTime.UtcNow;
        _walkTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => WalkTick());
        _walkTimer.Start();
        AimWalker();
        UpdateWhere();
        RebuildLines();
        UpdateHint();
        Dispatcher.UIThread.Post(() => Focus());   // a toolbar button may have kept the keyboard
        WalkingChanged?.Invoke();
        StatusChanged?.Invoke();
        Moved();
    }

    public void StopWalk()
    {
        if (!Walking) return;
        _walkTimer?.Stop();
        _walkTimer = null;
        _walker = null;
        _world = null;
        _keys.Clear();
        _leafAngle.Clear(); _leafTarget.Clear();   // every door as it was built
        _gl.LeafAngle = null;
        _gl.Walking = false;
        _gl.SetCutaway(Cutaway);
        (Camera.Target, Camera.Yaw, Camera.Pitch, Camera.Distance, Camera.Orthographic) = _before;
        Camera.Near = null;
        Cursor = Tool != Tool.Select ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        RebuildLines();
        UpdateHint();
        _gl.Redraw();
        WalkingChanged?.Invoke();
        StatusChanged?.Invoke();
    }

    /// <summary>Takes a few steps without the keyboard (for scripted screenshots: --walk-forward).</summary>
    public void WalkFor(Vector2 move, float seconds)
    {
        if (_walker == null || _world == null) return;
        for (var t = 0f; t < seconds; t += 1 / 60f)
        {
            // pushes doors open as walking by hand does, at once (no time passes here for them to swing)
            if (move.Y > 0 && _walker.DoorInTheWay(_world) is { } bump) _leafAngle[bump.Id] = _leafTarget[bump.Id] = 90;
            _walker.Step(_world, move, 1 / 60f, false);
        }
        _eyeY = _walker.Eye.Y;
        AimWalker();
        UpdateWhere();
        Moved();
    }

    /// <summary>Turns on the spot (for scripted screenshots).</summary>
    public void LookFor(float dHeading, float dUp) { _walker?.Look(dHeading, dUp); AimWalker(); Moved(); }

    private void WalkTick()
    {
        if (_walker == null || _world == null) return;
        var now = DateTime.UtcNow;
        var dt = (float)(now - _walkLast).TotalSeconds;
        _walkLast = now;
        float Held(params Key[] ks) => ks.Any(_keys.Contains) ? 1 : 0;
        var move = new Vector2(Held(Key.D) - Held(Key.A), Held(Key.W, Key.Up) - Held(Key.S, Key.Down));
        var turn = Held(Key.Right) - Held(Key.Left);
        var before = _walker.Feet;
        if (turn != 0) _walker.Look(-turn * 90 * dt, 0);
        // walking into a shut door pushes it open
        if (move.Y > 0 && _walker.DoorInTheWay(_world) is { } bump) Swing(bump, open: true);
        _walker.Step(_world, move, dt, _run);
        // doors on their way open or shut swing a little further (about half a second for a quarter turn)
        var swung = false;
        foreach (var (id, to) in _leafTarget.ToList())
        {
            var at = _leafAngle.TryGetValue(id, out var a) ? a : _world.Leaves.FirstOrDefault(l => l.Id == id)?.Default ?? to;
            var next = at < to ? MathF.Min(to, at + 180 * dt) : MathF.Max(to, at - 180 * dt);
            _leafAngle[id] = next;
            if (next == to) _leafTarget.Remove(id);
            swung = true;
        }
        if (swung) _gl.Redraw();
        // the eyes follow the feet up a step smoothly instead of jumping
        var target = _walker.Eye.Y;
        _eyeY = MathF.Abs(target - _eyeY) < 0.005f ? target : _eyeY + (target - _eyeY) * MathF.Min(1, dt * 12);
        if (_walker.Feet != before || turn != 0 || MathF.Abs(_eyeY - target) > 0.001f) AimWalker();
        if (_walker.Feet != before) UpdateWhere();
        if (_walker.Feet != before || turn != 0) Moved();
    }

    private void UpdateWhere()
    {
        if (_walker == null || _project == null) return;
        var at = new Vector2(_walker.Feet.X, _walker.Feet.Z);
        var where = "outside";
        foreach (var m in _cache.Values)
        {
            if (m.Plan is not { } plan || _project.Find(m.NodeId) is not BuildingNode b) continue;
            // the storey whose floor is just below the feet (a little give for a step)
            var storey = Enumerable.Range(0, plan.Levels).LastOrDefault(s => plan.FloorOf(s) <= _walker.Feet.Y + 0.3f, -1);
            if (storey < 0) continue;
            var room = plan.Rooms.FirstOrDefault(r => r.Storey == storey && r.Quads.Any(q => Plan.Contains(q, at)));
            if (room == null && !Plan.Contains(b.Footprint.Outer.Select(_project.ToProjectSpace(b)).ToList(), at)) continue;
            var floorName = storey == 0 ? "ground floor" : $"storey {storey}";
            where = $"{b.Name} · {floorName}{(room != null ? " · " + (room.Name ?? (room.Kind == "stair" ? "staircase" : room.Kind.Replace('_', ' '))) : "")}";
            break;
        }
        if (where == WalkWhere) return;
        WalkWhere = where;
        StatusChanged?.Invoke();
    }

    private void AimWalker()
    {
        if (_walker == null) return;
        _walker.Aim(Camera);
        var lift = _eyeY - _walker.Eye.Y;
        Camera.Target += new Vector3(0, lift, 0);
        _gl.Redraw();
    }

    // ===================================================================== picking

    /// <summary>The nearest building under a screen point (ray against its triangles), else a reference picture.</summary>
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
        if (best != null || _project == null) return best;
        foreach (var (n, _) in _project.Walk().Reverse())
            if (n is ReferenceNode r && Bridge.Shown(_project, r) && Ground((o, d), _project.BaseHeight(r)) is { } g)
            {
                var local = _project.ToNodeSpace(r)(g);
                var aspect = _refInfo.GetValueOrDefault(r.Id).Aspect;
                if (MathF.Abs(local.X) <= r.Width / 2 && MathF.Abs(local.Y) <= r.Width * (aspect == 0 ? 1 : aspect) / 2) return r.Id;
            }
        return null;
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

    // ===================================================================== lines, handles, labels

    private static readonly Vector3 Minor = Rgb("#3a4449"), Major = Rgb("#4f5b5d"), AxisX = Rgb("#8f5a5c"), AxisZ = Rgb("#557b79"),
        Outline = Rgb("#859289"), Selected = Rgb("#a7c080"), Draft = Rgb("#dbbc7f"), Closing = Rgb("#a7c080"), RefLine = Rgb("#7fbbb3"), StreetCol = Rgb("#6d7c74");

    private static Vector3 Rgb(string hex)
    {
        var c = Color.Parse(hex);
        return new Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        RebuildLines();
    }

    private void Ring(List<Line> lines, IReadOnlyList<Vector2> pts, float y, Vector3 col)
    {
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i]; var c = pts[(i + 1) % pts.Count];
            lines.Add(new(new(a.X, y, a.Y), new(c.X, y, c.Y), col));
        }
    }

    /// <summary>The ground under a plan point: the terrain, or the fallback height where there is none.</summary>
    private float Gy(Vector2 q, float fallback) => _ground(q) ?? fallback;

    /// <summary>A polyline lifted onto the ground, split every few metres so it doesn't cut through slopes.</summary>
    private void Draped(List<Line> lines, IReadOnlyList<Vector2> pts, bool closed, float fallback, float lift, Vector3 col)
    {
        var n = closed ? pts.Count : pts.Count - 1;
        for (var i = 0; i < n; i++)
        {
            Vector2 a = pts[i], b = pts[(i + 1) % pts.Count];
            var steps = _hasTerrain ? Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / 6)) : 1;
            var prev = new Vector3(a.X, Gy(a, fallback) + lift, a.Y);
            for (var k = 1; k <= steps; k++)
            {
                var q = Vector2.Lerp(a, b, (float)k / steps);
                var cur = new Vector3(q.X, Gy(q, fallback) + lift, q.Y);
                lines.Add(new(prev, cur, col));
                prev = cur;
            }
        }
    }

    /// <summary>Outlines, streets and picture frames: they change with the project and the selection, not the camera.</summary>
    private List<Line> StaticLines()
    {
        if (_static != null) return _static;
        var lines = new List<Line>();
        if (_project == null) return _static = lines;
        var hl = Highlighted();
        foreach (var b in Bridge.Buildings(_project))
            Draped(lines, b.Footprint.Outer.Select(_project.ToProjectSpace(b)).ToList(), true, _project.BaseHeight(b), 0.05f, hl.Contains(b.Id) ? Selected : Outline);
        foreach (var (node, _) in _project.Walk())
        {
            if (node is StreetNode st && st.Points.Count >= 2 && Bridge.Shown(_project, st))
            {
                // the street's two edges, so its width reads at a glance
                var pts = Scene.StreetLine(_project, st, ground: _ground);
                var col = hl.Contains(st.Id) ? Selected : StreetCol;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    var dd = new Vector2(pts[i + 1].X - pts[i].X, pts[i + 1].Z - pts[i].Z);
                    if (dd.LengthSquared() < 1e-6f) continue;
                    var off = Vector2.Normalize(new Vector2(-dd.Y, dd.X)) * st.HalfWidth;
                    foreach (var sgn in new[] { 1f, -1f })
                        lines.Add(new(pts[i] + new Vector3(off.X * sgn, 0.02f, off.Y * sgn), pts[i + 1] + new Vector3(off.X * sgn, 0.02f, off.Y * sgn), col));
                }
                continue;
            }
            if (node is not ReferenceNode r || !Bridge.Shown(_project, r)) continue;
            var info = _refInfo.GetValueOrDefault(r.Id);
            var corners = ReferenceCorners(r, info.Aspect == 0 ? 1 : info.Aspect).Select(c => new Vector2(c.X, c.Z)).ToList();
            var y = _project.BaseHeight(r) + 0.03f;
            Ring(lines, corners, y, hl.Contains(r.Id) ? Selected : RefLine);
            if (info.Missing) { lines.Add(new(new(corners[0].X, y, corners[0].Y), new(corners[2].X, y, corners[2].Y), RefLine)); lines.Add(new(new(corners[1].X, y, corners[1].Y), new(corners[3].X, y, corners[3].Y), RefLine)); }
        }
        return _static = lines;
    }

    private List<Line>? _static;
    private Func<Vector2, float?> _ground = _ => null;
    private bool _hasTerrain;

    private void RebuildLines()
    {
        if (Walking) { _gl.SetLines([]); PlaceHandles(); PlaceDimensions([]); return; }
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
        lines.AddRange(StaticLines());

        var dims = new List<(Vector2 A, Vector2 B, float Y)>();
        if (_project != null)
        {
            var hl = Highlighted();
            var moving = _drag == Drag.Move && _moveDelta != Vector2.Zero;
            var turning = _drag == Drag.Rotate && _rotDelta != 0;
            if (moving || turning)
            {
                // previews: where the selection goes, drawn as ghost outlines
                foreach (var b in Bridge.Buildings(_project).Where(b => hl.Contains(b.Id)))
                {
                    var ghost = b.Footprint.Outer.Select(_project.ToProjectSpace(b)).Select(q => Turn(q, _rotCentre, turning ? _rotDelta : 0) + (moving ? _moveDelta : Vector2.Zero)).ToList();
                    var y = _project.BaseHeight(b);
                    Draped(lines, ghost, true, y, 0.07f, Draft);
                    var top = _cache.TryGetValue(b.Id, out var m) && m.Vertices.Length > 0 ? m.Max.Y : y + 3;
                    Ring(lines, ghost, top, Draft);
                    foreach (var q in ghost) lines.Add(new(new(q.X, Gy(q, y), q.Y), new(q.X, top, q.Y), Draft));
                }
                foreach (var r in _project.Walk().Select(e => e.Node).OfType<ReferenceNode>().Where(r => hl.Contains(r.Id) && Bridge.Shown(_project, r)))
                {
                    var corners = ReferenceCorners(r, _refInfo.GetValueOrDefault(r.Id).Aspect is > 0 and var a ? a : 1).Select(c => new Vector2(c.X, c.Z));
                    Ring(lines, corners.Select(q => Turn(q, _rotCentre, turning ? _rotDelta : 0) + (moving ? _moveDelta : Vector2.Zero)).ToList(), _project.BaseHeight(r) + 0.05f, Draft);
                }
            }
            // the footprint being reshaped
            if (_drag == Drag.Corner && _ring != null && HandleNode is BuildingNode eb)
            {
                Draped(lines, _ring, true, _project.BaseHeight(eb), 0.1f, Draft);
                for (var i = 0; i < _ring.Count; i++) dims.Add((_ring[i], _ring[(i + 1) % _ring.Count], Gy((_ring[i] + _ring[(i + 1) % _ring.Count]) / 2, _project.BaseHeight(eb))));
            }
            // edge lengths of the selected building in the top view
            else if (Camera.Orthographic && Tool == Tool.Select && HandleNode is BuildingNode sb && _drag == Drag.None)
            {
                var pts = sb.Footprint.Outer.Select(_project.ToProjectSpace(sb)).ToList();
                for (var i = 0; i < pts.Count; i++) dims.Add((pts[i], pts[(i + 1) % pts.Count], Gy((pts[i] + pts[(i + 1) % pts.Count]) / 2, _project.BaseHeight(sb))));
            }
        }

        if (Tool != Tool.Select)
        {
            const float lift = 0.08f;
            Vector3 At(Vector2 q) => new(q.X, Gy(q, 0) + lift, q.Y);
            if (_draft.Count > 1) Draped(lines, _draft, false, 0, lift, Draft);
            for (var i = 0; i + 1 < _draft.Count; i++) dims.Add((_draft[i], _draft[i + 1], Gy((_draft[i] + _draft[i + 1]) / 2, 0)));
            if (_cursor is { } c)
            {
                if (_draft.Count > 0) Draped(lines, [_draft[^1], c], false, 0, lift, _cursorClosing ? Closing : Draft);
                if (Tool == Tool.DrawFootprint && _draft.Count >= 2 && !_cursorClosing) Draped(lines, [c, _draft[0]], false, 0, lift, Minor * 1.6f);
                var s = MathF.Max(0.25f, Camera.Distance * 0.01f);
                var cc = At(c);
                lines.Add(new(cc - new Vector3(s, 0, 0), cc + new Vector3(s, 0, 0), Draft));
                lines.Add(new(cc - new Vector3(0, 0, s), cc + new Vector3(0, 0, s), Draft));
                lines.Add(new(cc, cc + new Vector3(0, s * 2, 0), Draft));
            }
            foreach (var p in _draft)
            {
                var s = MathF.Max(0.15f, Camera.Distance * 0.005f);
                var q = At(p);
                lines.Add(new(q + new Vector3(-s, 0, -s), q + new Vector3(s, 0, s), Draft));
                lines.Add(new(q + new Vector3(-s, 0, s), q + new Vector3(s, 0, -s), Draft));
            }
        }
        _gl.SetLines(lines.ToArray());
        PlaceHandles();
        PlaceDimensions(dims);
    }

    /// <summary>Handles are small Avalonia shapes over the 3D view, so they stay crisp and the same size at any zoom.</summary>
    private void PlaceHandles()
    {
        var hs = Walking ? [] : Handles();
        while (_handleViews.Count < hs.Count)
        {
            var v = new Border { IsHitTestVisible = false };
            _handleViews.Add(v);
            _overlay.Children.Insert(0, v);
        }
        for (var i = 0; i < _handleViews.Count; i++)
        {
            var v = (Border)_handleViews[i];
            if (i >= hs.Count || ToScreen(hs[i].At) is not { } s) { v.IsVisible = false; continue; }
            var h = hs[i];
            var size = h.Kind switch { HandleKind.Corner => 10.0, HandleKind.Mid => 7.0, _ => 14.0 };
            v.IsVisible = true;
            v.Width = v.Height = size;
            v.CornerRadius = new CornerRadius(h.Kind == HandleKind.Corner ? 2 : size / 2);
            v.Background = new SolidColorBrush(Color.Parse(h.Kind switch { HandleKind.Corner => "#dbbc7f", HandleKind.Mid => "#9da9a0", _ => "#2d353b" }));
            v.BorderBrush = new SolidColorBrush(Color.Parse(h.Kind == HandleKind.Rotate ? "#a7c080" : "#232a2e"));
            v.BorderThickness = new Thickness(h.Kind == HandleKind.Rotate ? 2.5 : 1.5);
            Canvas.SetLeft(v, s.X - size / 2);
            Canvas.SetTop(v, s.Y - size / 2);
        }
    }

    private void PlaceDimensions(List<(Vector2 A, Vector2 B, float Y)> dims)
    {
        while (_dimViews.Count < dims.Count)
        {
            var v = new Border
            {
                IsHitTestVisible = false, Background = new SolidColorBrush(Color.Parse("#cc232a2e")), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1),
                Child = new TextBlock { FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#dbbc7f")) },
            };
            _dimViews.Add(v);
            _overlay.Children.Add(v);
        }
        for (var i = 0; i < _dimViews.Count; i++)
        {
            var v = _dimViews[i];
            var len = i < dims.Count ? Vector2.Distance(dims[i].A, dims[i].B) : 0;
            var mid = i < dims.Count ? (dims[i].A + dims[i].B) / 2 : default;
            if (i >= dims.Count || len < 0.05f || ToScreen(new Vector3(mid.X, dims[i].Y, mid.Y)) is not { } s ||
                ToScreen(new Vector3(dims[i].A.X, dims[i].Y, dims[i].A.Y)) is not { } sa || ToScreen(new Vector3(dims[i].B.X, dims[i].Y, dims[i].B.Y)) is not { } sb)
            { v.IsVisible = false; continue; }
            ((TextBlock)v.Child!).Text = Fmt($"{len:0.00} m");
            v.IsVisible = true;
            // Beside the edge, on the outside, so the dot in the middle of the edge stays free to grab.
            var centre = dims.Aggregate(Vector2.Zero, (acc, d) => acc + d.A) / dims.Count;
            var cs = ToScreen(new Vector3(centre.X, dims[i].Y, centre.Y)) ?? s;
            double dx = sb.X - sa.X, dy = sb.Y - sa.Y, l = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
            double nx = -dy / l, ny = dx / l;
            if (nx * (s.X - cs.X) + ny * (s.Y - cs.Y) < 0) { nx = -nx; ny = -ny; }
            var off = 14 + 18 * Math.Abs(nx);   // labels are wider than tall
            Canvas.SetLeft(v, s.X + nx * off - 24);
            Canvas.SetTop(v, s.Y + ny * 14 - 9);
        }
    }
}
