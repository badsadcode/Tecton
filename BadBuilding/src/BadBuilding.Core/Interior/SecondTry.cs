using BadBuilding.Validation;

namespace BadBuilding.Interior;

// D68: the second try. A building whose own plan doesn't fit (a wing too shallow, a yard in the middle, an L with a
// short arm) is planned again with the rules bent, and only then: whatever the first try plans is as it was.
// * With less room: wings from 6.5 m deep (the staircase with rooms beside it, none behind), sections from 6.9 m wide,
//   doors in walls from 3.5 m long; a building over 20 m deep is planned 13 m in (an office or a school 16) and the rest left solid. Blocks of
//   flats take the tenement's plan here: it knows shallow fronts, courtyards and the passages into them.
// * As a house: one staircase in a hall with rooms off it, in the biggest rectangle behind the door, the rooms named
//   for what the building is (a small school's are classrooms).
public static partial class InteriorGenerator
{
    private static AuthoredPlan? SecondTry(Shell s)
    {
        // (these have a plan of their own for any shape that holds a room)
        if (s.Style is "shop" or "industrial" or "farm" or "garages" or "church" or "orthodox_church" or "mosque") return null;
        bool Holds(AuthoredPlan? p) => p != null && p.Levels >= Math.Min(s.Levels, 2) && !Check(s, p).HasErrors;
        if (s.Style != "house")
        {
            var tight = new Work(s) { Second = true }.Plan();
            if (Holds(tight)) return tight;
        }
        // (not on columns: the house would fill the arcade)
        if (s.SetBacks.Count > 0 || s.Yards.Count > 0 || s.Levels > 8 || s.Type == "fire_station" || Geometry.Polygon.Area(s.Outer) > 350f) return null;
        var house = new Work(s) { Second = true, AsHouse = true }.Plan();
        return Holds(house) ? Work.Recast(s, house!) : null;
    }

    private sealed partial class Work
    {
        /// <summary>Planning with the rules bent (D68).</summary>
        public bool Second { get; init; }
        public bool AsHouse { get; init; }

        // the least a section may be, and the most: the first try's, and the second's
        private float LeastDepth => Second ? 6.5f : 8.5f;
        private float LeastWidth => Second ? 6.9f : 8f;
        private float LeastWall => Second ? 3.5f : 6f;

        /// <summary>The street rooms' least depth in a tenement's plan: a shallow front leaves what the yard rooms need.</summary>
        private float FrontLeast(float depth) => Second ? Math.Clamp(depth - YardMin, 3.2f, FrontMin) : FrontMin;

        /// <summary>A house's rooms named for what the building is.</summary>
        public static AuthoredPlan Recast(Shell s, AuthoredPlan p)
        {
            bool work = s.Style is "office" || s.Type is "office" or "townhall" or "government" or "public" or "civic" or "university" or "college" or "commercial" or "police" or "library" or "museum" or "service" or "courthouse";
            var names = s.Type switch
            {
                "kindergarten" => new Dictionary<string, string> { ["living"] = "playroom", ["bedroom"] = "playroom", ["bathroom"] = "toilet" },
                "hospital" or "clinic" => new() { ["living"] = "ward", ["bedroom"] = "ward", ["kitchen"] = "office", ["bathroom"] = "toilet" },
                _ when s.Style == "civic" => new() { ["living"] = "classroom", ["bedroom"] = "classroom", ["kitchen"] = "office", ["bathroom"] = "toilet" },
                _ when work => new() { ["living"] = "meeting", ["bedroom"] = "office", ["bathroom"] = "toilet" },
                _ => new(),
            };
            if (names.Count == 0) return p;
            foreach (var sto in p.Sections.SelectMany(x => x.Storeys))
            {
                var count = new Dictionary<string, int>();
                var ids = new Dictionary<string, string>();
                foreach (var r in sto.Rooms)
                {
                    string kind = names.GetValueOrDefault(r.Kind, r.Kind);
                    int n = count.GetValueOrDefault(kind);
                    count[kind] = n + 1;
                    string id = $"{r.Id[..(r.Id.LastIndexOf('/') + 1)]}{kind}{n}";
                    ids[r.Id] = id;
                    (r.Id, r.Kind) = (id, kind);
                }
                foreach (var d in sto.Doors) (d.From, d.To) = (ids.GetValueOrDefault(d.From, d.From), ids.GetValueOrDefault(d.To, d.To));
                foreach (var e in p.Sections.SelectMany(x => x.Entrances)) if (ids.TryGetValue(e.Room, out var to)) e.Room = to;
            }
            return p;
        }
    }
}
