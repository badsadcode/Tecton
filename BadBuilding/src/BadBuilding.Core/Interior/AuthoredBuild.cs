using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Validation;

namespace BadBuilding.Interior;

// D48: authored floor plans. The generator plans (Plan) and then builds the plan (Build); an authored plan is checked
// (Check) and built by the same code, so a generated plan handed back builds the same interior, byte for byte.
public static partial class InteriorGenerator
{
    /// <summary>Room kinds a plan may use; others build but get no furniture (a warning).</summary>
    public static readonly IReadOnlySet<string> RoomKinds = new HashSet<string>
        { "stair", "hall", "living", "bedroom", "kitchen", "bathroom", "storage", "shop", "backroom", "office", "meeting", "toilet", "corridor", "classroom", "playroom", "garage", "workshop", "warehouse", "changing", "nave", "porch", "sacristy", "sanctuary", "prayer_hall", "barn", "stable", "greenhouse", "hut", "ward" };

    /// <summary>The archetypes a plan may name (<see cref="AuthoredPlan.Archetype"/>).</summary>
    public static readonly IReadOnlySet<string> Archetypes = new HashSet<string> { "block", "house", "kamienica", "office", "civic", "shop", "industrial", "worship", "outbuilding" };

    /// <summary>The smallest doorway at game scale (D11).</summary>
    public const float MinDoorWidth = 1.1f, MinDoorHeight = 2.2f;

    private sealed partial class Work
    {
        private AuthoredPlan _plan = null!;
        // the section being planned or built, for its turn (D53): it is planned and built in its own frame, and its
        // rooms, doorways and openings handed on in the plan's
        private AuthoredSection _sec = new();

        private (Vector2 Min, Vector2 Max) ToPlan((Vector2 Min, Vector2 Max) q)
        {
            var r = _sec.ToPlan(new PlanRect(q.Min.X, q.Min.Y, q.Max.X, q.Max.Y));
            return (new Vector2(r.U0, r.V0), new Vector2(r.U1, r.V1));
        }

        private (Vector2 Min, Vector2 Max) ToLocal(PlanRect q)
        {
            var r = _sec.ToLocal(q);
            return (new Vector2(r.U0, r.V0), new Vector2(r.U1, r.V1));
        }

        /// <summary>A wall line and a span along it (a doorway's or an opening's), from one frame to the other: the
        /// line's point at <paramref name="at"/> turned, and the wall along u or v as the turn leaves it.</summary>
        private static (bool AlongU, float Line, float At) Turned(bool alongU, float line, float at, Func<float, float, (float U, float V)> map, int turn)
        {
            var (u, v) = alongU ? map(at, line) : map(line, at);
            bool a = (turn & 1) == 0 ? alongU : !alongU;
            return a ? (true, v, u) : (false, u, v);
        }

        private Aperture ToPlan(Aperture a)
        {
            if (_sec.Turn == 0) return a;
            var (al, line, a0) = Turned(a.AlongU, a.Line, a.A0, _sec.ToPlan, _sec.Turn);
            var (_, _, a1) = Turned(a.AlongU, a.Line, a.A1, _sec.ToPlan, _sec.Turn);
            var (_, back, _) = Turned(a.AlongU, a.Back, a.A0, _sec.ToPlan, _sec.Turn);
            return a with { AlongU = al, Line = line, A0 = MathF.Min(a0, a1), A1 = MathF.Max(a0, a1), Back = back };
        }

        /// <summary>The section's frame (D53): the plan's, turned.</summary>
        private static Frame TurnedFrame(Frame f, int turn) => (turn & 3) switch
        {
            1 => new Frame(f.Origin, f.In, -f.U),
            2 => new Frame(f.Origin, -f.U, -f.In),
            3 => new Frame(f.Origin, -f.In, f.U),
            _ => f,
        };

        private AuthoredPlan NewPlan(string archetype, int levels) => new()
        {
            Building = s.Id,
            Archetype = archetype,
            Frame = new PlanFrame { OriginX = _f.Origin.X, OriginZ = _f.Origin.Y, UX = _f.U.X, UZ = _f.U.Y },
            Levels = levels,
        };

        /// <summary>The storey just planned (<see cref="_rooms"/>, <see cref="_doors"/>) as plan data.</summary>
        private AuthoredStorey StoreyOf(int st) => new()
        {
            Storey = st,
            Rooms = _rooms.Select(r => new AuthoredRoom
            {
                Id = r.Id, Kind = r.Kind, Flat = r.Flat,
                Rects = r.Rects.Select(q => _sec.ToPlan(new PlanRect(q.Min.X, q.Min.Y, q.Max.X, q.Max.Y))).ToList(),
            }).ToList(),
            Doors = _doors.Select(d =>
            {
                var (al, line, at) = _sec.Turn == 0 ? (d.AlongU, d.C, d.Mid) : Turned(d.AlongU, d.C, d.Mid, _sec.ToPlan, _sec.Turn);
                return new AuthoredDoor { From = d.A, To = d.B, AlongU = al, Line = line, At = at, Width = d.Width, Height = d.Height, Leaf = d.Leaf };
            }).ToList(),
        };

        /// <summary>Builds a plan (generated, or authored and checked): everything the interior has.</summary>
        public InteriorModel Build(AuthoredPlan p, bool furnish)
        {
            _plan = p;
            _id = $"{s.Id}/interior";
            _f = FrameOf(p);
            _house = p.Archetype == "house";
            _m = new InteriorModel
            {
                Id = _id,
                Frame = _f,
                Footprint = s.Outer,
                Floor = s.Datum,
                Top = F(p.Levels),
                StoreyHeight = s.StoreyHeight,
                Levels = p.Levels,
                Seed = s.Seed,
                Style = s.Style,
                Decay = s.Decay,
            };
            _look = Rng.Stream(s.Seed, "interior");
            _decay = Rng.Stream(s.Seed, "interior_decay");
            Materials();

            var used = new HashSet<string>();
            var main = _f;
            var through = ThroughDoors(p);
            foreach (var sec in p.Sections)
            {
                _sec = sec;
                _f = TurnedFrame(main, sec.Turn);
                var lb = sec.ToLocal(sec.Box);
                _uMin = lb.U0; _vF = lb.V0; _uMax = lb.U1; _depth = lb.V1;
                _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT;
                _sv0 = _v0;
                // a ground floor behind columns (D59): its own outline, in the section's frame
                var groundBox = sec.Storeys.FirstOrDefault(x => x.Storey == 0)?.Box is { } gb ? sec.ToLocal(gb) : null;
                InsetsFrom(groundBox);
                _cores.Clear();
                _flight = null;
                _reverse = false;
                _alongU = false;
                foreach (var st in sec.Stairs)
                {
                    if (st.Kind == "dogleg")
                    {
                        _cores.Add(sec.LocalAlong(st.U));
                        (CoreHalf, Landing, StairRun, HalfLanding) = (st.HalfWidth, st.Landing, st.Run, st.HalfLanding);
                    }
                    else if (st.Flight is { } fl)
                    {
                        _flight = (fl.U0, fl.U1, fl.V0, fl.V1);
                        _steps = st.Steps;
                        _wallAtU0 = st.WallAtU0;
                        _reverse = st.Reverse;
                        _alongU = st.AlongU;
                    }
                }
                _dc = _v0 + Landing + StairRun + HalfLanding;

                // the ways in: each with its way up from the pavement; the facade's other doors stay shut
                var mine = new List<EntranceDoor>();
                var shops = new List<EntranceDoor>();
                _approach.Clear();
                foreach (var en in sec.Entrances)
                {
                    var door = s.Entrances.FirstOrDefault(e => e.Id == en.Door);
                    if (door != null) mine.Add(door);
                    else if ((door = s.ShopDoors.FirstOrDefault(e => e.Id == en.Door)) != null) shops.Add(door);
                    else continue;
                    _m.Entrances.Add(door);
                    used.Add(door.Id);
                    var (du, dv) = _f.Local(new Vector2(door.Position.X, door.Position.Z));
                    _approach.Add((du, p.Archetype is "shop" or "outbuilding" && MathF.Abs(dv - _depth) < 0.6f, p.Archetype == "outbuilding" ? HalfDoor(door, 0.8f) : 0.8f));
                }
                if (_house) HouseOpenings(mine.FirstOrDefault());
                else BlockOpenings(mine, shops);
                // doorways through to the next section (D54): a hole in this section's wall on the line they share
                foreach (var (st, d) in through)
                {
                    var (al, line, at) = Turned(d.AlongU, d.Line, d.At, sec.ToLocal, sec.Turn);
                    int side = al ? (MathF.Abs(line - _vF) < 0.05f ? 0 : MathF.Abs(line - _depth) < 0.05f ? 1 : -1)
                                  : (MathF.Abs(line - _uMin) < 0.05f ? 2 : MathF.Abs(line - _uMax) < 0.05f ? 3 : -1);
                    float lo = al ? _uMin : _vF, hi = al ? _uMax : _depth;
                    if (side < 0 || at < lo || at > hi) continue;
                    _segOpen.Add((side, at - d.Width * 0.5f, at + d.Width * 0.5f, F(st), F(st) + d.Height, "through"));
                }
                _m.Openings.AddRange(_segOpen);

                // furniture keeps off a house's flight and the well over it (D45)
                if (_house && _flight is { } kf)
                    for (int st = 0; st < p.Levels; st++)
                    {
                        // room to step onto the foot downstairs and off the top upstairs: at V0 and V1, or the other
                        // way round for a reversed flight (D50)
                        float foot = st == 0 ? 0.9f : 0.1f, head = st == 0 ? 0.1f : 1.0f;
                        if (_reverse) (foot, head) = (head, foot);
                        if (_alongU) _m.KeepOut.Add((st, new Vector2(kf.U0 - foot, kf.V0 - 0.1f), new Vector2(kf.U1 + head, kf.V1 + 0.1f)));   // D51
                        else _m.KeepOut.Add((st, new Vector2(kf.U0 - 0.1f, kf.V0 - foot), new Vector2(kf.U1 + 0.1f, kf.V1 + head)));
                    }

                foreach (var sto in sec.Storeys.OrderBy(x => x.Storey))
                {
                    _rooms = sto.Rooms.Select(r => new RoomPlan(r.Id, r.Kind, r.Flat, r.Rects.Select(ToLocal).ToList())).ToList();
                    _doors = sto.Doors.Select(d =>
                    {
                        var (al, line, at) = sec.Turn == 0 ? (d.AlongU, d.Line, d.At) : Turned(d.AlongU, d.Line, d.At, sec.ToLocal, sec.Turn);
                        return new DoorPlan(al, line, at, d.Width, d.Height, d.From, d.To, d.Leaf);
                    }).ToList();
                    var own = sto.Box is { } sbx ? sec.ToLocal(sbx) : null;
                    if (own != null) Ground(own);
                    Build(sto.Storey);
                    if (own != null) Ground(null);
                }
                // the steps up to the doors: at the ground floor's walls, behind the columns where it stands back
                if (groundBox != null) Ground(groundBox);
                Approach();
                if (groundBox != null) Ground(null);
                _sections++;
            }
            _f = main;
            _sec = new AuthoredSection();
            foreach (var e in s.Entrances) if (!used.Contains(e.Id)) _m.Sealed.Add(e);
            _m.Plan = p.Clone();
            if (furnish) NoorFengShui.Furnish(_m);
            DecayInterior();
            Validate();
            return _m;
        }

        /// <summary>Every room reachable from a way in (doorways, and the stairs between storeys); no room smaller
        /// than a bathroom.</summary>
        private void Validate()
        {
            var adj = new Dictionary<string, List<string>>();
            void Link(string a, string b)
            {
                (adj.TryGetValue(a, out var la) ? la : adj[a] = []).Add(b);
                (adj.TryGetValue(b, out var lb) ? lb : adj[b] = []).Add(a);
            }
            foreach (var d in _m.Doors) Link(d.From, d.To);
            foreach (var (a, b) in StairLinks(_plan, (st, u, v) => _m.Rooms.FirstOrDefault(r => r.Storey == st && r.Rects.Any(q => u > q.Min.X && u < q.Max.X && v > q.Min.Y && v < q.Max.Y))?.Id))
                Link(a, b);
            var seen = new HashSet<string>();
            var queue = new Queue<string>(_plan.Sections.SelectMany(x => x.Entrances).Select(e => e.Room).Where(seen.Add));
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (!adj.TryGetValue(cur, out var next)) continue;
                foreach (var nx in next) if (seen.Add(nx)) queue.Enqueue(nx);
            }
            int lost = _m.Rooms.Count(r => !seen.Contains(r.Id));
            if (lost > 0) _m.Report.Add(Severity.Error, "interior.unreachable", $"{lost} rooms can't be reached from the street door.");
            int tiny = _m.Rooms.Count(r => r.Area < 2.5f && !(r.Kind == "bathroom" && r.Flat == null));   // a shared WC is small (D55)
            if (tiny > 0) _m.Report.Add(Severity.Warn, "interior.tiny_room", $"{tiny} rooms under 2.5 m².");
            if (_m.Sealed.Count > 0) _m.Report.Add(Severity.Info, "interior.sealed_door", $"{_m.Sealed.Count} entrances stay shut (no staircase fits behind them).", "locked door");
            _m.Report.Metrics["rooms"] = _m.Rooms.Count;
            _m.Report.Metrics["flats"] = _m.Rooms.Select(r => r.Flat).Where(x => x != null).Distinct().Count();
            _m.Report.Metrics["staircases"] = _m.Entrances.Count(e => !s.ShopDoors.Contains(e));
            _m.Report.Metrics["sections"] = _sections;
            _m.Report.Metrics["colliders"] = _m.Colliders.Count;
            _m.Report.Metrics["triangles"] = _m.Mesh.TriangleCount;
        }
    }

    /// <summary>The doorways joining rooms of two sections (D54), with their storeys: a room of the storey's own
    /// section on one side, another section's on the other.</summary>
    private static List<(int Storey, AuthoredDoor Door)> ThroughDoors(AuthoredPlan p)
    {
        var res = new List<(int, AuthoredDoor)>();
        foreach (var sec in p.Sections)
            foreach (var sto in sec.Storeys)
            {
                var mine = sto.Rooms.Select(r => r.Id).ToHashSet();
                foreach (var d in sto.Doors)
                    if (mine.Contains(d.From) != mine.Contains(d.To)) res.Add((sto.Storey, d));
            }
        return res;
    }

    private static Frame FrameOf(AuthoredPlan p)
    {
        var d = new Vector2(p.Frame.UX, p.Frame.UZ);
        return new Frame(new Vector2(p.Frame.OriginX, p.Frame.OriginZ), d, new Vector2(d.Y, -d.X));
    }

    /// <summary>The rooms the stairs join, storey to storey: a staircase's room on one storey and the next (dogleg), or
    /// the rooms a flight stands in (straight). <paramref name="roomAt"/> finds the room at (storey, u, v).</summary>
    private static IEnumerable<(string A, string B)> StairLinks(AuthoredPlan p, Func<int, float, float, string?> roomAt)
    {
        foreach (var sec in p.Sections)
            foreach (var stp in sec.Stairs)
            {
                // a dogleg's landing, at its back (in every storey's stair room, a ground floor behind columns too: D59),
                // in the section's own frame (D53)
                var (u, v) = stp.Kind == "dogleg" ? sec.ToPlan(sec.LocalAlong(stp.U), sec.ToLocal(sec.Box).V0 + OuterT + stp.Landing - 0.1f)
                    : stp.Flight is { } fl ? ((fl.U0 + fl.U1) * 0.5f, (fl.V0 + fl.V1) * 0.5f) : (float.NaN, float.NaN);
                if (float.IsNaN(u)) continue;
                for (int st = 0; st + 1 < p.Levels; st++)
                    if (roomAt(st, u, v) is { } a && roomAt(st + 1, u, v) is { } b) yield return (a, b);
            }
    }

    /// <summary>
    /// Checks an authored plan against the building's shell (D48), as the generator's own plans are: the frame and
    /// storeys; every room inside its section and inside the footprint, no two overlapping; staircases where the plan
    /// says and whole on every storey; doorways on a wall between the two rooms they join, clear of other doorways and
    /// of the stairs, at least 1.1 × 2.2 m (D11); every way in a door of the building opening into its room; every room
    /// reachable from a way in; no wall run into a window. Errors mean the plan can't be built.
    /// </summary>
    public static ValidationReport Check(Shell shell, AuthoredPlan p)
    {
        using var _ = new InvariantText();
        var rep = new ValidationReport();
        void Err(string code, string msg) => rep.Add(Severity.Error, code, msg);
        void Warn(string code, string msg) => rep.Add(Severity.Warn, code, msg);

        if (p.Version != 1) Err("plan.version", $"version {p.Version}: this library reads version 1.");
        if (!Archetypes.Contains(p.Archetype)) Err("plan.archetype", $"unknown archetype '{p.Archetype}' (block, house, kamienica, office, civic, shop, industrial, worship, outbuilding).");
        if (p.Building != shell.Id) Warn("plan.building", $"made for '{p.Building}', built for '{shell.Id}'.");
        float ulen = MathF.Sqrt(p.Frame.UX * p.Frame.UX + p.Frame.UZ * p.Frame.UZ);
        if (!float.IsFinite(ulen) || MathF.Abs(ulen - 1) > 1e-3f) Err("plan.frame", "the frame's u axis must have unit length.");
        if (p.Levels < 1 || p.Levels > shell.Levels) Err("plan.levels", $"{p.Levels} storeys: the building has 1 to {shell.Levels}.");
        if (p.Sections.Count == 0) Err("plan.sections", "no sections: nothing to build.");
        if (rep.HasErrors) return rep;

        var f = FrameOf(p);
        bool house = p.Archetype == "house";
        float least = p.Archetype == "outbuilding" ? 2.5f : 3f;   // (a garage may be under 3 m deep, D67)
        var allIds = new HashSet<string>();
        var doorsUsed = new HashSet<string>();
        // every rectangle by storey, for the overlap and reach checks across sections
        var byStorey = new Dictionary<int, List<(AuthoredRoom Room, PlanRect R)>>();
        var home = new Dictionary<string, (int Section, int Storey)>();   // each room's section and storey
        string? RoomAt(int st, float u, float v) =>
            byStorey.TryGetValue(st, out var l) ? l.FirstOrDefault(x => u > x.R.U0 && u < x.R.U1 && v > x.R.V0 && v < x.R.V1).Room?.Id : null;
        bool Finite(params float[] xs) => xs.All(float.IsFinite);

        for (int si = 0; si < p.Sections.Count; si++)
        {
            var sec = p.Sections[si];
            var b = sec.Box;
            string where = $"section {si}";
            if (!Finite(b.U0, b.V0, b.U1, b.V1) || b.U1 - b.U0 < least || b.V1 - b.V0 < least) { Err("plan.box", $"{where}: its box must be at least {least} m each way."); continue; }
            if (sec.Turn is < 0 or > 3) { Err("plan.turn", $"{where}: turned {sec.Turn} quarters; 0 to 3."); continue; }
            if (sec.Turn != 0 && (house || sec.Stairs.Any(x => x.Kind != "dogleg"))) { Err("plan.turn", $"{where}: only a section with dogleg staircases can face another wall than the plan's front."); continue; }
            // the box inside the footprint: its corners and edge midpoints (within a few centimetres of the outline)
            foreach (var (u, v) in new[] { (b.U0, b.V0), (b.U1, b.V0), (b.U1, b.V1), (b.U0, b.V1), ((b.U0 + b.U1) * 0.5f, b.V0), ((b.U0 + b.U1) * 0.5f, b.V1), (b.U0, (b.V0 + b.V1) * 0.5f), (b.U1, (b.V0 + b.V1) * 0.5f) })
            {
                var pt = f.Plan(u, v);
                if (!Polygon.Contains(shell.Outer, pt) && DistanceToRing(shell.Outer, pt) > 0.05f)
                { Err("plan.outside", $"{where}: its box reaches outside the footprint at ({u:0.00}, {v:0.00})."); break; }
            }
            // and its middle: a box across the mouth of a U has its sides in order and the yard inside it (D69)
            for (int k = 0; k < 25; k++)
            {
                float mu = b.U0 + (b.U1 - b.U0) * (k % 5 + 1) / 6f, mv = b.V0 + (b.V1 - b.V0) * (k / 5 + 1) / 6f;
                var pt = f.Plan(mu, mv);
                if (Polygon.Contains(shell.Outer, pt) || DistanceToRing(shell.Outer, pt) <= 0.05f) continue;
                Err("plan.outside", $"{where}: its box reaches across open ground at ({mu:0.00}, {mv:0.00})."); break;
            }
            for (int sj = 0; sj < si; sj++)
            {
                var o = p.Sections[sj].Box;
                if (MathF.Min(b.U1, o.U1) - MathF.Max(b.U0, o.U0) > 0.05f && MathF.Min(b.V1, o.V1) - MathF.Max(b.V0, o.V0) > 0.05f)
                    Err("plan.overlap", $"sections {sj} and {si} overlap.");
            }
            float iu0 = b.U0 + OuterT, iu1 = b.U1 - OuterT, iv0 = b.V0 + OuterT, iv1 = b.V1 - OuterT;

            // storeys 0..Levels-1, once each
            var nums = sec.Storeys.Select(x => x.Storey).OrderBy(x => x).ToList();
            if (!nums.SequenceEqual(Enumerable.Range(0, p.Levels))) { Err("plan.storeys", $"{where}: storeys {string.Join(",", nums)}, expected 0 to {p.Levels - 1}."); continue; }

            // rooms
            foreach (var sto in sec.Storeys)
            {
                if (!byStorey.TryGetValue(sto.Storey, out var list)) byStorey[sto.Storey] = list = [];
                // a storey with walls of its own (D59: a ground floor behind columns): inside the section's box
                float su0 = iu0, su1 = iu1, sv0 = iv0, sv1 = iv1;
                if (sto.Box is { } ob)
                {
                    if (!Finite(ob.U0, ob.V0, ob.U1, ob.V1) || ob.U0 < b.U0 - 0.01f || ob.U1 > b.U1 + 0.01f || ob.V0 < b.V0 - 0.01f || ob.V1 > b.V1 + 0.01f
                        || ob.U1 - ob.U0 < 3f || ob.V1 - ob.V0 < 3f)
                    { Err("plan.box", $"{where}: storey {sto.Storey}'s own walls must stand inside the section's box, 3 m each way at least."); continue; }
                    (su0, su1, sv0, sv1) = (ob.U0 + OuterT, ob.U1 - OuterT, ob.V0 + OuterT, ob.V1 - OuterT);
                }
                foreach (var r in sto.Rooms)
                {
                    home.TryAdd(r.Id, (si, sto.Storey));
                    string rw = $"room '{r.Id}' (storey {sto.Storey})";
                    if (string.IsNullOrEmpty(r.Id) || !allIds.Add(r.Id)) Err("plan.room_id", $"{rw}: ids must be given and unique.");
                    if (!RoomKinds.Contains(r.Kind)) Warn("plan.room_kind", $"{rw}: kind '{r.Kind}' is not one the furnisher knows.");
                    if (r.Kind == "stair" && house) Err("plan.stair", $"{rw}: a house has no stair rooms (its flight stands in a room).");
                    if (r.Rects.Count == 0) Err("plan.room_rect", $"{rw}: no rectangles.");
                    foreach (var q in r.Rects)
                    {
                        if (!Finite(q.U0, q.V0, q.U1, q.V1) || q.U1 - q.U0 < 0.6f || q.V1 - q.V0 < 0.6f) { Err("plan.room_rect", $"{rw}: a rectangle under 0.6 m across."); continue; }
                        if (q.U0 < su0 - 0.01f || q.U1 > su1 + 0.01f || q.V0 < sv0 - 0.01f || q.V1 > sv1 + 0.01f)
                        { Err("plan.outside", $"{rw}: outside the section's walls ({su0:0.00}..{su1:0.00} × {sv0:0.00}..{sv1:0.00})."); continue; }
                        foreach (var (or, oq) in list)
                            if (MathF.Min(q.U1, oq.U1) - MathF.Max(q.U0, oq.U0) > 0.01f && MathF.Min(q.V1, oq.V1) - MathF.Max(q.V0, oq.V0) > 0.01f)
                                Err("plan.overlap", $"{rw} overlaps '{or.Id}'.");
                        list.Add((r, q));
                    }
                }
            }
        }
        if (rep.HasErrors) return rep;

        for (int si = 0; si < p.Sections.Count; si++)
        {
            var sec = p.Sections[si];
            var b = sec.ToLocal(sec.Box);   // the section's own frame (D53): its front at V0
            string where = $"section {si}";
            float iv0 = b.V0 + OuterT;
            // where a storey's rooms start in from the front (D59: a ground floor behind columns starts further in)
            float StoreyV0(int st) => sec.Storeys.FirstOrDefault(x => x.Storey == st)?.Box is { } ob ? sec.ToLocal(ob).V0 + OuterT : iv0;
            // the storey's rectangles and the section's doorways in its own frame
            List<(AuthoredRoom Room, PlanRect R)> Mine(int st) => byStorey[st].Select(x => (x.Room, sec.ToLocal(x.R))).ToList();
            (bool AlongU, float Line, float At) Door(AuthoredDoor d)
            {
                if (sec.Turn == 0) return (d.AlongU, d.Line, d.At);
                var (u, v) = d.AlongU ? sec.ToLocal(d.At, d.Line) : sec.ToLocal(d.Line, d.At);
                bool a = (sec.Turn & 1) == 0 ? d.AlongU : !d.AlongU;
                return a ? (true, v, u) : (false, u, v);
            }

            // staircases
            var dog = sec.Stairs.Where(x => x.Kind == "dogleg").ToList();
            var straight = sec.Stairs.Where(x => x.Kind == "straight").ToList();
            if (sec.Stairs.Any(x => x.Kind is not ("dogleg" or "straight"))) Err("plan.stair", $"{where}: stairs are dogleg or straight.");
            if (house && dog.Count > 0 || !house && straight.Count > 0) Err("plan.stair", $"{where}: a {p.Archetype} has {(house ? "straight flights" : "dogleg staircases")} only.");
            if (straight.Count > 1) Err("plan.stair", $"{where}: one flight per house.");
            if (dog.Count > 0 && dog.Any(x => x.HalfWidth != dog[0].HalfWidth || x.Landing != dog[0].Landing || x.Run != dog[0].Run || x.HalfLanding != dog[0].HalfLanding))
                Err("plan.stair", $"{where}: its staircases must all have the same size.");
            foreach (var d0 in dog)
            {
                var d = new AuthoredStair { U = sec.LocalAlong(d0.U), HalfWidth = d0.HalfWidth, Landing = d0.Landing, Run = d0.Run, HalfLanding = d0.HalfLanding };
                if (!(d.HalfWidth >= 1.3f && d.Landing >= 1.2f && d.Run >= 2.0f && d.HalfLanding >= 1.2f) || !Finite(d.U, d.HalfWidth, d.Landing, d.Run, d.HalfLanding))
                { Err("plan.stair", $"{where}: a staircase at u {d.U:0.00} is too small to climb (half width 1.3, landing 1.2, run 2, half landing 1.2 m at least)."); continue; }
                float dc = iv0 + d.Landing + d.Run + d.HalfLanding;
                for (int st = 0; st < p.Levels; st++)
                {
                    float rv0 = StoreyV0(st);
                    if (d.Landing < rv0 - iv0 + 1.2f) { Err("plan.stair", $"{where}: the staircase's landing doesn't reach storey {st}'s front wall behind the columns (D59)."); break; }
                    var room = Mine(st).FirstOrDefault(x => x.Room.Kind == "stair" && MathF.Abs(x.R.U0 - (d.U - d.HalfWidth)) < 1e-3f && MathF.Abs(x.R.U1 - (d.U + d.HalfWidth)) < 1e-3f
                                                               && MathF.Abs(x.R.V0 - rv0) < 1e-3f && MathF.Abs(x.R.V1 - dc) < 1e-3f);
                    if (room.Room == null) { Err("plan.stair", $"{where}: the staircase at u {d.U:0.00} has no stair room with its rectangle on storey {st}."); break; }
                    if (room.Room.Rects.Count != 1) Err("plan.stair", $"stair room '{room.Room.Id}' must be the staircase's rectangle alone.");
                }
            }
            foreach (var r in sec.Storeys.SelectMany(x => x.Rooms).Where(r => r.Kind == "stair"))
                if (!r.Rects.Select(sec.ToLocal).All(q => dog.Select(x => (U: sec.LocalAlong(x.U), x.HalfWidth)).Any(d => MathF.Abs(q.U0 - (d.U - d.HalfWidth)) < 1e-3f && MathF.Abs(q.U1 - (d.U + d.HalfWidth)) < 1e-3f)))
                    Err("plan.stair", $"stair room '{r.Id}' stands where no staircase is.");
            foreach (var d in straight)
            {
                // across the climb and along it: u and v, or the other way round for a flight along u (D51)
                if (d.Flight is not { } fl || !Finite(fl.U0, fl.V0, fl.U1, fl.V1)
                    || (d.AlongU ? fl.V1 - fl.V0 : fl.U1 - fl.U0) < 0.9f || d.Steps < 4 || (d.AlongU ? fl.U1 - fl.U0 : fl.V1 - fl.V0) / d.Steps < 0.2f)
                { Err("plan.stair", $"{where}: a flight must be at least 0.9 m wide with 4 or more steps of 0.2 m going."); continue; }
                if (shell.StoreyHeight / d.Steps > 0.25f) Err("plan.stair", $"{where}: risers of {shell.StoreyHeight / d.Steps:0.00} m are too steep (0.25 m at most).");
                for (int st = 0; st < p.Levels; st++)
                {
                    var holders = byStorey[st].Where(x => x.R.U0 <= fl.U0 + 0.01f && x.R.U1 >= fl.U1 - 0.01f && x.R.V0 <= fl.V0 + 0.01f && x.R.V1 >= fl.V1 - 0.01f).ToList();
                    if (holders.Count == 0) Err("plan.stair", $"{where}: the flight isn't inside one room on storey {st}.");
                }
            }

            // ways in
            // (a wing may have no way in of its own, joined to the rest by its doorways, D69)
            if (sec.Entrances.Count == 0 && !ThroughDoors(p).Any(t => sec.Storeys.SelectMany(x => x.Rooms).Any(r => r.Id == t.Door.From || r.Id == t.Door.To))) Err("plan.entrance", $"{where}: no way in.");
            foreach (var en in sec.Entrances)
            {
                var door = shell.Entrances.FirstOrDefault(e => e.Id == en.Door) ?? shell.ShopDoors.FirstOrDefault(e => e.Id == en.Door);
                if (door == null) { Err("plan.entrance", $"{where}: no door '{en.Door}' in the building."); continue; }
                if (!doorsUsed.Add(door.Id)) Err("plan.entrance", $"door '{door.Id}' is used twice.");
                if (house && !shell.Entrances.Contains(door)) Err("plan.entrance", $"a house's way in is its front door, not '{door.Id}'.");
                var (pu, pv) = f.Local(new Vector2(door.Position.X, door.Position.Z));
                var (u, v) = sec.ToLocal(pu, pv);
                // a shop's service door is in its back wall (D64), and a barn may be driven through (D67)
                if (p.Archetype is "shop" or "outbuilding" && MathF.Abs(v - b.V1) < 0.6f && u > b.U0 + OuterT && u < b.U1 - OuterT)
                {
                    var (bu, bv) = sec.ToPlan(u, b.V1 - OuterT - 0.3f);
                    if (RoomAt(0, bu, bv) != en.Room) Err("plan.entrance", $"door '{door.Id}' opens into '{RoomAt(0, bu, bv) ?? "nothing"}', not '{en.Room}'.");
                    continue;
                }
                float gv0 = StoreyV0(0);   // (the ground floor's front wall may stand behind columns, D59)
                if (MathF.Abs(v - b.V0) > 0.6f && MathF.Abs(v - (gv0 - OuterT)) > 0.6f || u < b.U0 + OuterT || u > b.U1 - OuterT)
                { Err("plan.entrance", $"door '{door.Id}' isn't on the section's front wall."); continue; }
                var (iu, ivv) = sec.ToPlan(u, gv0 + 0.3f);
                if (RoomAt(0, iu, ivv) != en.Room) Err("plan.entrance", $"door '{door.Id}' opens into '{RoomAt(0, iu, ivv) ?? "nothing"}', not '{en.Room}'.");
            }

            // doorways
            foreach (var sto in sec.Storeys)
            {
                var ids = sto.Rooms.ToDictionary(r => r.Id, r => r);
                for (int di = 0; di < sto.Doors.Count; di++)
                {
                    var d = sto.Doors[di];
                    string dw = $"doorway {d.From} -> {d.To} (storey {sto.Storey})";
                    // a doorway through to the next section (D54): one of its rooms is the other section's, on this
                    // storey, and it stands on the line the two sections' boxes share
                    string? other = ids.ContainsKey(d.From) ? d.To : ids.ContainsKey(d.To) ? d.From : null;
                    bool through = other != null && !ids.ContainsKey(other) && home.TryGetValue(other, out var oh) && oh.Storey == sto.Storey && oh.Section != si;
                    if (through)
                    {
                        var ob = p.Sections[home[other!].Section].Box;
                        bool Edge(PlanRect bx, float x) => d.AlongU ? MathF.Abs(bx.V0 - x) < 0.05f || MathF.Abs(bx.V1 - x) < 0.05f : MathF.Abs(bx.U0 - x) < 0.05f || MathF.Abs(bx.U1 - x) < 0.05f;
                        float lo = MathF.Max(d.AlongU ? sec.Box.U0 : sec.Box.V0, d.AlongU ? ob.U0 : ob.V0), hi = MathF.Min(d.AlongU ? sec.Box.U1 : sec.Box.V1, d.AlongU ? ob.U1 : ob.V1);
                        if (!Edge(sec.Box, d.Line) || !Edge(ob, d.Line) || d.At - d.Width * 0.5f < lo + OuterT || d.At + d.Width * 0.5f > hi - OuterT)
                        { Err("plan.door_wall", $"{dw}: a doorway to another section stands on the line their boxes share."); continue; }
                        if (byStorey[sto.Storey].Any(x => (x.Room.Id == d.From || x.Room.Id == d.To) && x.Room.Kind == "stair"))
                        { Err("plan.door_stair", $"{dw}: a staircase is entered from its own section."); continue; }
                        if (d.Leaf) { Err("plan.door_leaf", $"{dw}: a doorway to another section has no door leaf (yet)."); continue; }
                    }
                    else if (!ids.ContainsKey(d.From) || !ids.ContainsKey(d.To) || d.From == d.To) { Err("plan.door_rooms", $"{dw}: joins rooms that aren't two rooms of this storey."); continue; }
                    if (!Finite(d.Line, d.At, d.Width, d.Height) || d.Width < MinDoorWidth - 1e-3f || d.Height < MinDoorHeight - 1e-3f || d.Height > shell.StoreyHeight - Slab)
                    { Err("plan.door_size", $"{dw}: {d.Width:0.00} × {d.Height:0.00} m; game scale needs {MinDoorWidth} × {MinDoorHeight} m at least, under the ceiling (D11)."); continue; }
                    // the wall between the two rooms, all along the doorway
                    bool ok = true;
                    int sides = 0;
                    float probe = through ? OuterT + 0.12f : 0.12f;   // past the outer wall each side of the line
                    for (float t = -d.Width * 0.5f + 0.03f; t <= d.Width * 0.5f - 0.03f + 1e-4f; t += MathF.Max(0.05f, (d.Width - 0.06f) / 12f))
                    {
                        float a = d.At + t;
                        string? neg = d.AlongU ? RoomAt(sto.Storey, a, d.Line - probe) : RoomAt(sto.Storey, d.Line - probe, a);
                        string? pos = d.AlongU ? RoomAt(sto.Storey, a, d.Line + probe) : RoomAt(sto.Storey, d.Line + probe, a);
                        int here = neg == d.From && pos == d.To ? 1 : neg == d.To && pos == d.From ? 2 : 0;
                        if (here == 0 || sides != 0 && here != sides) { ok = false; break; }
                        sides = here;
                    }
                    if (!ok) { Err("plan.door_wall", $"{dw}: not on a wall between the two rooms all along its {d.Width:0.00} m (at {d.At:0.00} on the line {(d.AlongU ? "v" : "u")} = {d.Line:0.00})."); continue; }
                    for (int dj = 0; dj < di; dj++)
                    {
                        var o = sto.Doors[dj];
                        if (o.AlongU == d.AlongU && MathF.Abs(o.Line - d.Line) < 0.3f && MathF.Abs(o.At - d.At) < (o.Width + d.Width) * 0.5f + 0.1f)
                            Err("plan.door_overlap", $"{dw}: overlaps the doorway {o.From} -> {o.To}.");
                    }
                    // into a staircase only at its landing, the flights fill the rest
                    var ld = Door(d);
                    foreach (var sd0 in dog)
                    {
                        var sd = (U: sec.LocalAlong(sd0.U), sd0.HalfWidth, sd0.Landing, sd0.Run, sd0.HalfLanding);
                        var dd = (ld.AlongU, ld.Line, ld.At, d.Width);
                        bool onSide = !dd.AlongU && (MathF.Abs(dd.Line - (sd.U - sd.HalfWidth)) < 0.02f || MathF.Abs(dd.Line - (sd.U + sd.HalfWidth)) < 0.02f) && dd.At < iv0 + sd.Landing + sd.Run + sd.HalfLanding;
                        bool onBack = dd.AlongU && MathF.Abs(dd.Line - (iv0 + sd.Landing + sd.Run + sd.HalfLanding)) < 0.02f && MathF.Abs(dd.At - sd.U) < sd.HalfWidth;
                        float lv0 = StoreyV0(sto.Storey);
                        if (onBack || onSide && (dd.At - dd.Width * 0.5f < lv0 - 0.01f || dd.At + dd.Width * 0.5f > iv0 + sd.Landing + 0.01f))
                            Err("plan.door_stair", $"{dw}: a staircase is entered from its landing (v {lv0:0.00} to {iv0 + sd.Landing:0.00}).");
                    }
                    foreach (var sd in straight)
                    {
                        // a door in a wall along the flight's side (D51: its sides are at V0, V1 for a flight along u)
                        if (sd.Flight is not { } fl || d.AlongU != sd.AlongU) continue;
                        float s0 = sd.AlongU ? fl.V0 : fl.U0, s1 = sd.AlongU ? fl.V1 : fl.U1, a0 = sd.AlongU ? fl.U0 : fl.V0, a1 = sd.AlongU ? fl.U1 : fl.V1;
                        bool beside = MathF.Abs(d.Line - s0) < 0.1f || MathF.Abs(d.Line - s1) < 0.1f;
                        if (beside && d.At + d.Width * 0.5f > a0 && d.At - d.Width * 0.5f < a1)
                            Err("plan.door_stair", $"{dw}: opens onto the side of the flight.");
                    }
                }
            }
        }
        if (rep.HasErrors) return rep;

        // every room reachable from a way in
        {
            var adj = new Dictionary<string, List<string>>();
            void Link(string a, string b)
            {
                (adj.TryGetValue(a, out var la) ? la : adj[a] = []).Add(b);
                (adj.TryGetValue(b, out var lb) ? lb : adj[b] = []).Add(a);
            }
            foreach (var sto in p.Sections.SelectMany(x => x.Storeys)) foreach (var d in sto.Doors) Link(d.From, d.To);
            foreach (var (a, b2) in StairLinks(p, RoomAt)) Link(a, b2);
            var seen = new HashSet<string>();
            var queue = new Queue<string>(p.Sections.SelectMany(x => x.Entrances).Select(e => e.Room).Where(seen.Add));
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (adj.TryGetValue(cur, out var next)) foreach (var nx in next) if (seen.Add(nx)) queue.Enqueue(nx);
            }
            var lost = allIds.Where(id => !seen.Contains(id)).ToList();
            if (lost.Count > 0) Err("plan.unreachable", $"{lost.Count} rooms can't be reached from a way in: {string.Join(", ", lost.Take(4))}{(lost.Count > 4 ? ", ..." : "")}.");
        }

        // windows: no wall between rooms runs into one
        foreach (var sec in p.Sections)
        {
            var b = sec.Box;
            float iu0 = b.U0 + OuterT, iu1 = b.U1 - OuterT, iv0 = b.V0 + OuterT, iv1 = b.V1 - OuterT;
            var boxes = Work.ShopBoxesOf(shell);
            foreach (var o in shell.Openings)
            {
                // (a curtain wall, or a ribbon of glass longer than 6 m, is glass from end to end: walls meet it at its
                // mullions, D60)
                if (boxes.Contains(o) || o.Kind == "curtain" || Vector2.Distance(o.A, o.B) > 6f) continue;
                var (ua, va) = f.Local(o.A); var (ub, vb) = f.Local(o.B);
                float um = (ua + ub) * 0.5f, vm = (va + vb) * 0.5f;
                bool inU = um > b.U0 - 0.1f && um < b.U1 + 0.1f, inV = vm > b.V0 - 0.1f && vm < b.V1 + 0.1f;
                int side = inU && MathF.Abs(vm - b.V0) < 0.7f ? 0 : inU && MathF.Abs(vm - b.V1) < 0.7f ? 1
                         : inV && MathF.Abs(um - b.U0) < 0.7f ? 2 : inV && MathF.Abs(um - b.U1) < 0.7f ? 3 : -1;
                if (side < 0) continue;
                float a0 = side < 2 ? MathF.Min(ua, ub) : MathF.Min(va, vb), a1 = side < 2 ? MathF.Max(ua, ub) : MathF.Max(va, vb);
                int st = (int)MathF.Floor((o.Y0 - shell.Datum + 0.3f) / shell.StoreyHeight);
                if (st < 0 || st >= p.Levels) continue;
                // the rooms built into a hall stop under its high windows (D65)
                if (p.Archetype is "industrial" or "worship" && shell.StoreyHeight >= 4f && o.Y0 >= shell.Datum + st * shell.StoreyHeight + LowCeilingOf(shell)) continue;
                float inner = side switch { 0 => iv0, 1 => iv1, 2 => iu0, _ => iu1 }, sign = side is 0 or 2 ? 1f : -1f;
                // a wall meeting this outer wall inside the opening's span: the rooms either side of it differ
                foreach (var (room, q) in byStorey[st])
                {
                    foreach (float x in side < 2 ? new[] { q.U0, q.U1 } : new[] { q.V0, q.V1 })
                    {
                        bool touches = side < 2 ? (side == 0 ? MathF.Abs(q.V0 - inner) < 0.02f : MathF.Abs(q.V1 - inner) < 0.02f)
                                                : (side == 2 ? MathF.Abs(q.U0 - inner) < 0.02f : MathF.Abs(q.U1 - inner) < 0.02f);
                        if (!touches || x <= a0 + 0.05f || x >= a1 - 0.05f) continue;   // flush with its edge is fine
                        float probe = inner + sign * 0.15f;
                        string? l = side < 2 ? RoomAt(st, x - 0.1f, probe) : RoomAt(st, probe, x - 0.1f);
                        string? r = side < 2 ? RoomAt(st, x + 0.1f, probe) : RoomAt(st, probe, x + 0.1f);
                        if (l == r) continue;
                        Warn("plan.window_blocked", $"storey {st}: the wall at {(side < 2 ? "u" : "v")} {x:0.00} runs into a {o.Kind} opening ({a0:0.00} to {a1:0.00}).");
                        goto nextOpening;
                    }
                }
                nextOpening:;
            }
        }
        rep.Metrics["rooms"] = allIds.Count;
        return rep;
    }

    private static float DistanceToRing(IReadOnlyList<Vector2> ring, Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 0; i < ring.Count; i++) best = MathF.Min(best, Polygon.DistanceToSegment(p, ring[i], ring[(i + 1) % ring.Count]));
        return best;
    }
}
