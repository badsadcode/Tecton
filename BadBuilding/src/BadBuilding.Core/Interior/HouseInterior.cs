using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Model;

namespace BadBuilding.Interior;

// D45: the second archetype, the house (style "house": cottages, kostka cubes, villas, Podlasie's wooden houses).
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        // the house's plan: a hall from the front door to the back, the stairs along one of its walls
        private bool _house;
        private float _hallA, _hallB;                     // the hall's sides (u)
        private (float U0, float U1, float V0, float V1)? _flight;   // the straight flight (and the well above it)
        private int _steps;
        private bool _wallAtU0;                            // the flight's closed side is against the wall at its U0
        private bool _reverse;                             // the flight climbs towards -v (its foot at V1), D50
        private bool _alongU;                              // the flight climbs along u instead of v (D51)
        private const float FlightWidth = 1.05f, StepRun = 0.27f, MaxRiser = 0.19f;

        /// <summary>
        /// A house (D45): one door in the front, a hall running from it to the back wall, rooms either side of the hall
        /// split along its length, each with a door onto the hall. Two or more storeys: a straight flight along one
        /// of the hall's walls, an open well over it upstairs with a rail round it. Ground floor: living room,
        /// kitchen, bathroom (and bedrooms in a one-storey house); upstairs: bedrooms and a bathroom.
        /// </summary>
        /// <summary>Whether a rectangle (in the frame) stands inside the outline (in the frame): its corners and edges'
        /// middles in it or on it, and none of the outline's corners inside the rectangle.</summary>
        private static bool InsideOutline(List<(float U, float V)> local, float u0, float v0, float u1, float v1)
        {
            var poly = local.Select(p => new Vector2(p.U, p.V)).ToList();
            bool In(float u, float v)
            {
                var q = new Vector2(u, v);
                if (Polygon.Contains(poly, q)) return true;
                for (int i = 0; i < poly.Count; i++) if (Polygon.DistanceToSegment(q, poly[i], poly[(i + 1) % poly.Count]) < 0.05f) return true;
                return false;
            }
            float um = (u0 + u1) * 0.5f, vm = (v0 + v1) * 0.5f;
            if (!In(u0, v0) || !In(u1, v0) || !In(u1, v1) || !In(u0, v1) || !In(um, v0) || !In(um, v1) || !In(u0, vm) || !In(u1, vm)) return false;
            // and all through the middle: a box across the mouth of a U has every side in order and the yard inside it (D69)
            for (int i = 1; i < 6; i++) for (int j = 1; j < 6; j++) if (!In(u0 + (u1 - u0) * i / 6f, v0 + (v1 - v0) * j / 6f)) return false;
            return !local.Any(p => p.U > u0 + 0.05f && p.U < u1 - 0.05f && p.V > v0 + 0.05f && p.V < v1 - 0.05f);
        }

        private AuthoredPlan? PlanHouse()
        {
            _house = true;
            var ring = s.Outer;
            int n = ring.Count;
            // the front door: the house's entrance (not a garage door)
            var doors = s.Entrances.Where(e => !e.Id.Contains("garage", StringComparison.Ordinal)).ToList();
            int bestEdge = -1; float bestLen = 0;
            for (int i = 0; i < n; i++)
            {
                var a = ring[i]; var b = ring[(i + 1) % n];
                float len = Vector2.Distance(a, b);
                var dir = (b - a) / len; var outN = new Vector2(-dir.Y, dir.X);
                bool has = doors.Any(e => Polygon.DistanceToSegment(new Vector2(e.Position.X, e.Position.Z), a, b) < 0.6f
                                          && Vector2.Dot(new Vector2(e.Out.X, e.Out.Z), outN) > 0.9f);
                if (has && len > bestLen) { bestEdge = i; bestLen = len; }
            }
            if (bestEdge < 0) { Why = "no front door on a wall"; return null; }
            var ea = ring[bestEdge]; var eb = ring[(bestEdge + 1) % n];
            var d = Vector2.Normalize(eb - ea);
            _f = new Frame(ea, d, new Vector2(d.Y, -d.X));

            // the house must be close to a rectangle in that frame (an L or a wing gets no interior yet)
            var local = ring.Select(p => _f.Local(p)).ToList();
            float uLo = local.Min(p => p.U), uHi = local.Max(p => p.U), vLo = local.Min(p => p.V), vHi = local.Max(p => p.V);
            if (!Second && Polygon.Area(ring) < 0.9f * (uHi - uLo) * (vHi - vLo)) { Why = "not close to a rectangle"; return null; }
            if (uHi - uLo < 5.5f || vHi - vLo < 5.5f) { Why = $"too small ({uHi - uLo:0.0} x {vHi - vLo:0.0} m)"; return null; }
            _uMin = uLo; _uMax = uHi; _vF = vLo; _depth = vHi;
            // an L with a small notch (D62): the bounding box reached outside the footprint, rooms and all. The biggest
            // rectangle inside it instead, on the door wall's line and holding the door; the notch's corner stays solid
            if (!InsideOutline(local, uLo, vLo, uHi, vHi))
            {
                var doorU = doors.Select(e => _f.Local(new Vector2(e.Position.X, e.Position.Z))).Where(x => MathF.Abs(x.V) < 0.6f).Select(x => x.U).ToList();
                var us = local.Select(p => p.U).Distinct().OrderBy(x => x).ToList();
                var vs = local.Select(p => p.V).Where(v => v > 0.01f).Distinct().ToList();
                float best = 0;
                foreach (float a0 in us) foreach (float a1 in us) foreach (float b1 in vs)
                {
                    float area = (a1 - a0) * b1;
                    if (a1 - a0 < 5.5f || b1 < 5.5f || area <= best || !doorU.Any(u => u > a0 + 0.6f && u < a1 - 0.6f) || !InsideOutline(local, a0, 0, a1, b1)) continue;
                    best = area; (_uMin, _vF, _uMax, _depth) = (a0, 0, a1, b1);
                }
                if (best < (Second ? 0.4f : 0.8f) * Polygon.Area(ring)) { Why = "not close to a rectangle"; return null; }
            }
            _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT;

            var door = doors.FirstOrDefault(e =>
            {
                var (u, v) = _f.Local(new Vector2(e.Position.X, e.Position.Z));
                return MathF.Abs(v - _vF) < 0.6f && u > _u0 && u < _u1;
            });
            if (door == null) { Why = "the front door is off the house's front"; return null; }
            float eu = _f.Local(new Vector2(door.Position.X, door.Position.Z)).U;

            // the hall round the door; a side too narrow for a room joins the hall
            int levels = s.Levels;
            float hw = levels > 1 ? 2.4f : 1.9f;
            _hallA = Math.Clamp(eu - hw * 0.5f, _u0, _u1 - hw);
            _hallB = _hallA + hw;
            const float minSide = 2.4f;
            if (_hallA - _u0 < minSide) _hallA = _u0;
            if (_u1 - _hallB < minSide) _hallB = _u1;
            if (_hallA <= _u0 + 0.01f && _hallB >= _u1 - 0.01f) { Why = $"too narrow for rooms beside a hall ({_u1 - _u0:0.0} m)"; return null; }

            // the stairs: along one of the hall's walls, from just inside the door toward the back. Of the two walls (and
            // two starts), the first where every room on that side still gets a door, onto the hall or through a
            // neighbour; a wall with no rooms beside it first
            if (levels > 1)
            {
                float sh = s.StoreyHeight;
                _steps = (int)MathF.Ceiling(sh / MaxRiser);
                var options = new List<(bool Left, float Start)>();
                bool leftBare = _hallA - _u0 < minSide, rightBare = _u1 - _hallB < minSide;
                foreach (float start in new[] { 1.5f, 2.2f })
                {
                    if (leftBare || !rightBare) options.Add((true, start));
                    if (rightBare || !leftBare) options.Add((false, start));
                }
                foreach (var (left, start) in options)
                {
                    float vA = _v0 + start, run = MathF.Min(_steps * StepRun, _v1 - 1.2f - vA);
                    if (run / _steps < 0.2f) continue;
                    float fu0 = left ? _hallA : _hallB - FlightWidth;
                    var cand = (fu0, fu0 + FlightWidth, vA, vA + run);
                    if (!SideReachable(left ? (_u0, _hallA) : (_hallB, _u1), cand)) continue;
                    _flight = cand;
                    break;
                }
                if (_flight == null) { levels = 1; Why = "the stairs don't fit: one storey"; }
            }

            var plan = NewPlan("house", levels);
            _wallAtU0 = _flight is { } f0 && MathF.Abs(f0.U0 - _hallA) < 0.01f;
            var sec = new AuthoredSection { Box = new PlanRect(_uMin, _vF, _uMax, _depth) };
            sec.Entrances.Add(new AuthoredEntrance { Door = door.Id, Room = $"{_id}/s0/hall0" });
            if (_flight is { } fl)
                sec.Stairs.Add(new AuthoredStair { Kind = "straight", Flight = new PlanRect(fl.U0, fl.V0, fl.U1, fl.V1), Steps = _steps, WallAtU0 = _wallAtU0 });
            for (int st = 0; st < levels; st++)
            {
                HouseStorey(st, levels);
                sec.Storeys.Add(StoreyOf(st));
            }
            plan.Sections.Add(sec);
            return plan;
        }

        /// <summary>A house's openings (D45), by side; doors other than the front door stay shut.</summary>
        private void HouseOpenings(EntranceDoor? door)
        {
            _segOpen.Clear();
            foreach (var o in s.Openings)
            {
                var (ua, va) = _f.Local(o.A); var (ub, vb) = _f.Local(o.B);
                float um = (ua + ub) * 0.5f, vm = (va + vb) * 0.5f;
                int side = MathF.Abs(vm - _vF) < 0.7f ? 0 : MathF.Abs(vm - _depth) < 0.7f ? 1 : MathF.Abs(um - _uMin) < 0.7f ? 2 : MathF.Abs(um - _uMax) < 0.7f ? 3 : -1;
                if (side < 0) continue;
                float a0 = side < 2 ? MathF.Min(ua, ub) : MathF.Min(va, vb), a1 = side < 2 ? MathF.Max(ua, ub) : MathF.Max(va, vb);
                string kind = o.Kind;
                if (kind == "balcony_door" && !s.Balconies.Any(bs => !bs.Loggia && Vector2.Distance(new Vector2(bs.Position.X, bs.Position.Z), (o.A + o.B) * 0.5f) < 0.8f)) kind = "glass";
                if (kind == "door" && (door == null || Vector2.Distance(new Vector2(door.Position.X, door.Position.Z), (o.A + o.B) * 0.5f) > 1.2f)) kind = "shut";
                _segOpen.Add((side, a0, a1, o.Y0, o.Y1, kind));
            }
        }

        /// <summary>One storey's rooms and doors: the hall, and the rooms either side of it.</summary>
        private void HouseStorey(int st, int levels)
        {
            _rooms = [];
            _doors = [];
            string id = $"{_id}/s{st}";
            var hall = new RoomPlan($"{id}/hall0", "hall", null, [(new Vector2(_hallA, _v0), new Vector2(_hallB, _v1))]);
            _rooms.Add(hall);

            // each side split along the hall into rooms of about 4.2 m
            var cells = new List<(int Side, float U0, float U1, float V0, float V1)>();
            float depth = _v1 - _v0;
            foreach (var (side, ua, ub) in new[] { (-1, _u0, _hallA), (1, _hallB, _u1) })
            {
                if (ub - ua < 2.3f) continue;
                int k = Math.Clamp((int)MathF.Round(depth / 4.2f), 1, 3);
                for (int j = 0; j < k; j++) cells.Add((side, ua, ub, _v0 + depth * j / k, _v0 + depth * (j + 1) / k));
            }
            // a one-storey house needs its bathroom on this floor: split one off the back of the deepest room
            bool bathHere = st == levels - 1 || st == 0;
            if (cells.Count < 3 && bathHere)
            {
                int deepest = cells.Select((c, i) => (c, i)).OrderByDescending(t => t.c.V1 - t.c.V0).First().i;
                var c = cells[deepest];
                if (c.V1 - c.V0 >= 5.6f)
                {
                    cells[deepest] = (c.Side, c.U0, c.U1, c.V0, c.V1 - 2.6f);
                    cells.Add((c.Side, c.U0, c.U1, c.V1 - 2.6f, c.V1));
                }
            }

            // what each room is: the largest at the front the living room, the largest at the back the kitchen, the
            // smallest the bathroom, the rest bedrooms (small ones storage)
            float Area((int, float U0, float U1, float V0, float V1) c) => (c.U1 - c.U0) * (c.V1 - c.V0);
            var kinds = new string[cells.Count];
            var free = Enumerable.Range(0, cells.Count).ToList();
            void Take(string kind, Func<int, float> score)
            {
                if (free.Count == 0) return;
                int best = free.OrderByDescending(score).First();
                kinds[best] = kind; free.Remove(best);
            }
            if (st == 0)
            {
                Take("living", i => Area(cells[i]) - cells[i].V0 * 0.5f);
                Take("kitchen", i => Area(cells[i]) * 0.3f + cells[i].V1);
            }
            if (st == levels - 1 || st == 0 && levels == 1 || st == 0 && cells.Count >= 4) Take("bathroom", i => -Area(cells[i]));
            foreach (int i in free) kinds[i] = st == 0 && levels > 1 && Area(cells[i]) < 7f ? "storage" : "bedroom";

            int[] counts = new int[8];
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                string kind = kinds[i];
                int no = kind switch { "bedroom" => counts[0]++, "storage" => counts[1]++, "bathroom" => counts[2]++, _ => 0 };
                var room = new RoomPlan($"{id}/{kind}{no}", kind, $"{_id}/house", [(new Vector2(c.U0, c.V0), new Vector2(c.U1, c.V1))]);
                _rooms.Add(room);
                // its door onto the hall, clear of the flight (and of the well upstairs)
                float line = c.Side < 0 ? c.U1 : c.U0;
                float w = kind is "bathroom" or "storage" ? SmallDoor : DoorWidth;
                float lo = c.V0 + 0.25f, hi = c.V1 - 0.25f;
                var spans = new List<(float, float)> { (lo, hi) };
                if (_flight is { } fl && MathF.Abs(line - (c.Side < 0 ? fl.U0 : fl.U1)) < 0.05f)
                    spans = Cut(spans, fl.V0 - (st == 0 ? 0.3f : 0.1f), fl.V1 + 0.2f);
                var spot = spans.Where(sp => sp.Item2 - sp.Item1 >= w + 0.1f).OrderByDescending(sp => sp.Item2 - sp.Item1).FirstOrDefault();
                if (spot != default)
                {
                    float mid = Math.Clamp((c.V0 + c.V1) * 0.5f, spot.Item1 + w * 0.5f, spot.Item2 - w * 0.5f);
                    _doors.Add(new DoorPlan(false, line, mid, w, DoorHeight, hall.Id, room.Id, true));
                }
            }
            // a room whose wall onto the hall is all flight: through a neighbour on its side that already has a way in,
            // repeated until nothing changes (the doors chain along the side)
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int i = 0; i < cells.Count; i++)
                {
                    var room = _rooms[i + 1];
                    if (_doors.Any(dp => dp.B == room.Id)) continue;
                    var c = cells[i];
                    float w = kinds[i] is "bathroom" or "storage" ? SmallDoor : DoorWidth;
                    foreach (int j in new[] { i + 1, i - 1 })
                    {
                        if (j < 0 || j >= cells.Count || cells[j].Side != c.Side || !_doors.Any(dp => dp.B == _rooms[j + 1].Id)) continue;
                        float line = j > i ? c.V1 : c.V0;
                        _doors.Add(new DoorPlan(true, line, (c.U0 + c.U1) * 0.5f, w, DoorHeight, _rooms[j + 1].Id, room.Id, true));
                        changed = true;
                        break;
                    }
                }
            }
        }

        /// <summary>Whether every room on the side (<paramref name="side"/> u range) beside the flight still gets a door:
        /// onto the hall clear of the flight, or through a neighbour that has one.</summary>
        private bool SideReachable((float U0, float U1) side, (float U0, float U1, float V0, float V1) fl)
        {
            if (side.U1 - side.U0 < 2.3f) return true;
            float depth = _v1 - _v0;
            int k = Math.Clamp((int)MathF.Round(depth / 4.2f), 1, 3);
            var has = new bool[k];
            for (int j = 0; j < k; j++)
            {
                float c0 = _v0 + depth * j / k, c1 = _v0 + depth * (j + 1) / k;
                var spans = Cut(Cut([(c0 + 0.25f, c1 - 0.25f)], fl.V0 - 0.3f, fl.V1 + 0.2f), fl.V0 - 0.1f, fl.V1 + 0.2f);
                has[j] = spans.Any(sp => sp.Item2 - sp.Item1 >= DoorWidth + 0.1f);
            }
            return has.Any(h => h);   // the rest reach through a neighbour (doors chain along the side)
        }

        private static List<(float, float)> Cut(List<(float, float)> spans, float a, float b)
        {
            var res = new List<(float, float)>();
            foreach (var (s0, s1) in spans)
            {
                if (b <= s0 || a >= s1) { res.Add((s0, s1)); continue; }
                if (a > s0) res.Add((s0, a));
                if (b < s1) res.Add((b, s1));
            }
            return res;
        }

        /// <summary>The well over the flight on storey <paramref name="st"/> (the floor is open there), or null.</summary>
        private (float U0, float U1, float V0, float V1)? WellOn(int st) => _house && st > 0 && _flight is { } fl ? fl : null;

        /// <summary>The flight rising from storey <paramref name="st"/> (none from the top floor), or null.</summary>
        private (float U0, float U1, float V0, float V1)? FlightFrom(int st) => _house && st < _m.Levels - 1 && _flight is { } fl ? fl : null;

        /// <summary>A rectangle minus a hole: up to four pieces.</summary>
        private static IEnumerable<(float U0, float U1, float V0, float V1)> Minus((float U0, float U1, float V0, float V1) r, (float U0, float U1, float V0, float V1)? hole)
        {
            if (hole is not { } h || h.U1 <= r.U0 || h.U0 >= r.U1 || h.V1 <= r.V0 || h.V0 >= r.V1) { yield return r; yield break; }
            if (h.V0 > r.V0) yield return (r.U0, r.U1, r.V0, h.V0);
            if (h.V1 < r.V1) yield return (r.U0, r.U1, h.V1, r.V1);
            float v0 = MathF.Max(r.V0, h.V0), v1 = MathF.Min(r.V1, h.V1);
            if (h.U0 > r.U0) yield return (r.U0, h.U0, v0, v1);
            if (h.U1 < r.U1) yield return (h.U1, r.U1, v0, v1);
        }

        /// <summary>The house's straight flight from this storey to the next, and the rail round the well on the storey
        /// above's side (drawn on that storey).</summary>
        private void HouseStairs(int st, float f, bool top)
        {
            if (_alongU) { HouseStairsAlongU(st, f); return; }
            if (WellOn(st) is { } well)
            {
                // a rail along the well's open side and its front end; you arrive over its back end (the top of the
                // flight: V1, or V0 for a reversed one, D50)
                bool wallOnLeft = _wallAtU0;
                float open = wallOnLeft ? well.U1 : well.U0;
                RailV(open, well.V0, well.V1, f);
                Rail(well.U0, well.U1, _reverse ? well.V1 : well.V0, f);
            }
            if (FlightFrom(st) is not { } fl) return;
            float sh = s.StoreyHeight, h = sh / _steps, r = (fl.V1 - fl.V0) / _steps;
            bool left = _wallAtU0;
            float inner = left ? fl.U1 : fl.U0;
            var innerN = left ? _f.AxisU : -_f.AxisU;
            for (int k = 0; k < _steps; k++)
            {
                // step k from the foot: at V0 going +v, or at V1 going -v when reversed (D50); its riser faces the foot
                float va = _reverse ? fl.V1 - (k + 1) * r : fl.V0 + k * r, vb = va + r, yt = f + (k + 1) * h;
                HQuad("stair", fl.U0, fl.U1, va, vb, yt, true);
                if (_reverse) VQuad("stair", true, vb, fl.U0, fl.U1, yt - h, yt, _f.AxisV);
                else VQuad("stair", true, va, fl.U0, fl.U1, yt - h, yt, -_f.AxisV);
                // the closed side under the steps (a cupboard under the stairs), and its physics
                Face("plaster", false, inner, va, vb, f, yt, innerN, f);
                Box(false, left ? inner - 0.04f : inner, left ? inner : inner + 0.04f, va, vb, f, yt - 0.02f);
            }
            // the walk up: a ramp through the step nosings
            if (_reverse) Ramp(fl.U0, fl.U1, fl.V1 + r, f, fl.V0 + r, f + sh);
            else Ramp(fl.U0, fl.U1, fl.V0 - r, f, fl.V1 - r, f + sh);
        }

        /// <summary>
        /// The flight turned a quarter (D51): it climbs along u (towards +u, or -u when reversed), its closed side
        /// against the wall at its V0 side when <see cref="_wallAtU0"/> (the "low side across the climb"), else at V1.
        /// The same parts as the flight up v, the axes swapped.
        /// </summary>
        private void HouseStairsAlongU(int st, float f)
        {
            if (WellOn(st) is { } well)
            {
                // the rail along the open side (across: v) and across the end you don't arrive at
                float open = _wallAtU0 ? well.V1 : well.V0;
                Rail(well.U0, well.U1, open, f);
                RailV(_reverse ? well.U1 : well.U0, well.V0, well.V1, f);
            }
            if (FlightFrom(st) is not { } fl) return;
            float sh = s.StoreyHeight, h = sh / _steps, r = (fl.U1 - fl.U0) / _steps;
            bool low = _wallAtU0;
            float inner = low ? fl.V1 : fl.V0;
            var innerN = low ? _f.AxisV : -_f.AxisV;
            for (int k = 0; k < _steps; k++)
            {
                float ua = _reverse ? fl.U1 - (k + 1) * r : fl.U0 + k * r, ub = ua + r, yt = f + (k + 1) * h;
                HQuad("stair", ua, ub, fl.V0, fl.V1, yt, true);
                if (_reverse) VQuad("stair", false, ub, fl.V0, fl.V1, yt - h, yt, _f.AxisU);
                else VQuad("stair", false, ua, fl.V0, fl.V1, yt - h, yt, -_f.AxisU);
                Face("plaster", true, inner, ua, ub, f, yt, innerN, f);
                Box(true, low ? inner - 0.04f : inner, low ? inner : inner + 0.04f, ua, ub, f, yt - 0.02f);
            }
            float vm = (fl.V0 + fl.V1) * 0.5f, half = (fl.V1 - fl.V0) * 0.5f;
            if (_reverse) TiltBox(_f.P(fl.U1 + r, f, vm), _f.P(fl.U0 + r, f + sh, vm), half, _f.AxisV);
            else TiltBox(_f.P(fl.U0 - r, f, vm), _f.P(fl.U1 - r, f + sh, vm), half, _f.AxisV);
        }

        /// <summary>A rail along v at <paramref name="u"/> (the stairwell's open side).</summary>
        private void RailV(float u, float v0, float v1, float f)
        {
            const float t = 0.03f;
            Box(false, u - t, u + t, v0, v1, f, f + 1.0f);
            VQuad("rail", false, u - t, v0, v1, f + 0.95f, f + 1.0f, -_f.AxisU);
            VQuad("rail", false, u + t, v0, v1, f + 0.95f, f + 1.0f, _f.AxisU);
            HQuad("rail", u - t, u + t, v0, v1, f + 1.0f, true);
            for (float v = v0 + 0.12f; v < v1; v += 0.14f)
            {
                VQuad("rail", false, u - 0.01f, v - 0.01f, v + 0.01f, f, f + 0.95f, -_f.AxisU);
                VQuad("rail", false, u + 0.01f, v - 0.01f, v + 0.01f, f, f + 0.95f, _f.AxisU);
            }
        }

        /// <summary>The house's floor slabs for physics: whole on the ground floor, open over the flight above it.</summary>
        private void HouseFloors(int st, float f)
        {
            float t = st == 0 ? 0.3f : Slab;
            foreach (var p in Minus((_u0, _u1, _v0, _v1), WellOn(st)))
                Box(true, p.V0, p.V1, p.U0, p.U1, f - t, f);
        }
    }
}
