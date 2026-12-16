using System.Numerics;
using BadBuilding.Interior;

namespace Tecton.Procedural;

/// <summary>
/// Edits of a drawn floor plan (DECISIONS T29), on BadBuilding's own plan (<see cref="AuthoredPlan"/>, its D48), in the
/// interior's frame (u along the entrance wall, v into the building). Each returns null when it did its job, else why
/// not; the plan is changed in place, so callers edit a copy. Whether the result can be built is BadBuilding's call
/// (<see cref="InteriorGenerator.Check"/>): these only keep the plan tidy (rooms meeting on wall lines, doorways
/// pointing at the right rooms).
/// </summary>
public static class PlanEdits
{
    private const float Eps = 1e-3f, OuterT = 0.3f;

    /// <summary>A room, its storey and its section.</summary>
    public static (AuthoredSection Section, AuthoredStorey Storey, AuthoredRoom Room)? Find(AuthoredPlan p, string id)
    {
        foreach (var sec in p.Sections)
            foreach (var st in sec.Storeys)
                if (st.Rooms.FirstOrDefault(r => r.Id == id) is { } r) return (sec, st, r);
        return null;
    }

    /// <summary>Every section's storeys with this number (a doorway through to the next section, BadBuilding D54, is
    /// kept in one of them and joins rooms of both).</summary>
    private static IEnumerable<AuthoredStorey> Storeys(AuthoredPlan p, int storey) =>
        p.Sections.SelectMany(s => s.Storeys).Where(s => s.Storey == storey);

    /// <summary>The longest stretch of wall two rooms share: the wall's line (u = line when it runs along v, v = line
    /// when it runs along u), its extent along the line, and which side room b is on (+1: the higher side).</summary>
    public static (bool AlongU, float Line, float From, float To, int BSide)? SharedWall(AuthoredRoom a, AuthoredRoom b)
    {
        (bool, float, float, float, int)? best = null;
        var bestLen = 0f;
        foreach (var qa in a.Rects)
            foreach (var qb in b.Rects)
            {
                void Try(bool alongU, float line, float lo, float hi, int side)
                {
                    if (hi - lo > bestLen + Eps) { bestLen = hi - lo; best = (alongU, line, lo, hi, side); }
                }
                // a wall along v at u = line
                if (MathF.Abs(qa.U1 - qb.U0) < Eps) Try(false, qa.U1, MathF.Max(qa.V0, qb.V0), MathF.Min(qa.V1, qb.V1), +1);
                if (MathF.Abs(qa.U0 - qb.U1) < Eps) Try(false, qa.U0, MathF.Max(qa.V0, qb.V0), MathF.Min(qa.V1, qb.V1), -1);
                // a wall along u at v = line
                if (MathF.Abs(qa.V1 - qb.V0) < Eps) Try(true, qa.V1, MathF.Max(qa.U0, qb.U0), MathF.Min(qa.U1, qb.U1), +1);
                if (MathF.Abs(qa.V0 - qb.V1) < Eps) Try(true, qa.V0, MathF.Max(qa.U0, qb.U0), MathF.Min(qa.U1, qb.U1), -1);
            }
        return best;
    }

    /// <summary>Moves the wall between rooms a and b by <paramref name="intoB"/> metres towards b (b gets smaller; a
    /// negative distance makes a smaller). The whole straight wall moves, with every room along it, its doorways and a
    /// flight of stairs standing against it.</summary>
    public static string? MoveWall(AuthoredPlan p, string a, string b, float intoB)
    {
        if (Find(p, a) is not { } fa || Find(p, b) is not { } fb) return "no such room";
        if (fa.Storey.Storey != fb.Storey.Storey) return "the two rooms are on different storeys";
        if (!ReferenceEquals(fa.Storey, fb.Storey)) return "the two rooms are in different parts of the building, two outer walls apart";
        if (SharedWall(fa.Room, fb.Room) is not { } w) return "the two rooms don't share a wall";
        var d = intoB * w.BSide;
        var line = w.Line;
        // the outer walls stay where the facade is
        var box = fa.Section.Box;
        if (w.AlongU ? MathF.Abs(line - (box.V0 + OuterT)) < Eps || MathF.Abs(line - (box.V1 - OuterT)) < Eps
                     : MathF.Abs(line - (box.U0 + OuterT)) < Eps || MathF.Abs(line - (box.U1 - OuterT)) < Eps)
            return "that's an outer wall";
        MoveLine(fa.Storey, w.AlongU, line, w.From, w.To, d);
        // a house's flight against this wall goes with it, and so does the wall it stands against on every storey
        foreach (var s in fa.Section.Stairs)
            if (s.Kind == "straight" && s.Flight is { } fl && !w.AlongU && (MathF.Abs(fl.U0 - line) < Eps || MathF.Abs(fl.U1 - line) < Eps)
                && fl.V1 > w.From && fl.V0 < w.To)
            {
                fl.U0 += d; fl.U1 += d;
                foreach (var other in fa.Section.Storeys.Where(x => !ReferenceEquals(x, fa.Storey)))
                    MoveLine(other, false, line, fl.V0, fl.V1, d);
            }
        return null;
    }

    /// <summary>Moves the straight run of wall on a line that takes in the stretch [from, to]: every room edge on the
    /// line touching that run (a T-junction's far side too, so rooms stay rectangles) and the doorways in it.</summary>
    private static void MoveLine(AuthoredStorey st, bool alongU, float line, float from, float to, float d)
    {
        var edges = new List<(PlanRect R, bool Low)>();   // Low: the rect's U0/V0 edge is on the line
        foreach (var r in st.Rooms)
            foreach (var q in r.Rects)
            {
                if (alongU ? MathF.Abs(q.V0 - line) < Eps : MathF.Abs(q.U0 - line) < Eps) edges.Add((q, true));
                if (alongU ? MathF.Abs(q.V1 - line) < Eps : MathF.Abs(q.U1 - line) < Eps) edges.Add((q, false));
            }
        (float Lo, float Hi) Span((PlanRect R, bool) e) => alongU ? (e.R.U0, e.R.U1) : (e.R.V0, e.R.V1);
        float lo = from, hi = to;
        var moving = new List<(PlanRect R, bool Low)>();
        bool grew;
        do
        {
            grew = false;
            foreach (var e in edges.Except(moving).ToList())
            {
                var (s0, s1) = Span(e);
                if (s1 < lo - Eps || s0 > hi + Eps) continue;
                moving.Add(e);
                lo = MathF.Min(lo, s0); hi = MathF.Max(hi, s1);
                grew = true;
            }
        } while (grew);
        if (moving.Count == 0) return;
        foreach (var (q, low) in moving)
        {
            if (alongU) { if (low) q.V0 += d; else q.V1 += d; }
            else { if (low) q.U0 += d; else q.U1 += d; }
        }
        foreach (var door in st.Doors)
        {
            if (door.AlongU == alongU && MathF.Abs(door.Line - line) < Eps && door.At > lo - Eps && door.At < hi + Eps) door.Line += d;
            // a doorway in a wall that meets this one, close enough that the move would reach it: it keeps its distance
            // from the corner, or the moved wall would cut into it
            else if (door.AlongU != alongU && door.Line > lo - Eps && door.Line < hi + Eps && MathF.Abs(door.At - line) < door.Width / 2 + MathF.Abs(d) + 0.15f) door.At += d;
        }
    }

    /// <summary>
    /// Moves a staircase (the <paramref name="index"/>th of all the plan's stairs) by <paramref name="by"/> in the frame
    /// (u, v). A house's flight moves anywhere in its room, on every storey at once (the well above goes with it), and
    /// keeps a wall at one side: it snaps sideways to the nearer wall of its room (within half a metre) and its closed
    /// side goes against it. A block's or tenement's staircase (a core from the front wall) slides along u only; its
    /// side walls move with it on every storey, with the rooms and doorways along them.
    /// </summary>
    public static string? MoveStairs(AuthoredPlan p, int index, Vector2 by)
    {
        var all = p.Sections.SelectMany(sec => sec.Stairs.Select(st => (sec, st))).ToList();
        if (index < 0 || index >= all.Count) return "no such staircase";
        var (section, stair) = all[index];
        if (stair.Kind == "straight" && stair.Flight is { } fl)
        {
            fl.U0 += by.X; fl.U1 += by.X; fl.V0 += by.Y; fl.V1 += by.Y;
            return FitFlight(section, stair, 0.5f, slide: false);
        }
        if (stair.Kind != "dogleg") return "that staircase can't be moved";
        // along the section's front: the plan's u, or its v in a courtyard wing turned a quarter (D53), where U is a v
        bool odd = (section.Turn & 1) == 1;
        var du = odd ? by.Y : by.X;
        if (MathF.Abs(du) < 1e-4f) return null;
        var c = section.Core(stair);
        float left = odd ? c.V0 : c.U0, right = odd ? c.V1 : c.U1, a0 = odd ? c.U0 : c.V0, a1 = odd ? c.U1 : c.V1;
        // both side walls on every storey, the far one first so the walls don't meet on the way
        foreach (var st in section.Storeys)
            foreach (var line in du > 0 ? new[] { right, left } : [left, right])
                MoveLine(st, odd, line, a0, a1, du);
        stair.U += du;
        return null;
    }

    /// <summary>
    /// Fits a house's flight into the room it stands in (on the ground floor): its closed side against the nearer wall
    /// across the climb (within <paramref name="within"/>; BadBuilding builds flights against a wall, D45), and with
    /// <paramref name="slide"/> along the climb too, to stay inside the room.
    /// </summary>
    private static string? FitFlight(AuthoredSection section, AuthoredStair stair, float within, bool slide)
    {
        var fl = stair.Flight!;
        var mid = new Vector2((fl.U0 + fl.U1) / 2, (fl.V0 + fl.V1) / 2);
        var room = section.Storeys.OrderBy(s => s.Storey).First().Rooms.FirstOrDefault(r => r.Rects.Any(q => mid.X > q.U0 && mid.X < q.U1 && mid.Y > q.V0 && mid.Y < q.V1));
        if (room == null) return "the flight has to stand in a room";
        // the room's extent around the flight: its rectangles that the flight's middle line crosses
        var q0 = room.Rects.First(q => mid.X > q.U0 && mid.X < q.U1 && mid.Y > q.V0 && mid.Y < q.V1);
        bool au = stair.AlongU;
        if (slide)
        {
            float lo = au ? fl.U0 : fl.V0, hi = au ? fl.U1 : fl.V1;
            // the room along the climb: the union of its rectangles on the flight's line
            float rlo = room.Rects.Where(q => au ? mid.Y > q.V0 && mid.Y < q.V1 : mid.X > q.U0 && mid.X < q.U1).Min(q => au ? q.U0 : q.V0);
            float rhi = room.Rects.Where(q => au ? mid.Y > q.V0 && mid.Y < q.V1 : mid.X > q.U0 && mid.X < q.U1).Max(q => au ? q.U1 : q.V1);
            if (hi - lo > rhi - rlo) return $"the flight is {hi - lo:0.0} m long and the room only {rhi - rlo:0.0} m that way: merge it with the room beside it first";
            var push = lo < rlo ? rlo - lo : hi > rhi ? rhi - hi : 0;
            if (au) { fl.U0 += push; fl.U1 += push; } else { fl.V0 += push; fl.V1 += push; }
        }
        // across the climb: the nearer wall of the room's rectangle it stands in
        float toLow = au ? fl.V0 - q0.V0 : fl.U0 - q0.U0, toHigh = au ? q0.V1 - fl.V1 : q0.U1 - fl.U1;
        if (MathF.Min(MathF.Abs(toLow), MathF.Abs(toHigh)) > within) return "a house's flight stands against a wall: move it nearer one side of the room";
        var shift = MathF.Abs(toLow) <= MathF.Abs(toHigh) ? -toLow : toHigh;
        if (au) { fl.V0 += shift; fl.V1 += shift; } else { fl.U0 += shift; fl.U1 += shift; }
        stair.WallAtU0 = MathF.Abs(toLow) <= MathF.Abs(toHigh);
        return null;
    }

    /// <summary>
    /// Turns a house's flight a quarter (T36, BadBuilding's D51) about its middle: up v, along u, down v, along -u, and
    /// round again. It then slides to stay in its room and goes against the nearer wall across its new climb. A flight
    /// is about four metres long, so a quarter turn wants a big room (merge the hall with a room first).
    /// </summary>
    public static string? QuarterTurn(AuthoredPlan p, int index)
    {
        var all = p.Sections.SelectMany(sec => sec.Stairs.Select(st => (sec, st))).ToList();
        if (index < 0 || index >= all.Count) return "no such staircase";
        var (section, stair) = all[index];
        if (stair.Kind != "straight" || stair.Flight is not { } fl) return "a block's staircase starts at the street door: it can't be turned";
        float len = stair.AlongU ? fl.U1 - fl.U0 : fl.V1 - fl.V0, wide = stair.AlongU ? fl.V1 - fl.V0 : fl.U1 - fl.U0;
        var mid = new Vector2((fl.U0 + fl.U1) / 2, (fl.V0 + fl.V1) / 2);
        // +v -> +u -> -v -> -u -> +v
        (stair.AlongU, stair.Reverse) = (stair.AlongU, stair.Reverse) switch
        {
            (false, false) => (true, false),
            (true, false) => (false, true),
            (false, true) => (true, true),
            _ => (false, false),
        };
        float hu = (stair.AlongU ? len : wide) / 2, hv = (stair.AlongU ? wide : len) / 2;
        (fl.U0, fl.U1, fl.V0, fl.V1) = (mid.X - hu, mid.X + hu, mid.Y - hv, mid.Y + hv);
        return FitFlight(section, stair, float.MaxValue, slide: true);
    }

    /// <summary>Turns a house's flight round (T35, BadBuilding's D50): it climbs the other way, from the same place.
    /// A block's staircase can't be: its landing is at the street door.</summary>
    public static string? TurnStairs(AuthoredPlan p, int index)
    {
        var all = p.Sections.SelectMany(sec => sec.Stairs).ToList();
        if (index < 0 || index >= all.Count) return "no such staircase";
        var stair = all[index];
        if (stair.Kind != "straight") return "a block's staircase starts at the street door: it can't be turned round";
        stair.Reverse = !stair.Reverse;
        return null;
    }

    /// <summary>Splits a room in two with a new wall across its biggest rectangle at <paramref name="at"/> (0..1 of
    /// the way along it), the wall running along u when <paramref name="alongU"/>; the new room (same kind) gets the
    /// far part and a doorway to the old one, and the old room's doorways go to whichever part they open into.
    /// <paramref name="ways"/>: where the building's doors are in the frame, by id (a way in goes with its part).</summary>
    public static string? Split(AuthoredPlan p, string id, bool alongU, float at, IReadOnlyDictionary<string, Vector2>? ways, out string newId)
    {
        newId = "";
        if (Find(p, id) is not { } f) return "no such room";
        var room = f.Room;
        if (room.Kind == "stair") return "a staircase can't be split";
        var q = room.Rects.OrderByDescending(r => (r.U1 - r.U0) * (r.V1 - r.V0)).First();
        var line = alongU ? q.V0 + (q.V1 - q.V0) * at : q.U0 + (q.U1 - q.U0) * at;
        line = MathF.Round(line / 0.05f) * 0.05f;   // walls on a 5 cm grid, like dragged ones
        // not through a doorway in the room's walls: slide to the nearer side of any it would cut (then the room
        // must still be big enough each side, which the check below says)
        var blocked = Storeys(p, f.Storey.Storey).SelectMany(s => s.Doors).Where(d => (d.From == id || d.To == id) && d.AlongU != alongU)
            .Select(d => (Lo: d.At - d.Width / 2 - 0.15f, Hi: d.At + d.Width / 2 + 0.15f)).ToList();
        for (var tries = 0; tries < 4 && blocked.FirstOrDefault(x => line > x.Lo && line < x.Hi) is { Hi: > 0 } cut; tries++)
        {
            line = MathF.Round((line - cut.Lo < cut.Hi - line ? cut.Lo : cut.Hi) / 0.05f) * 0.05f;
        }
        if (alongU ? line - q.V0 < 0.6f || q.V1 - line < 0.6f : line - q.U0 < 0.6f || q.U1 - line < 0.6f) return "the room is too small to split there";
        var n = 1;
        while (p.Sections.SelectMany(s => s.Storeys).SelectMany(s => s.Rooms).Any(r => r.Id == $"{id}+{n}")) n++;
        var part = new AuthoredRoom { Id = $"{id}+{n}", Kind = room.Kind, Flat = room.Flat };
        // the far side of the line, from every rectangle of the room
        foreach (var r in room.Rects.ToList())
        {
            float lo = alongU ? r.V0 : r.U0, hi = alongU ? r.V1 : r.U1;
            if (lo >= line - Eps) { room.Rects.Remove(r); part.Rects.Add(r); }
            else if (hi > line + Eps && ReferenceEquals(r, q))
            {
                part.Rects.Add(alongU ? new PlanRect(r.U0, line, r.U1, r.V1) : new PlanRect(line, r.V0, r.U1, r.V1));
                if (alongU) r.V1 = line; else r.U1 = line;
            }
        }
        f.Storey.Rooms.Add(part);
        Repoint(p, f.Storey.Storey, room, part);
        foreach (var e in f.Section.Entrances.Where(e => e.Room == id))
            if (ways?.GetValueOrDefault(e.Door) is { } door && Inside(part, JustInside(f.Section, door))) e.Room = part.Id;
        newId = part.Id;
        return AddDoor(p, id, part.Id, null);
    }

    /// <summary>Just inside a way in on the section's front wall (in its own frame: a wing's front is the yard wall, D53).</summary>
    private static Vector2 JustInside(AuthoredSection sec, Vector2 door)
    {
        var (u, _) = sec.ToLocal(door.X, door.Y);
        var (pu, pv) = sec.ToPlan(u, sec.ToLocal(sec.Box).V0 + OuterT + 0.3f);
        return new Vector2(pu, pv);
    }

    /// <summary>Makes two rooms one: the second's rectangles join the first, the doorways between them go, its other
    /// doorways (and a way in) move to the first.</summary>
    public static string? Merge(AuthoredPlan p, string a, string b)
    {
        if (Find(p, a) is not { } fa || Find(p, b) is not { } fb) return "no such room";
        if (!ReferenceEquals(fa.Storey, fb.Storey)) return "the two rooms are on different storeys";
        if (fa.Room.Kind == "stair" || fb.Room.Kind == "stair") return "a staircase can't be merged";
        if (SharedWall(fa.Room, fb.Room) is null) return "the two rooms aren't next to each other";
        fa.Room.Rects.AddRange(fb.Room.Rects);
        Coalesce(fa.Room);
        fa.Storey.Rooms.Remove(fb.Room);
        fa.Storey.Doors.RemoveAll(d => d.From == a && d.To == b || d.From == b && d.To == a);
        foreach (var d in Storeys(p, fa.Storey.Storey).SelectMany(s => s.Doors))
        {
            if (d.From == b) d.From = a;
            if (d.To == b) d.To = a;
        }
        foreach (var e in fa.Section.Entrances.Where(e => e.Room == b)) e.Room = a;
        return null;
    }

    /// <summary>A room's rectangles that together make one rectangle become it (two sharing a whole side, again and
    /// again): a merged room reads as the one room it is (BadBuilding wants a flight inside one rectangle, D45).</summary>
    private static void Coalesce(AuthoredRoom room)
    {
        for (var joined = true; joined;)
        {
            joined = false;
            for (var i = 0; i < room.Rects.Count && !joined; i++)
                for (var j = 0; j < room.Rects.Count && !joined; j++)
                {
                    if (i == j) continue;
                    PlanRect a = room.Rects[i], b = room.Rects[j];
                    bool sideBySide = MathF.Abs(a.U1 - b.U0) < Eps && MathF.Abs(a.V0 - b.V0) < Eps && MathF.Abs(a.V1 - b.V1) < Eps;
                    bool oneAbove = MathF.Abs(a.V1 - b.V0) < Eps && MathF.Abs(a.U0 - b.U0) < Eps && MathF.Abs(a.U1 - b.U1) < Eps;
                    if (!sideBySide && !oneAbove) continue;
                    room.Rects[i] = new PlanRect(a.U0, a.V0, sideBySide ? b.U1 : a.U1, oneAbove ? b.V1 : a.V1);
                    room.Rects.RemoveAt(j);
                    joined = true;
                }
        }
    }

    /// <summary>A doorway between two rooms on the wall they share, nearest <paramref name="near"/> along it (else in
    /// the middle): 1.3 m wide where it fits, 1.1 m (the least, D11) where it doesn't.</summary>
    public static string? AddDoor(AuthoredPlan p, string a, string b, float? near)
    {
        if (Find(p, a) is not { } fa || Find(p, b) is not { } fb) return "no such room";
        if (fa.Storey.Storey != fb.Storey.Storey) return "the two rooms are on different storeys";
        if (!ReferenceEquals(fa.Storey, fb.Storey)) return "the two rooms are in different parts of the building, two outer walls apart";
        if (SharedWall(fa.Room, fb.Room) is not { } w) return "the two rooms don't share a wall";
        var len = w.To - w.From;
        var width = len >= InteriorGenerator.DoorWidth + 0.3f ? InteriorGenerator.DoorWidth : InteriorGenerator.SmallDoor;
        if (len < width + 0.2f) return $"their wall is only {len:0.00} m long: a doorway needs {InteriorGenerator.SmallDoor + 0.2f:0.0} m";
        var mid = Math.Clamp(near ?? (w.From + w.To) / 2, w.From + width / 2 + 0.1f, w.To - width / 2 - 0.1f);
        fa.Storey.Doors.Add(new AuthoredDoor { From = a, To = b, AlongU = w.AlongU, Line = w.Line, At = MathF.Round(mid / 0.05f) * 0.05f, Width = width });
        return null;
    }

    /// <summary>Takes away the doorway between two rooms (the one nearest <paramref name="near"/> along its wall when
    /// there are several).</summary>
    public static string? RemoveDoor(AuthoredPlan p, string a, string b, float? near = null)
    {
        if (Find(p, a) is not { } fa) return "no such room";
        var doors = Storeys(p, fa.Storey.Storey).SelectMany(s => s.Doors.Select(d => (s, d))).Where(x => x.d.From == a && x.d.To == b || x.d.From == b && x.d.To == a).ToList();
        if (doors.Count == 0) return "there's no doorway between those rooms";
        var (owner, door) = near is { } n ? doors.MinBy(x => MathF.Abs(x.d.At - n)) : doors[0];
        owner.Doors.Remove(door);
        return null;
    }

    /// <summary>The doorway between two rooms nearest a point in the frame (u, v), or null.</summary>
    public static AuthoredDoor? FindDoor(AuthoredPlan p, string a, string b, Vector2? near)
    {
        if (Find(p, a) is not { } fa) return null;
        var doors = Storeys(p, fa.Storey.Storey).SelectMany(s => s.Doors).Where(d => d.From == a && d.To == b || d.From == b && d.To == a).ToList();
        return near is { } n ? doors.MinBy(d => MathF.Abs((d.AlongU ? n.X : n.Y) - d.At) + MathF.Abs((d.AlongU ? n.Y : n.X) - d.Line)) : doors.FirstOrDefault();
    }

    /// <summary>A door leaf in a doorway, or an open doorway without one (T30).</summary>
    public static string? SetLeaf(AuthoredPlan p, string a, string b, Vector2? near, bool leaf)
    {
        if (FindDoor(p, a, b, near) is not { } d) return "there's no doorway between those rooms";
        d.Leaf = leaf;
        return null;
    }

    /// <summary>The leaf swings into the other room (BadBuilding swings it into the doorway's second room, so the two
    /// swap places; the hinge stays at the same end).</summary>
    public static string? SwapSwing(AuthoredPlan p, string a, string b, Vector2? near)
    {
        if (FindDoor(p, a, b, near) is not { } d) return "there's no doorway between those rooms";
        if (!d.Leaf) return "that doorway has no door leaf";
        (d.From, d.To) = (d.To, d.From);
        return null;
    }

    /// <summary>A split room's doorways: each goes to the part whose side of its wall it is on.</summary>
    private static void Repoint(AuthoredPlan p, int storey, AuthoredRoom room, AuthoredRoom part)
    {
        foreach (var d in Storeys(p, storey).SelectMany(s => s.Doors))
        {
            var mine = d.From == room.Id ? 0 : d.To == room.Id ? 1 : -1;
            if (mine < 0) continue;
            // both sides of the doorway's wall: the one that isn't the other room is ours (a doorway through to the
            // next section has an outer wall's thickness to each side of its line)
            bool Ours(float o)
            {
                Vector2 a = d.AlongU ? new(d.At, d.Line - o) : new(d.Line - o, d.At);
                Vector2 b = d.AlongU ? new(d.At, d.Line + o) : new(d.Line + o, d.At);
                return Inside(part, a) || Inside(part, b);
            }
            if (!Ours(0.12f) && !Ours(OuterT + 0.12f)) continue;
            if (mine == 0) d.From = part.Id; else d.To = part.Id;
        }
    }

    private static bool Inside(AuthoredRoom r, Vector2 uv) => r.Rects.Any(q => uv.X > q.U0 && uv.X < q.U1 && uv.Y > q.V0 && uv.Y < q.V1);
}
