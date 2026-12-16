using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;

namespace BadBuilding.Interior;

// D66: churches, Orthodox churches and mosques (the Church, Orthodox and Mosque styles). One tall room on the door's
// axis, with low rooms built into it as a hall's are (D65):
// * A church: the porch behind the door, under the tower, with the organ loft on top of it; the nave; at the far end
//   the altar, in a wide church between a sacristy and a store room, which makes a chancel of the space between them.
//   A wide nave stands on two rows of pillars. A chapel is the nave alone.
// * An Orthodox church: the porch, the nave, and the sanctuary behind a wall of its own, which carries the iconostasis.
// * A mosque: the entrance, where shoes are left, and the prayer hall.
public static partial class InteriorGenerator
{
    /// <summary>The main room of a place of worship (D66).</summary>
    internal static bool WorshipFloor(string? kind) => kind is "nave" or "prayer_hall";

    /// <summary>A tall room with low ones built into it (D65, D66).</summary>
    internal static bool TallFloor(string? kind) => HallFloor(kind) || WorshipFloor(kind);

    /// <summary>The ceiling of the low rooms built into a tall one: over a church's portal, which is up to 3.6 m high.</summary>
    private static float LowCeilingOf(Shell s) => s.Style == "church" ? 3.8f : 3.0f;

    /// <summary>The way to Mecca from Poland, about 150° from north (x east, z south).</summary>
    internal static readonly Vector2 Qibla = new(0.5f, 0.866f);

    private sealed partial class Work
    {
        private bool FreeWorship => _plan.Archetype == "worship";

        private AuthoredPlan? PlanWorship()
        {
            if (s.Entrances.Count == 0) { Why = "no door"; return null; }
            var door = s.Entrances[0];
            if (!FrameBehind(door, "a place of worship", 3.6f)) return null;
            float doorU = _f.Local(new Vector2(door.Position.X, door.Position.Z)).U;
            float wide = _u1 - _u0, deep = _v1 - _v0;
            bool mosque = s.Style == "mosque", orthodox = s.Style == "orthodox_church";
            string pre = $"{_id}/s0";
            string mainKind = mosque ? "prayer_hall" : "nave", mainId = $"{pre}/{mainKind}0";
            _rooms = [];
            _doors = [];
            (Vector2 Min, Vector2 Max) R(float a, float b, float v0, float v1) => (new Vector2(a, v0), new Vector2(b, v1));
            void Door(bool alongU, float line, float at, float w, string a, string b) => _doors.Add(new DoorPlan(alongU, line, at, w, DoorHeight, a, b, true));

            // the porch behind the door: as wide as the front, or a box in its middle with the main room either side of it
            var rects = new List<(Vector2 Min, Vector2 Max)>();
            float front = _v0;
            string way = mainId;
            bool tall = s.StoreyHeight >= LowCeilingOf(s) + 1f;
            float porch = mosque ? 2.4f : 3.0f;
            if (deep >= (mosque ? 9f : 11f) && wide >= 3.6f)
            {
                float half = Math.Clamp(wide * 0.22f, 1.8f, 3.2f), a = doorU - half, b = doorU + half;
                // (a side under 1.8 m joins the porch; its walls clear of the front's windows)
                a = tall && a - _u0 >= 1.8f ? ClearCut(a, 0, 0, MathF.Max(_u0 + 1.8f, a - 1.2f), doorU - 1.2f) : _u0;
                b = tall && _u1 - b >= 1.8f ? ClearCut(b, 0, 0, doorU + 1.2f, MathF.Min(_u1 - 1.8f, b + 1.2f)) : _u1;
                front = ClearOfSides(_v0 + porch, _v0 + porch - 0.4f, _v0 + porch + 1.6f);
                way = $"{pre}/porch0";
                _rooms.Add(new RoomPlan(way, "porch", null, [R(a, b, _v0, front)]));
                Door(true, front, Math.Clamp((_u0 + _u1) * 0.5f, a + 0.8f, b - 0.8f), DoorWidth, way, mainId);   // onto the aisle, though the street door may be off the middle
                if (a > _u0) rects.Add(R(_u0, a, _v0, front));
                if (b < _u1) rects.Add(R(b, _u1, _v0, front));
            }

            float end = _v1;
            if (orthodox && _v1 - front >= 7f)
            {
                // the sanctuary, behind the iconostasis's wall
                end = ClearOfSides(_v1 - Math.Clamp(deep * 0.24f, 2.6f, 6f), front + 4f, _v1 - 2.4f);
                var altar = new RoomPlan($"{pre}/sanctuary0", "sanctuary", null, [R(_u0, _u1, end, _v1)]);
                _rooms.Add(altar);
                Door(true, end, (_u0 + _u1) * 0.5f, SmallDoor, mainId, altar.Id);
            }
            else if (!mosque && !orthodox && tall && wide >= 11f && _v1 - front >= 13f)
            {
                // the sacristy and a store room in the far corners, the chancel between them
                float side = Math.Clamp((wide - MathF.Max(5f, wide * 0.42f)) * 0.5f, 2.6f, 5f);
                float a = ClearCut(_u0 + side, 1, 0, _u0 + 2.4f, _u0 + side + 0.5f), b = ClearCut(_u1 - side, 1, 0, _u1 - side - 0.5f, _u1 - 2.4f);
                end = ClearOfSides(_v1 - 4f, _v1 - 5.5f, _v1 - 3f);
                foreach (var (kind, x0, x1) in new[] { ("sacristy", _u0, a), ("storage", b, _u1) })
                {
                    var r = new RoomPlan($"{pre}/{kind}0", kind, null, [R(x0, x1, end, _v1)]);
                    _rooms.Add(r);
                    Door(true, end, (x0 + x1) * 0.5f, SmallDoor, mainId, r.Id);
                }
                rects.Insert(0, R(a, b, end, _v1));
            }
            rects.Insert(0, R(_u0, _u1, front, end));
            _rooms.Add(new RoomPlan(mainId, mainKind, null, rects));

            var sec = new AuthoredSection { Box = new PlanRect(_uMin, _vF, _uMax, _depth) };
            sec.Entrances.Add(new AuthoredEntrance { Door = door.Id, Room = way });
            sec.Storeys.Add(StoreyOf(0));
            var plan = NewPlan("worship", 1);
            plan.Sections.Add(sec);
            return plan;
        }

        /// <summary>The frame at the wall a door stands in, and the biggest box behind it: what a shop (D64), a hall
        /// (D65) and a place of worship are planned in. False, and why, when there's none.</summary>
        private bool FrameBehind(EntranceDoor door, string what, float least = 4f)
        {
            var ring = s.Outer;
            int n = ring.Count;
            if (n < 4) { Why = "no outline to plan in"; return false; }
            var at = new Vector2(door.Position.X, door.Position.Z);
            var outward = new Vector2(door.Out.X, door.Out.Z);
            int edge = Enumerable.Range(0, n)
                .Where(i => { var dir = Vector2.Normalize(ring[(i + 1) % n] - ring[i]); return Vector2.Dot(new Vector2(-dir.Y, dir.X), outward) > 0.9f; })
                .OrderBy(i => Polygon.DistanceToSegment(at, ring[i], ring[(i + 1) % n])).DefaultIfEmpty(-1).First();
            if (edge < 0) { Why = "the door is on no wall"; return false; }
            var ea = ring[edge];
            var d = Vector2.Normalize(ring[(edge + 1) % n] - ea);
            _f = new Frame(ea, d, new Vector2(d.Y, -d.X));
            if (!BoxBehind(ring.Select(p => _f.Local(p)).ToList(), _f.Local(at).U, what, least)) return false;
            _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT; _sv0 = _v0;
            Array.Clear(_inset);
            SectionOpenings();
            return true;
        }

        /// <summary>What stands in a church besides its rooms (D66): the pillars of a wide nave, and the organ in the
        /// loft over the porch.</summary>
        private void WorshipFrame(int st, float f, float c)
        {
            _m.Materials.TryAdd("carpet", Kit.Mat("carpet", _look.Weighted<string>([("7a2f2f", 3), ("2f5a44", 3), ("2f4a6a", 1)]), 0.98f));
            BuildVault(c);   // D69
            if (s.Style != "church" || _rooms.FirstOrDefault(r => r.Kind == "nave") is not { } nave) return;
            var body = nave.Rects[0];
            float wide = body.Max.X - body.Min.X, run = body.Max.Y - body.Min.Y;
            if (wide >= 13f && run >= 9f)
            {
                _m.Materials.TryAdd("pillar", Kit.Mat("pillar", "d9d2c2", 0.85f));
                foreach (float u in new[] { body.Min.X + wide * 0.22f, body.Max.X - wide * 0.22f })
                    foreach (float v in Ribs())
                    {
                        // (up to the vault where there is one)
                        float top = _vault is { } vt && v > vt.V0 && v < vt.V1 ? VaultAt(u) : c;
                        Pillar(u, v, 0.45f, f, f + 0.5f);
                        Pillar(u, v, 0.32f, f + 0.5f, top - 0.5f);
                        Pillar(u, v, 0.5f, top - 0.5f, top);
                        Box(true, v - 0.45f, v + 0.45f, u - 0.45f, u + 0.45f, f, c);
                        _m.KeepOut.Add((st, new Vector2(u - 0.55f, v - 0.55f), new Vector2(u + 0.55f, v + 0.55f)));
                    }
            }
            if (_rooms.FirstOrDefault(r => r.Kind == "porch") is not { } porch || !Low(porch)) return;
            // the organ: a case with its pipes in a row, the tallest in the middle, and a rail along the loft's edge
            var q = porch.Rects[0];
            float y = f + LowCeilingOf(s) + Slab, mid = (q.Min.X + q.Max.X) * 0.5f, room = c - y, ow = MathF.Min(3.6f, q.Max.X - q.Min.X - 0.8f);
            _m.Materials.TryAdd("organ_case", Kit.Mat("organ_case", "5a3c28", 0.6f));
            _m.Materials.TryAdd("organ_pipes", Kit.Mat("organ_pipes", "b9bcbf", 0.3f, 0.8f));
            if (room >= 2.4f && ow >= 1.6f)
            {
                Solid("organ_case", mid - ow * 0.5f, mid + ow * 0.5f, _v0 + 0.15f, _v0 + 0.9f, y, y + 0.9f);
                const int pipes = 9;
                for (int k = 0; k < pipes; k++)
                {
                    float w = ow / pipes, u = mid - ow * 0.5f + k * w, tall = MathF.Min(room - 0.5f, 3.6f) * (1f - 0.1f * Math.Abs(k - pipes / 2));
                    Solid("organ_pipes", u + w * 0.12f, u + w * 0.88f, _v0 + 0.3f, _v0 + 0.3f + w * 0.76f, y + 0.9f, y + tall);
                }
            }
            Solid("organ_case", q.Min.X, q.Max.X, q.Max.Y - 0.06f, q.Max.Y + 0.02f, y, y + 1.0f);
        }

        private void Pillar(float u, float v, float half, float y0, float y1) => Solid("pillar", u - half, u + half, v - half, v + half, y0, y1);

        /// <summary>A box to look at (no physics): four sides, its top and its underside.</summary>
        private void Solid(string role, float u0, float u1, float v0, float v1, float y0, float y1)
        {
            VQuad(role, true, v0, u0, u1, y0, y1, -_f.AxisV);
            VQuad(role, true, v1, u0, u1, y0, y1, _f.AxisV);
            VQuad(role, false, u0, v0, v1, y0, y1, -_f.AxisU);
            VQuad(role, false, u1, v0, v1, y0, y1, _f.AxisU);
            HQuad(role, u0, u1, v0, v1, y1, true);
            HQuad(role, u0, u1, v0, v1, y0, false);
        }
    }
}
