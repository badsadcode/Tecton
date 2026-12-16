using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Model;
using BadBuilding.Validation;

namespace BadBuilding.Interior;

/// <summary>
/// Interiors on demand (milestone 3, D33), first archetype: the staircase block (klatkowiec). Each entrance on the
/// main wall gets a staircase core repeated on every storey (a landing at the door, a dog-leg stair with a half
/// landing at the back), and two flats per landing, one on each side, reached from the landing only. A flat is a hall
/// with a short corridor, the bathroom and kitchen on the entrance side, the living room and bedrooms on the far side
/// (the left flat also gets the room behind the staircase). Game scale (D11): doors 1.1 × 2.15 m, halls 1.5 m, stairs
/// 1.3 m wide, about 2.6 m to the ceiling.
/// <para>
/// The facade was built first, so the interior takes its windows: every opening the exterior made is cut through the
/// interior's outer walls where it is, and the rooms fall where they fall behind them. Layouts are invented (D11):
/// believable, not the real building's plan. Footprints this archetype can't fill (not close to a rectangle, too
/// shallow or deep) get no interior and their doors stay shut.
/// </para>
/// </summary>
public static partial class InteriorGenerator
{
    public const string Version = "0.1.0";

    // game scale (D11)
    public const float DoorWidth = 1.3f, DoorHeight = 2.3f, SmallDoor = 1.1f;
    private const float Half = 0.07f;          // half a partition's thickness
    private const float OuterT = 0.3f;         // the outer wall, inside the facade line
    private const float GlassAt = 0.21f;       // the interior's window glass, behind the facade (the exterior's is at 0.2)
    private const float Slab = 0.2f;
    private const float Inset = 0.012f;        // the interior's openings, inside the exterior's (no cracks, no flicker)
    // roomy (Tom, 20 Nov: "very cramped"): a 3.8 m staircase with 1.75 m flights, 2.1 m halls, 1.9 m corridors;
    // the landing, flights and half landing shrink toward the tight sizes only where the block is too shallow
    private const float Bath = 2.5f;
    private const float Corridor = 1.9f, RoomTarget = 5f, MinRoom = 3.2f;
    // narrow blocks (D37): where the roomy staircase would leave no flat beside it, the tight one and a narrower hall
    private static readonly (float Core, float Hall, float MinFlat) RoomyPlan = (1.9f, 2.1f, 4.6f), TightPlan = (1.45f, 1.6f, 3.6f);
    private static readonly (float Landing, float Run, float Half) Roomy = (2.0f, 2.7f, 1.9f), Tight = (1.3f, 2.3f, 1.3f);

    /// <summary>The interior of a building, or null when its footprint doesn't suit a staircase block.</summary>
    public static InteriorModel? Generate(Shell shell) => Generate(shell, out _);

    /// <summary>Whether interiors are furnished (NoorFengShui, D38), for the overloads that don't say. Set it once,
    /// before generating; never while other threads generate (D56): say <c>furnish</c> to the overloads that take it
    /// instead.</summary>
    public static bool Furnish = true;

    /// <summary>As <see cref="Generate(Shell)"/>, saying why not when there's no interior. The generator plans first
    /// (<see cref="Plan"/>) and then builds that plan, exactly as it builds an authored one (D48).</summary>
    public static InteriorModel? Generate(Shell shell, out string why) => Generate(shell, out why, Furnish);

    /// <summary>As <see cref="Generate(Shell, out string)"/>, furnished or not (D56: safe on many threads at once,
    /// unlike changing <see cref="Furnish"/>).</summary>
    public static InteriorModel? Generate(Shell shell, out string why, bool furnish)
    {
        using var _ = new InvariantText();
        var plan = Plan(shell, out why);
        if (plan == null) return null;
        return new Work(shell).Build(plan, furnish);
    }

    /// <summary>The plan the generator would build for a shell (D48), without building it, or null (and why) when the
    /// building can't have an interior yet. The same plan as <see cref="InteriorModel.ToAuthoredPlan"/> of
    /// <see cref="Generate(Shell)"/>'s model.</summary>
    public static AuthoredPlan? Plan(Shell shell, out string why)
    {
        using var _ = new InvariantText();
        var w = new Work(shell);
        var plan = w.Plan();
        why = w.Why;
        if (plan == null && SecondTry(shell) is { } again) { why = ""; plan = again; }   // D68
        if (plan != null) OpenWings(shell, plan);   // D69
        return plan;
    }

    /// <summary>The interior built from an authored plan (D48): walls between its rooms, its doorways, the outer walls
    /// with the facade's windows, floors, ceilings, stairs, physics, markers, decay and furniture for the rooms' kinds.
    /// The plan is checked first (<see cref="Check"/>); a plan with errors gives null and the reasons in
    /// <paramref name="why"/>, never broken geometry.</summary>
    public static InteriorModel? Generate(Shell shell, AuthoredPlan plan, out string why) => Generate(shell, plan, out why, Furnish);

    /// <summary>As <see cref="Generate(Shell, AuthoredPlan, out string)"/>, furnished or not (D56).</summary>
    public static InteriorModel? Generate(Shell shell, AuthoredPlan plan, out string why, bool furnish)
    {
        using var _ = new InvariantText();
        var report = Check(shell, plan);
        if (report.HasErrors)
        {
            why = string.Join("; ", report.Issues.Where(i => i.Severity == Severity.Error).Select(i => $"{i.Code}: {i.Message}"));
            return null;
        }
        why = "";
        var m = new Work(shell).Build(plan, furnish);
        foreach (var i in report.Issues) m.Report.Issues.Add(i);
        return m;
    }

    private sealed record RoomPlan(string Id, string Kind, string? Flat, List<(Vector2 Min, Vector2 Max)> Rects);
    private sealed record DoorPlan(bool AlongU, float C, float Mid, float Width, float Height, string A, string B, bool Leaf);
    private sealed record Hole(float A0, float A1, float Y0, float Y1, string Kind);

    private sealed partial class Work(Shell s)
    {
        public string Why = "";
        private bool _shopFlats;                              // a shop with flats over it (D64)
        private Frame _f;
        private string _id = "";                              // the interior's id (room ids start with it)
        private readonly List<(float U, bool Back, float Half)> _approach = [];   // the section's entrances (u; a shop's service door at the back, D64), each with a way up to it
        private float _uMin, _uMax, _depth, _u0, _u1, _v0, _v1, _dc;
        // the section's own front line inside (D59): the staircase is measured from it on every storey, while a
        // ground floor set back behind columns has its walls (_vF, _v0…) further in
        private float _sv0;
        // how far the ground floor stands back behind columns on each side (0 front, 1 back, 2, 3 the ends; D59)
        private readonly float[] _inset = new float[4];
        private bool GroundSetBack => _inset[0] > 0 || _inset[1] > 0 || _inset[2] > 0 || _inset[3] > 0;
        // on the storey being planned: the landing's middle and length along the staircase's side walls, where the
        // flats' doors open off it (the landing reaches back to the door behind the columns on a set-back ground floor)
        private float LandMid => _v0 == _sv0 ? _v0 + Landing * 0.5f : (_v0 + _sv0 + Landing) * 0.5f;
        private float LandLen => _v0 == _sv0 ? Landing : _sv0 + Landing - _v0;
        private readonly List<float> _cores = [];
        private int _coreBase, _sections;
        private float _vF;                                    // the section's front line (v)
        private float Landing, StairRun, HalfLanding;          // this section's staircase (roomy where it fits)
        private float CoreHalf, Hall, MinFlat;                 // this section's staircase width, hall, narrowest flat
        private readonly List<(int Side, float A0, float A1, float Y0, float Y1, string Kind)> _segOpen = [];
        private InteriorModel _m = null!;
        private Rng _look = null!, _decay = null!;
        private string _wallpaperA = "", _wallpaperB = "";
        // per storey while building
        private List<RoomPlan> _rooms = [];
        private List<DoorPlan> _doors = [];

        private float F(int st) => s.Datum + st * s.StoreyHeight;
        private float C(int st) => F(st) + s.StoreyHeight - Slab;

        /// <summary>The plan (D48): what goes where, storey by storey, before anything is built.</summary>
        public AuthoredPlan? Plan()
        {
            _id = $"{s.Id}/interior";
            if (s.Style == "plain" && _mode == "") return PlanPlain();   // D67: the plan its use calls for
            if (s.Style == "house" || _mode == "house" || AsHouse) return PlanHouse();   // D45
            if (s.Style is "farm" or "garages" || _mode == "room") return PlanOutbuilding();   // D67
            // D64: a free-standing shop; with storeys over it and a staircase door of its own, planned as a tenement is
            // (the shop beside the staircase, flats above), else only its ground floor
            if (s.Style == "shop" && !_shopFlats)
                return s.Levels > 1 && new Work(s) { _shopFlats = true }.Plan() is { } over ? over : PlanShop();
            // D49: the tenement, planned on the block's sections and staircases; and socialist realism's blocks (D57), street
            // fronts of flats over shops in the same tradition, round courtyards like the tenement's
            // D65: works and warehouses: one hall, or with several storeys a staircase and a hall on each
            if (s.Style == "industrial" && !_hallStairs)
                return s.Levels > 1 && new Work(s) { _hallStairs = true }.Plan() is { } works ? works : PlanHall();
            if (s.Style is "church" or "orthodox_church" or "mosque") return PlanWorship();   // D66
            bool kam = s.Style is "kamienica" or "socrealism" || _shopFlats;
            // D60: offices and public buildings, the corridor building
            if (_mode == "office" && s.Type is "hospital" or "clinic") (_roomKind, _roomTarget, _roomMin) = ("ward", 5.0f, 3.2f);
            bool office = _mode == "office" || s.Style == "office" || s.Style == "brutalism" && s.Type is not ("apartments" or "residential" or "yes" or null);
            // D61: schools and kindergartens are corridor buildings too, with classrooms and playrooms; a fire station
            // is planned by its doors
            bool civic = s.Style == "civic", fire = civic && s.Type == "fire_station";
            if (civic && !fire)
            {
                office = true;
                (_roomKind, _roomTarget, _roomMin) = s.Type == "kindergarten" ? ("playroom", 6.0f, 4.0f) : ("classroom", 7.2f, 4.0f);
            }
            var ring = s.Outer;
            int n = ring.Count;
            if (n < 3) return null;
            // round a courtyard (D68): blocks of flats are planned as the tenements there are, offices and schools only
            // where no passage runs through their ground floor
            if (s.Yards.Count > 0 && !kam)
            {
                if (!Second) { Why = "round a courtyard"; return null; }
                if ((office || civic) && s.Passages.Count > 0) { Why = "a passage runs through the ground floor"; return null; }
            }
            string label = kam ? "kamienica" : civic ? "civic" : office ? "office" : "block";
            if (Second && !kam && !office && !civic) kam = true;
            // the main wall: the one with the most entrances on it (then the longest)
            int bestEdge = -1, bestCount = 0; float bestLen = 0;
            for (int i = 0; i < n; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % n];
                float len = Vector2.Distance(a, b);
                if (len < LeastWall) continue;
                var dir = (b - a) / len; var outN = new Vector2(-dir.Y, dir.X);
                // a door on the wall, or on the ground floor's wall behind its columns (D59)
                float Behind(EntranceDoor e) => s.SetBacks.Where(sb => Vector2.Dot(sb.Out, outN) > 0.99f && Polygon.DistanceToSegment(sb.A, a, b) < 0.3f && Polygon.DistanceToSegment(sb.B, a, b) < 0.3f)
                    .Select(sb => sb.Depth).DefaultIfEmpty(0f).Max();
                int count = s.Entrances.Count(e => (Polygon.DistanceToSegment(new Vector2(e.Position.X, e.Position.Z), a, b) < 0.6f
                                                    || Behind(e) > 0 && MathF.Abs(Polygon.DistanceToSegment(new Vector2(e.Position.X, e.Position.Z), a, b) - Behind(e)) < 0.6f)
                                                   && Vector2.Dot(new Vector2(e.Out.X, e.Out.Z), outN) > 0.9f);
                if (count > bestCount || count == bestCount && count > 0 && len > bestLen) { bestEdge = i; bestCount = count; bestLen = len; }
            }
            if (bestEdge < 0) { Why = "no entrance on a wall of 6 m or more"; return null; }
            var ea = ring[bestEdge]; var eb = ring[(bestEdge + 1) % n];
            var d = Vector2.Normalize(eb - ea);
            _f = new Frame(ea, d, new Vector2(d.Y, -d.X));

            // the rectangle the interior fills (D33): along the door wall, as far as the outline keeps its front on
            // that line and stays deep enough, and only as deep as its shallowest part. Stepped slabs give up the steps
            // (rooms there are blind at the back, the space behind is left solid) instead of having no interior at all.
            var local = ring.Select(p => _f.Local(p)).ToList();
            // a courtyard's walls count too (D52): the front house ends at the yard
            var yards = s.Yards.Select(y => y.Select(p => _f.Local(p)).ToList()).ToList();
            float uLo = local.Min(p => p.U), uHi = local.Max(p => p.U);
            const float step = 0.5f;
            int ns = Math.Max(1, (int)((uHi - uLo) / step));
            var lo = new float[ns]; var hi = new float[ns];
            for (int k = 0; k < ns; k++)
            {
                float u = uLo + (k + 0.5f) * (uHi - uLo) / ns;
                var xs = new List<float>();
                foreach (var rg in yards.Prepend(local))
                    for (int i = 0; i < rg.Count; i++)
                    {
                        var (pa, pb) = (rg[i], rg[(i + 1) % rg.Count]);
                        if ((pa.U <= u) == (pb.U <= u)) continue;
                        xs.Add(pa.V + (u - pa.U) / (pb.U - pa.U) * (pb.V - pa.V));
                    }
                xs.Sort();
                // the front-most piece of the outline across this line: its front and back
                lo[k] = float.MaxValue; hi[k] = float.MinValue;
                if (xs.Count >= 2) { lo[k] = xs[0]; hi[k] = xs[1]; }
            }
            float cell = (uHi - uLo) / ns;
            float Su(int k) => uLo + (k + 0.5f) * cell;
            // sections: runs of samples deep enough whose front stays on one line (a stepped slab gives several)
            var runs = new List<(int A, int B)>();
            for (int k = 0; k < ns;)
            {
                if (hi[k] - lo[k] < LeastDepth) { k++; continue; }
                int j = k;
                while (j + 1 < ns && hi[j + 1] - lo[j + 1] >= LeastDepth && MathF.Abs(lo[j + 1] - lo[k]) <= 0.35f) j++;
                runs.Add((k, j));
                k = j + 1;
            }

            var plan = NewPlan(_hallStairs ? "industrial" : _shopFlats ? "shop" : label, s.Levels);
            var whys = new List<string>();
            foreach (var (ra, rb) in runs)
            {
                // the ends: the outline's own ends when the run reaches them, else half a sample in
                _uMin = ra == 0 ? uLo : Su(ra) - cell * 0.5f + 0.05f;
                _uMax = rb == ns - 1 ? uHi : Su(rb) + cell * 0.5f - 0.05f;
                // where the outline turns a corner between the last sample out and the first in (an L's inner corner,
                // a step), the section ends at that corner, not half a sample on: past it the box was outside (D62)
                {
                    float a0 = Su(ra) - cell, a1 = Su(ra), b0 = Su(rb), b1 = Su(rb) + cell;
                    if (ra > 0 && local.Where(p => p.U > a0 && p.U <= a1).Select(p => p.U).DefaultIfEmpty(float.NaN).Max() is var ca && !float.IsNaN(ca)) _uMin = ca;
                    if (rb < ns - 1 && local.Where(p => p.U >= b0 && p.U < b1).Select(p => p.U).DefaultIfEmpty(float.NaN).Min() is var cb && !float.IsNaN(cb)) _uMax = cb;
                }
                // (its front and back from the samples inside its ends: an end sample can catch a leaning end wall and
                // cost the whole section its depth; the fit below sees to the ends, D62)
                int ka = rb - ra >= 4 ? ra + 1 : ra, kb = rb - ra >= 4 ? rb - 1 : rb;
                _vF = Enumerable.Range(ka, kb - ka + 1).Max(k => lo[k]);
                _depth = Enumerable.Range(ka, kb - ka + 1).Min(k => hi[k]);
                // a real outline's walls are seldom square: the box fitted inside it, each side pulled in to where the
                // wall is all along it (the samples only saw the walls at their own lines) (D62)
                FitInside(yards.Prepend(local).ToList(), ref _uMin, ref _vF, ref _uMax, ref _depth);
                // an end that cuts through the building (at an L's inner corner the back wall runs on past it) moves in,
                // 1.5 m at most, to miss the windows of the front and back walls it meets (D62)
                {
                    var spans = s.Openings.Select(o => (A: _f.Local(o.A), B: _f.Local(o.B)))
                        .Where(x => MathF.Abs((x.A.V + x.B.V) * 0.5f - _vF) < 0.7f || MathF.Abs((x.A.V + x.B.V) * 0.5f - _depth) < 0.7f)
                        .Select(x => (Lo: MathF.Min(x.A.U, x.B.U), Hi: MathF.Max(x.A.U, x.B.U))).ToList();
                    bool Hit(float line) => spans.Any(o => line > o.Lo - 0.15f && line < o.Hi + 0.15f);
                    if (ra > 0 && Hit(_uMin + OuterT))
                        for (float g = 0.05f; g <= 1.5f; g += 0.05f) if (!Hit(_uMin + g + OuterT)) { _uMin += g; break; }
                    if (rb < ns - 1 && Hit(_uMax - OuterT))
                        for (float g = 0.05f; g <= 1.5f; g += 0.05f) if (!Hit(_uMax - g - OuterT)) { _uMax -= g; break; }
                }
                if (Second && _depth - _vF > 20f) _depth = _vF + (kam ? 13f : 16f);   // (what's behind stays solid, D68)
                if (_depth - _vF > 20f || _uMax - _uMin < LeastWidth) { whys.Add($"a section {_uMax - _uMin:0.0} x {_depth - _vF:0.0} m"); continue; }
                _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT;
                _sv0 = _v0;
                // a ground floor behind columns (D59): how far in on each side, and enough left to plan
                GroundInsets();
                if (_v1 - _inset[1] - (_v0 + _inset[0]) < 4f || _u1 - _inset[3] - (_u0 + _inset[2]) < 6f)
                { whys.Add("the ground floor behind its columns is too small for rooms"); continue; }
                // the staircase as roomy as the depth allows, leaving at least 3.4 m of rooms behind it
                float room = _v1 - 3.4f - _v0, want = Roomy.Landing + Roomy.Run + Roomy.Half, least = Tight.Landing + Tight.Run + Tight.Half;
                float t = Math.Clamp((room - least) / (want - least), 0f, 1f);
                Landing = Tight.Landing + (Roomy.Landing - Tight.Landing) * t;
                StairRun = Tight.Run + (Roomy.Run - Tight.Run) * t;
                HalfLanding = Tight.Half + (Roomy.Half - Tight.Half) * t;
                // its landing reaches back to the door behind the columns (D59): upstairs, a generous landing; the flights
                // give way first (as tight as still climbs) so the rooms behind keep their depth, 2.5 m at least
                if (_inset[0] > 0)
                {
                    Landing = MathF.Max(Landing, _inset[0] + 1.4f);   // 1.4 m behind the door: the flats' doors off it 1.2 m wide
                    if (_v0 + Landing + StairRun + HalfLanding > _v1 - 3.4f) (StairRun, HalfLanding) = (Tight.Run, Tight.Half);
                }
                _dc = _v0 + Landing + StairRun + HalfLanding;
                if (s.Levels == 1) _dc = MathF.Min(_dc, _v0 + Landing + 1.0f);   // one storey (D61): an entrance hall, no stairs
                if (_inset[0] > 0 && _dc > _v1 - 2.5f) { whys.Add("no staircase fits behind the columns"); continue; }

                // the staircases: the entrances on this section's front, far enough apart and clear of the ends
                (CoreHalf, Hall, MinFlat) = TightPlan;
                _cores.Clear();
                var mine = new List<EntranceDoor>();
                // a fire station's vehicle doors (D61) open into the garage, not onto a staircase
                var rollers = fire ? s.Openings.Where(o => o.Kind == "roller").Select(o => (A: MathF.Min(_f.Local(o.A).U, _f.Local(o.B).U), B: MathF.Max(_f.Local(o.A).U, _f.Local(o.B).U))).ToList() : [];
                foreach (var e in s.Entrances.OrderBy(e => _f.Local(new Vector2(e.Position.X, e.Position.Z)).U))
                {
                    var (u, v) = _f.Local(new Vector2(e.Position.X, e.Position.Z));
                    // (or on the ground floor's wall behind the columns, D59)
                    bool onFront = (MathF.Abs(v - _vF) < 0.6f || _inset[0] > 0 && MathF.Abs(v - _vF - _inset[0]) < 0.6f)
                                   && Vector2.Dot(new Vector2(e.Out.X, e.Out.Z), -_f.In) > 0.9f && u > _uMin && u < _uMax;
                    if (!onFront) continue;
                    if (fire)
                    {
                        if (_cores.Count > 0 || rollers.Any(r => u > r.A - 0.1f && u < r.B + 0.1f)) continue;
                        // the staff door's staircase, between the garage (its wall clear of the vehicle doors, 3 m wide
                        // at least) and the end wall, its landing in front of the door; flush with the end wall when
                        // there'd be no room beside it; the narrowest that climbs where it's tight, and on one storey
                        // an entrance hall as narrow as 1.8 m
                        float left = rollers.Where(r => r.A < u).Select(r => r.B + 0.25f).DefaultIfEmpty(_u0).Max();
                        left = MathF.Max(left, _u0 + 3.0f);
                        foreach (float h in s.Levels > 1 ? new[] { TightPlan.Core, 1.3f } : new[] { TightPlan.Core, 1.3f, 1.1f, 0.9f })
                        {
                            float cLo = MathF.Max(u - (h - 0.6f), left + h), cHi = MathF.Min(u + (h - 0.6f), _u1 - h);
                            if (cLo > cHi + 1e-4f) continue;
                            float uc = Math.Clamp(u, cLo, cHi);
                            if (_u1 - (uc + h) < 2.6f && cHi >= _u1 - h - 1e-4f) uc = _u1 - h;
                            CoreHalf = h;
                            _cores.Add(uc); mine.Add(e);
                            break;
                        }
                        continue;
                    }
                    bool fits = (u - CoreHalf - MinFlat >= _u0 - 0.01f || u - CoreHalf >= _u0 + 0.5f) && u + CoreHalf <= _u1 - 0.5f;
                    if (fits && (_cores.Count == 0 || u - _cores[^1] >= 7.5f)) { _cores.Add(u); mine.Add(e); }
                }
                if (_cores.Count == 0) { whys.Add(fire ? "no staff door beside the vehicle doors" : $"no staircase fits in a {_uMax - _uMin:0.0} m section"); continue; }
                if (office && !OfficeFits(out var ow)) { whys.Add(ow); continue; }
                // roomy unless a flat beside some staircase would be too narrow for it (a fire station's is the tight one, D61)
                if (!fire)
                {
                    var bnd = new List<float> { _u0 };
                    for (int i = 1; i < _cores.Count; i++) bnd.Add((_cores[i - 1] + _cores[i]) * 0.5f);
                    bnd.Add(_u1);
                    bool roomy = true;
                    for (int i = 0; i < _cores.Count; i++)
                        foreach (float wdt in new[] { _cores[i] - RoomyPlan.Core - bnd[i], bnd[i + 1] - _cores[i] - RoomyPlan.Core })
                            if (wdt < RoomyPlan.MinFlat && wdt + RoomyPlan.Core - TightPlan.Core >= TightPlan.MinFlat) roomy = false;
                    (CoreHalf, Hall, MinFlat) = roomy ? RoomyPlan : TightPlan;
                }
                // a tenement's staircase stands in its door's bay (D49): the narrow one where the roomy one would run
                // into the windows (or shop fronts) of the bays beside it
                if (kam)
                {
                    KamSection();
                    KamPassages();
                    bool Hits(float half) => _cores.Any(e => _kamOpen.Any(o => o.Side == 0 && (e - half > o.A0 - 0.15f && e - half < o.A1 + 0.15f || e + half > o.A0 - 0.15f && e + half < o.A1 + 0.15f)));
                    if (CoreHalf > TightPlan.Core && Hits(CoreHalf) && !Hits(TightPlan.Core)) (CoreHalf, Hall, MinFlat) = TightPlan;
                }

                var sec = new AuthoredSection { Box = new PlanRect(_uMin, _vF, _uMax, _depth) };
                for (int i = 0; i < _cores.Count; i++)
                {
                    sec.Entrances.Add(new AuthoredEntrance { Door = mine[i].Id, Room = $"{_id}/s0/c{_coreBase + i}/stair" });
                    if (s.Levels > 1) sec.Stairs.Add(new AuthoredStair { Kind = "dogleg", U = _cores[i], HalfWidth = CoreHalf, Landing = Landing, Run = StairRun, HalfLanding = HalfLanding });
                }
                if (!kam) SectionOpenings();   // the block's walls miss the windows too (D58)
                for (int st = 0; st < s.Levels; st++)
                {
                    // the ground floor behind its columns: planned in its own, smaller outline (D59)
                    var groundBox = st == 0 && GroundSetBack ? GroundBox() : null;
                    if (groundBox != null) Ground(groundBox);
                    if (kam) KamStorey(st); else if (_hallStairs) HallStorey(st, _cores.Select(e => (e - CoreHalf - 1.6f, e + CoreHalf + 1.6f)).ToList()); else if (fire) FireStorey(st); else if (office) OfficeStorey(st); else Storey(st);
                    var sto = StoreyOf(st);
                    if (groundBox != null) { sto.Box = _sec.ToPlan(groundBox); Ground(null); }
                    sec.Storeys.Add(sto);
                }
                if (kam) foreach (var (sd, sr) in _kamEntrances) sec.Entrances.Add(new AuthoredEntrance { Door = sd, Room = sr });
                _coreBase += _cores.Count;
                if (_civicFail != null) { whys.Add(_civicFail); _civicFail = null; continue; }
                // an office building's section with no room for offices beside its staircase isn't one (D60)
                if (office && !sec.Storeys.SelectMany(x => x.Rooms).Any(r => r.Kind is "office" or "meeting" or "classroom" or "playroom" or "ward"))
                { whys.Add($"no room for {(civic ? _roomKind : "office")}s beside the staircase"); continue; }
                plan.Sections.Add(sec);
            }
            // the courtyard's wings (D53), behind a front house that has an interior
            if (kam && yards.Count > 0 && plan.Sections.Count > 0) KamWings(plan, local, yards, whys);
            // a fire station with a hose tower inside has its plan checked before it's built (D61: rooms cut round it)
            if (fire && s.Shafts.Count > 0 && plan.Sections.Count > 0 && Check(s, plan) is { HasErrors: true } rep)
            {
                Why = "the plan doesn't hold: " + string.Join("; ", rep.Issues.Where(i => i.Severity == Severity.Error).Select(i => i.Message).Take(3));
                return null;
            }
            if (plan.Sections.Count == 0)
            {
                Why = runs.Count == 0 ? $"footprint {uHi - uLo:0.0} m long: nowhere 8.5 m deep behind a door wall" : string.Join("; ", whys);
                return null;
            }
            return plan;
        }

        /// <summary>Pulls a box (in the frame) in until it stands inside the outline's rings: across it at a few
        /// heights and along it at a few places, the stretch of floor through its middle bounds each side (D62).</summary>
        private static void FitInside(List<List<(float U, float V)>> rings, ref float u0, ref float v0, ref float u1, ref float v1)
        {
            // where the rings cross a line (along u at v = at, or along v at u = at): the span holding mid
            (float Lo, float Hi)? Span(bool alongU, float at, float mid)
            {
                var xs = new List<float>();
                foreach (var rg in rings)
                    for (int i = 0; i < rg.Count; i++)
                    {
                        var (pa, pb) = (rg[i], rg[(i + 1) % rg.Count]);
                        float ca = alongU ? pa.V : pa.U, cb = alongU ? pb.V : pb.U;
                        if ((ca <= at) == (cb <= at)) continue;
                        float t = (at - ca) / (cb - ca);
                        xs.Add(alongU ? pa.U + t * (pb.U - pa.U) : pa.V + t * (pb.V - pa.V));
                    }
                xs.Sort();
                for (int i = 0; i + 1 < xs.Count; i += 2)
                    if (xs[i] <= mid && mid <= xs[i + 1]) return (xs[i], xs[i + 1]);
                return null;
            }
            const int n = 12;
            for (int pass = 0; pass < 2; pass++)
            {
                float um = (u0 + u1) * 0.5f, vm = (v0 + v1) * 0.5f;
                for (int k = 0; k <= n; k++)
                {
                    float v = v0 + (v1 - v0) * (0.002f + 0.996f * k / n);
                    if (Span(true, v, um) is { } su) { u0 = MathF.Max(u0, su.Lo); u1 = MathF.Min(u1, su.Hi); }
                }
                for (int k = 0; k <= n; k++)
                {
                    float u = u0 + (u1 - u0) * (0.002f + 0.996f * k / n);
                    if (Span(false, u, vm) is { } sv) { v0 = MathF.Max(v0, sv.Lo); v1 = MathF.Min(v1, sv.Hi); }
                }
            }
        }

        /// <summary>A section's openings (D33) as a block or a tenement reads them: by the side of the section they're
        /// on; doors with no entrance of the plan behind them stay shut; balcony doors open onto their balconies;
        /// loggias cut into the wall. A shop door the plan uses (D49) opens the bottom of its display window.</summary>
        private void BlockOpenings(List<EntranceDoor> mine, List<EntranceDoor> shops)
        {
            _segOpen.Clear();
            var boxes = ShopBoxes(s);
            foreach (var o in s.Openings)
            {
                if (boxes.Contains(o)) continue;
                var (ua, va) = _f.Local(o.A); var (ub, vb) = _f.Local(o.B);
                float um = (ua + ub) * 0.5f, vm = (va + vb) * 0.5f;
                bool inU = um > _uMin - 0.1f && um < _uMax + 0.1f, inV = vm > _vF - 0.1f && vm < _depth + 0.1f;
                // (or on a ground floor's wall behind columns, D59: that side's line, set in)
                bool On(float x, float line, int k) => MathF.Abs(x - line) < 0.7f || _inset[k] > 0 && MathF.Abs(x - line - (k is 0 or 2 ? _inset[k] : -_inset[k])) < 0.7f;
                int side = inU && On(vm, _vF, 0) ? 0 : inU && On(vm, _depth, 1) ? 1
                         : inV && On(um, _uMin, 2) ? 2 : inV && On(um, _uMax, 3) ? 3 : -1;
                if (side < 0) continue;
                float a0 = side < 2 ? MathF.Min(ua, ub) : MathF.Min(va, vb), a1 = side < 2 ? MathF.Max(ua, ub) : MathF.Max(va, vb);
                // a door with no staircase behind it stays shut: drawn as a door, solid
                string kind = o.Kind;
                // a balcony door is a way out onto its balcony, when the exterior says there is one (D35)
                if (kind == "balcony_door" && !s.Balconies.Any(bs => !bs.Loggia && Vector2.Distance(new Vector2(bs.Position.X, bs.Position.Z), (o.A + o.B) * 0.5f) < 0.8f && MathF.Abs(bs.Position.Y - o.Y0) < 0.3f)) kind = "glass";
                if (kind == "roller") kind = "shut";   // a fire station's vehicle door (D61): shut, seen from the garage
                if (kind == "door" && !mine.Any(e => Vector2.Distance(new Vector2(e.Position.X, e.Position.Z), (o.A + o.B) * 0.5f) < 1.2f)) kind = "shut";
                // a shop's door (D49): the exterior draws it in front of the display window; the interior opens the
                // window from the floor there, a game-scale doorway, and keeps the glass either side
                // (a shop front of plate glass with its door in the middle, socialist realism's, D57, as well as a
                // tenement's display window with a door in front)
                var shop = kind is "glass" or "shopfront" && side < 2 ? shops.FirstOrDefault(e => ShopDoorIn(e, o)) : null;
                if (shop != null)
                {
                    float at = side < 2 ? _f.Local(new Vector2(shop.Position.X, shop.Position.Z)).U : 0;
                    // centred on the exterior's door, slid along to stay inside the window
                    float d0 = Math.Clamp(at - ShopDoor * 0.5f, a0, MathF.Max(a0, a1 - ShopDoor)), d1 = MathF.Min(a1, d0 + ShopDoor);
                    if (d0 - a0 > 0.25f) _segOpen.Add((side, a0, d0, o.Y0, o.Y1, kind));
                    _segOpen.Add((side, d0, d1, shop.Position.Y, o.Y1, "door"));
                    if (a1 - d1 > 0.25f) _segOpen.Add((side, d1, a1, o.Y0, o.Y1, kind));
                    continue;
                }
                _segOpen.Add((side, a0, a1, o.Y0, o.Y1, kind));
            }
            // a passage through the ground floor into the courtyard (D52): open at the street and at the yard, no room in it
            foreach (var pw in PassagesHere())
            {
                _segOpen.Add((0, pw.U0, pw.U1, pw.Y0, pw.Y1, "passage"));
                if (pw.Yard is { } y) _segOpen.Add((1, y.U0, y.U1, pw.Y0, pw.Y1, "passage"));
            }
            // loggias (D36): a recess in the wall from the floor to 0.3 m under the next, the glass at its back
            foreach (var lg in s.Balconies.Where(b => b.Loggia))
            {
                var (lu, lv) = _f.Local(new Vector2(lg.Position.X, lg.Position.Z));
                bool inU = lu > _uMin && lu < _uMax, inV = lv > _vF && lv < _depth;
                int side = inU && MathF.Abs(lv - _vF) < 0.4f ? 0 : inU && MathF.Abs(lv - _depth) < 0.4f ? 1
                         : inV && MathF.Abs(lu - _uMin) < 0.4f ? 2 : inV && MathF.Abs(lu - _uMax) < 0.4f ? 3 : -1;
                if (side < 0) continue;
                float along = side < 2 ? lu : lv;
                _segOpen.Add((side, along - lg.Width * 0.5f, along + lg.Width * 0.5f, lg.Position.Y, lg.Position.Y + s.StoreyHeight - 0.3f, "loggia"));
            }
        }

        /// <summary>The courtyard passages through this section's ground floor (D52): their span on the front wall, the
        /// span where they come out on the back wall (when that's the yard wall), and their floor and ceiling.</summary>
        private List<(float U0, float U1, (float U0, float U1)? Yard, float Y0, float Y1)> PassagesHere()
        {
            var res = new List<(float, float, (float, float)?, float, float)>();
            foreach (var pw in s.Passages)
            {
                var (su, sv) = _f.Local(new Vector2(pw.Street.X, pw.Street.Z));
                if (MathF.Abs(sv - _vF) > 0.7f || su < _uMin || su > _uMax) continue;
                var (yu, yv) = _f.Local(new Vector2(pw.Yard.X, pw.Yard.Z));
                (float, float)? yard = MathF.Abs(yv - _depth) < 0.7f ? (yu - pw.Width * 0.5f, yu + pw.Width * 0.5f) : null;
                res.Add((su - pw.Width * 0.5f, su + pw.Width * 0.5f, yard, MathF.Min(pw.Street.Y, F(0)), pw.Ceiling));
            }
            return res;
        }

        /// <summary>The way into a shop (D49): wider than the exterior's 0.95 m door, to game scale (D11).</summary>
        private const float ShopDoor = 1.15f;

        /// <summary>The exterior draws a shop's door and its stall riser as boxes in front of the display window
        /// (D9); read back from the facade they look like door openings. They are not holes in the wall.</summary>
        private static HashSet<Opening> ShopBoxes(Shell s)
        {
            var res = new HashSet<Opening>(ReferenceEqualityComparer.Instance);
            if (s.ShopDoors.Count == 0) return res;
            var windows = s.Openings.Where(o => o.Kind is "glass" or "shopfront" && s.ShopDoors.Any(d => ShopDoorIn(d, o))).ToList();
            foreach (var o in s.Openings)
            {
                if (o.Kind != "door") continue;
                foreach (var w in windows)
                {
                    var dir = w.B - w.A; float len = dir.Length(); dir /= len;
                    float ta = Vector2.Dot(o.A - w.A, dir), tb = Vector2.Dot(o.B - w.A, dir);
                    if (Polygon.DistanceToSegment(o.A, w.A, w.B) < 0.05f && Polygon.DistanceToSegment(o.B, w.A, w.B) < 0.05f
                        && MathF.Min(ta, tb) > -0.05f && MathF.Max(ta, tb) < len + 0.05f && o.Y1 <= w.Y1 + 0.05f) { res.Add(o); break; }
                }
            }
            return res;
        }

        /// <summary>Whether a shop door stands in a display window: on its line, within its ends, at its foot.</summary>
        private static bool ShopDoorIn(EntranceDoor e, Opening o)
        {
            var p = new Vector2(e.Position.X, e.Position.Z);
            var d = o.B - o.A;
            float len = d.Length();
            if (len < 0.5f) return false;
            float t = Vector2.Dot(p - o.A, d / len);
            return Polygon.DistanceToSegment(p, o.A, o.B) < 0.4f && t > 0.2f && t < len - 0.2f && o.Y0 - e.Position.Y < 0.8f && o.Y0 >= e.Position.Y - 0.1f;
        }

        // ---- materials ----------------------------------------------------------------------------------------------

        private void Materials()
        {
            var mm = _m.Materials;
            // the staircase's oil-painted lower wall (lamperia) and whitewash above, a terrazzo floor
            string paint = _look.Weighted<string>([("6f8f7a", 3), ("7d93a8", 2), ("a89a78", 2), ("8a6f5a", 1), ("9aa36f", 1)]);
            mm["stair_paint"] = Kit.Mat("stair_paint", paint, 0.45f);
            mm["stair_wall"] = Kit.Mat("stair_wall", "e4e1d8", 0.95f);
            mm["terrazzo"] = Kit.Mat("terrazzo", "8e8a82", 0.7f);
            mm["stair"] = Kit.Mat("stair", "7b776f", 0.75f);
            mm["rail"] = Kit.Mat("rail", "3e4a45", 0.5f, 0.4f);
            // flats: plaster, wallpaper in two shades, tiles in the bathroom, parquet, lino
            mm["plaster"] = Kit.Mat("plaster", "e8e3d6", 0.95f);
            _wallpaperA = "wallpaper"; _wallpaperB = "wallpaper_b";
            mm["wallpaper"] = Kit.Mat("wallpaper", _look.Weighted<string>([("d9cfae", 2), ("c9d3c0", 2), ("d8c2b0", 2), ("bfc8d0", 1), ("d6b98f", 1)]), 0.9f);
            mm["wallpaper_b"] = Kit.Mat("wallpaper_b", _look.Weighted<string>([("e3d9c0", 2), ("b9c6b4", 1), ("cbb5a4", 2), ("c3ccd6", 1), ("a7b49c", 1)]), 0.9f);
            mm["kitchen"] = Kit.Mat("kitchen", _look.Weighted<string>([("e9e0b8", 2), ("dfe6d8", 1), ("e6d3b8", 1)]), 0.8f);
            mm["tile"] = Kit.Mat("tile", _look.Weighted<string>([("e9ece8", 3), ("bcd2d8", 2), ("d9cba8", 1), ("9fb7a4", 1)]), 0.3f);
            mm["parquet"] = Kit.Mat("parquet", _look.Weighted<string>([("8a6142", 3), ("9c7450", 2), ("6e4c35", 1)]), 0.6f);
            mm["lino"] = Kit.Mat("lino", _look.Weighted<string>([("7f7a68", 2), ("6c7766", 1), ("8a7660", 1)]), 0.55f);
            mm["floor_tile"] = Kit.Mat("floor_tile", _look.Weighted<string>([("b8b0a2", 2), ("8f5a46", 1), ("9aa1a3", 1)]), 0.4f);
            mm["ceiling"] = Kit.Mat("ceiling", "eeece6", 0.95f);
            mm["door_leaf"] = Kit.Mat("door_leaf", _look.Weighted<string>([("9a7a55", 2), ("d9d4c6", 1), ("6b5240", 1)]), 0.6f);
            mm["window"] = Kit.Mat("window", "9fb9c8", 0.04f, 0.15f, 0.32f);
            mm["glass_block"] = Kit.Mat("glass_block", "c9d8da", 0.3f, 0f, 0.55f);
            mm["loggia_floor"] = Kit.Mat("loggia_floor", "8b8984", 0.9f);
            // abandonment (D46): everything grimier, and rubble
            if (s.Decay > 0)
            {
                var stain = new Vector3(0.26f, 0.23f, 0.19f);
                foreach (var (role, md) in mm.ToList())
                    mm[role] = md with { Color = Vector3.Lerp(md.Color, stain * (md.Color.X + md.Color.Y + md.Color.Z) / 1.2f, s.Decay * 0.45f), Roughness = MathF.Min(1, md.Roughness + s.Decay * 0.3f) };
                mm["rubble"] = Kit.Mat("rubble", "9c958a", 1f);   // plaster and brick dust
                mm["boards_old"] = Kit.Mat("boards_old", "47392b", 0.95f);
            }
        }

        private string WallRole(string? kind, string? flat) => kind switch
        {
            null => "",
            not null when Outbuilding && kind != "shop" => "out_wall",
            "ward" => "lamperia",
            not "stair" when FreeHall || FreeWorship => "plaster",   // whitewash all over (D65)
            // a free-standing shop is painted and tiled, not papered (D64)
            "shop" or "backroom" or "office" when FreeShop => "plaster",
            "toilet" when FreeShop => "tile",
            "stair" => "lamperia",
            "hall" => "plaster",
            "bathroom" => "tile",
            "kitchen" => "kitchen",
            "storage" or "garage" => "plaster",
            "classroom" => "lamperia",
            "playroom" => "kitchen",
            "bedroom" => flat != null && (Rng.Fnv1a(flat) & 1) == 1 ? _wallpaperB : _wallpaperA,
            _ => _wallpaperA,
        };

        private bool FreeShop => _plan.Archetype == "shop";

        private string FloorRole(string kind) => kind switch
        {
            not "shop" when Outbuilding => "out_floor",
            "ward" => "lino",
            "workshop" or "warehouse" => "terrazzo",   // the colour of bare concrete (D65)
            "prayer_hall" => "carpet",                   // D66: stone in a church, boards in an Orthodox one
            "nave" or "sanctuary" or "porch" when s.Style == "orthodox_church" => "parquet",
            "nave" or "porch" => "terrazzo",
            "toilet" or "changing" when FreeHall => "floor_tile",
            "office" when FreeHall => "lino",
            "shop" or "backroom" or "toilet" when FreeShop => "floor_tile",
            "office" when FreeShop => "lino",
            "stair" => "terrazzo",
            "hall" or "classroom" or "playroom" => "lino",
            "garage" => "terrazzo",
            "bathroom" or "kitchen" => "floor_tile",
            _ => "parquet",
        };

        // ---- planning ---------------------------------------------------------------------------------------------

        private void Storey(int st)
        {
            _rooms = [];
            _doors = [];
            var bounds = new List<float> { _u0 };
            for (int i = 1; i < _cores.Count; i++)
            {
                // the wall between two staircases' flats runs front to back: clear of the windows of both walls (D58).
                // Where that leaves a flat whose own walls can't miss them, a few places are tried, each with the two
                // flats beside it planned, and the one whose walls run into the fewest openings kept (D62)
                float mid = (_cores[i - 1] + _cores[i]) * 0.5f, lo = _cores[i - 1] + CoreHalf + MinFlat, hi = _cores[i] - CoreHalf - MinFlat;
                if (lo >= hi) { bounds.Add(mid); continue; }
                float first = ClearCutBoth(mid, st, lo, hi);
                // (the first choice, then every quarter metre clear of the front's windows, nearest the middle first)
                var tries = new List<float> { first };
                for (float x = lo; x <= hi; x += 0.25f) if (!Blocked(x, 0)) tries.Add(ClearCut(x, 1, st, MathF.Max(lo, x - 0.2f), MathF.Min(hi, x + 0.2f)));
                tries = tries.Take(1).Concat(tries.Skip(1).OrderBy(x => MathF.Abs(x - mid))).ToList();
                float best = first; int bestHits = int.MaxValue;
                foreach (float x in tries.Select(x => Math.Clamp(x, lo, hi)).Distinct())
                {
                    int r0 = _rooms.Count, d0 = _doors.Count;
                    Flat(st, _coreBase + i - 1, _cores[i - 1], +1, x - (_cores[i - 1] + CoreHalf), "");
                    Flat(st, _coreBase + i, _cores[i], -1, _cores[i] - CoreHalf - x, "");
                    int hits = _rooms.Skip(r0).SelectMany(r => r.Rects).Sum(q => WallHits(q, st)) + (Blocked(x, 0) ? 1 : 0) + (Blocked(x, 1) ? 1 : 0);
                    _rooms.RemoveRange(r0, _rooms.Count - r0);
                    _doors.RemoveRange(d0, _doors.Count - d0);
                    if (hits < bestHits) { bestHits = hits; best = x; }
                    if (hits == 0) break;
                }
                bounds.Add(best);
            }
            bounds.Add(_u1);
            bool Blocked(float x, int side) => _kamOpen.Any(o => o.Side == side && o.St == st && x > o.A0 - 0.15f && x < o.A1 + 0.15f);
            for (int i = 0; i < _cores.Count; i++)
            {
                float e = _cores[i];
                string core = $"{_id}/s{st}/c{_coreBase + i}/stair";
                _rooms.Add(new RoomPlan(core, "stair", null, [(new Vector2(e - CoreHalf, _v0), new Vector2(e + CoreHalf, _dc))]));
                Flat(st, _coreBase + i, e, -1, e - CoreHalf - bounds[i], core);
                Flat(st, _coreBase + i, e, +1, bounds[i + 1] - (e + CoreHalf), core);
            }
        }

        /// <summary>How many of a room rectangle's end walls (along v) run into an opening of the front or back wall
        /// they meet, on storey <paramref name="st"/> (D62).</summary>
        private int WallHits((Vector2 Min, Vector2 Max) q, int st)
        {
            int n = 0;
            foreach (float x in new[] { q.Min.X, q.Max.X })
            {
                if (x <= _u0 + 0.01f || x >= _u1 - 0.01f) continue;
                if (q.Min.Y <= _v0 + 0.01f && _kamOpen.Any(o => o.Side == 0 && o.St == st && x > o.A0 - 0.15f && x < o.A1 + 0.15f)) n++;
                if (q.Max.Y >= _v1 - 0.01f && _kamOpen.Any(o => o.Side == 1 && o.St == st && x > o.A0 - 0.15f && x < o.A1 + 0.15f)) n++;
            }
            return n;
        }

        /// <summary>One flat beside a staircase: <paramref name="side"/> −1 left (it also takes the room behind the
        /// staircase), +1 right; <paramref name="width"/> from the staircase wall to the section's edge.</summary>
        private void Flat(int st, int ci, float e, int side, float width, string core)
        {
            if (width < MinFlat) return;   // too narrow: left as a sealed void (no door to it)
            string id = $"{_id}/s{st}/c{ci}/{(side < 0 ? "L" : "R")}";
            float cw = e + side * CoreHalf, a = _dc, k = side < 0 ? 2 * CoreHalf : 0f;
            float U(float x) => cw + side * x;
            float X(float u) => (u - cw) * side;
            // a wall's place near x within lo..hi (in x), clear of the windows of the wall it meets (D58)
            float Cut(float x, float lo, float hi, int wall) =>
                lo > hi ? x : Math.Clamp(X(ClearCut(U(x), wall, st, MathF.Min(U(lo), U(hi)), MathF.Max(U(lo), U(hi)))), lo, hi);
            // the hall's wall meets the front wall: it moves to miss its windows, from 1.2 m wide up to 1.3 m wider than
            // planned, never so wide that the kitchen beside it goes
            float hallMax = width - Hall >= Bath + 2.2f ? width - (Bath + 2.2f) : width - 1.6f;
            float hall = Cut(Hall, 1.2f, MathF.Max(1.2f, MathF.Min(Hall + 1.3f, MathF.Min(hallMax, width - 1.6f))), 0);
            (Vector2, Vector2) R(float x0, float x1, float v0, float v1) => (new Vector2(MathF.Min(U(x0), U(x1)), v0), new Vector2(MathF.Max(U(x0), U(x1)), v1));
            var rooms = new List<RoomPlan>();
            RoomPlan Add(string kind, int no, params (Vector2, Vector2)[] rects)
            {
                var r = new RoomPlan($"{id}/{kind}{no}", kind, id, rects.ToList());
                rooms.Add(r);
                return r;
            }

            bool corridor = width - hall >= 2.6f;
            // a deep block (more than 7.5 m behind the staircase): the back rooms keep 5 m, a corridor runs along them,
            // and what's left between is storage, reached from that corridor; the hall goes straight through to it
            float back = _v1 - a;
            bool deep = back > 8.5f;
            float vb = deep ? _v1 - 5.5f : a;                       // where the back rooms start
            float vs = deep ? vb - Corridor : a;                  // where the back corridor starts
            bool storage = deep && vs - a >= 1.8f;
            if (deep && !storage) vs = a;
            var hallRects = new List<(Vector2, Vector2)> { R(0, hall, _v0, deep ? vs : a) };
            if (corridor) hallRects.Add(R(hall, width, a - Corridor, a));
            if (deep) hallRects.Add(R(-k, width, vs, vb));
            var hallRoom = Add("hall", 0, hallRects.ToArray());
            if (storage)
            {
                int sn = 0;
                foreach (var (x0, x1) in new[] { (-k, 0f), (hall, width) })
                {
                    if (x1 - x0 < 1.6f) continue;
                    var st2 = Add("storage", sn++, R(x0, x1, a, vs));
                    _doors.Add(new DoorPlan(true, vs, U(x0 + MathF.Min(0.9f, (x1 - x0) * 0.5f)), SmallDoor, DoorHeight, hallRoom.Id, st2.Id, true));
                }
            }
            // the way in from the landing, a door leaf swung into the hall
            _doors.Add(new DoorPlan(false, cw, LandMid, MathF.Min(DoorWidth, LandLen - 0.2f), DoorHeight, core, hallRoom.Id, true));
            if (corridor)
            {
                float restW = width - hall;
                if (restW >= Bath + 2.2f)
                {
                    // the bathroom's wall to the kitchen meets the front wall too
                    float bw = Cut(hall + Bath, hall + 2.0f, width - 2.2f, 0) - hall;
                    var bath = Add("bathroom", 0, R(hall, hall + bw, _v0, a - Corridor));
                    var kitchen = Add("kitchen", 0, R(hall + bw, width, _v0, a - Corridor));
                    _doors.Add(new DoorPlan(true, a - Corridor, U(hall + bw * 0.5f), SmallDoor, DoorHeight, hallRoom.Id, bath.Id, true));
                    _doors.Add(new DoorPlan(true, a - Corridor, U(hall + bw + MathF.Min(1.3f, (width - hall - bw) * 0.5f)), DoorWidth, DoorHeight, hallRoom.Id, kitchen.Id, false));
                }
                else
                {
                    var bath = Add("bathroom", 0, R(hall, width, _v0, a - Corridor));
                    _doors.Add(new DoorPlan(true, a - Corridor, U(hall + MathF.Min(1.0f, restW * 0.5f)), SmallDoor, DoorHeight, hallRoom.Id, bath.Id, true));
                }
            }
            else
            {
                var bath = Add("bathroom", 0, R(hall, width, _v0, a));
                _doors.Add(new DoorPlan(false, U(hall), (_v0 + a) * 0.5f, SmallDoor, DoorHeight, hallRoom.Id, bath.Id, true));
            }

            // the far side: living room (on the hall) and bedrooms
            float t = width + k;
            int nr = Math.Clamp((int)MathF.Round(t / RoomTarget), 1, 3);
            var cuts = new List<float>();
            for (int j = 1; j < nr; j++)
            {
                float x = -k + t * j / nr;
                if (x > -0.2f && x < hall + 0.2f) x = hall + 0.2f;     // the living room keeps the hall's door
                float prev = cuts.Count > 0 ? cuts[^1] : -k;
                // the wall between two back rooms meets the back wall: clear of its windows (D58), on the same side of
                // the hall's door as it was
                x = x <= -0.2f ? Cut(x, prev + MinRoom, -0.2f, 1) : Cut(x, MathF.Max(prev + MinRoom, hall + 0.2f), width - MinRoom, 1);
                if (x - prev < MinRoom || width - x < MinRoom) continue;
                cuts.Add(x);
            }
            var xs = new List<float> { -k };
            xs.AddRange(cuts);
            xs.Add(width);
            var far = new List<RoomPlan>();
            int bed = 0;
            for (int j = 0; j + 1 < xs.Count; j++)
            {
                bool living = xs[j] <= hall * 0.5f && xs[j + 1] >= hall * 0.5f;
                far.Add(Add(living ? "living" : "bedroom", living ? 0 : bed++, R(xs[j], xs[j + 1], vb, _v1)));
            }
            if (deep)
            {
                // every back room opens onto the back corridor
                for (int j = 0; j < far.Count; j++)
                    _doors.Add(new DoorPlan(true, vb, U((xs[j] + xs[j + 1]) * 0.5f), DoorWidth, DoorHeight, hallRoom.Id, far[j].Id, true));
                _rooms.AddRange(rooms);
                return;
            }
            for (int j = 0; j < far.Count; j++)
            {
                float x0 = xs[j], x1 = xs[j + 1];
                var r = far[j];
                if (r.Kind == "living") { _doors.Add(new DoorPlan(true, a, U(hall * 0.5f), DoorWidth, DoorHeight, hallRoom.Id, r.Id, true)); continue; }
                float o0 = MathF.Max(x0, hall), o1 = MathF.Min(x1, width);
                if (corridor && o1 - o0 >= DoorWidth + 0.4f) { _doors.Add(new DoorPlan(true, a, U((o0 + o1) * 0.5f), DoorWidth, DoorHeight, hallRoom.Id, r.Id, true)); continue; }
                // behind the staircase (or no corridor): through the neighbour nearer the hall
                var nb = x1 <= hall * 0.5f ? far[j + 1] : far[j - 1];
                float line = x1 <= hall * 0.5f ? x1 : x0;
                _doors.Add(new DoorPlan(false, U(line), (a + _v1) * 0.5f, DoorWidth, DoorHeight, nb.Id, r.Id, true));
            }
            _rooms.AddRange(rooms);
        }

        // ---- building ---------------------------------------------------------------------------------------------

        private RoomPlan? RoomAt(float u, float v)
        {
            foreach (var r in _rooms)
                foreach (var q in r.Rects)
                    if (u > q.Min.X && u < q.Max.X && v > q.Min.Y && v < q.Max.Y) return r;
            return null;
        }

        private void Build(int st)
        {
            float f = F(st), c = C(st);
            bool top = st == s.Levels - 1;
            var mesh = _m.Mesh;

            PlanVault();   // D69
            // rooms, doorways, floors and ceilings
            foreach (var r in _rooms)
            {
                var first = r.Rects[0];
                var mid = (first.Min + first.Max) * 0.5f;
                _m.Rooms.Add(new Room(r.Id, r.Kind, st, r.Flat, _sec.Turn == 0 ? r.Rects : r.Rects.Select(ToPlan).ToList(), f, _f.P(mid.X, f, mid.Y)));
                _m.Markers.Add(new Marker($"{r.Id}.centre", "room_" + r.Kind, _f.P(mid.X, f, mid.Y), Vector3.UnitY));
                foreach (var q in r.Rects)
                {
                    if (r.Kind == "stair")
                    {
                        // the landing at the door; the ground floor and the top close the whole stairwell
                        float vf = st == 0 ? q.Max.Y : _sv0 + Landing, vc = top ? q.Max.Y : _sv0 + Landing;
                        HQuad(FloorRole(r.Kind), q.Min.X, q.Max.X, q.Min.Y, vf, f + 0.002f, true);
                        HQuad("ceiling", q.Min.X, q.Max.X, q.Min.Y, vc, top ? c : c, false);
                        if (st > 0)   // the edge of the landing slab, seen from the stair
                            VQuad("terrazzo", true, _sv0 + Landing, q.Min.X, q.Max.X, C(st - 1), f, _f.AxisV);
                        continue;
                    }
                    // a house's hall is open over its flight (D45): no floor over the well, no ceiling under the flight up
                    foreach (var p in Minus((q.Min.X, q.Max.X, q.Min.Y, q.Max.Y), WellOn(st)))
                        HQuad(FloorRole(r.Kind), p.U0, p.U1, p.V0, p.V1, f + 0.002f, true);
                    foreach (var p in Minus((q.Min.X, q.Max.X, q.Min.Y, q.Max.Y), _vault != null ? VaultOver() : FlightFrom(st)))   // (or under a church's vault, D69)
                        Ceiling(p.U0, p.U1, p.V0, p.V1, c, top);
                    if (Low(r)) LowRoof(q, f);   // (the hall's own ceiling is over it, D65)
                }
            }
            foreach (var dp in _doors)
            {
                var pos = dp.AlongU ? _f.P(dp.Mid, f, dp.C) : _f.P(dp.C, f, dp.Mid);
                _m.Doors.Add(new Doorway($"{dp.B}.door", dp.A, dp.B, pos, dp.AlongU ? _f.AxisV : _f.AxisU, dp.Width, dp.Height));
                if (dp.Leaf && !(s.Decay > 0 && _decay.Chance(s.Decay * 0.5))) Leaf(dp, f);   // some doors gone (D46)
            }

            Partitions(st, f, c, top);
            OuterWalls(st, f, c, top);
            if (_house) { HouseStairs(st, f, top); HouseFloors(st, f); }
            else { Stairs(st, f, top); Floors(st, f); }
            if (FreeHall) HallFrame(st, f, c);
            if (FreeWorship) WorshipFrame(st, f, c);
            if (Outbuilding) OutbuildingFrame(c);
        }

        /// <summary>The walls between rooms: every rectangle edge inside the outer walls, merged per line, split where
        /// the rooms beside it change, left out where both sides are the same room, cut by doorways.</summary>
        private void Partitions(int st, float f, float c, bool top)
        {
            var lines = new Dictionary<(bool, int), (bool AlongU, float C, List<(float, float)> Spans)>();
            void Edge(bool alongU, float cc, float a0, float a1)
            {
                // the outer walls are built on their own
                if (alongU && (MathF.Abs(cc - _v0) < 0.01f || MathF.Abs(cc - _v1) < 0.01f)) return;
                if (!alongU && (MathF.Abs(cc - _u0) < 0.01f || MathF.Abs(cc - _u1) < 0.01f)) return;
                var key = (alongU, (int)MathF.Round(cc * 100));
                if (!lines.TryGetValue(key, out var l)) lines[key] = l = (alongU, cc, []);
                l.Spans.Add((a0, a1));
            }
            foreach (var r in _rooms)
                foreach (var q in r.Rects)
                {
                    Edge(true, q.Min.Y, q.Min.X, q.Max.X); Edge(true, q.Max.Y, q.Min.X, q.Max.X);
                    Edge(false, q.Min.X, q.Min.Y, q.Max.Y); Edge(false, q.Max.X, q.Min.Y, q.Max.Y);
                }
            foreach (var (alongU, cc, spans) in lines.Values)
            {
                // break points: span ends and every room corner along the line
                var xs = new SortedSet<float>();
                foreach (var (a0, a1) in spans) { xs.Add(a0); xs.Add(a1); }
                foreach (var r in _rooms) foreach (var q in r.Rects) { xs.Add(alongU ? q.Min.X : q.Min.Y); xs.Add(alongU ? q.Max.X : q.Max.Y); }
                foreach (var lg in Loggias(f)) { if (alongU == (lg.Side >= 2)) { xs.Add(lg.Back0); xs.Add(lg.Back1); } }
                var pts = xs.ToList();
                var doors = _doors.Where(dp => dp.AlongU == alongU && MathF.Abs(dp.C - cc) < 0.01f).ToList();
                var segs = new List<(float A0, float A1, RoomPlan? Neg, RoomPlan? Pos)?>();
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    float a0 = pts[i], a1 = pts[i + 1];
                    float am = (a0 + a1) * 0.5f;
                    if (a1 - a0 < 0.02f || !spans.Any(sp => am > sp.Item1 && am < sp.Item2)) { segs.Add(null); continue; }
                    // no room wall out in a loggia's open air (D36)
                    if (InLoggia(f, alongU ? am : cc, alongU ? cc : am)) { segs.Add(null); continue; }
                    var neg = alongU ? RoomAt(am, cc - 0.1f) : RoomAt(cc - 0.1f, am);
                    var pos = alongU ? RoomAt(am, cc + 0.1f) : RoomAt(cc + 0.1f, am);
                    segs.Add(neg == null && pos == null || neg != null && ReferenceEquals(neg, pos) ? null : (a0, a1, neg, pos));
                }
                for (int i = 0; i < segs.Count; i++)
                {
                    if (segs[i] is not { } sg) continue;
                    // where the run of wall ends, it reaches into the wall it meets (or stops with an end face)
                    float e0 = i == 0 || segs[i - 1] == null ? Half - 0.004f : 0f;
                    float e1 = i == segs.Count - 1 || segs[i + 1] == null ? Half - 0.004f : 0f;
                    bool stair = sg.Neg?.Kind == "stair" || sg.Pos?.Kind == "stair";
                    float yTop = stair && !top ? F(st + 1) : !stair && (Low(sg.Neg) || Low(sg.Pos)) ? f + LowCeilingOf(s) + Slab : c;
                    var holes = doors.Where(dp => dp.Mid + dp.Width * 0.5f > sg.A0 && dp.Mid - dp.Width * 0.5f < sg.A1)
                                     .Select(dp => new Hole(dp.Mid - dp.Width * 0.5f, dp.Mid + dp.Width * 0.5f, f, f + dp.Height, "door")).ToList();
                    WallRun(alongU, cc - Half, cc + Half, sg.A0 - e0, sg.A1 + e1, f, yTop, holes,
                        WallRole(sg.Neg?.Kind, sg.Neg?.Flat), WallRole(sg.Pos?.Kind, sg.Pos?.Flat), f, e0 > 0, e1 > 0);
                }
            }
        }

        /// <summary>A straight wall from <paramref name="w0"/> to <paramref name="w1"/> across its line (the
        /// thickness), <paramref name="a0"/>..<paramref name="a1"/> along it, with door holes: both faces (each in the
        /// role of the room on its side, none where there's no room), the reveals of each hole, and its physics.</summary>
        private void WallRun(bool alongU, float w0, float w1, float a0, float a1, float y0, float y1, List<Hole> holes,
            string roleNeg, string rolePos, float floor, bool cap0 = false, bool cap1 = false)
        {
            var nNeg = alongU ? -_f.AxisV : -_f.AxisU;
            var cols = new SortedSet<float> { a0, a1 };
            foreach (var h in holes) { cols.Add(Math.Clamp(h.A0, a0, a1)); cols.Add(Math.Clamp(h.A1, a0, a1)); }
            var xs = cols.ToList();
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                float x0 = xs[i], x1 = xs[i + 1];
                if (x1 - x0 < 0.005f) continue;
                float xm = (x0 + x1) * 0.5f;
                var hole = holes.FirstOrDefault(h => xm > h.A0 && xm < h.A1);
                var pieces = hole == null ? [(y0, y1)] : new List<(float, float)> { (y0, hole.Y0), (hole.Y1, y1) };
                foreach (var (p0, p1) in pieces)
                {
                    if (p1 - p0 < 0.01f) continue;
                    if (roleNeg != "") Face(roleNeg, alongU, w0, x0, x1, p0, p1, nNeg, floor);
                    if (rolePos != "") Face(rolePos, alongU, w1, x0, x1, p0, p1, -nNeg, floor);
                    Box(alongU, w0, w1, x0, x1, p0, p1);
                }
                if (hole != null)
                {
                    string r = roleNeg != "" ? roleNeg : rolePos;
                    if (hole.Y1 < y1) HFace(r, alongU, w0, w1, x0, x1, hole.Y1, false);    // the lintel's underside
                }
            }
            // jambs: the wall ends either side of each hole, and the run's own ends
            string jr = roleNeg != "" ? roleNeg : rolePos;
            if (cap0) EndFace(jr, alongU, w0, w1, a0, y0, y1, -1, floor);
            if (cap1) EndFace(jr, alongU, w0, w1, a1, y0, y1, +1, floor);
            foreach (var h in holes)
            {
                if (h.A0 > a0 + 0.01f) EndFace(jr, alongU, w0, w1, h.A0, y0, h.Y1, +1, floor);
                if (h.A1 < a1 - 0.01f) EndFace(jr, alongU, w0, w1, h.A1, y0, h.Y1, -1, floor);
            }
        }

        /// <summary>The outer walls inside the facade: from the facade line in to the rooms, with every opening the
        /// exterior made cut through (glass at the back of windows, the entrance left open) and the rooms' faces.</summary>
        private void OuterWalls(int st, float f, float c, bool top)
        {
            float y0 = st == 0 ? f - 0.3f : C(st - 1), y1 = top ? F(s.Levels) : c;
            for (int side = 0; side < 4; side++)
            {
                bool alongU = side < 2;
                float facade = side switch { 0 => _vF, 1 => _depth, 2 => _uMin, _ => _uMax };
                float inner = side switch { 0 => _v0, 1 => _v1, 2 => _u0, _ => _u1 };
                float sign = side is 0 or 2 ? 1f : -1f;                       // from the facade inward
                float a0 = alongU ? _uMin : _vF, a1 = alongU ? _uMax : _depth;
                var normal = (alongU ? _f.AxisV : _f.AxisU) * sign;           // the inner face looks into the building
                var holes = _segOpen.Where(o => o.Side == side && MathF.Min(o.Y1, c) - MathF.Max(o.Y0, f) > 0.3f)
                                     // a hair inside the exterior's hole, so the interior's reveals run out to the facade in
                                     // front of the exterior's own instead of leaving a crack where they meet (D83)
                                     .Select(o => new Hole(o.A0 + Inset, o.A1 - Inset, o.Kind is "door" or "balcony_door" or "passage" or "through" ? MathF.Max(o.Y0, f) : MathF.Max(o.Y0, f) + Inset, MathF.Min(o.Y1, c) - Inset, o.Kind)).ToList();
                // break at holes and room corners
                var cols = new SortedSet<float> { a0, a1 };
                foreach (var h in holes) { cols.Add(h.A0); cols.Add(h.A1); }
                foreach (var r in _rooms) foreach (var q in r.Rects) { cols.Add(alongU ? q.Min.X : q.Min.Y); cols.Add(alongU ? q.Max.X : q.Max.Y); }
                var xs = cols.Where(x => x >= a0 && x <= a1).ToList();
                for (int i = 0; i + 1 < xs.Count; i++)
                {
                    float x0 = xs[i], x1 = xs[i + 1];
                    if (x1 - x0 < 0.005f) continue;
                    float xm = (x0 + x1) * 0.5f;
                    var room = alongU ? RoomAt(xm, inner + sign * 0.1f) : RoomAt(inner + sign * 0.1f, xm);
                    string role = WallRole(room?.Kind, room?.Flat);
                    var hole = holes.FirstOrDefault(h => xm > h.A0 && xm < h.A1);
                    var pieces = hole == null ? [(y0, y1)] : new List<(float, float)> { (y0, hole.Y0), (hole.Y1, y1) };
                    foreach (var (p0, p1) in pieces)
                    {
                        if (p1 - p0 < 0.01f) continue;
                        if (role != "") Face(role, alongU, inner, x0, x1, MathF.Max(p0, f), MathF.Min(p1, c), normal, f);
                    }
                    if (hole is { Kind: "loggia" })
                    {
                        // the room's wall stands at the loggia's back, all glass (it opens, like a balcony door), and the
                        // loggia's floor is concrete, not the room's parquet; the exterior draws its sides and ceiling
                        float backL = facade + sign * (LoggiaD - 0.01f);
                        Face("window", alongU, backL, x0, x1, f, hole.Y1, normal, f);
                        if (role != "") Face(role, alongU, backL, x0, x1, hole.Y1, c, normal, f);   // over the glass, to the ceiling
                        float l0 = MathF.Min(facade, backL), l1 = MathF.Max(facade, backL);
                        if (alongU) HQuad("loggia_floor", x0, x1, l0, l1, f + 0.004f, true); else HQuad("loggia_floor", l0, l1, x0, x1, f + 0.004f, true);
                        continue;
                    }
                    if (hole == null || role == "") continue;
                    // the reveal back to the glass (or, for the entrance, to the exterior's own reveal)
                    bool door = hole.Kind is "door" or "balcony_door" or "through";
                    float back = facade + sign * GlassAt;
                    float w0 = MathF.Min(facade, inner), w1 = MathF.Max(facade, inner);      // the reveal, out to the facade
                    // a doorway into the next section (D54): its floor runs on through the wall, the next one's meets it
                    if (hole.Kind == "through") HFace(FloorRole(room?.Kind ?? ""), alongU, w0, w1, x0, x1, hole.Y0 + 0.002f, true);
                    else if (!(door && hole.Y0 <= f + 0.06f)) HFace(role, alongU, w0, w1, x0, x1, hole.Y0, true);
                    HFace(role, alongU, w0, w1, x0, x1, hole.Y1, false);
                    if (!door && hole.Kind != "broken")   // a broken pane (D46): the opening stays open
                    {
                        Face(hole.Kind switch { "glass_block" => "glass_block", "shut" => "door_leaf", _ => "window" }, alongU, back, x0, x1, hole.Y0, hole.Y1, normal, f);
                    }
                }
                // physics: the whole wall, glass and all, with only the street doors left open
                float px = a0;
                foreach (var h in holes.Where(h => h.Kind is "door" or "balcony_door" or "loggia" or "passage" or "through").OrderBy(h => h.A0))
                {
                    Box(alongU, MathF.Min(facade, inner), MathF.Max(facade, inner), px, h.A0, y0, y1);
                    if (h.Kind == "through") Box(alongU, MathF.Min(facade, inner), MathF.Max(facade, inner), h.A0, h.A1, y0, h.Y0);   // the floor through it
                    Box(alongU, MathF.Min(facade, inner), MathF.Max(facade, inner), h.A0, h.A1, h.Y1, y1);
                    px = h.A1;
                }
                Box(alongU, MathF.Min(facade, inner), MathF.Max(facade, inner), px, a1, y0, y1);
                foreach (var h in holes)
                {
                    // what the rooms will be furnished around (D38); a doorway through is a doorway, furnished round as one
                    if (h.Kind != "through") _m.Apertures.Add(ToPlan(new Aperture(st, alongU, inner, h.A0, h.A1, h.Y0, h.Y1, h.Kind, h.Kind == "loggia" ? facade + sign * LoggiaD : inner)));
                    var room = alongU ? RoomAt((h.A0 + h.A1) * 0.5f, inner + sign * 0.1f) : RoomAt(inner + sign * 0.1f, (h.A0 + h.A1) * 0.5f);
                    string role = WallRole(room?.Kind, room?.Flat);
                    if (role == "") continue;
                    float w0 = MathF.Min(facade, inner), w1 = MathF.Max(facade, inner);
                    if (h.Kind == "loggia")
                    {
                        // the recess's sides seen from the rooms beside it, its floor and front rail, and their physics
                        float backL = facade + sign * LoggiaD, s0 = MathF.Min(inner, backL), s1 = MathF.Max(inner, backL);
                        var left = alongU ? RoomAt(h.A0 - 0.2f, inner + sign * 0.6f) : RoomAt(inner + sign * 0.6f, h.A0 - 0.2f);
                        var right = alongU ? RoomAt(h.A1 + 0.2f, inner + sign * 0.6f) : RoomAt(inner + sign * 0.6f, h.A1 + 0.2f);
                        EndFace(WallRole(left?.Kind, left?.Flat) is { Length: > 0 } rl ? rl : role, alongU, s0, s1, h.A0, f, h.Y1, -1, f);
                        EndFace(WallRole(right?.Kind, right?.Flat) is { Length: > 0 } rr ? rr : role, alongU, s0, s1, h.A1, f, h.Y1, +1, f);
                        Box(alongU, s0, s1, h.A0 - 0.12f, h.A0, f, h.Y1);
                        Box(alongU, s0, s1, h.A1, h.A1 + 0.12f, f, h.Y1);
                        Box(alongU, MathF.Min(facade, inner), MathF.Max(facade, inner), h.A0, h.A1, f - 0.25f, f);
                        Box(alongU, MathF.Min(facade, facade + sign * 0.1f), MathF.Max(facade, facade + sign * 0.1f), h.A0, h.A1, f, f + 1.15f);
                        float mid = (h.A0 + h.A1) * 0.5f;
                        var at = alongU ? _f.P(mid, f, facade) : _f.P(facade, f, mid);
                        _m.Balconies.Add(new BalconySite(at, alongU ? _f.AxisV * -sign : _f.AxisU * -sign, h.A1 - h.A0, LoggiaD) { Loggia = true });
                        continue;
                    }
                    if (h.Kind == "balcony_door" && st >= 0) Balcony(side, facade, sign, h, f);
                    // the jambs face into the opening
                    EndFace(role, alongU, w0, w1, h.A0, h.Y0, h.Y1, +1, f);
                    EndFace(role, alongU, w0, w1, h.A1, h.Y0, h.Y1, -1, f);
                }
            }
        }

        private const float LoggiaD = 1.3f;

        /// <summary>This storey's loggias in the section (D36): the side, the span along it, and the band across it they
        /// cut out of the rooms (from the facade to their back).</summary>
        private IEnumerable<(int Side, float A0, float A1, float Back0, float Back1)> Loggias(float f)
        {
            foreach (var o in _segOpen)
            {
                if (o.Kind != "loggia" || MathF.Abs(o.Y0 - f) > 0.4f) continue;
                float facade = o.Side switch { 0 => _vF, 1 => _depth, 2 => _uMin, _ => _uMax };
                float sign = o.Side is 0 or 2 ? 1f : -1f;
                float b0 = MathF.Min(facade, facade + sign * LoggiaD), b1 = MathF.Max(facade, facade + sign * LoggiaD);
                yield return (o.Side, o.A0, o.A1, b0, b1);
            }
        }

        private bool InLoggia(float f, float u, float v)
        {
            foreach (var lg in Loggias(f))
            {
                float along = lg.Side < 2 ? u : v, across = lg.Side < 2 ? v : u;
                if (along > lg.A0 && along < lg.A1 && across > lg.Back0 - 0.01f && across < lg.Back1 + Half) return true;
            }
            return false;
        }

        /// <summary>A balcony outside a balcony door (D35): the exterior draws it; the interior gives it a floor and
        /// railings a little higher than the drawn ones, and records it so a game can let you out there.</summary>
        private void Balcony(int side, float facade, float sign, Hole h, float f)
        {
            bool alongU = side < 2;
            float mid = (h.A0 + h.A1) * 0.5f;
            var at = alongU ? _f.P(mid, f, facade) : _f.P(facade, f, mid);
            var site = s.Balconies.Where(b => !b.Loggia && MathF.Abs(b.Position.Y - f) < 0.4f).OrderBy(b => Vector2.Distance(new Vector2(b.Position.X, b.Position.Z), new Vector2(at.X, at.Z))).FirstOrDefault();
            if (site == null || Vector2.Distance(new Vector2(site.Position.X, site.Position.Z), new Vector2(at.X, at.Z)) > 0.8f) return;
            _m.Balconies.Add(site with { Position = at });
            if (site.Depth < 0.3f) return;   // a garden door: the ground is the floor
            float hw = MathF.Max(site.Width * 0.5f, (h.A1 - h.A0) * 0.5f + 0.2f), d = site.Depth, o = -sign;   // outward along the axis
            float w0 = MathF.Min(facade, facade + o * d), w1 = MathF.Max(facade, facade + o * d);
            Box(alongU, w0, w1, mid - hw, mid + hw, f - 0.25f, f);                                         // the slab
            float wf = facade + o * d;                                                                       // the front rail
            Box(alongU, MathF.Min(wf, wf - o * 0.06f), MathF.Max(wf, wf - o * 0.06f), mid - hw, mid + hw, f, f + 1.15f);
            Box(alongU, w0, w1, mid - hw - 0.06f, mid - hw, f, f + 1.15f);                                // the sides
            Box(alongU, w0, w1, mid + hw, mid + hw + 0.06f, f, f + 1.15f);
        }

        /// <summary>The staircase: a spine wall between the flights, the flight up from the landing, the half landing
        /// at the back and the flight on up to the next floor; a rail across the stairwell on the top floor.</summary>
        private void Stairs(int st, float f, bool top)
        {
            float sh = s.StoreyHeight, rise = sh * 0.5f;
            int n = Math.Max(6, (int)MathF.Round(rise / 0.17f));
            float h = rise / n, vA = _sv0 + Landing, vB = _dc - HalfLanding, r = (vB - vA) / n;
            foreach (var e in _cores)
            {
                float inL = e - CoreHalf + Half, inR = e + CoreHalf - Half;
                float spineTop = top ? C(st) : F(st + 1);
                // the spine
                foreach (float w in new[] { e - Half, e + Half })
                    Face("lamperia", false, w, vA, vB, f, spineTop, w < e ? -_f.AxisU : _f.AxisU, f);
                VQuad("lamperia", true, vA, e - Half, e + Half, f, spineTop, -_f.AxisV);
                VQuad("lamperia", true, vB, e - Half, e + Half, f, spineTop, _f.AxisV);
                Box(false, e - Half, e + Half, vA, vB, f, spineTop);
                if (top)
                {
                    // nothing climbs on from the top floor: a rail keeps you out of the stairwell
                    Rail(inL, e - Half, vA, f);
                    continue;
                }
                // up from the landing (left), the half landing, on up (right)
                for (int k = 0; k < n; k++)
                {
                    float va = vA + k * r, vb = va + r, yt = f + (k + 1) * h;
                    HQuad("stair", inL, e - Half, va, vb, yt, true);
                    VQuad("stair", true, va, inL, e - Half, yt - h, yt, -_f.AxisV);
                    float wa = vB - (k + 1) * r, wb = vB - k * r, yt2 = f + rise + (k + 1) * h;
                    HQuad("stair", e + Half, inR, wa, wb, yt2, true);
                    VQuad("stair", true, wb, e + Half, inR, yt2 - h, yt2, _f.AxisV);
                }
                // soffits under both flights
                Soffit(inL, e - Half, vA, f - 0.25f, vB, f + rise - 0.25f);
                Soffit(e + Half, inR, vB, f + rise - 0.25f, vA, f + sh - 0.25f);
                // the half landing, a slab
                float hl = f + rise;
                HQuad("terrazzo", inL, inR, vB, _dc - Half, hl, true);
                HQuad("ceiling", inL, inR, vB, _dc - Half, hl - 0.25f, false);
                VQuad("terrazzo", true, vB, inL, e - Half, hl - 0.25f, hl - h, -_f.AxisV);
                VQuad("terrazzo", true, vB, e + Half, inR, hl - 0.25f, hl, -_f.AxisV);
                Box(true, vB, _dc - Half, inL, inR, hl - 0.25f, hl);
                // physics: ramps through the step nosings
                Ramp(inL, e - Half, vA - r, f, vB - r, hl);
                Ramp(e + Half, inR, vB + r, hl, vA + r, f + sh);
            }
        }

        private void Rail(float u0, float u1, float v, float f)
        {
            float t = 0.03f;
            Box(true, v - t, v + t, u0, u1, f, f + 1.0f);
            VQuad("rail", true, v - t, u0, u1, f + 0.95f, f + 1.0f, -_f.AxisV);
            VQuad("rail", true, v + t, u0, u1, f + 0.95f, f + 1.0f, _f.AxisV);
            HQuad("rail", u0, u1, v - t, v + t, f + 1.0f, true);
            for (float u = u0 + 0.12f; u < u1; u += 0.14f)
            {
                VQuad("rail", true, v - 0.01f, u - 0.01f, u + 0.01f, f, f + 0.95f, -_f.AxisV);
                VQuad("rail", true, v + 0.01f, u - 0.01f, u + 0.01f, f, f + 0.95f, _f.AxisV);
            }
        }

        /// <summary>Floor slabs for physics: the whole ground floor; above it, everything but the stairwells.</summary>
        private void Floors(int st, float f)
        {
            float t = st == 0 ? 0.3f : Slab;
            if (st == 0)
            {
                // the ground floor's slab, whole but for the courtyard passages (D52), which run at street level
                float from = _u0;
                foreach (var pw in PassagesHere().OrderBy(x => x.U0))
                {
                    if (pw.U1 <= _u0 || pw.U0 >= _u1) continue;
                    if (pw.U0 > from) Box(true, _v0, _v1, from, pw.U0, f - t, f);
                    from = MathF.Max(from, pw.U1);
                }
                if (_u1 > from) Box(true, _v0, _v1, from, _u1, f - t, f);
                return;
            }
            float cur = _u0;
            foreach (var e in _cores)
            {
                Box(true, _v0, _v1, cur, e - CoreHalf, f - t, f);
                Box(true, _v0, _sv0 + Landing, e - CoreHalf, e + CoreHalf, f - t, f);
                Box(true, _dc, _v1, e - CoreHalf, e + CoreHalf, f - t, f);
                cur = e + CoreHalf;
            }
            Box(true, _v0, _v1, cur, _u1, f - t, f);
        }

        /// <summary>The way up to each door from the pavement (the plinth puts the ground floor up to a metre above it):
        /// a step in front and a ramp down to below the lowest ground; and jambs either side, so nobody slips into the
        /// wall beside the door while the building's solid mass is switched off for them.</summary>
        private void Approach()
        {
            float f = F(0);
            foreach (var (e, _, half) in _approach.Where(x => !x.Back))
            {
                // a landing 2.6 m wide, with ramps down its front and both sides (D37: coming at the door at an angle
                // you met the landing's side, up to 0.9 m high)
                // (a barn's or a garage's doors are wider than a house's, D67: half is half their width, 0.8 m at least)
                float hw = half + 0.5f; const float deep = 1.2f;
                Box(true, _vF - deep, _vF, e - hw, e + hw, s.GroundLow - 0.6f, f);
                float drop = f - (s.GroundLow - 0.4f);
                if (drop > 0.05f)
                {
                    float run = drop / MathF.Tan(28f * MathF.PI / 180f);
                    Ramp(e - hw - run, e + hw + run, _vF - deep - run, f - drop, _vF - deep, f);
                    TiltBox(_f.P(e - hw - run, f - drop, _vF - deep * 0.5f), _f.P(e - hw, f, _vF - deep * 0.5f), deep * 0.5f, _f.AxisV);
                    TiltBox(_f.P(e + hw + run, f - drop, _vF - deep * 0.5f), _f.P(e + hw, f, _vF - deep * 0.5f), deep * 0.5f, _f.AxisV);
                }
                // the threshold (D45): a floor through the wall's thickness, from the landing outside to the slab inside;
                // without it a narrow walker dropped into the 0.3 m slot under the doorway and stuck there
                Box(true, _vF - 0.05f, _v0 + 0.05f, e - half - 0.2f, e + half + 0.2f, f - 0.3f, f);
                // jambs on the wall line only (D37: 0.6 m deep they caught you coming at the door at an angle)
                Box(true, _vF - 0.12f, _vF, e - half - 0.45f, e - half, f, f + 2.4f);
                Box(true, _vF - 0.12f, _vF, e + half, e + half + 0.45f, f, f + 2.4f);
            }
            // the same at the back wall, for a shop's service door (D64)
            foreach (var (e, _, half) in _approach.Where(x => x.Back))
            {
                // (a barn's or a garage's doors are wider than a house's, D67: half is half their width, 0.8 m at least)
                float hw = half + 0.5f; const float deep = 1.2f;
                Box(true, _depth, _depth + deep, e - hw, e + hw, s.GroundLow - 0.6f, f);
                float drop = f - (s.GroundLow - 0.4f);
                if (drop > 0.05f)
                {
                    float run = drop / MathF.Tan(28f * MathF.PI / 180f);
                    Ramp(e - hw - run, e + hw + run, _depth + deep + run, f - drop, _depth + deep, f);
                    TiltBox(_f.P(e - hw - run, f - drop, _depth + deep * 0.5f), _f.P(e - hw, f, _depth + deep * 0.5f), deep * 0.5f, _f.AxisV);
                    TiltBox(_f.P(e + hw + run, f - drop, _depth + deep * 0.5f), _f.P(e + hw, f, _depth + deep * 0.5f), deep * 0.5f, _f.AxisV);
                }
                Box(true, _v1 - 0.05f, _depth + 0.05f, e - half - 0.2f, e + half + 0.2f, f - 0.3f, f);
                Box(true, _depth, _depth + 0.12f, e - half - 0.45f, e - half, f, f + 2.4f);
                Box(true, _depth, _depth + 0.12f, e + half, e + half + 0.45f, f, f + 2.4f);
            }
        }

        // ---- geometry helpers -------------------------------------------------------------------------------------

        /// <summary>A vertical face on a line (v = w when alongU, else u = w), from a0 to a1 along it; "lamperia" paints
        /// the lower 1.5 m above <paramref name="floor"/>.</summary>
        private void Face(string role, bool alongU, float w, float a0, float a1, float y0, float y1, Vector3 normal, float floor)
        {
            if (role == "lamperia")
            {
                float split = floor + 1.5f;
                if (y0 < split) Face("stair_paint", alongU, w, a0, a1, y0, MathF.Min(y1, split), normal, floor);
                if (y1 > split) Face("stair_wall", alongU, w, a0, a1, MathF.Max(y0, split), y1, normal, floor);
                return;
            }
            if (a1 - a0 < 1e-3f || y1 - y0 < 1e-3f) return;
            Vector3 P(float a, float y) => alongU ? _f.P(a, y, w) : _f.P(w, y, a);
            _m.Mesh.AddQuad(role, P(a0, y0), P(a1, y0), P(a1, y1), P(a0, y1), normal);
        }

        private void VQuad(string role, bool alongU, float w, float a0, float a1, float y0, float y1, Vector3 normal) => Face(role, alongU, w, a0, a1, y0, y1, normal, y0);

        /// <summary>A wall's end face at <paramref name="a"/> across its thickness, facing <paramref name="dir"/> along it.</summary>
        private void EndFace(string role, bool alongU, float w0, float w1, float a, float y0, float y1, int dir, float floor)
        {
            if (role == "lamperia")
            {
                float split = floor + 1.5f;
                if (y0 < split) EndFace("stair_paint", alongU, w0, w1, a, y0, MathF.Min(y1, split), dir, floor);
                if (y1 > split) EndFace("stair_wall", alongU, w0, w1, a, MathF.Max(y0, split), y1, dir, floor);
                return;
            }
            if (y1 - y0 < 1e-3f) return;
            var n = (alongU ? _f.AxisU : _f.AxisV) * dir;
            Vector3 P(float w, float y) => alongU ? _f.P(a, y, w) : _f.P(w, y, a);
            _m.Mesh.AddQuad(role, P(w0, y0), P(w1, y0), P(w1, y1), P(w0, y1), n);
        }

        /// <summary>A horizontal face inside a wall's thickness (a sill or a lintel's underside).</summary>
        private void HFace(string role, bool alongU, float w0, float w1, float a0, float a1, float y, bool up)
        {
            if (role == "lamperia") role = up ? "stair_paint" : "stair_wall";
            if (alongU) HQuad(role, a0, a1, w0, w1, y, up); else HQuad(role, w0, w1, a0, a1, y, up);
        }

        private void HQuad(string role, float u0, float u1, float v0, float v1, float y, bool up)
        {
            if (u1 - u0 < 1e-3f || v1 - v0 < 1e-3f) return;
            _m.Mesh.AddQuad(role, _f.P(u0, y, v0), _f.P(u1, y, v0), _f.P(u1, y, v1), _f.P(u0, y, v1), up ? Vector3.UnitY : -Vector3.UnitY);
        }

        private void Soffit(float u0, float u1, float va, float ya, float vb, float yb)
        {
            var dir = _f.AxisV * (vb - va) + Vector3.UnitY * (yb - ya);
            var n = Vector3.Normalize(Vector3.Cross(dir, _f.AxisU));
            if (n.Y > 0) n = -n;
            _m.Mesh.AddQuad("ceiling", _f.P(u0, ya, va), _f.P(u1, ya, va), _f.P(u1, yb, vb), _f.P(u0, yb, vb), n);
        }

        /// <summary>A door leaf standing open: for the way into a flat, hinged at the far end of the hole and swung
        /// against the wall inside room B.</summary>
        private void Leaf(DoorPlan dp, float f)
        {
            // which side is B: sample just beside the door's middle
            float off = 0.2f;
            var bSide = dp.AlongU ? RoomAt(dp.Mid, dp.C + off) : RoomAt(dp.C + off, dp.Mid);
            float sgn = bSide != null && bSide.Id == dp.B ? 1f : -1f;
            float hinge = dp.Mid + dp.Width * 0.5f - 0.03f, w = dp.C + sgn * Half;
            float l0 = MathF.Min(w, w + sgn * dp.Width * 0.95f), l1 = MathF.Max(w, w + sgn * dp.Width * 0.95f);
            float t0 = hinge - 0.04f, t1 = hinge;
            // the leaf is a thin box at right angles to the wall
            if (dp.AlongU) LeafBox(t0, t1, l0, l1, f, f + dp.Height - 0.02f);
            else LeafBox(l0, l1, t0, t1, f, f + dp.Height - 0.02f);
        }

        private void LeafBox(float u0, float u1, float v0, float v1, float y0, float y1)
        {
            HQuad("door_leaf", u0, u1, v0, v1, y1, true);
            VQuad("door_leaf", true, v0, u0, u1, y0, y1, -_f.AxisV);
            VQuad("door_leaf", true, v1, u0, u1, y0, y1, _f.AxisV);
            VQuad("door_leaf", false, u0, v0, v1, y0, y1, -_f.AxisU);
            VQuad("door_leaf", false, u1, v0, v1, y0, y1, _f.AxisU);
        }

        /// <summary>An upright physics box: <paramref name="w0"/>..<paramref name="w1"/> across the line, a0..a1 along.</summary>
        private void Box(bool alongU, float w0, float w1, float a0, float a1, float y0, float y1)
        {
            float u0 = alongU ? a0 : w0, u1 = alongU ? a1 : w1, v0 = alongU ? w0 : a0, v1 = alongU ? w1 : a1;
            if (u1 - u0 < 0.005f || v1 - v0 < 0.005f || y1 - y0 < 0.005f) return;
            var centre = _f.P((u0 + u1) * 0.5f, (y0 + y1) * 0.5f, (v0 + v1) * 0.5f);
            _m.Colliders.Add(new Collider(centre, new Vector3((u1 - u0) * 0.5f, (y1 - y0) * 0.5f, (v1 - v0) * 0.5f), _f.AxisU, Vector3.UnitY));
        }

        /// <summary>A tilted physics box whose top runs from (va, ya) to (vb, yb), u0..u1 across.</summary>
        private void Ramp(float u0, float u1, float va, float ya, float vb, float yb) =>
            TiltBox(_f.P((u0 + u1) * 0.5f, ya, va), _f.P((u0 + u1) * 0.5f, yb, vb), (u1 - u0) * 0.5f, _f.AxisU);

        /// <summary>A tilted physics box whose top runs from <paramref name="a"/> to <paramref name="b"/> (building
        /// space), <paramref name="halfAcross"/> to each side along <paramref name="across"/>.</summary>
        private void TiltBox(Vector3 a, Vector3 b, float halfAcross, Vector3 across)
        {
            const float t = 0.15f;
            var along = b - a; float len = along.Length();
            var z = along / len;
            var y = Vector3.Normalize(Vector3.Cross(z, across));
            if (y.Y < 0) y = -y;
            var x = Vector3.Normalize(Vector3.Cross(y, z));
            var centre = (a + b) * 0.5f - y * t;
            _m.Colliders.Add(new Collider(centre, new Vector3(halfAcross, t, len * 0.5f), x, y));
        }
    }
}
