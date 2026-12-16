using System.Numerics;

namespace BadBuilding.Interior;

// D49: the kamienica, the pre-war tenement in a street frontage (D9, D10, D13), its first interior archetype: a
// street-front house without a courtyard. It stands on the block's sections and dogleg staircases (D33), with its own
// flats: a hall along the staircase, an enfilade of tall rooms along the street, a corridor behind them and the
// kitchen, bathroom and a maid's room toward the yard; shops with back rooms on the ground floor.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        // the section's openings by wall and storey (side 0 the street front, 1 the yard), for walls that miss them
        private readonly List<(int Side, int St, float A0, float A1)> _kamOpen = [];
        // the shop doors on this section's front that open (a shuttered shop has no doorway)
        private readonly List<(EntranceDoor Door, float U)> _kamShops = [];
        // the ways into the shops (door id, shop room id), collected on the ground floor
        private readonly List<(string Door, string Room)> _kamEntrances = [];
        // the passages through the ground floor into the courtyard (D52): their span along the front (u)
        private readonly List<(float U0, float U1)> _kamPass = [];
        private const float FrontMin = 4.2f, FrontMax = 6.0f, FrontRoom = 4.8f, TallRoomMin = 3.0f;
        private const float KamBath = 2.4f, KamKitchen = 3.6f, MaidMin = 3.0f, YardMin = 2.4f;

        /// <summary>The section's windows and doors by wall (side 0 the front, 1 the back) and storey, for walls between
        /// rooms to miss (the tenement's D49; the block's too, D58).</summary>
        private void SectionOpenings()
        {
            _kamOpen.Clear();
            var boxes = ShopBoxes(s);
            foreach (var o in s.Openings)
            {
                if (boxes.Contains(o)) continue;
                var (ua, va) = _f.Local(o.A); var (ub, vb) = _f.Local(o.B);
                float um = (ua + ub) * 0.5f, vm = (va + vb) * 0.5f;
                if (um < _uMin - 0.1f || um > _uMax + 0.1f) continue;
                // (a ground floor's wall behind columns is its front or back too, D59)
                int side = MathF.Abs(vm - _vF) < 0.7f || _inset[0] > 0 && MathF.Abs(vm - _vF - _inset[0]) < 0.7f ? 0
                         : MathF.Abs(vm - _depth) < 0.7f || _inset[1] > 0 && MathF.Abs(vm - _depth + _inset[1]) < 0.7f ? 1 : -1;
                if (side < 0) continue;
                for (int st = 0; st < s.Levels; st++)
                    if (MathF.Min(o.Y1, F(st + 1)) - MathF.Max(o.Y0, F(st)) > 0.3f)
                        _kamOpen.Add((side, st, MathF.Min(ua, ub), MathF.Max(ua, ub)));
            }
        }

        /// <summary>What the tenement's plan needs from the section's facade: where its windows are, and its shops.</summary>
        private void KamSection()
        {
            SectionOpenings();
            _kamShops.Clear();
            _kamEntrances.Clear();
            foreach (var d in s.ShopDoors)
            {
                var (u, v) = _f.Local(new Vector2(d.Position.X, d.Position.Z));
                // (a shop behind an arcade's columns, D59, is on the front too)
                bool front = (MathF.Abs(v - _vF) < 0.6f || _inset[0] > 0 && MathF.Abs(v - _vF - _inset[0]) < 0.6f) && u > _u0 + 0.6f && u < _u1 - 0.6f && Vector2.Dot(new Vector2(d.Out.X, d.Out.Z), -_f.In) > 0.9f;
                if (front && s.Openings.Any(o => o.Kind is "glass" or "shopfront" && ShopDoorIn(d, o))) _kamShops.Add((d, u));
            }
        }

        /// <summary>The section's courtyard passages (D52), for the ground floor to keep clear.</summary>
        private void KamPassages()
        {
            _kamPass.Clear();
            foreach (var pw in PassagesHere()) _kamPass.Add((pw.U0, pw.U1));
        }

        internal static HashSet<Opening> ShopBoxesOf(Shell sh) => ShopBoxes(sh);

        /// <summary>A wall's position (u) near <paramref name="u"/>, within lo..hi, that misses the openings on wall
        /// <paramref name="side"/> of storey <paramref name="st"/> (with room for the wall's thickness).</summary>
        private float ClearCut(float u, int side, int st, float lo, float hi)
        {
            bool Blocked(float x) => _kamOpen.Any(o => o.Side == side && o.St == st && x > o.A0 - 0.15f && x < o.A1 + 0.15f);
            if (!Blocked(u)) return u;
            for (float d = 0.05f; d < 3f; d += 0.05f)
            {
                if (u + d <= hi && !Blocked(u + d)) return u + d;
                if (u - d >= lo && !Blocked(u - d)) return u - d;
            }
            return Mullion(u, side, st, lo, hi) ?? u;
        }

        /// <summary>A ribbon of windows leaves no wall clear of glass (D58): the middle of the nearest mullion between
        /// two panes instead, where an architect would put it (the check takes a wall flush with a pane's edge), or
        /// null.</summary>
        private float? Mullion(float u, int side, int st, float lo, float hi)
        {
            var panes = _kamOpen.Where(o => o.Side == side && o.St == st).OrderBy(o => o.A0).ToList();
            float? best = null;
            for (int i = 0; i + 1 < panes.Count; i++)
            {
                float gap = panes[i + 1].A0 - panes[i].A1;
                if (gap is <= 0f or > 0.4f) continue;
                float mid = (panes[i].A1 + panes[i + 1].A0) * 0.5f;
                if (mid < lo || mid > hi || panes.Any(o => mid > o.A0 + 0.04f && mid < o.A1 - 0.04f)) continue;
                if (best == null || MathF.Abs(mid - u) < MathF.Abs(best.Value - u)) best = mid;
            }
            return best;
        }

        /// <summary>As <see cref="ClearCut"/> for a wall that runs from the front wall to the back one: clear of the
        /// openings of both (D58), else of the front's at least.</summary>
        private float ClearCutBoth(float u, int st, float lo, float hi)
        {
            bool Blocked(float x) => _kamOpen.Any(o => o.Side is 0 or 1 && o.St == st && x > o.A0 - 0.15f && x < o.A1 + 0.15f);
            if (!Blocked(u)) return u;
            for (float d = 0.05f; d < 3f; d += 0.05f)
            {
                if (u + d <= hi && !Blocked(u + d)) return u + d;
                if (u - d >= lo && !Blocked(u - d)) return u - d;
            }
            // no place clear of both: a mullion of both, else clear of the front's at least
            if (Mullion(u, 0, st, lo, hi) is { } m && !_kamOpen.Any(o => o.Side == 1 && o.St == st && m > o.A0 + 0.04f && m < o.A1 - 0.04f)) return m;
            return ClearCut(u, 0, st, lo, hi);
        }

        /// <summary>One storey of the tenement: each staircase with what lies either side of it.</summary>
        private void KamStorey(int st)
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
                KamSide(st, _coreBase + i, e, -1, e - CoreHalf - bounds[i], core);
                KamSide(st, _coreBase + i, e, +1, bounds[i + 1] - (e + CoreHalf), core);
            }
        }

        /// <summary>The part of a storey beside a staircase (<paramref name="side"/> −1 left, +1 right), <paramref
        /// name="width"/> from the staircase wall to the section's edge: a flat, shops on the ground floor where the
        /// facade has them, or store rooms off the landing where it's too narrow for a flat.</summary>
        private void KamSide(int st, int ci, float e, int side, float width, string core)
        {
            if (width < 1.2f) return;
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
            float landing = LandMid, landW = MathF.Min(DoorWidth, LandLen - 0.2f);
            // the brama (D52): a courtyard passage through this side's ground floor. The rooms stop at its walls (theirs a
            // partition's half in, so they stand behind the passage's own); this side of it is planned as usual, narrower;
            // beyond it only shops with their own street doors, else the space stays closed
            if (st == 0)
                foreach (var (pu0, pu1) in _kamPass)
                {
                    float xa = MathF.Min(X(pu0), X(pu1)), xb = MathF.Max(X(pu0), X(pu1));
                    if (xb <= 0.05f || xa >= width - 0.05f) continue;
                    float near = xa - Half, far = xb + Half;
                    if (near >= 1.2f) KamSide(st, ci, e, side, near, core);
                    if (width - far >= 2.5f) KamFarShops(st, ci, e, side, far, width, id);
                    return;
                }
            // the walls between rooms of a band, in x: near even splits, moved to miss the windows on that wall
            List<float> Cuts(float a, float b, float target, float min, int wall, float bias = 0f)
            {
                int n = Math.Clamp((int)MathF.Round((b - a) / target + bias), 1, 4);
                var xs = new List<float> { a };
                for (int j = 1; j < n; j++)
                {
                    float x = a + (b - a) * j / n;
                    float lo = MathF.Min(U(xs[^1] + min), U(b - min)), hi = MathF.Max(U(xs[^1] + min), U(b - min));
                    float c = X(ClearCut(U(x), wall, st, lo, hi));
                    if (c - xs[^1] >= min && b - c >= min) xs.Add(c);
                }
                xs.Add(b);
                return xs;
            }
            float depth = _v1 - _v0;
            float vm = _v0 + Math.Clamp(depth * 0.45f, FrontLeast(depth), FrontMax);   // the street rooms' back wall
            // the left side takes the space behind the staircase too, when there's room for one
            bool behind = side < 0 && _v1 - _dc >= YardMin;
            var shops = st == 0 ? _kamShops.Where(sp => X(sp.U) > 0.05f && X(sp.U) < width - 0.05f).OrderBy(sp => X(sp.U)).ToList() : [];

            if (shops.Count > 0 && width >= 2.5f)
            {
                // shops (D10): one per open shop door, split between their doors along the walls between the shop
                // fronts; each with a back room behind it; the one by the staircase also opens onto the landing
                var xs = new List<float> { 0f };
                for (int j = 1; j < shops.Count; j++)
                {
                    float x = (X(shops[j - 1].U) + X(shops[j].U)) * 0.5f;
                    float lo = MathF.Min(shops[j - 1].U, shops[j].U), hi = MathF.Max(shops[j - 1].U, shops[j].U);
                    float c = X(ClearCut(U(x), 0, 0, lo + 0.7f, hi - 0.7f));
                    if (c - xs[^1] >= 2.4f && X(shops[j].U) - c > 0.7f && c - X(shops[j - 1].U) > 0.7f) xs.Add(c);
                }
                xs.Add(width);
                // a free-standing shop (D64) is mostly shop; a tenement's has as much behind it as in front
                if (_shopFlats) vm = ClearOfSides(MathF.Max(_v0 + depth * 0.68f, _v1 - 4.5f), vm, _v1 - YardMin);
                bool back = _v1 - vm >= YardMin;
                for (int j = 0; j + 1 < xs.Count; j++)
                {
                    float x0 = xs[j], x1 = xs[j + 1];
                    string sid = $"{id}/shop{j}";
                    var shop = Add(sid, "shop", sid, R(x0, x1, _v0, back ? vm : _v1));
                    foreach (var sp in shops.Where(sp => X(sp.U) > x0 && X(sp.U) < x1)) _kamEntrances.Add((sp.Door.Id, shop.Id));
                    if (j == 0) Door(false, cw, landing, landW, core, shop.Id);
                    if (back && x1 - x0 >= SmallDoor + 0.6f)
                    {
                        var br = Add($"{sid}/backroom0", "backroom", sid, R(x0, x1, vm, _v1));
                        Door(true, vm, U((x0 + x1) * 0.5f), SmallDoor, shop.Id, br.Id);
                    }
                    else if (back) shop.Rects[0] = R(x0, x1, _v0, _v1);   // too narrow for a back room: the shop runs through
                }
                if (behind) BehindStairs(e, $"{id}/storage0", id, "storage");
                return;
            }

            if (width < MinFlat)
            {
                // too narrow for a flat: store rooms (komórki) off the landing
                var sr = Add($"{id}/storage0", "storage", null, R(0, width, _v0, _v1));
                Door(false, cw, landing, MathF.Min(SmallDoor, landW), core, sr.Id);
                return;
            }

            // a flat: the hall along the staircase, the street rooms in an enfilade, a corridor behind them and the
            // kitchen, bathroom and maid's room on the yard
            // a narrow flat takes the tight hall (D37), so its street room keeps its height-to-width
            float hw = width - Hall < TallRoomMin + 0.4f ? MathF.Min(Hall, TightPlan.Hall) : Hall;
            // and its wall misses the street windows (between 1.5 m and what leaves the street room its width)
            float hwMax = MathF.Max(1.5f, MathF.Min(2.8f, width - TallRoomMin));
            hw = Math.Clamp(X(ClearCut(U(hw), 0, st, MathF.Min(U(1.5f), U(hwMax)), MathF.Max(U(1.5f), U(hwMax)))), 1.5f, hwMax);
            bool corridor = _v1 - vm >= Corridor + YardMin;
            float vy = corridor ? vm + Corridor : vm;                 // the yard rooms' front wall
            var hallRects = new List<(Vector2, Vector2)> { R(0, hw, _v0, corridor ? vy : _v1) };
            if (corridor) hallRects.Add(R(hw, width, vm, vy));
            var hall = Add($"{id}/hall0", "hall", id, hallRects.ToArray());
            Door(false, cw, landing, landW, core, hall.Id);

            var fx = Cuts(hw, width, FrontRoom, TallRoomMin, 0, bias: 0.3f);   // leaning to an enfilade
            var front = new List<RoomPlan>();
            for (int j = 0; j + 1 < fx.Count; j++)
                front.Add(Add($"{id}/{(j == 0 ? "living0" : $"bedroom{j - 1}")}", j == 0 ? "living" : "bedroom", id, R(fx[j], fx[j + 1], _v0, vm)));
            // the salon off the hall; the enfilade: doors in line near the windows
            Door(false, U(hw), Math.Clamp(_v0 + (vm - _v0) * 0.6f, _v0 + 0.8f, vm - 0.8f), DoorWidth, hall.Id, front[0].Id);
            for (int j = 1; j < front.Count; j++)
                Door(false, U(fx[j]), _v0 + 1.0f, DoorWidth, front[j - 1].Id, front[j].Id);
            if (corridor && front.Count > 1)
                Door(true, vm, U((fx[^2] + fx[^1]) * 0.5f), DoorWidth, hall.Id, front[^1].Id);

            int bedNo = front.Count - 1;
            if (corridor)
            {
                // the yard rooms open onto the corridor (or the hall's end)
                float y0 = 0f, y1 = width;
                var cuts = new List<float> { y0 };
                // bathroom, kitchen, maid's room; beside the pantry behind the stairs the kitchen comes first
                float firstW = behind ? KamKitchen : KamBath, secondW = behind ? KamBath : KamKitchen;
                float c1 = y0 + firstW, c2;
                if (y1 - y0 >= KamBath + 2.2f)
                {
                    c1 = MathF.Min(c1, y1 - 2.2f);
                    c1 = X(ClearCut(U(c1), 1, st, MathF.Min(U(y0 + 2.0f), U(y1 - 2.2f)), MathF.Max(U(y0 + 2.0f), U(y1 - 2.2f))));
                    cuts.Add(c1);
                    if (y1 - c1 >= secondW + MaidMin)
                    {
                        c2 = X(ClearCut(U(c1 + secondW), 1, st, MathF.Min(U(c1 + 2.2f), U(y1 - MaidMin)), MathF.Max(U(c1 + 2.2f), U(y1 - MaidMin))));
                        if (c2 - c1 >= 2.2f && y1 - c2 >= MaidMin - 0.3f) cuts.Add(c2);
                    }
                }
                cuts.Add(y1);
                string[] kinds = cuts.Count switch
                {
                    2 => ["kitchen"],
                    3 => behind ? ["kitchen", "bathroom"] : ["bathroom", "kitchen"],
                    _ => behind ? ["kitchen", "bathroom", "bedroom"] : ["bathroom", "kitchen", "bedroom"],
                };
                for (int j = 0; j + 1 < cuts.Count; j++)
                {
                    string kind = kinds[j];
                    var r = Add($"{id}/{kind}{(kind == "bedroom" ? bedNo++ : 0)}", kind, id, R(cuts[j], cuts[j + 1], vy, _v1));
                    float w = kind == "bathroom" ? SmallDoor : DoorWidth;
                    Door(true, vy, U(Math.Clamp((cuts[j] + cuts[j + 1]) * 0.5f, cuts[j] + w * 0.5f + 0.15f, cuts[j + 1] - w * 0.5f - 0.15f)), w, hall.Id, r.Id);
                }
            }
            else if (_v1 - vm >= YardMin)
            {
                // shallow: the kitchen off the hall, the bathroom through it, a back room through the street room before it
                var yx = Cuts(hw, width, KamKitchen, 2.2f, 1);
                RoomPlan? prev = null;
                for (int j = 0; j + 1 < yx.Count; j++)
                {
                    string kind = j == 0 ? "kitchen" : j == 1 ? "bathroom" : "bedroom";
                    var r = Add($"{id}/{kind}{(kind == "bedroom" ? bedNo++ : 0)}", kind, id, R(yx[j], yx[j + 1], vm, _v1));
                    if (j == 0) Door(false, U(hw), (vm + _v1) * 0.5f, DoorWidth, hall.Id, r.Id);
                    else if (j == 1) Door(false, U(yx[j]), (vm + _v1) * 0.5f, SmallDoor, prev!.Id, r.Id);
                    else
                    {
                        float mid = (yx[j] + yx[j + 1]) * 0.5f;
                        var above = front.Select((fr, k) => (fr, k)).First(t => fx[t.k] <= mid && fx[t.k + 1] >= mid).fr;
                        int k2 = front.IndexOf(above);
                        float lo2 = MathF.Max(yx[j], fx[k2]) + DoorWidth * 0.5f + 0.15f, hi2 = MathF.Min(yx[j + 1], fx[k2 + 1]) - DoorWidth * 0.5f - 0.15f;
                        if (hi2 >= lo2) Door(true, vm, U((lo2 + hi2) * 0.5f), DoorWidth, above.Id, r.Id);
                        else Door(false, U(yx[j]), (vm + _v1) * 0.5f, SmallDoor, prev!.Id, r.Id);
                    }
                    prev = r;
                }
            }
            else
            {
                // too shallow for yard rooms: the street rooms run through to the yard
                for (int j = 0; j < front.Count; j++) _rooms[_rooms.IndexOf(front[j])].Rects[0] = R(fx[j], fx[j + 1], _v0, _v1);
            }
            if (behind) BehindStairs(e, $"{id}/storage0", id, "storage");
        }

        /// <summary>Beyond a passage on the ground floor (D52): a shop for each open shop door between <paramref
        /// name="from"/> and <paramref name="to"/> (in x from the staircase wall), with a back room where it's deep enough;
        /// no door to the landing (the passage is in the way). No shop door there: nothing, the space stays closed.</summary>
        private void KamFarShops(int st, int ci, float e, int side, float from, float to, string id)
        {
            float cw = e + side * CoreHalf;
            float U(float x) => cw + side * x;
            float X(float u) => (u - cw) * side;
            (Vector2, Vector2) R(float x0, float x1, float v0, float v1) => (new Vector2(MathF.Min(U(x0), U(x1)), v0), new Vector2(MathF.Max(U(x0), U(x1)), v1));
            var shops = _kamShops.Where(sp => X(sp.U) > from + 0.6f && X(sp.U) < to - 0.6f).OrderBy(sp => X(sp.U)).ToList();
            if (shops.Count == 0) return;
            float depth = _v1 - _v0, vm = _v0 + Math.Clamp(depth * 0.45f, FrontLeast(depth), FrontMax);
            var xs = new List<float> { from };
            for (int j = 1; j < shops.Count; j++)
            {
                float x = (X(shops[j - 1].U) + X(shops[j].U)) * 0.5f;
                if (x - xs[^1] >= 2.4f && to - x >= 2.4f) xs.Add(x);
            }
            xs.Add(to);
            bool back = _v1 - vm >= YardMin;
            for (int j = 0; j + 1 < xs.Count; j++)
            {
                float x0 = xs[j], x1 = xs[j + 1];
                string sid = $"{id}/shop{j}b";
                var shop = new RoomPlan(sid, "shop", sid, [R(x0, x1, _v0, back ? vm : _v1)]);
                _rooms.Add(shop);
                foreach (var sp in shops.Where(sp => X(sp.U) > x0 && X(sp.U) < x1)) _kamEntrances.Add((sp.Door.Id, shop.Id));
                if (!shops.Any(sp => X(sp.U) > x0 && X(sp.U) < x1)) { _rooms.Remove(shop); continue; }   // no way in of its own
                if (back && x1 - x0 >= SmallDoor + 0.6f)
                {
                    var br = new RoomPlan($"{sid}/backroom0", "backroom", sid, [R(x0, x1, vm, _v1)]);
                    _rooms.Add(br);
                    _doors.Add(new DoorPlan(true, vm, U((x0 + x1) * 0.5f), SmallDoor, DoorHeight, shop.Id, br.Id, true));
                }
                else if (back) shop.Rects[0] = R(x0, x1, _v0, _v1);
            }
        }

        /// <summary>The room behind the staircase (the left side's, D49): a pantry or store room, with a door from
        /// the room of the same flat that meets it along the staircase's left wall line for longest, or none (then the
        /// space stays solid).</summary>
        private void BehindStairs(float e, string rid, string flat, string kind)
        {
            float u0 = e - CoreHalf, u1 = e + CoreHalf;
            // off the hall or the kitchen (a pantry) rather than a bathroom
            static int Rank(string kind) => kind switch { "hall" => 0, "kitchen" => 1, "backroom" => 1, "bathroom" => 3, _ => 2 };
            RoomPlan? to = null; float best0 = 0, best1 = 0;
            foreach (var r in _rooms)
            {
                if (r.Flat != flat && !(r.Flat?.StartsWith(flat + "/", StringComparison.Ordinal) ?? false)) continue;
                foreach (var q in r.Rects)
                {
                    if (MathF.Abs(q.Max.X - u0) > 0.01f) continue;
                    float a = MathF.Max(_dc, q.Min.Y), b = MathF.Min(_v1, q.Max.Y);
                    if (b - a < SmallDoor + 0.3f) continue;
                    if (to == null || Rank(r.Kind) < Rank(to.Kind) || Rank(r.Kind) == Rank(to.Kind) && b - a > best1 - best0) { to = r; best0 = a; best1 = b; }
                }
            }
            if (to == null) return;
            _rooms.Add(new RoomPlan(rid, kind, to.Flat, [(new Vector2(u0, _dc), new Vector2(u1, _v1))]));
            _doors.Add(new DoorPlan(false, u0, (best0 + best1) * 0.5f, SmallDoor, DoorHeight, to.Id, rid, true));
        }
    }
}
