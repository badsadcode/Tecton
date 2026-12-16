using System.Numerics;

namespace BadBuilding.Interior;

// D60: offices and public buildings (the Office style; brutalism's offices, hospitals, universities, town halls…): the
// corridor building. The staircases stand at the entrance doors, as in a block of flats; a corridor runs the building's
// length right behind them, reached from each landing through a lobby beside the staircase (on the ground floor the
// entrance hall); offices take the front between the staircases and the back behind the corridor, their walls clear
// of the windows, each with its door off the corridor; across the corridor from each staircase its toilets, two of
// them; the biggest office of a storey is its meeting room. Too shallow for rooms behind the corridor: the corridor
// runs along the back wall.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        private const float OfficeCorridor = 2.0f, OfficeBack = 3.5f, OfficeRoom = 4.2f, OfficeRoomMin = 2.7f, OfficeLobby = 2.2f;
        // the rooms off the corridor (D61: a school's classrooms and a kindergarten's playrooms, wider than offices)
        private string _roomKind = "office";
        private float _roomTarget = OfficeRoom, _roomMin = OfficeRoomMin;
        // the staircase's room; a building of one storey (D61) has an entrance hall in its place
        private string CoreKind => s.Levels > 1 ? "stair" : "hall";

        /// <summary>Whether the corridor fits behind the staircases (and how): rooms behind it, or along the back wall.</summary>
        private bool OfficeFits(out string why)
        {
            why = "";
            if (_v1 - _dc >= 1.4f) return true;
            why = "too shallow for a corridor behind the staircase";
            return false;
        }

        private void OfficeStorey(int st)
        {
            _rooms = [];
            _doors = [];
            string pre = $"{_id}/s{st}";
            float c0 = _dc, c1 = MathF.Min(_v1, _dc + OfficeCorridor);
            bool back = _v1 - c1 >= OfficeBack;
            if (!back) c1 = _v1;   // no rooms behind it: the corridor runs along the back wall
            void Door(bool alongU, float line, float at, float w, string a, string b) => _doors.Add(new DoorPlan(alongU, line, at, w, DoorHeight, a, b, true));

            // the staircases, each with its lobby beside it (on the side with more room) opening onto the corridor
            var corridor = new RoomPlan($"{pre}/corridor0", "corridor", null, [(new Vector2(_u0, c0), new Vector2(_u1, c1))]);
            var taken = new List<(float A, float B)>();   // the front band's u spans that aren't offices
            var bounds = new List<float> { _u0 };
            for (int i = 1; i < _cores.Count; i++) bounds.Add((_cores[i - 1] + _cores[i]) * 0.5f);
            bounds.Add(_u1);
            for (int i = 0; i < _cores.Count; i++)
            {
                float e = _cores[i];
                int ci = _coreBase + i;
                string core = $"{pre}/c{ci}/stair";
                _rooms.Add(new RoomPlan(core, CoreKind, null, [(new Vector2(e - CoreHalf, _v0), new Vector2(e + CoreHalf, _dc))]));
                float right = bounds[i + 1] - (e + CoreHalf), left = e - CoreHalf - bounds[i];
                int side = right >= left ? 1 : -1;
                float cw = e + side * CoreHalf, lw = MathF.Min(OfficeLobby, MathF.Max(side > 0 ? right : left, 0));
                // a school's lobby (D61) ends between its wide windows: 1.4 to 4.4 m wide, wherever the wall is clear
                // (leaving room for the toilets beside it when there are none behind the corridor)
                float most = MathF.Min(4.4f, (side > 0 ? right : left) - (back ? 0.5f : 2.0f + OfficeRoomMin));
                if (_roomKind != "office" && lw >= 1.4f && most >= lw)
                {
                    float far = side > 0 ? ClearCut(cw + lw, 0, st, cw + 1.4f, cw + most) : ClearCut(cw - lw, 0, st, cw - most, cw - 1.4f);
                    lw = Math.Clamp(MathF.Abs(far - cw), 1.4f, most);
                }
                taken.Add((e - CoreHalf, e + CoreHalf));
                if (lw >= 1.4f)
                {
                    float l0 = MathF.Min(cw, cw + side * lw), l1 = MathF.Max(cw, cw + side * lw);
                    corridor.Rects.Add((new Vector2(l0, _v0), new Vector2(l1, c0)));
                    taken.Add((l0, l1));
                    Door(false, cw, LandMid, MathF.Min(DoorWidth, LandLen - 0.2f), core, corridor.Id);
                    // no rooms behind the corridor: the toilets beside the lobby instead, on the front
                    float room = (side > 0 ? right : left) - lw;
                    if (!back && room >= 2.0f + OfficeRoomMin)
                    {
                        float t0 = side > 0 ? l1 : l0 - 2.0f, t1 = t0 + 2.0f;
                        // (a school's, D61, ends between the windows too: 2 to 3 m wide)
                        if (_roomKind != "office" && room >= 3.0f + OfficeRoomMin)
                        {
                            if (side > 0) t1 = ClearCut(t1, 0, st, l1 + 2.0f, l1 + 3.0f);
                            else t0 = ClearCut(t0, 0, st, l0 - 3.0f, l0 - 2.0f);
                        }
                        var wc = new RoomPlan($"{pre}/c{ci}/toilet0", "toilet", null, [(new Vector2(t0, _v0), new Vector2(t1, c0))]);
                        _rooms.Add(wc);
                        Door(true, c0, (t0 + t1) * 0.5f, SmallDoor, corridor.Id, wc.Id);
                        taken.Add((t0, t1));
                    }
                }
                // its toilets across the corridor: two, side by side, behind the staircase
                if (back && 2 * CoreHalf >= 2 * 1.4f)
                    foreach (var (t0, t1, k) in new[] { (e - CoreHalf, e, 0), (e, e + CoreHalf, 1) })
                    {
                        var wc = new RoomPlan($"{pre}/c{ci}/toilet{k}", "toilet", null, [(new Vector2(t0, c1), new Vector2(t1, _v1))]);
                        _rooms.Add(wc);
                        Door(true, c1, (t0 + t1) * 0.5f, SmallDoor, corridor.Id, wc.Id);
                    }
            }
            _rooms.Add(corridor);

            // the offices: the front band's free spans, and the back band's beside the toilets
            int no = 0;
            var offices = new List<RoomPlan>();
            void Band(float a0, float a1, float v0, float v1, int wall, float doorLine)
            {
                if (a1 - a0 < OfficeRoomMin) return;
                int n = Math.Clamp((int)MathF.Round((a1 - a0) / _roomTarget), 1, 20);
                float least = MathF.Min(_roomMin, (a1 - a0) / n);
                var xs = new List<float> { a0 };
                for (int j = 1; j < n; j++)
                {
                    float x = a0 + (a1 - a0) * j / n;
                    float lo = xs[^1] + least, hi = a1 - least;
                    if (lo > hi) break;
                    x = Math.Clamp(ClearCut(x, wall, st, lo, hi), lo, hi);
                    xs.Add(x);
                }
                xs.Add(a1);
                for (int j = 0; j + 1 < xs.Count; j++)
                {
                    var r = new RoomPlan($"{pre}/{_roomKind}{no++}", _roomKind, null, [(new Vector2(xs[j], v0), new Vector2(xs[j + 1], v1))]);
                    _rooms.Add(r);
                    offices.Add(r);
                    float mid = Math.Clamp((xs[j] + xs[j + 1]) * 0.5f, xs[j] + DoorWidth * 0.5f + 0.15f, xs[j + 1] - DoorWidth * 0.5f - 0.15f);
                    Door(true, doorLine, mid, DoorWidth, corridor.Id, r.Id);
                }
            }
            foreach (var (a0, a1) in Free(_u0, _u1, taken)) Band(a0, a1, _v0, c0, 0, c0);
            if (back)
                foreach (var (a0, a1) in Free(_u0, _u1, _cores.Select(e => (e - CoreHalf, e + CoreHalf)).ToList())) Band(a0, a1, c1, _v1, 1, c1);
            // the storey's biggest office, if it's big enough, is its meeting room (its doorway follows the new id)
            static float Area(RoomPlan r) => (r.Rects[0].Max.X - r.Rects[0].Min.X) * (r.Rects[0].Max.Y - r.Rects[0].Min.Y);
            var big = offices.OrderByDescending(Area).FirstOrDefault();
            if (_roomKind == "office" && big != null && Area(big) >= 22f) Rename(big, "meeting");
            if (_roomKind != "office") CivicRooms(st, offices);   // (a hospital's wards too, D67)
        }

        /// <summary>A room of the storey planned given another kind (its id follows, and its doorways).</summary>
        private RoomPlan Rename(RoomPlan r, string kind)
        {
            int k = r.Id.LastIndexOf($"/{r.Kind}", StringComparison.Ordinal);
            var to = r with { Kind = kind, Id = $"{r.Id[..k]}/{kind}{r.Id[(k + r.Kind.Length + 1)..]}" };
            _rooms[_rooms.IndexOf(r)] = to;
            for (int d = 0; d < _doors.Count; d++)
            {
                if (_doors[d].A == r.Id) _doors[d] = _doors[d] with { A = to.Id };
                if (_doors[d].B == r.Id) _doors[d] = _doors[d] with { B = to.Id };
            }
            return to;
        }

        /// <summary>The parts of lo..hi that none of the spans covers.</summary>
        private static List<(float A, float B)> Free(float lo, float hi, List<(float A, float B)> spans)
        {
            var res = new List<(float, float)>();
            float cur = lo;
            foreach (var (a, b) in spans.OrderBy(x => x.A))
            {
                if (a > cur) res.Add((cur, MathF.Min(a, hi)));
                cur = MathF.Max(cur, b);
            }
            if (cur < hi) res.Add((cur, hi));
            return res.Where(x => x.Item2 - x.Item1 > 0.01f).ToList();
        }
    }
}
