using System.Numerics;
using BadBuilding.Geometry;

namespace BadBuilding.Interior;

// D64: free-standing shops (the Shop style).
// * The ground floor: the shop itself behind the glass, the building's whole width; behind it a band of back rooms:
//   the store room (with the service door where the back wall has one), the staff toilet off it, and in a wide shop an
//   office off the shop floor. A shop too shallow for back rooms is one room.
// * With storeys above and room for a staircase at its own street door, the building is planned as a tenement is (D49):
//   the shop beside the staircase, flats over it. Where no staircase fits, only the ground floor has rooms.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        private const float StaffWc = 2.0f, ShopOffice = 3.4f;

        private AuthoredPlan? PlanShop()
        {
            var ring = s.Outer;
            int n = ring.Count;
            if (n < 4) { Why = "no outline to plan in"; return null; }
            if (s.ShopDoors.Count == 0) { Why = "no shop door"; return null; }
            // the front: the wall the shop's door is in
            var main = s.ShopDoors[0];
            var at = new Vector2(main.Position.X, main.Position.Z);
            var outward = new Vector2(main.Out.X, main.Out.Z);
            int edge = Enumerable.Range(0, n)
                .Where(i => { var dir = Vector2.Normalize(ring[(i + 1) % n] - ring[i]); return Vector2.Dot(new Vector2(-dir.Y, dir.X), outward) > 0.9f; })
                .OrderBy(i => Polygon.DistanceToSegment(at, ring[i], ring[(i + 1) % n])).DefaultIfEmpty(-1).First();
            if (edge < 0) { Why = "the shop's door is on no wall"; return null; }
            var ea = ring[edge];
            var d = Vector2.Normalize(ring[(edge + 1) % n] - ea);
            _f = new Frame(ea, d, new Vector2(d.Y, -d.X));
            float doorU = _f.Local(at).U;

            if (!BoxBehind(ring.Select(p => _f.Local(p)).ToList(), doorU, "a shop")) return null;
            _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT; _sv0 = _v0;
            Array.Clear(_inset);
            SectionOpenings();

            float wide = _u1 - _u0, deep = _v1 - _v0;
            string pre = $"{_id}/s0";
            _rooms = [];
            _doors = [];
            void Door(bool alongU, float line, float mid, string a, string b) => _doors.Add(new DoorPlan(alongU, line, mid, SmallDoor, DoorHeight, a, b, true));
            (Vector2, Vector2) R(float a, float b, float v0, float v1) => (new Vector2(a, v0), new Vector2(b, v1));

            // the band at the back: 2.4 m or more, a quarter of the depth, 7 m at most; its wall clear of the side windows
            bool large = wide * deep >= 350f;
            float band = Math.Clamp(deep * (large ? 0.2f : 0.28f), 2.4f, large ? 7f : 3.6f), vm = _v1 - band;
            bool behind = deep - band >= 3.2f && wide >= 4f;
            if (behind) vm = ClearOfSides(vm, _v0 + 3.2f, _v1 - 2.2f);
            var shop = new RoomPlan($"{pre}/shop0", "shop", null, [R(_u0, _u1, _v0, behind ? vm : _v1)]);
            _rooms.Add(shop);

            // the service door, in the back wall
            var service = s.Entrances.FirstOrDefault(e =>
            {
                var (u, v) = _f.Local(new Vector2(e.Position.X, e.Position.Z));
                return MathF.Abs(v - _depth) < 0.6f && u > _u0 + 0.7f && u < _u1 - 0.7f && Vector2.Dot(new Vector2(e.Out.X, e.Out.Z), _f.In) > 0.9f;
            });
            string goods = shop.Id;   // the room the service door opens into
            if (behind)
            {
                float serviceU = service == null ? _u0 + 1f : _f.Local(new Vector2(service.Position.X, service.Position.Z)).U;
                // the toilet (and the office) at the end away from the service door: x runs from that end inward
                bool atHigh = serviceU < (_u0 + _u1) * 0.5f;
                float U(float x) => atHigh ? _u1 - x : _u0 + x;
                (Vector2, Vector2) Span(float x0, float x1, float v0, float v1) => R(MathF.Min(U(x0), U(x1)), MathF.Max(U(x0), U(x1)), v0, v1);
                // a wall across the band, clear of the back wall's windows
                float Cut(float x, float lo, float hi) => lo >= hi ? x
                    : MathF.Abs(ClearCut(U(x), 1, 0, MathF.Min(U(lo), U(hi)), MathF.Max(U(lo), U(hi))) - U(0));
                float office = wide >= 12f ? Cut(ShopOffice, 2.8f, 4.6f) : 0f;
                float wc = wide >= office + StaffWc + 2.4f ? office + StaffWc : office;
                if (wc > office) wc = Cut(wc, office + 1.6f, MathF.Min(office + 3.0f, wide - 2.4f));
                var back = new RoomPlan($"{pre}/backroom0", "backroom", null, [Span(wc, wide, vm, _v1)]);
                _rooms.Add(back);
                goods = back.Id;
                Door(true, vm, U((wc + wide) * 0.5f), shop.Id, back.Id);
                if (office > 0)
                {
                    var room = new RoomPlan($"{pre}/office0", "office", null, [Span(0, office, vm, _v1)]);
                    _rooms.Add(room);
                    Door(true, vm, U(office * 0.5f), shop.Id, room.Id);
                }
                if (wc > office)
                {
                    // a deep band's toilet takes only its back part; what's in front of it belongs to the store room
                    float tv = _v1 - vm > 4.4f ? _v1 - 2.4f : vm;
                    var toilet = new RoomPlan($"{pre}/toilet0", "toilet", null, [Span(office, wc, tv, _v1)]);
                    _rooms.Add(toilet);
                    Door(false, U(wc), (tv + _v1) * 0.5f, back.Id, toilet.Id);
                    if (tv > vm) back.Rects.Add(Span(office, wc, vm, tv));
                }
            }

            var sec = new AuthoredSection { Box = new PlanRect(_uMin, _vF, _uMax, _depth) };
            foreach (var sd in s.ShopDoors)
            {
                var (u, v) = _f.Local(new Vector2(sd.Position.X, sd.Position.Z));
                if (MathF.Abs(v - _vF) < 0.6f && u > _u0 + 0.6f && u < _u1 - 0.6f) sec.Entrances.Add(new AuthoredEntrance { Door = sd.Id, Room = shop.Id });
            }
            if (sec.Entrances.Count == 0) { Why = "the shop's door is off its front wall"; return null; }
            if (service != null) sec.Entrances.Add(new AuthoredEntrance { Door = service.Id, Room = goods });
            sec.Storeys.Add(StoreyOf(0));
            var plan = NewPlan("shop", 1);
            plan.Sections.Add(sec);
            return plan;
        }

        /// <summary>The box a shop or a hall (D65) fills: the outline's own rectangle, or the biggest one inside it on the door's wall
        /// that holds the door (an L, a step), fitted inside walls that lean.</summary>
        private bool BoxBehind(List<(float U, float V)> local, float doorU, string what)
        {
            float uLo = local.Min(p => p.U), uHi = local.Max(p => p.U), vHi = local.Max(p => p.V);
            var us = local.Select(p => p.U).Distinct().OrderBy(x => x).ToList();
            var vs = local.Select(p => p.V).Where(v => v > 1f).Distinct().ToList();
            float best = 0;
            (float U0, float V0, float U1, float V1) box = default;
            foreach (float a0 in us) foreach (float a1 in us) foreach (float b1 in vs)
            {
                if (doorU < a0 + 1f || doorU > a1 - 1f) continue;
                float u0 = a0, v0 = 0, u1 = a1, v1 = b1;
                if (!InsideOutline(local, u0, v0, u1, v1))
                {
                    // leaning walls: pulled in to where they are, if that still leaves most of it
                    FitInside([local], ref u0, ref v0, ref u1, ref v1);
                    if (u1 - u0 < 0.7f * (a1 - a0) || v1 - v0 < 0.7f * b1 || v0 > 0.3f || !InsideOutline(local, u0, v0, u1, v1)) continue;
                    if (doorU < u0 + 1f || doorU > u1 - 1f) continue;
                }
                float area = (u1 - u0) * (v1 - v0);
                if (area > best) { best = area; box = (u0, v0, u1, v1); }
            }
            if (best == 0) { Why = "no rectangle behind the door"; return false; }
            (_uMin, _vF, _uMax, _depth) = box;
            if (_uMax - _uMin >= 4f && _depth - _vF >= 4f) return true;
            Why = $"too small for {what} ({_uMax - _uMin:0.0} x {_depth - _vF:0.0} m)";
            return false;
        }

        /// <summary>A wall across the building near <paramref name="v"/>, clear of the windows in the side walls.</summary>
        private float ClearOfSides(float v, float lo, float hi)
        {
            var spans = s.Openings.Where(o => o.Y0 < F(1)).Select(o => (A: _f.Local(o.A), B: _f.Local(o.B)))
                .Where(x => new[] { _uMin, _uMax }.Any(w => MathF.Abs((x.A.U + x.B.U) * 0.5f - w) < 0.7f))
                .Select(x => (Lo: MathF.Min(x.A.V, x.B.V) - 0.15f, Hi: MathF.Max(x.A.V, x.B.V) + 0.15f)).ToList();
            bool Clear(float x) => x >= lo && x <= hi && !spans.Any(o => x > o.Lo && x < o.Hi);
            for (float g = 0; g < 3f; g += 0.05f)
            {
                if (Clear(v - g)) return v - g;
                if (Clear(v + g)) return v + g;
            }
            return Math.Clamp(v, lo, hi);
        }
    }
}
