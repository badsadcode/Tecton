using System.Numerics;

namespace BadBuilding.Interior;

// D61: schools, kindergartens and fire stations (the Civic style).
// * A school is the corridor building of D60 with classrooms in place of offices: the staircase at the main door, the
//   corridor behind it, classrooms either side (two window bays each, about 7 m), the toilets across the corridor; on
//   the ground floor the smallest room is the staff room (an office), and a room too small to teach in is one too.
// * A kindergarten likewise, with playrooms (about 6 m), and its kitchen on the ground floor; most have one storey,
//   and a building of one storey has an entrance hall where the staircase would stand.
// * A fire station is planned by its doors: behind the vehicle doors the garage, the whole depth of the building, with
//   a fire engine at each door; the staff door opens onto the staircase beside it; beyond the staircase the duty room
//   and the lockers; behind the staircase the toilet. Upstairs over the garage the hall (the świetlica, where the
//   village holds its meetings and dances), the office and a kitchen. The hose tower standing inside the footprint is
//   kept out of the rooms.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        private const float GarageLocker = 2.2f;
        private string? _civicFail;   // why a section's storey couldn't be planned (the tower in the staircase)

        /// <summary>A school's or kindergarten's storey, after the corridor building planned it: the rooms too small to
        /// teach or play in become offices (or store rooms), and the ground floor gets its staff room or kitchen.</summary>
        private void CivicRooms(int st, List<RoomPlan> planned)
        {
            static float Area(RoomPlan r) => r.Rects.Sum(q => (q.Max.X - q.Min.X) * (q.Max.Y - q.Min.Y));
            bool school = _roomKind is "classroom" or "ward";   // (a hospital's small rooms are its doctors', D67)
            var rooms = planned.ToList();
            // (a small building keeps its biggest room for the children all the same)
            var biggest = rooms.OrderByDescending(Area).FirstOrDefault();
            foreach (var r in rooms.Where(r => Area(r) < (school ? 16f : 12f) && r != biggest).ToList())
            {
                Rename(r, school ? "office" : "storage");
                rooms.Remove(r);
            }
            if (st != 0) return;
            bool hasOffice = _rooms.Any(r => r.Kind == "office");
            if (school ? !hasOffice && rooms.Count >= 3 : rooms.Count >= 2)
                Rename(rooms.OrderBy(Area).First(), school ? "office" : "kitchen");
        }

        /// <summary>The fire station's storey: the garage (upstairs the hall) between the vehicle doors' end of the
        /// building and the staircase, the rooms beyond the staircase and behind it.</summary>
        private void FireStorey(int st)
        {
            _rooms = [];
            _doors = [];
            string pre = $"{_id}/s{st}";
            void Door(bool alongU, float line, float at, float w, string a, string b) => _doors.Add(new DoorPlan(alongU, line, at, w, DoorHeight, a, b, true));
            float e = _cores[0], a = e - CoreHalf, b = e + CoreHalf;
            int ci = _coreBase;
            string core = $"{pre}/c{ci}/stair";
            _rooms.Add(new RoomPlan(core, CoreKind, null, [(new Vector2(a, _v0), new Vector2(b, _dc))]));
            var big = new RoomPlan(st == 0 ? $"{pre}/garage0" : $"{pre}/meeting0", st == 0 ? "garage" : "meeting", null, [(new Vector2(_u0, _v0), new Vector2(a, _v1))]);
            _rooms.Add(big);
            Door(false, a, LandMid, MathF.Min(DoorWidth, LandLen - 0.2f), core, big.Id);

            // behind the staircase: the toilet, and on a deep ground floor the lockers behind it, off the garage (the hall)
            float behind = _v1 - _dc;
            if (behind >= 1.6f)
            {
                float t1 = behind >= 2.0f + GarageLocker ? _dc + 2.0f : _v1;
                var wc = new RoomPlan($"{pre}/c{ci}/toilet0", "toilet", null, [(new Vector2(a, _dc), new Vector2(b, t1))]);
                _rooms.Add(wc);
                Door(false, a, (_dc + t1) * 0.5f, SmallDoor, big.Id, wc.Id);
                if (t1 < _v1)
                {
                    var lk = new RoomPlan($"{pre}/c{ci}/storage0", "storage", null, [(new Vector2(a, t1), new Vector2(b, _v1))]);
                    _rooms.Add(lk);
                    Door(false, a, (t1 + _v1) * 0.5f, SmallDoor, big.Id, lk.Id);
                }
            }
            else if (behind > 0.01f) big.Rects.Add((new Vector2(a, _dc), new Vector2(b, _v1)));

            // beyond the staircase to the end wall: the duty room (upstairs the office), and in a long building more
            // rooms on from it, one through another (their walls clear of the windows); a room behind each when it's deep
            if (_u1 - b >= 1.6f)
            {
                int n = Math.Clamp((int)MathF.Round((_u1 - b) / 5f), 1, 8);
                var xs = new List<float> { b };
                for (int j = 1; j < n; j++)
                {
                    float lo = xs[^1] + 3.0f, hi = _u1 - 3.0f;
                    if (lo > hi) break;
                    xs.Add(Math.Clamp(ClearCutBoth(b + (_u1 - b) * j / n, st, lo, hi), lo, hi));
                }
                xs.Add(_u1);
                float depth = _v1 - _v0, vm = _v0 + depth * 0.55f;
                bool split = depth >= 7f && vm >= _v0 + LandLen + 0.2f;
                string prev = core;
                for (int j = 0; j + 1 < xs.Count; j++)
                {
                    float x0 = xs[j], x1 = xs[j + 1];
                    var room = new RoomPlan($"{pre}/office{j}", "office", null, [(new Vector2(x0, _v0), new Vector2(x1, split && x1 - x0 >= 2.2f ? vm : _v1))]);
                    _rooms.Add(room);
                    if (j == 0) Door(false, x0, LandMid, MathF.Min(DoorWidth, LandLen - 0.2f), prev, room.Id);
                    else Door(false, x0, (_v0 + room.Rects[0].Max.Y) * 0.5f, DoorWidth, prev, room.Id);
                    prev = room.Id;
                    if (room.Rects[0].Max.Y < _v1 - 0.01f)
                    {
                        // behind the first: the lockers (upstairs the hall's kitchen); behind the others, store rooms
                        string kind = j == 0 && st > 0 ? "kitchen" : "storage";
                        var back = new RoomPlan($"{pre}/{kind}{j + 1}", kind, null, [(new Vector2(x0, vm), new Vector2(x1, _v1))]);
                        _rooms.Add(back);
                        Door(true, vm, (x0 + x1) * 0.5f, SmallDoor, room.Id, back.Id);
                    }
                }
            }
            else if (_u1 - b > 0.01f) _civicFail = "no room beside the staircase";
            CarveShafts();
        }

        /// <summary>Keeps the rooms out of what stands inside the footprint (D61: the hose tower): each rectangle a
        /// tower overlaps is cut round it (pieces under 0.6 m dropped); a tower in the staircase gives up the storey.</summary>
        private void CarveShafts()
        {
            foreach (var (min, max) in s.Shafts)
            {
                var corners = new[] { min, max, new Vector2(min.X, max.Y), new Vector2(max.X, min.Y) }.Select(p => _f.Local(p)).ToList();
                float t0 = corners.Min(p => p.U), t1 = corners.Max(p => p.U), w0 = corners.Min(p => p.V), w1 = corners.Max(p => p.V);
                for (int i = 0; i < _rooms.Count; i++)
                {
                    var r = _rooms[i];
                    var keep = new List<(Vector2 Min, Vector2 Max)>();
                    bool hit = false;
                    foreach (var q in r.Rects)
                    {
                        if (q.Max.X <= t0 + 0.01f || q.Min.X >= t1 - 0.01f || q.Max.Y <= w0 + 0.01f || q.Min.Y >= w1 - 0.01f) { keep.Add(q); continue; }
                        hit = true;
                        // left and right of the tower the rectangle's whole depth, in front and behind it between them
                        float c0 = MathF.Max(q.Min.X, t0), c1 = MathF.Min(q.Max.X, t1);
                        var pieces = new List<(Vector2 Min, Vector2 Max)>
                        {
                            (q.Min, new Vector2(c0, q.Max.Y)),
                            (new Vector2(c1, q.Min.Y), q.Max),
                            (new Vector2(c0, q.Min.Y), new Vector2(c1, MathF.Max(q.Min.Y, w0))),
                            (new Vector2(c0, MathF.Min(q.Max.Y, w1)), new Vector2(c1, q.Max.Y)),
                        };
                        keep.AddRange(pieces.Where(p => p.Max.X - p.Min.X >= 0.6f && p.Max.Y - p.Min.Y >= 0.6f));
                    }
                    if (!hit) continue;
                    if (r.Kind is "stair" or "hall" && r.Id.EndsWith("/stair", StringComparison.Ordinal)) { _civicFail = "the hose tower stands in the staircase"; return; }
                    if (keep.Count == 0) { _civicFail = "the hose tower fills a room"; return; }
                    // the biggest piece first: the one the furnisher furnishes
                    keep = keep.OrderByDescending(p => (p.Max.X - p.Min.X) * (p.Max.Y - p.Min.Y)).ToList();
                    r.Rects.Clear();
                    r.Rects.AddRange(keep);
                }
            }
        }
    }
}
