using System.Numerics;
using BadBuilding.Geometry;

namespace BadBuilding.Interior;

// D69: the arms of an L, a U or a court that no staircase of their own serves. A plan fills the rectangle behind the
// doors; what's left of the outline beside it stayed solid, windows and all. Each leftover rectangle that touches the
// plan becomes a section without a way in from outside, joined to it by a doorway on every storey (as the pokój
// berliński is, D54):
// * off an office's, a school's or a hospital's corridor: the corridor goes on into the wing, rooms along it;
// * off a flat or a house: the flat's own further rooms, 13 m along and 120 m² at most;
// * off a hall, a shop or an outbuilding: one more room.
// For each storey several layouts are drawn (a passage into the wing, or along the shared wall, or rooms one through
// another) and the one whose rooms are nearest a sensible size and shape is kept.
// A wing that can't be joined on every storey, or doesn't pass the plan's check, is left as it was.
public static partial class InteriorGenerator
{
    private const float WingLeast = 4.0f, FlatWingMost = 13f;

    /// <summary>Opens what it can of the outline that the plan leaves closed (D69).</summary>
    private static void OpenWings(Shell s, AuthoredPlan p)
    {
        if (p.Archetype == "worship" || s.SetBacks.Count > 0 || s.Type == "fire_station" || p.Archetype == "outbuilding" && p.Sections.Sum(x => x.Storeys[0].Rooms.Count) > 1) return;
        var f = FrameOf(p);
        List<(float U, float V)> Ring(IEnumerable<Vector2> r) => r.Select(q => f.Local(q)).ToList();
        var outer = Ring(s.Outer);
        // nothing much left over: done (most buildings)
        float Area(PlanRect b) => (b.U1 - b.U0) * (b.V1 - b.V0);
        float whole = Polygon.Area(s.Outer) - s.Yards.Sum(y => MathF.Abs(Polygon.Area(y)));
        if (whole - p.Sections.Sum(x => Area(x.Box)) < 16f) return;
        var yards = s.Yards.Select(Ring).ToList();
        // (the passages into a courtyard stay open, at street level)
        var passages = s.Passages.Select(w => (A: f.Local(new Vector2(w.Street.X, w.Street.Z)), B: f.Local(new Vector2(w.Yard.X, w.Yard.Z)), Half: w.Width * 0.5f + 0.1f))
            .Select(w => new PlanRect(MathF.Min(w.A.U, w.B.U) - w.Half, MathF.Min(w.A.V, w.B.V) - w.Half, MathF.Max(w.A.U, w.B.U) + w.Half, MathF.Max(w.A.V, w.B.V) + w.Half)).ToList();
        var planner = new WingPlanner(s, p, f, outer, yards, passages);
        var refused = new HashSet<(int, int, int, int)>();
        static int Balconies(Validation.ValidationReport rep) => rep.Issues.Count(i => i.Code == "plan.window_blocked" && i.Message.Contains("balcony_door", StringComparison.Ordinal));
        int balconies = Balconies(Check(s, p));
        for (int made = 0, tries = 0; made < 8 && tries < 24; tries++)
        {
            if (planner.Best(refused) is not { } w) break;
            var key = ((int)MathF.Round(w.Box.U0 * 10), (int)MathF.Round(w.Box.V0 * 10), (int)MathF.Round(w.Box.U1 * 10), (int)MathF.Round(w.Box.V1 * 10));
            refused.Add(key);
            if (planner.Plan(w, made) is not { } sec) continue;
            p.Sections.Add(sec);
            // (a window cut by the wall between is a fair price for a wing; a balcony door isn't)
            if (Check(s, p) is var after && (after.HasErrors || Balconies(after) > balconies)) { p.Sections.RemoveAt(p.Sections.Count - 1); planner.Dropped(); }
            else { made++; planner.Kept(); }
        }
    }

    /// <summary>A leftover rectangle, and the wall it shares with the plan: along u (<paramref name="AlongU"/>) at
    /// <paramref name="Line"/>, with the wing on the far side of it (<paramref name="Sign"/> of the other axis);
    /// <paramref name="From"/> is where along that wall the section it opens from begins.</summary>
    private sealed record Wing(PlanRect Box, bool AlongU, float Line, int Sign, float From);

    private sealed class WingPlanner(Shell s, AuthoredPlan p, Frame f, List<(float U, float V)> outer, List<List<(float U, float V)>> yards, List<PlanRect> passages)
    {
        private readonly List<Vector2> _outer = outer.Select(q => new Vector2(q.U, q.V)).ToList();
        private readonly List<List<Vector2>> _yards = yards.Select(y => y.Select(q => new Vector2(q.U, q.V)).ToList()).ToList();
        private readonly List<(Vector2 A, Vector2 B, float Y0, float Y1)> _openings = s.Openings.Select(o => { var a = f.Local(o.A); var b = f.Local(o.B); return (new Vector2(a.U, a.V), new Vector2(b.U, b.V), o.Y0, o.Y1); }).ToList();

        private static float Area(PlanRect b) => (b.U1 - b.U0) * (b.V1 - b.V0);

        private bool Inside(PlanRect b)
        {
            const int n = 6;
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= n; j++)
                {
                    var q = new Vector2(b.U0 + (b.U1 - b.U0) * i / n, b.V0 + (b.V1 - b.V0) * j / n);
                    if (!Polygon.Contains(_outer, q) && Off(_outer, q) > 0.04f) return false;
                    foreach (var y in _yards) if (Polygon.Contains(y, q) && Off(y, q) > 0.04f) return false;
                }
            bool In(Vector2 q) => q.X > b.U0 + 0.05f && q.X < b.U1 - 0.05f && q.Y > b.V0 + 0.05f && q.Y < b.V1 - 0.05f;
            return !_outer.Any(In) && !_yards.Any(y => y.Any(In));
        }

        private static float Off(List<Vector2> ring, Vector2 q)
        {
            float best = float.MaxValue;
            for (int i = 0; i < ring.Count; i++) best = MathF.Min(best, Polygon.DistanceToSegment(q, ring[i], ring[(i + 1) % ring.Count]));
            return best;
        }

        private static bool Overlap(PlanRect a, PlanRect b) => MathF.Min(a.U1, b.U1) - MathF.Max(a.U0, b.U0) > 0.05f && MathF.Min(a.V1, b.V1) - MathF.Max(a.V0, b.V0) > 0.05f;

        /// <summary>The biggest rectangle left over beside a section, not tried yet.</summary>
        public Wing? Best(HashSet<(int, int, int, int)> refused)
        {
            // (all found once for the sections there are: a refused one costs nothing but itself)
            if (_for != p.Sections.Count) { _found = [.. Find().OrderByDescending(w => Area(w.Box))]; _for = p.Sections.Count; }
            // (nor one within half a metre of a refused one: it would fare the same)
            return _found.FirstOrDefault(w => !refused.Any(r => MathF.Abs(r.Item1 - w.Box.U0 * 10) < 5 && MathF.Abs(r.Item2 - w.Box.V0 * 10) < 5 && MathF.Abs(r.Item3 - w.Box.U1 * 10) < 5 && MathF.Abs(r.Item4 - w.Box.V1 * 10) < 5));
        }

        private List<Wing> _found = [];
        private int _for = -1;

        private IEnumerable<Wing> Find()
        {
            // where a wing's sides may be: the outline's corners at walls long enough to matter
            List<float> Lines(bool u)
            {
                var xs = new List<float>();
                foreach (var ring in _yards.Prepend(_outer))
                    for (int i = 0; i < ring.Count; i++)
                    {
                        var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                        if (Vector2.Distance(a, b) < 2.5f) continue;
                        xs.Add(u ? a.X : a.Y); xs.Add(u ? b.X : b.Y);
                    }
                foreach (var x in p.Sections) { xs.Add(u ? x.Box.U0 : x.Box.V0); xs.Add(u ? x.Box.U1 : x.Box.V1); }
                xs.Sort();
                var res = new List<float>();
                foreach (float x in xs) if (res.Count == 0 || x - res[^1] > 0.15f) res.Add(x);
                return res;
            }
            var us = Lines(true); var vs = Lines(false);
            const float most = 14f;
            foreach (var sec in p.Sections)
                foreach (var (alongU, line, sign) in new[] { (true, sec.Box.V0, -1), (true, sec.Box.V1, 1), (false, sec.Box.U0, -1), (false, sec.Box.U1, 1) })
                {
                    var side = alongU ? us : vs; var far = alongU ? vs : us;
                    float s0 = alongU ? sec.Box.U0 : sec.Box.V0, s1 = alongU ? sec.Box.U1 : sec.Box.V1;
                    for (int i = 0; i < side.Count; i++)
                        for (int j = i + 1; j < side.Count; j++)
                        {
                            if (side[j] - side[i] < WingLeast || MathF.Min(side[j], s1) - MathF.Max(side[i], s0) < 2.2f) continue;
                            foreach (float to in far)
                            {
                                float deep = (to - line) * sign;
                                if (deep < WingLeast || deep * (side[j] - side[i]) <= most) continue;
                                // leaning walls: pulled in a little, all but the shared side
                                for (int g = 0; g <= 8; g++)
                                {
                                    float a = side[i] + g * 0.1f, b = side[j] - g * 0.1f, e = to - sign * g * 0.1f;
                                    var box = alongU ? new PlanRect(a, MathF.Min(line, e), b, MathF.Max(line, e)) : new PlanRect(MathF.Min(line, e), a, MathF.Max(line, e), b);
                                    if (b - a < WingLeast || Area(box) <= most) break;
                                    if (g == 0 && !Polygon.Contains(_outer, new Vector2((box.U0 + box.U1) * 0.5f, (box.V0 + box.V1) * 0.5f))) break;
                                    if (p.Sections.Any(x => Overlap(x.Box, box)) || passages.Any(x => Overlap(x, box))) break;
                                    if (!Inside(box)) continue;
                                    yield return new Wing(box, alongU, line, sign, MathF.Max(a, s0));
                                    break;
                                }
                            }
                        }
                }
        }

        private AuthoredRoom? RoomAt(int st, float u, float v)
        {
            foreach (var sto in p.Sections.SelectMany(x => x.Storeys))
                if (sto.Storey == st)
                    foreach (var r in sto.Rooms)
                        if (r.Rects.Any(q => u > q.U0 && u < q.U1 && v > q.V0 && v < q.V1)) return r;
            return null;
        }

        /// <summary>How good a room is to open a wing from: a corridor or a hall best, a bathroom or a staircase never.</summary>
        private static int Worth(AuthoredRoom? r) => r?.Kind switch
        {
            "corridor" or "hall" or "workshop" or "warehouse" => 4,
            "shop" or "backroom" or "barn" => 3,
            "living" or "storage" or "stable" => 2,
            "kitchen" or "bedroom" or "office" or "meeting" or "ward" or "classroom" or "playroom" => 1,
            _ => 0,
        };

        /// <summary>The wing as a section of the plan, every storey joined to it; null when one can't be.</summary>
        public AuthoredSection? Plan(Wing w, int no)
        {
            Begin();
            var box = w.Box;
            // a home only wants so many more rooms: the part of a big wing nearest the door, and what's left may join another
            if (p.Archetype is "block" or "kamienica" or "house" || p.Archetype == "shop" && p.Levels > 1)
            {
                float x0 = w.AlongU ? box.U0 : box.V0, x1 = w.AlongU ? box.U1 : box.V1, deep = w.AlongU ? box.V1 - box.V0 : box.U1 - box.U0;
                if (x1 - x0 > FlatWingMost)
                {
                    // along the shared wall: as much of it as touches the section
                    float a = Math.Clamp(w.From, x0, x1 - FlatWingMost);
                    // (no sliver left beside it)
                    if (a - x0 < WingLeast) a = x0;
                    (x0, x1) = (a, x1 - a - FlatWingMost < WingLeast && x1 - a < FlatWingMost + 2f ? x1 : a + FlatWingMost);
                }
                deep = MathF.Min(deep, MathF.Max(WingLeast + 0.6f, MathF.Min(FlatWingMost, 112f / (x1 - x0))));
                float far = w.Line + w.Sign * deep;
                box = w.AlongU ? new PlanRect(x0, MathF.Min(w.Line, far), x1, MathF.Max(w.Line, far)) : new PlanRect(MathF.Min(w.Line, far), x0, MathF.Max(w.Line, far), x1);
            }
            var sec = new AuthoredSection { Box = box };
            for (int st = 0; st < p.Levels; st++)
            {
                if (Storey(w with { Box = box }, no, st) is not { } sto) return null;
                sec.Storeys.Add(sto);
            }
            Apply();
            return sec;
        }

        private AuthoredStorey? Storey(Wing w, int no, int st)
        {
            // the wing's own axes: r away from the shared wall, x along it
            float x0 = (w.AlongU ? w.Box.U0 : w.Box.V0) + OuterT, x1 = (w.AlongU ? w.Box.U1 : w.Box.V1) - OuterT;
            float deep = (w.AlongU ? w.Box.V1 - w.Box.V0 : w.Box.U1 - w.Box.U0) - 2 * OuterT, wide = x1 - x0;
            float R(float r) => w.Line + w.Sign * (OuterT + r);   // the plan's coordinate r into the wing
            PlanRect Rect(float a, float b, float r0, float r1)
            {
                float q0 = MathF.Min(R(r0), R(r1)), q1 = MathF.Max(R(r0), R(r1));
                return w.AlongU ? new PlanRect(a, q0, b, q1) : new PlanRect(q0, a, q1, b);
            }

            // the doorway: where along the shared wall, and into which room (the same all across it)
            const float dw = 1.2f;
            AuthoredRoom? Beyond(float at)
            {
                float v = w.Line - w.Sign * (OuterT + 0.15f);
                AuthoredRoom? At(float a) => w.AlongU ? RoomAt(st, a, v) : RoomAt(st, v, a);
                var r = At(at);
                return r != null && ReferenceEquals(At(at - dw * 0.5f - 0.1f), r) && ReferenceEquals(At(at + dw * 0.5f + 0.1f), r) ? r : null;
            }
            (float At, AuthoredRoom Room, int Worth)? Way(float a, float b)
            {
                (float, AuthoredRoom, int)? best = null;
                float mid = (a + b) * 0.5f, reach = (b - a) * 0.5f - dw * 0.5f - 0.12f;
                for (float g = 0; g <= MathF.Max(0, reach) + 1e-3f; g += 0.2f)
                    foreach (float at in new[] { mid - g, mid + g })
                        if (Beyond(at) is { } r && Worth(r) is > 0 and var n && n > (best?.Item3 ?? 0)) best = (at, r, n);
                return best;
            }

            if (Way(x0, x1) is not { } any) return null;
            string kindOf = any.Room.Kind;
            // what the wing is for: more of what the building is; a home's is more of the home
            string? work = p.Archetype is "shop" or "industrial" or "outbuilding" ? null
                : p.Sections.SelectMany(x => x.Storeys).SelectMany(x => x.Rooms).Select(q => q.Kind).Where(k => k is "office" or "ward" or "classroom" or "playroom").GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            if (p.Archetype is "office" or "civic") work ??= "office";
            // off a block's store rooms (a range too narrow for flats): a flat of its own, its hall where they are
            bool newFlat = work == null && p.Archetype is "block" or "kamienica" && kindOf == "storage" && any.Room.Flat == null && any.Room.Rects.Count == 1;
            bool home = work == null && (newFlat || kindOf is "hall" or "living" or "bedroom" or "kitchen" || kindOf == "storage" && any.Room.Flat != null);
            string main = work ?? "bedroom", pre = $"{s.Id}/interior/s{st}/w{no}";
            if (work == null && !home)
            {
                // a hall's, a shop's, a barn's: one more room
                var one = new Draft(this, w, pre, st);
                one.Join(any.At, any.Room, one.Add(kindOf is "shop" or "backroom" or "office" ? "storage" : kindOf, null, Rect(x0, x1, 0, deep)));
                return one.Storey;
            }
            string? flat = work != null ? null : newFlat ? pre : any.Room.Flat;
            // a home grows by 120 m² at most
            if (home && p.Archetype != "house" && wide * deep + _grown.GetValueOrDefault(flat ?? "") > 120f) return null;

            float way = work != null ? 1.9f : 1.5f, least = work != null ? 3.0f : 2.7f;
            float target = main switch { "classroom" => 7.2f, "playroom" => 6f, "ward" => 5f, "office" => 4.2f, _ => 4.0f };
            float ideal = main switch { "classroom" => 48f, "playroom" => 36f, "ward" => 28f, "office" => 20f, _ => 17f };
            string passage = work != null ? "corridor" : "hall";

            // this storey's windows on a wall of the wing, in its own coordinate along that wall; whether a place is clear of
            // them; and the place nearest c that is
            List<(float A, float B)> Spans(bool alongX, float wallAt)
            {
                float y0 = s.Datum + st * s.StoreyHeight, y1 = y0 + s.StoreyHeight;
                var spans = new List<(float A, float B)>();
                foreach (var o in _openings)
                {
                    if (MathF.Min(o.Y1, y1) - MathF.Max(o.Y0, y0) < 0.3f) continue;
                    var (pa, pb) = w.AlongU ? (o.A, o.B) : (new Vector2(o.A.Y, o.A.X), new Vector2(o.B.Y, o.B.X));   // (x, r's axis)
                    float across = alongX ? (pa.Y + pb.Y) * 0.5f : (pa.X + pb.X) * 0.5f;
                    if (MathF.Abs(across - wallAt) > 0.8f) continue;
                    float u0 = alongX ? pa.X : (pa.Y - w.Line) * w.Sign - OuterT, u1 = alongX ? pb.X : (pb.Y - w.Line) * w.Sign - OuterT;
                    spans.Add((MathF.Min(u0, u1) - 0.15f, MathF.Max(u0, u1) + 0.15f));
                }
                return spans;
            }
            bool ClearAt(float v, bool alongX, float wallAt) => !Spans(alongX, wallAt).Any(q => v > q.A && v < q.B);
            float Clear(float c, float lo, float hi, bool alongX, float wallAt)
            {
                var spans = Spans(alongX, wallAt);
                bool Ok(float v) => !spans.Any(q => v > q.A && v < q.B);
                for (float g = 0; g < 2.5f; g += 0.05f)
                {
                    if (c + g <= hi && Ok(c + g)) return c + g;
                    if (c - g >= lo && Ok(c - g)) return c - g;
                }
                return c;
            }
            // the walls between rooms along a line; a home's first room is its bathroom when there's length for one
            List<float> Cuts(float a, float b, bool alongX, float wallAt, bool bath)
            {
                var xs = new List<float> { a };
                if (bath && b - a >= 7f) xs.Add(Clear(a + 2.5f, a + 2.1f, a + 3.6f, alongX, wallAt));
                float from = xs[^1];
                int n = Math.Max(1, (int)MathF.Round((b - from) / target));
                for (int k = 1; k < n; k++)
                {
                    float c = from + (b - from) * k / n, lo = xs[^1] + least, hi = b - least;
                    if (lo > hi) break;
                    xs.Add(Clear(Math.Clamp(c, lo, hi), lo, hi, alongX, wallAt));
                }
                xs.Add(b);
                return xs;
            }
            // a flat of its own has a kitchen and a living room before its bedrooms
            string Next(Draft d, bool bath) => work ?? (bath ? "bathroom" : newFlat && d.Count("kitchen") == 0 ? "kitchen" : newFlat && d.Count("living") == 0 ? "living" : "bedroom");

            var drafts = new List<(Draft D, float Cost)>();
            void Keep(Draft d, int worth, float extra = 0)
            {
                float cost = extra + (4 - worth) * 0.5f;
                foreach (var room in d.Storey.Rooms)
                {
                    var q = room.Rects[0];
                    float a = q.U1 - q.U0, b = q.V1 - q.V0, area = a * b;
                    if (room.Kind == passage) { cost += area / (wide * deep) * 2f; continue; }
                    float fit = room.Kind == "bathroom" ? 8f : ideal;
                    cost += (MathF.Max(0, area / fit - 1.5f) * 2f + MathF.Max(0, MathF.Max(a, b) / MathF.Min(a, b) - 1.9f) * 1.5f) * (area / (wide * deep) + 0.15f);
                }
                if (newFlat && (d.Count("kitchen") == 0 || d.Count("bathroom") == 0)) cost += 3f;
                drafts.Add((d, cost));
            }

            // the passage runs into the wing: along one side of it, or down the middle of a wide one
            if (deep >= 5.5f && wide >= way + least)
                // (a little wider where its walls would end in a window of the far wall)
                foreach (var (a, b) in new[] { 0f, 0.35f, 0.7f }.SelectMany(g => new[] { (x0, x0 + way + g), (x1 - way - g, x1), ((x0 + x1 - way) * 0.5f - g, (x0 + x1 + way) * 0.5f + g) }))
                {
                    float far = w.Line + w.Sign * (deep + 2 * OuterT);
                    int hits = new[] { a, b }.Count(x => x > x0 + 0.01f && x < x1 - 0.01f && !ClearAt(x, true, far));
                    if (a > x0 + 0.01f && b < x1 - 0.01f && wide < way + 2 * least) continue;
                    if (Way(a, b) is not { } door) continue;
                    if (home && !newFlat && door.Room.Flat != flat) continue;
                    var d = new Draft(this, w, pre, st);
                    var hall = d.Add(passage, flat, Rect(a, b, 0, deep));
                    d.Join(door.At, door.Room, hall);
                    foreach (var (r0, r1, line, wallAt) in new[] { (x0, a, a, w.AlongU ? w.Box.U0 : w.Box.V0), (b, x1, b, w.AlongU ? w.Box.U1 : w.Box.V1) })
                    {
                        if (r1 - r0 < least) continue;
                        bool bath = home && d.Count("bathroom") == 0 && deep >= 7f;
                        var cuts = Cuts(0, deep, false, wallAt, bath);
                        for (int k = 0; k + 1 < cuts.Count; k++)
                            d.Door(false, line, (cuts[k] + cuts[k + 1]) * 0.5f, hall, d.Add(Next(d, bath && k == 0), flat, Rect(r0, r1, cuts[k], cuts[k + 1])));
                    }
                    Keep(d, door.Worth, 0.8f * hits);
                }
            // the passage along the shared wall, the rooms beyond it
            if (deep >= way + least && wide >= 5.5f)
            {
                var d = new Draft(this, w, pre, st);
                var hall = d.Add(passage, flat, Rect(x0, x1, 0, way));
                d.Join(any.At, any.Room, hall);
                bool bath = home && wide >= 7f;
                var cuts = Cuts(x0, x1, true, w.Line + w.Sign * (deep + 2 * OuterT), bath);
                for (int k = 0; k + 1 < cuts.Count; k++)
                    d.Door(true, way, (cuts[k] + cuts[k + 1]) * 0.5f, hall, d.Add(Next(d, bath && k == 0), flat, Rect(cuts[k], cuts[k + 1], way, deep)));
                Keep(d, any.Worth);
            }
            // no passage: the rooms one through another, from the shared wall in, or along it either way from the door
            if (!newFlat)
            {
                var d = new Draft(this, w, pre, st);
                var cuts = Cuts(0, deep, false, w.AlongU ? w.Box.U1 : w.Box.V1, false);
                AuthoredRoom? before = null;
                for (int k = 0; k + 1 < cuts.Count; k++)
                {
                    var room = d.Add(main, flat, Rect(x0, x1, cuts[k], cuts[k + 1]));
                    if (before == null) d.Join(any.At, any.Room, room); else d.Door(true, cuts[k], (x0 + x1) * 0.5f, before, room);
                    before = room;
                }
                Keep(d, any.Worth, 0.4f * (cuts.Count - 2));
                if (wide >= 7f)
                {
                    d = new Draft(this, w, pre, st);
                    cuts = Cuts(x0, x1, true, w.Line + w.Sign * (deep + 2 * OuterT), false);
                    // (the doorway through a wall's whole room: the wall beside it gives way)
                    cuts.RemoveAll(c => c > x0 + 0.01f && c < x1 - 0.01f && MathF.Abs(c - any.At) < dw * 0.5f + 0.25f);
                    var row = new List<AuthoredRoom>();
                    for (int k = 0; k + 1 < cuts.Count; k++)
                    {
                        row.Add(d.Add(main, flat, Rect(cuts[k], cuts[k + 1], 0, deep)));
                        if (any.At > cuts[k] && any.At < cuts[k + 1]) d.Join(any.At, any.Room, row[^1]);
                        if (k > 0) d.Door(false, cuts[k], deep * 0.5f, row[^2], row[^1]);
                    }
                    Keep(d, any.Worth, 0.4f * (cuts.Count - 2));
                }
            }
            if (drafts.Count == 0) return null;
            var chosen = drafts.OrderBy(x => x.Cost).First().D;
            if (newFlat) _becomesHall.Add((any.Room, flat!));
            if (home && flat != null) _wanted[flat] = wide * deep;
            return chosen.Storey;
        }

        // what a wing changes besides itself, done only when it is kept: homes grown, store rooms become halls
        private readonly Dictionary<string, float> _grown = [], _wanted = [];
        private readonly List<(AuthoredRoom Room, string Flat)> _becomesHall = [];
        private readonly List<AuthoredRoom> _undo = [];

        private void Begin() { _wanted.Clear(); _becomesHall.Clear(); _undo.Clear(); }

        /// <summary>The store rooms a wing's flats begin in become their halls (before the plan is checked with it).</summary>
        private void Apply()
        {
            foreach (var (room, flat) in _becomesHall) { _undo.Add(room); room.Kind = "hall"; room.Flat = flat; }
        }

        public void Kept() { foreach (var (flat, area) in _wanted) _grown[flat] = _grown.GetValueOrDefault(flat) + area; }
        public void Dropped() { foreach (var room in _undo) { room.Kind = "storage"; room.Flat = null; } }

        /// <summary>A storey of a wing as it is drawn.</summary>
        private sealed class Draft(WingPlanner planner, Wing w, string pre, int st)
        {
            private readonly Dictionary<string, int> _count = [];
            public AuthoredStorey Storey { get; } = new() { Storey = st, Rooms = [], Doors = [] };
            public int Count(string kind) => _count.GetValueOrDefault(kind);

            public AuthoredRoom Add(string kind, string? flat, PlanRect q)
            {
                int n = Count(kind);
                _count[kind] = n + 1;
                var r = new AuthoredRoom { Id = $"{pre}/{kind}{n}", Kind = kind, Flat = flat, Rects = [q] };
                Storey.Rooms.Add(r);
                return r;
            }

            private float R(float r) => w.Line + w.Sign * (OuterT + r);

            /// <summary>A doorway across the wing (on a line at r), or along it (on a line at x).</summary>
            public void Door(bool across, float line, float at, AuthoredRoom a, AuthoredRoom b) =>
                Storey.Doors.Add(new AuthoredDoor { From = a.Id, To = b.Id, AlongU = across == w.AlongU, Line = across ? R(line) : line, At = across ? at : R(at), Width = SmallDoor, Height = planner.Clear, Leaf = true });

            /// <summary>The doorway through the shared wall.</summary>
            public void Join(float at, AuthoredRoom from, AuthoredRoom to) =>
                Storey.Doors.Add(new AuthoredDoor { From = from.Id, To = to.Id, AlongU = w.AlongU, Line = w.Line, At = at, Width = 1.2f, Height = planner.Clear, Leaf = false });
        }

        private float Clear => DoorHeight;
    }
}
