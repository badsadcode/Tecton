using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;

namespace BadBuilding.Interior;

// D65: factories, works and warehouses (the Industrial style).
// * The hall: one open space the whole building long and deep, behind the street door; loading docks stay shut.
// * The staff's rooms (an office, a changing room, a toilet) stand in a corner of it on the door's wall, the corner
//   farthest from the door and clear of the docks. A hall is up to 9 m high and they aren't: each has a ceiling of its
//   own at 3 m and the hall carries on over them, as works offices are built.
// * The structure: a steel frame across the hall's short way every 6 m or so, with columns under it where the span is
//   more than 16 m.
// * Works of two storeys or more get a staircase at the street door and a hall on every storey; where none fits, only
//   the ground floor has rooms.
public static partial class InteriorGenerator
{
    /// <summary>The ceiling of the rooms built into a hall (D65).</summary>
    private const float LowCeiling = 3.0f;

    /// <summary>The open floor of a factory or a warehouse (D65), as against the rooms built into it.</summary>
    internal static bool HallFloor(string? kind) => kind is "workshop" or "warehouse";

    private sealed partial class Work
    {
        private const float StaffDepth = 4.0f, FrameEvery = 6.5f, ClearSpan = 16f;
        private bool _hallStairs;                             // works of several storeys, planned round a staircase (D65)

        private bool FreeHall => _plan.Archetype == "industrial";

        /// <summary>Whether a room stands in a hall under a ceiling of its own.</summary>
        private bool Low(RoomPlan? r) => r != null && FreeHall && s.StoreyHeight >= 4f && r.Kind != "stair" && !HallFloor(r.Kind);

        private string HallKind => s.Type is "warehouse" or "depot" or "hangar" or "storage_tank_house" ? "warehouse" : "workshop";

        private AuthoredPlan? PlanHall()
        {
            var ring = s.Outer;
            int n = ring.Count;
            if (n < 4) { Why = "no outline to plan in"; return null; }
            if (s.Entrances.Count == 0) { Why = "no door but the loading docks"; return null; }
            var main = s.Entrances[0];
            var at = new Vector2(main.Position.X, main.Position.Z);
            var outward = new Vector2(main.Out.X, main.Out.Z);
            int edge = Enumerable.Range(0, n)
                .Where(i => { var dir = Vector2.Normalize(ring[(i + 1) % n] - ring[i]); return Vector2.Dot(new Vector2(-dir.Y, dir.X), outward) > 0.9f; })
                .OrderBy(i => Polygon.DistanceToSegment(at, ring[i], ring[(i + 1) % n])).DefaultIfEmpty(-1).First();
            if (edge < 0) { Why = "the door is on no wall"; return null; }
            var ea = ring[edge];
            var d = Vector2.Normalize(ring[(edge + 1) % n] - ea);
            _f = new Frame(ea, d, new Vector2(d.Y, -d.X));
            if (!BoxBehind(ring.Select(p => _f.Local(p)).ToList(), _f.Local(at).U, "a hall")) return null;
            _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT; _sv0 = _v0;
            Array.Clear(_inset);
            SectionOpenings();

            // the ways in on this wall
            var ways = s.Entrances.Select(e => (Door: e, At: _f.Local(new Vector2(e.Position.X, e.Position.Z))))
                .Where(x => MathF.Abs(x.At.V - _vF) < 0.6f && x.At.U > _u0 + 0.6f && x.At.U < _u1 - 0.6f).ToList();
            if (ways.Count == 0) { Why = "the door is off the hall's front wall"; return null; }
            HallStorey(0, ways.Select(x => (x.At.U - 1.6f, x.At.U + 1.6f)).ToList());

            var sec = new AuthoredSection { Box = new PlanRect(_uMin, _vF, _uMax, _depth) };
            foreach (var (door, _) in ways) sec.Entrances.Add(new AuthoredEntrance { Door = door.Id, Room = $"{_id}/s0/{HallKind}0" });
            sec.Storeys.Add(StoreyOf(0));
            var plan = NewPlan("industrial", 1);
            plan.Sections.Add(sec);
            return plan;
        }

        /// <summary>One storey: the staircases (if there are any), the staff's rooms, and the hall round them.
        /// <paramref name="ways"/>: the stretches of the front wall the staff's rooms keep off (the doors).</summary>
        private void HallStorey(int st, List<(float A, float B)> ways)
        {
            _rooms = [];
            _doors = [];
            string pre = $"{_id}/s{st}";
            string hallId = $"{pre}/{HallKind}0";
            // what stands on the front wall, and how far back it reaches: the hall takes the rest
            var taken = new List<(float A, float B, float Back)>();
            for (int i = 0; i < _cores.Count; i++)
            {
                float a = _cores[i] - CoreHalf, b = _cores[i] + CoreHalf;
                string core = $"{pre}/c{_coreBase + i}/stair";
                _rooms.Add(new RoomPlan(core, "stair", null, [(new Vector2(a, _v0), new Vector2(b, _dc))]));
                taken.Add((a, b, _dc));
                // onto the floor on the side with more of it
                bool right = _u1 - b >= a - _u0;
                _doors.Add(new DoorPlan(false, right ? b : a, LandMid, MathF.Min(DoorWidth, LandLen - 0.2f), DoorHeight, core, hallId, true));
            }
            if (StaffRooms(st, ways) is { } staff)
            {
                taken.Add((staff.A, staff.B, _v0 + StaffDepth));
                foreach (var (kind, a, b) in staff.Rooms)
                {
                    var r = new RoomPlan($"{pre}/{kind}0", kind, null, [(new Vector2(a, _v0), new Vector2(b, _v0 + StaffDepth))]);
                    _rooms.Add(r);
                    _doors.Add(new DoorPlan(true, _v0 + StaffDepth, (a + b) * 0.5f, SmallDoor, DoorHeight, hallId, r.Id, true));
                }
            }
            // the hall: the whole depth between them, and what's behind each
            var cuts = new SortedSet<float> { _u0, _u1 };
            foreach (var (a, b, _) in taken) { cuts.Add(a); cuts.Add(b); }
            var xs = cuts.ToList();
            var rects = new List<(Vector2 Min, Vector2 Max)>();
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                if (xs[i + 1] - xs[i] < 0.6f) continue;
                float mid = (xs[i] + xs[i + 1]) * 0.5f, from = taken.Where(t => mid > t.A && mid < t.B).Select(t => t.Back).DefaultIfEmpty(_v0).Max();
                if (_v1 - from >= 0.6f) rects.Add((new Vector2(xs[i], from), new Vector2(xs[i + 1], _v1)));
            }
            _rooms.Add(new RoomPlan(hallId, HallKind, null, rects.OrderByDescending(q => (q.Max.X - q.Min.X) * (q.Max.Y - q.Min.Y)).ToList()));
        }

        /// <summary>The staff's rooms along the front wall from one of its ends: as many of toilet, office and changing
        /// room as there's room for, or none in a small shed or where the docks are in the way.</summary>
        private (float A, float B, List<(string Kind, float A, float B)> Rooms)? StaffRooms(int st, List<(float A, float B)> ways)
        {
            float wide = _u1 - _u0, deep = _v1 - _v0;
            if (wide * deep < 60f || deep < StaffDepth + 3f) return null;
            // the loading docks, on the front wall and on the two ends
            var docks = s.Openings.Where(o => o.Kind == "roller" && o.Y0 < F(1)).Select(o => (A: _f.Local(o.A), B: _f.Local(o.B))).ToList();
            var front = docks.Where(o => MathF.Abs((o.A.V + o.B.V) * 0.5f - _vF) < 0.7f).Select(o => (A: MathF.Min(o.A.U, o.B.U) - 0.4f, B: MathF.Max(o.A.U, o.B.U) + 0.4f));
            var keep = (st == 0 ? ways.Concat(front) : ways).ToList();
            (float Free, bool High) End(bool high)
            {
                bool blocked = st == 0 && docks.Any(o => MathF.Abs((o.A.U + o.B.U) * 0.5f - (high ? _uMax : _uMin)) < 0.7f && MathF.Min(o.A.V, o.B.V) < _v0 + StaffDepth + 0.4f);
                float free = high ? _u1 - keep.Select(k => k.B).DefaultIfEmpty(_u0).Max() : keep.Select(k => k.A).DefaultIfEmpty(_u1).Min() - _u0;
                return (blocked ? 0 : MathF.Min(free, wide * 0.45f), high);
            }
            var (room, atHigh) = new[] { End(false), End(true) }.OrderByDescending(x => x.Free).First();
            if (room < 2.2f) return null;
            var kinds = new List<(string Kind, float Width)> { ("toilet", 2.2f) };
            if (room >= 6.4f) kinds.Add(("office", 4.2f));
            if (room >= 9.8f && st == 0) kinds.Add(("changing", 3.4f));
            float U(float x) => atHigh ? _u1 - x : _u0 + x;
            var rooms = new List<(string, float, float)>();
            float cur = 0;
            foreach (var (kind, most) in kinds)
            {
                // (a little narrower where the room before it took more)
                float width = MathF.Min(most, MathF.Max(most - 0.8f, room - cur));
                // its far wall clear of the front's windows where they come down that low
                if (cur + width > room + 0.01f) break;
                float lo = cur + width - 0.4f, hi = MathF.Min(room, cur + width + 1.3f);
                float end = lo < hi ? MathF.Abs(ClearCut(U(MathF.Min(cur + width, hi)), 0, st, MathF.Min(U(lo), U(hi)), MathF.Max(U(lo), U(hi))) - U(0)) : cur + width;
                rooms.Add((kind, MathF.Min(U(cur), U(end)), MathF.Max(U(cur), U(end))));
                cur = end;
            }
            return (MathF.Min(U(0), U(cur)), MathF.Max(U(0), U(cur)), rooms);
        }

        /// <summary>The ceiling of a low room (D65) and what the hall sees of it: its flat top.</summary>
        private void LowRoof((Vector2 Min, Vector2 Max) q, float f)
        {
            HQuad("ceiling", q.Min.X, q.Max.X, q.Min.Y, q.Max.Y, f + LowCeiling, false);
            float u0 = MathF.Max(_u0, q.Min.X - Half), u1 = MathF.Min(_u1, q.Max.X + Half), v0 = MathF.Max(_v0, q.Min.Y - Half), v1 = MathF.Min(_v1, q.Max.Y + Half);
            HQuad("plaster", u0, u1, v0, v1, f + LowCeiling + Slab, true);
            Box(true, v0, v1, u0, u1, f + LowCeiling, f + LowCeiling + Slab);
        }

        /// <summary>The hall's frame (D65): beams across its short way, and columns under them where the span is long.</summary>
        private void HallFrame(int st, float f, float c)
        {
            float wide = _u1 - _u0, deep = _v1 - _v0;
            if (wide * deep < 120f || s.StoreyHeight < 4f) return;
            bool acrossV = deep <= wide;                          // the beams run along v
            float run = acrossV ? wide : deep, span = acrossV ? deep : wide, r0 = acrossV ? _u0 : _v0, s0 = acrossV ? _v0 : _u0;
            int frames = Math.Max(1, (int)MathF.Round(run / FrameEvery)), bays = (int)MathF.Ceiling(span / ClearSpan);
            _m.Materials.TryAdd("steel", Kit.Mat("steel", "5f6b72", 0.5f, 0.5f));
            var stairs = _rooms.Where(r => r.Kind == "stair").SelectMany(r => r.Rects).ToList();
            var built = _rooms.Where(r => !HallFloor(r.Kind)).SelectMany(r => r.Rects).ToList();
            const float hw = 0.12f, hc = 0.17f;
            for (int k = 1; k < frames; k++)
            {
                float at = r0 + run * k / frames, a = s0, b = s0 + span;
                // (it stops at a staircase, which goes up through it)
                foreach (var q in stairs)
                {
                    var (lo, hi, back) = acrossV ? (q.Min.X, q.Max.X, q.Max.Y) : (q.Min.Y, q.Max.Y, q.Max.X);
                    if (at <= lo - 0.2f || at >= hi + 0.2f) continue;
                    if (acrossV) a = MathF.Max(a, back + Half); else b = a;
                }
                if (b - a < 1f) continue;
                VQuad("steel", !acrossV, at - hw, a, b, c - 0.45f, c, acrossV ? -_f.AxisU : -_f.AxisV);
                VQuad("steel", !acrossV, at + hw, a, b, c - 0.45f, c, acrossV ? _f.AxisU : _f.AxisV);
                if (acrossV) HQuad("steel", at - hw, at + hw, a, b, c - 0.45f, false); else HQuad("steel", a, b, at - hw, at + hw, c - 0.45f, false);
                for (int j = 1; j < bays; j++)
                {
                    float x = s0 + span * j / bays, u = acrossV ? at : x, v = acrossV ? x : at;
                    if (built.Any(q => u > q.Min.X - 0.5f && u < q.Max.X + 0.5f && v > q.Min.Y - 0.5f && v < q.Max.Y + 0.5f)) continue;
                    VQuad("steel", true, v - hc, u - hc, u + hc, f, c - 0.45f, -_f.AxisV);
                    VQuad("steel", true, v + hc, u - hc, u + hc, f, c - 0.45f, _f.AxisV);
                    VQuad("steel", false, u - hc, v - hc, v + hc, f, c - 0.45f, -_f.AxisU);
                    VQuad("steel", false, u + hc, v - hc, v + hc, f, c - 0.45f, _f.AxisU);
                    Box(true, v - hc, v + hc, u - hc, u + hc, f, c);
                    _m.KeepOut.Add((st, new Vector2(u - hc - 0.1f, v - hc - 0.1f), new Vector2(u + hc + 0.1f, v + hc + 0.1f)));
                }
            }
        }
    }
}
