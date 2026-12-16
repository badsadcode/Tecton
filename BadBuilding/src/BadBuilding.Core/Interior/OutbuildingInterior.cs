using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Model;

namespace BadBuilding.Interior;

// D67: the last three styles.
// * Farm buildings (D27) and garages (D28), archetype "outbuilding": one room behind the doors, whatever it is kept for;
//   a row of garages has a room behind each door. A barn may have doors in its back wall too, to drive through.
// * The plain style (D2) covers whatever no other style does, so it has no plan of its own: each building takes the
//   plan its use calls for, and the next one when that doesn't fit. Hospitals (wards), town halls, offices and the like:
//   the corridor building. Flats: the block. Small ones: the house. What's left: one room.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        private string _mode = "";                            // the plan a plain building is trying (D67)

        private bool Outbuilding => _plan.Archetype == "outbuilding";
        private string CeilingRole => Outbuilding ? "out_ceiling" : "ceiling";

        /// <summary>What an outbuilding is kept for, as its room's kind.</summary>
        private string OutbuildingKind => s.Use switch
        {
            "garage" or "garagerow" => "garage",
            "allotment" => "hut",
            "barn" or "hall" => "barn",
            "livestock" => "stable",
            "greenhouse" => "greenhouse",
            _ => s.Style == "plain" && s.Type is "retail" or "commercial" or "supermarket" or "kiosk" ? "shop" : "storage",
        };

        private AuthoredPlan? PlanOutbuilding()
        {
            if (s.Entrances.Count == 0) { Why = "no door"; return null; }
            if (!FrameBehind(s.Entrances[0], "a room", 2.6f)) return null;
            string kind = OutbuildingKind, pre = $"{_id}/s0";
            _rooms = [];
            _doors = [];
            var sec = new AuthoredSection { Box = new PlanRect(_uMin, _vF, _uMax, _depth) };
            var ways = s.Entrances.Select(e => (Door: e, At: _f.Local(new Vector2(e.Position.X, e.Position.Z)), Facing: Vector2.Dot(new Vector2(e.Out.X, e.Out.Z), _f.In)))
                .Where(x => x.At.U > _u0 + 0.3f && x.At.U < _u1 - 0.3f).ToList();
            var front = ways.Where(x => MathF.Abs(x.At.V - _vF) < 0.6f && x.Facing < -0.9f).OrderBy(x => x.At.U).ToList();
            var back = ways.Where(x => MathF.Abs(x.At.V - _depth) < 0.6f && x.Facing > 0.9f).ToList();
            if (front.Count == 0) { Why = "the door is off the front wall"; return null; }
            if (kind == "garage" && front.Count > 1)
            {
                // a row: the walls halfway between one door and the next
                var xs = new List<float> { _u0 };
                for (int k = 1; k < front.Count; k++) xs.Add((front[k - 1].At.U + front[k].At.U) * 0.5f);
                xs.Add(_u1);
                for (int k = 0; k < front.Count; k++)
                {
                    var r = new RoomPlan($"{pre}/garage{k}", kind, null, [(new Vector2(xs[k], _v0), new Vector2(xs[k + 1], _v1))]);
                    _rooms.Add(r);
                    sec.Entrances.Add(new AuthoredEntrance { Door = front[k].Door.Id, Room = r.Id });
                }
            }
            else
            {
                var r = new RoomPlan($"{pre}/{kind}0", kind, null, [(new Vector2(_u0, _v0), new Vector2(_u1, _v1))]);
                _rooms.Add(r);
                foreach (var w in front.Concat(back)) sec.Entrances.Add(new AuthoredEntrance { Door = w.Door.Id, Room = r.Id });
            }
            sec.Storeys.Add(StoreyOf(0));
            var plan = NewPlan("outbuilding", 1);
            plan.Sections.Add(sec);
            return plan;
        }

        /// <summary>A plain building's plan: the first of those its use calls for that fits and holds.</summary>
        private AuthoredPlan? PlanPlain()
        {
            float area = Geometry.Polygon.Area(s.Outer);
            bool work = s.Type is "hospital" or "clinic" or "townhall" or "office" or "government" or "public" or "civic" or "university" or "college" or "commercial"
                or "hotel" or "service" or "courthouse" or "library" or "museum" or "police";
            bool house = s.Type is "house" or "detached" or "semidetached_house" or "bungalow" or "terrace" or "villa" or "cabin" or "farm";
            string[] modes = work && area >= 60f ? ["office", "house", "room"]
                : s.Type is "retail" or "supermarket" or "kiosk" ? ["room"]
                : house && area < 250f || s.Levels == 1 ? ["house", "room"]
                : ["block", "house", "room"];
            // (one store room is a fair guess for something small, not for a hospital whose shape no plan fits)
            if (s.Type is not ("retail" or "supermarket" or "kiosk") && (area > 120f || s.Levels > 2)) modes = modes.Where(m => m != "room").ToArray();
            var whys = new List<string>();
            foreach (var mode in modes)
            {
                var w = new Work(s) { _mode = mode, Second = Second };
                if (w.Plan() is { } p)
                {
                    if (!Check(s, p).HasErrors) return p;
                    whys.Add($"{mode}: the plan doesn't hold");
                }
                else whys.Add($"{mode}: {w.Why}");
            }
            Why = string.Join("; ", whys);
            return null;
        }

        /// <summary>How wide the door is that stands at an entrance: half of it, and no less than <paramref name="least"/>.</summary>
        private float HalfDoor(EntranceDoor e, float least)
        {
            var at = new Vector2(e.Position.X, e.Position.Z);
            var o = s.Openings.Where(x => x.Kind == "door" && MathF.Abs(x.Y0 - e.Position.Y) < 0.6f).OrderBy(x => Vector2.Distance((x.A + x.B) * 0.5f, at)).FirstOrDefault();
            return o != null && Vector2.Distance((o.A + o.B) * 0.5f, at) < 0.6f ? MathF.Max(least, Vector2.Distance(o.A, o.B) * 0.5f) : least;
        }

        /// <summary>An outbuilding's own surfaces (D67), by its use, and the beams under a barn's loft.</summary>
        private void OutbuildingFrame(float c)
        {
            var (wall, floor, ceiling) = s.Use switch
            {
                "barn" => ("6b5540", "7a6a54", "5a4836"),
                "hall" => ("b4b6b4", "8e8a82", "9a9d9e"),
                "livestock" => ("ddd8ca", "8a847a", "8a7458"),
                "greenhouse" => ("dfe6e3", "5e4c3a", "e6ece9"),
                "allotment" => ("c9a878", "8a6142", "b8966a"),
                "shack" => ("6e5c48", "7a6a54", "5a4c3c"),
                "garage" or "garagerow" => ("c4c0b6", "8e8a82", "a5a198"),
                _ => ("cfcabd", "8e8a82", "b5aea0"),
            };
            var mm = _m.Materials;
            mm.TryAdd("out_wall", Kit.Mat("out_wall", wall, 0.95f));
            mm.TryAdd("out_floor", Kit.Mat("out_floor", floor, 0.95f));
            mm.TryAdd("out_ceiling", Kit.Mat("out_ceiling", ceiling, 0.95f));
            if (s.Use is not ("barn" or "livestock" or "greenhouse")) return;
            mm.TryAdd("out_beam", Kit.Mat("out_beam", s.Use == "greenhouse" ? "e6e6e2" : "4a3a2c", 0.9f));
            float run = _u1 - _u0, every = s.Use == "greenhouse" ? 2.4f : 3.5f, deep = s.Use == "greenhouse" ? 0.08f : 0.22f;
            int n = (int)MathF.Round(run / every);
            for (int k = 1; k < n; k++)
            {
                float u = _u0 + run * k / n;
                Solid("out_beam", u - deep * 0.4f, u + deep * 0.4f, _v0, _v1, c - deep, c - 0.005f);
            }
        }
    }
}
