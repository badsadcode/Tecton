using System.Numerics;

namespace BadBuilding.Interior;

// D53: a courtyard tenement's wings (the oficyny): the side wings and the rear wing round the yard, behind the front
// house (D52). Each is a section of its own, facing the yard: its staircases stand at its yard doors and climb away
// from the yard, its flats are one room deep (a kitchen off the landing, the rooms in a row through it), every window
// on the yard, the back wall blind (a firewall or the neighbour's). The side wings face sideways, so their sections are
// turned (AuthoredSection.Turn): planned and built in their own frame, handed on in the plan's.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        private AuthoredPlan? _wingPlan;   // the plan the wings join (its front house planned already)
        private int _fronts;               // how many of its sections are the street-front house's

        // the shared WC on the landing (D55): its size, and the landing long enough for its door and a flat's beside it
        private const float WcW = 1.6f, WcD = 1.7f, WcLanding = 3.0f;
        private bool _wc;                  // this wing's staircases have a shared WC on every landing

        private const float WingKitchen = 3.2f, WingRoom = 4.2f, WingRoomMin = 2.8f, WingFlatMin = 3.0f, WingBath = 2.1f;

        /// <summary>The wings round each courtyard: the rear wing across the yard's back (and the corners beside it),
        /// a side wing either side of it, each planned where it is deep enough for a staircase and has a door.</summary>
        private void KamWings(AuthoredPlan plan, List<(float U, float V)> outer, List<List<(float U, float V)>> yards, List<string> whys)
        {
            var main = _f;
            _fronts = plan.Sections.Count;
            var rings = yards.Prepend(outer).ToList();
            float uLo = outer.Min(p => p.U), uHi = outer.Max(p => p.U);
            const float step = 0.5f;

            // the solid pieces across a line: at u = x along v, or at v = x along u
            List<(float A, float B)> Pieces(bool atU, float x)
            {
                var xs = new List<float>();
                foreach (var rg in rings)
                    for (int i = 0; i < rg.Count; i++)
                    {
                        var (pa, pb) = (rg[i], rg[(i + 1) % rg.Count]);
                        float a = atU ? pa.U : pa.V, b = atU ? pb.U : pb.V;
                        if ((a <= x) == (b <= x)) continue;
                        float ta = atU ? pa.V : pa.U, tb = atU ? pb.V : pb.U;
                        xs.Add(ta + (x - a) / (b - a) * (tb - ta));
                    }
                xs.Sort();
                var res = new List<(float, float)>();
                for (int i = 0; i + 1 < xs.Count; i += 2) res.Add((xs[i], xs[i + 1]));
                return res;
            }
            (float A, float B)? PieceAt(bool atU, float x, float at) =>
                Pieces(atU, x).Where(p => p.A <= at && p.B >= at).Select(p => ((float, float)?)p).FirstOrDefault();

            foreach (var y in yards)
            {
                float yu0 = y.Min(p => p.U), yu1 = y.Max(p => p.U), yv0 = y.Min(p => p.V), yv1 = y.Max(p => p.V);
                if (yu1 - yu0 < 2f || yv1 - yv0 < 2f) continue;
                var wings = new List<(PlanRect Box, int Turn)>();

                // the rear wing: behind the yard, on across the corners while its back stays on one line
                {
                    int ns = Math.Max(1, (int)((uHi - uLo) / step));
                    float cell = (uHi - uLo) / ns;
                    float Su(int k) => uLo + (k + 0.5f) * cell;
                    var back = new float?[ns];
                    for (int k = 0; k < ns; k++)
                        if (PieceAt(true, Su(k), yv1 + 0.3f) is { } pc && pc.A <= yv1 + 0.3f && pc.B - yv1 >= Generation.Entrances.WingDepth - 0.05f) back[k] = pc.B;
                    int kc = Math.Clamp((int)(((yu0 + yu1) * 0.5f - uLo) / cell), 0, ns - 1);
                    if (back[kc] is { } b0)
                    {
                        int ra = kc, rb = kc;
                        while (ra > 0 && back[ra - 1] is { } bb && MathF.Abs(bb - b0) <= 0.35f) ra--;
                        while (rb + 1 < ns && back[rb + 1] is { } bb && MathF.Abs(bb - b0) <= 0.35f) rb++;
                        float u0 = ra == 0 ? uLo : Su(ra) - cell * 0.5f + 0.05f, u1 = rb == ns - 1 ? uHi : Su(rb) + cell * 0.5f - 0.05f;
                        float v1 = Enumerable.Range(ra, rb - ra + 1).Min(k => back[k]!.Value);
                        wings.Add((new PlanRect(u0, yv1, u1, v1), 0));
                    }
                }
                // the side wings: beside the yard, from the front house's back to the rear wing's front
                foreach (int side in new[] { -1, 1 })
                {
                    int ns = Math.Max(1, (int)((yv1 - yv0) / step));
                    float cell = (yv1 - yv0) / ns;
                    float probe = side < 0 ? yu0 - 0.3f : yu1 + 0.3f;
                    float lo = float.MinValue, hi = float.MaxValue;
                    bool ok = true;
                    for (int k = 0; k < ns && ok; k++)
                    {
                        if (PieceAt(false, yv0 + (k + 0.5f) * cell, probe) is not { } pc) { ok = false; break; }
                        lo = MathF.Max(lo, pc.A); hi = MathF.Min(hi, pc.B);
                    }
                    if (ok && hi - lo >= Generation.Entrances.WingDepth - 0.05f) wings.Add((new PlanRect(lo, yv0, hi, yv1), side < 0 ? 1 : 3));
                }

                foreach (var (box, turn) in wings)
                {
                    if (plan.Sections.Any(o => MathF.Min(box.U1, o.Box.U1) - MathF.Max(box.U0, o.Box.U0) > 0.05f && MathF.Min(box.V1, o.Box.V1) - MathF.Max(box.V0, o.Box.V0) > 0.05f))
                        continue;   // already part of another section (a yard reaching the front, say)
                    KamWing(plan, box, turn, main, whys);
                }
            }
            _f = main;
            _sec = new AuthoredSection();
        }

        /// <summary>One wing (in the plan's frame, <paramref name="turn"/> quarters from facing the plan's front).</summary>
        private void KamWing(AuthoredPlan plan, PlanRect box, int turn, Frame main, List<string> whys)
        {
            _sec = new AuthoredSection { Box = box, Turn = turn };
            _f = TurnedFrame(main, turn);
            var lb = _sec.ToLocal(box);
            _uMin = lb.U0; _vF = lb.V0; _uMax = lb.U1; _depth = lb.V1;
            _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT;
            _sv0 = _v0;
            Array.Clear(_inset);
            string what = turn == 0 ? "the rear wing" : "a side wing";

            // the staircase runs the wing's depth: roomy as far as it goes, squeezed to the least that climbs
            float depth = _v1 - _v0, least = Tight.Landing + Tight.Run + Tight.Half, want = Roomy.Landing + Roomy.Run + Roomy.Half;
            if (depth < 1.2f + 2.1f + 1.2f) { whys.Add($"{what} {_depth - _vF:0.0} m deep: too thin for a staircase"); return; }
            // a wing's flats share a WC on the landing (D55) where the landing can be long enough for its door
            _wc = depth >= WcLanding + 2.1f + 1.2f;
            if (_wc)
            {
                float t = Math.Clamp((depth - WcLanding - 3.3f) / (Roomy.Run + Roomy.Half - 3.3f), 0f, 1f);
                (Landing, StairRun, HalfLanding) = (WcLanding, 2.1f + (Roomy.Run - 2.1f) * t, 1.2f + (Roomy.Half - 1.2f) * t);
            }
            // (a landing of 1.3 m at least: its doors 1.1 m wide, the game's narrowest, D11; the flight still 2 m or more)
            else if (depth < least) (Landing, StairRun, HalfLanding) = (1.3f, depth - 2.5f, 1.2f);
            else
            {
                float t = Math.Clamp((depth - least) / (want - least), 0f, 1f);
                Landing = Tight.Landing + (Roomy.Landing - Tight.Landing) * t;
                StairRun = Tight.Run + (Roomy.Run - Tight.Run) * t;
                HalfLanding = Tight.Half + (Roomy.Half - Tight.Half) * t;
            }
            _dc = _v0 + Landing + StairRun + HalfLanding;
            (CoreHalf, Hall, MinFlat) = TightPlan;

            // its staircases: the doors on its yard wall
            _cores.Clear();
            var mine = new List<EntranceDoor>();
            foreach (var e in s.Entrances.OrderBy(e => _f.Local(new Vector2(e.Position.X, e.Position.Z)).U))
            {
                var (u, v) = _f.Local(new Vector2(e.Position.X, e.Position.Z));
                bool onFront = MathF.Abs(v - _vF) < 0.6f && Vector2.Dot(new Vector2(e.Out.X, e.Out.Z), -_f.In) > 0.9f && u > _uMin && u < _uMax;
                if (!onFront || u - CoreHalf < _u0 - 0.01f || u + CoreHalf > _u1 + 0.01f) continue;
                if (_cores.Count == 0 || u - _cores[^1] >= 7.5f) { _cores.Add(u); mine.Add(e); }
            }
            if (_cores.Count == 0) { whys.Add($"{what} has no staircase door on the yard"); return; }
            KamSection();
            _kamPass.Clear();

            var sec = _sec;
            for (int i = 0; i < _cores.Count; i++)
            {
                sec.Entrances.Add(new AuthoredEntrance { Door = mine[i].Id, Room = $"{_id}/s0/c{_coreBase + i}/stair" });
                sec.Stairs.Add(new AuthoredStair { Kind = "dogleg", U = sec.PlanAlong(_cores[i]), HalfWidth = CoreHalf, Landing = Landing, Run = StairRun, HalfLanding = HalfLanding });
            }
            _wingPlan = plan;
            for (int st = 0; st < s.Levels; st++)
            {
                WingStorey(st);
                if (turn != 0) Berlin(st);
                sec.Storeys.Add(StoreyOf(st));
            }
            _coreBase += _cores.Count;
            plan.Sections.Add(sec);
        }

        /// <summary>
        /// The pokój berliński (D54): where a side wing meets the front house, the wing's end room joins the front
        /// house's flat behind the wall, through a doorway in it: the flat's big corner room, lit from the yard, which
        /// its own back rooms (blind against the wing) never were. The wing's flat gives up its end room only if it
        /// keeps its kitchen and a living room; a one-room flat there becomes the corner room whole (its door to the
        /// wing's landing stays: the back stairs). Not where the front house has no flat behind the wall (shops).
        /// </summary>
        private void Berlin(int st)
        {
            if (_wingPlan == null) return;
            var box = _sec.Box;
            // the front house: the section whose box meets this wing's across the wing's end (a line of v)
            foreach (var front in _wingPlan.Sections.Take(_fronts))
            {
                float line;
                if (MathF.Abs(front.Box.V1 - box.V0) < 0.05f) line = box.V0;
                else if (MathF.Abs(front.Box.V0 - box.V1) < 0.05f) line = box.V1;
                else continue;
                if (MathF.Min(front.Box.U1, box.U1) - MathF.Max(front.Box.U0, box.U0) < 2f) continue;
                var sto = front.Storeys.FirstOrDefault(x => x.Storey == st);
                if (sto == null) continue;
                bool wingBelow = line == box.V1;   // the wing at lower v than the line
                float wv = wingBelow ? line - OuterT : line + OuterT, fv = wingBelow ? line + OuterT : line - OuterT;
                static int Rank(string k) => k switch { "living" => 0, "bedroom" => 1, "hall" => 2, "kitchen" => 3, _ => 9 };

                // the wing's end room on this line, in the plan's frame
                RoomPlan? end = null; PlanRect? er = null;
                foreach (var r in _rooms.Where(r => r.Flat != null && r.Kind != "stair"))
                    foreach (var q in r.Rects)
                    {
                        var pr = _sec.ToPlan(new PlanRect(q.Min.X, q.Min.Y, q.Max.X, q.Max.Y));
                        if (MathF.Abs((wingBelow ? pr.V1 : pr.V0) - wv) < 0.02f) { end = r; er = pr; }
                    }
                if (end == null || er == null) continue;
                var flat = _rooms.Where(r => r.Flat == end.Flat).ToList();
                bool whole = flat.All(r => r == end || r.Kind == "storage");   // a one-room flat (and its store behind the stairs)
                if (!whole && !(flat.Any(r => r.Kind == "kitchen") && flat.Any(r => r != end && r.Kind == "living"))) continue;

                // the front house's room behind the wall: a flat's, not a bathroom or a store, with the most wall shared
                AuthoredRoom? to = null; float a0 = 0, a1 = 0;
                foreach (var r in sto.Rooms.Where(r => r.Flat != null && Rank(r.Kind) < 9))
                    foreach (var q in r.Rects)
                    {
                        if (MathF.Abs((wingBelow ? q.V0 : q.V1) - fv) > 0.02f) continue;
                        float lo = MathF.Max(q.U0, er.U0) + 0.15f, hi = MathF.Min(q.U1, er.U1) - 0.15f;
                        if (hi - lo < DoorWidth) continue;
                        if (to == null || Rank(r.Kind) < Rank(to.Kind) || Rank(r.Kind) == Rank(to.Kind) && hi - lo > a1 - a0) { to = r; a0 = lo; a1 = hi; }
                    }
                if (to == null) continue;

                // the end room joins the front flat: no way on into the wing's flat, a doorway through to the front
                if (whole) foreach (var r in flat) _rooms[_rooms.IndexOf(r)] = r with { Flat = to.Flat };
                else _doors.RemoveAll(d => d.A == end.Id || d.B == end.Id);
                _rooms[_rooms.IndexOf(_rooms.First(r => r.Id == end.Id))] = _rooms.First(r => r.Id == end.Id) with { Kind = "living" };
                var (al, ln, at) = Turned(true, line, (a0 + a1) * 0.5f, _sec.ToLocal, _sec.Turn);
                _doors.Add(new DoorPlan(al, ln, at, DoorWidth, DoorHeight, end.Id, to.Id, false));
            }
        }

        /// <summary>One storey of a wing: each staircase with a flat (or store rooms) either side of it.</summary>
        private void WingStorey(int st)
        {
            _rooms = [];
            _doors = [];
            var bounds = new List<float> { _u0 };
            for (int i = 1; i < _cores.Count; i++) bounds.Add((_cores[i - 1] + _cores[i]) * 0.5f);
            bounds.Add(_u1);
            for (int i = 0; i < _cores.Count; i++)
            {
                float e = _cores[i];
                string core = $"{_id}/s{st}/c{_coreBase + i}/stair";
                _rooms.Add(new RoomPlan(core, "stair", null, [(new Vector2(e - CoreHalf, _v0), new Vector2(e + CoreHalf, _dc))]));
                // the shared WC on the right of the landing, else the left: a side with a flat to give it the room.
                // Where neither has a place for it clear of the windows, the flats keep bathrooms of their own
                float wl = e - CoreHalf - bounds[i], wr = bounds[i + 1] - (e + CoreHalf);
                int ci = _coreBase + i;
                int nr = _rooms.Count, nd = _doors.Count;
                bool done = false;
                if (_wc)
                    foreach (int sd in new[] { 1, -1 })
                    {
                        if (WingSide(st, ci, e, sd, sd > 0 ? wr : wl, core, wc: true, shared: true))
                        {
                            WingSide(st, ci, e, -sd, sd > 0 ? wl : wr, core, wc: false, shared: true);
                            done = true;
                            break;
                        }
                        _rooms.RemoveRange(nr, _rooms.Count - nr);
                        _doors.RemoveRange(nd, _doors.Count - nd);
                    }
                if (!done)
                {
                    WingSide(st, ci, e, -1, wl, core, wc: false, shared: false);
                    WingSide(st, ci, e, +1, wr, core, wc: false, shared: false);
                }
            }
        }

        /// <summary>The part of a wing's storey beside a staircase, <paramref name="width"/> from the staircase wall: a
        /// flat one room deep (the kitchen off the landing, a bathroom behind it where the wing has no shared WC, then the
        /// rooms in a row, doors in line by the windows), a one-room flat where it's narrow, store rooms where it's
        /// narrower. With <paramref name="wc"/> the landing's shared WC (D55) takes the flat's corner by the yard wall,
        /// its door nearer the yard door than the flat's.</summary>
        /// <returns>Whether the shared WC is in it (asked for with <paramref name="wc"/>, it may not fit).</returns>
        private bool WingSide(int st, int ci, float e, int side, float width, string core, bool wc, bool shared)
        {
            if (width < 1.2f) return false;
            string id = $"{_id}/s{st}/c{ci}/{(side < 0 ? "L" : "R")}";
            float cw = e + side * CoreHalf;
            float U(float x) => cw + side * x;
            float X(float u) => (u - cw) * side;
            (Vector2, Vector2) R(float x0, float x1, float v0, float v1) => (new Vector2(MathF.Min(U(x0), U(x1)), v0), new Vector2(MathF.Max(U(x0), U(x1)), v1));
            RoomPlan Add(string rid, string kind, string? flat, params (Vector2, Vector2)[] rects)
            {
                var r = new RoomPlan(rid, kind, flat, rects.ToList());
                _rooms.Add(r);
                return r;
            }
            void Door(bool alongU, float line, float at, float w, string a, string b) => _doors.Add(new DoorPlan(alongU, line, at, w, DoorHeight, a, b, true));
            float landing = _v0 + Landing * 0.5f, landW = MathF.Min(DoorWidth, Landing - 0.2f);
            bool behind = side < 0 && _v1 - _dc >= YardMin;

            if (width < WingFlatMin)
            {
                var sr = Add($"{id}/storage0", "storage", null, R(0, width, _v0, _v1));
                Door(false, cw, landing, MathF.Min(SmallDoor, landW), core, sr.Id);
                return false;
            }
            // a wall's place near x, leaving min either side, clear of the windows: a wing's rooms run from the yard
            // wall to the back wall, so of both (the back has windows where no neighbour stands against it)
            float Cut(float x, float a, float b, float min)
            {
                float lo = MathF.Min(U(a + min), U(b - min)), hi = MathF.Max(U(a + min), U(b - min));
                bool Blocked(float u) => _kamOpen.Any(o => o.Side is 0 or 1 && o.St == st && u > o.A0 - 0.15f && u < o.A1 + 0.15f);
                float u0 = U(x);
                if (!Blocked(u0)) return x;
                for (float d = 0.05f; d < 3f; d += 0.05f)
                {
                    if (u0 + d <= hi && !Blocked(u0 + d)) return X(u0 + d);
                    if (u0 - d >= lo && !Blocked(u0 - d)) return X(u0 - d);
                }
                return X(ClearCut(u0, 0, st, lo, hi));   // no place clear of both: clear of the yard's at least
            }
            var xs = new List<float> { 0f };
            if (width >= WingKitchen + WingRoomMin)
            {
                xs.Add(Cut(MathF.Min(WingKitchen, width - WingRoomMin), 0, width, MathF.Min(2.4f, width - WingRoomMin)));
                int n = Math.Clamp((int)MathF.Round((width - xs[1]) / WingRoom), 1, 3);
                for (int j = 1; j < n; j++)
                {
                    float c = Cut(xs[1] + (width - xs[1]) * j / n, xs[^1], width, WingRoomMin);
                    if (c - xs[^1] >= WingRoomMin && width - c >= WingRoomMin) xs.Add(c);
                }
            }
            xs.Add(width);

            // the shared WC: in the corner by the yard wall and the landing, the first room round it (an L)
            // 1.2 to 2.3 m wide, as near 1.6 as its wall can be and miss the windows (a WC, not a bathroom: under 2.5 m²
            // is fine, Validate lets it be)
            float ww = 0;
            if (wc)
            {
                // its side wall meets the yard wall only (it stops at the WC's back, well short of the back wall)
                bool Blocked(float x) => _kamOpen.Any(o => o.Side == 0 && o.St == st && U(x) > o.A0 - 0.15f && U(x) < o.A1 + 0.15f);
                float most = MathF.Min(2.3f, xs[1] - 0.9f);
                for (float d = 0; d <= 0.8f && ww == 0; d += 0.05f)
                    foreach (float x in new[] { WcW + d, WcW - d })
                        if (x >= 1.2f - 1e-3f && x <= most && !Blocked(x)) { ww = x; break; }
                if (ww == 0) return false;   // no wall clear of the windows: no WC on this side
            }
            float vw = _v0 + WcD;
            (Vector2, Vector2)[] First(float x1, float v1) => wc ? [R(ww, x1, _v0, v1), R(0, ww, vw, v1)] : [R(0, x1, _v0, v1)];

            var rooms = new List<RoomPlan>();
            if (xs.Count == 2)
                rooms.Add(Add($"{id}/living0", "living", id, First(width, _v1)));   // a room with a stove: the whole flat
            else
            {
                // the kitchen at the landing door, its bathroom behind it where the wing is deep enough and has no WC
                bool bath = !shared && _v1 - _v0 - WingBath >= 2.4f && xs[1] >= SmallDoor + 0.6f;
                float vb = _v1 - WingBath;
                var k = Add($"{id}/kitchen0", "kitchen", id, First(xs[1], bath ? vb : _v1));
                rooms.Add(k);
                if (bath)
                {
                    var b = Add($"{id}/bathroom0", "bathroom", id, R(0, xs[1], vb, _v1));
                    Door(true, vb, U(xs[1] * 0.5f), SmallDoor, k.Id, b.Id);
                }
                for (int j = 1; j + 1 < xs.Count; j++)
                    rooms.Add(Add($"{id}/{(j == 1 ? "living0" : $"bedroom{j - 2}")}", j == 1 ? "living" : "bedroom", id, R(xs[j], xs[j + 1], _v0, _v1)));
            }
            if (wc)
            {
                // the WC's door by the yard door, the flat's beyond it (the landing is long enough for both)
                var w = Add($"{_id}/s{st}/c{ci}/wc", "bathroom", null, R(0, ww, _v0, vw));
                Door(false, cw, _v0 + 0.15f + SmallDoor * 0.5f, SmallDoor, core, w.Id);
                Door(false, cw, vw + 0.15f + SmallDoor * 0.5f, SmallDoor, core, rooms[0].Id);
            }
            else Door(false, cw, landing, landW, core, rooms[0].Id);
            for (int j = 1; j < rooms.Count; j++)
                Door(false, U(xs[j]), _v0 + 1.0f, DoorWidth, rooms[j - 1].Id, rooms[j].Id);
            if (behind) BehindStairs(e, $"{id}/storage0", id, "storage");
            return wc;
        }
    }
}
