using System.Numerics;
using BadBuilding.Model;

namespace BadBuilding.Cli;

/// <summary>
/// The safety net's buildings (D56): a fixed set of requests the way games send them, for the golden fingerprints
/// (tests: every building's exterior and interior, so any change to any building shows) and the benchmark
/// (<c>badbuilding bench</c>). Three parts:
/// <list type="bullet">
/// <item>the real Warsaw footprints with their neighbours and streets (samples/warsaw.json) and the synthetic shapes;</item>
/// <item>game-like requests as Baltic Drive's adapter makes them: footprints of every kind, OSM types and facts,
/// neighbours for party walls, a street, the ground's slope, district seeds; each picks its own style;</item>
/// <item>every style forced on four footprints, so each style's code is covered whatever the choosing does.</item>
/// </list>
/// Made from its own small random numbers (SplitMix64), never BadBuilding's, so the set itself can't move when the
/// generator changes. Coordinates are rounded to the millimetre. Change the set only on purpose: every fingerprint
/// is tied to it (bump <see cref="Version"/>).
/// </summary>
public static class Corpus
{
    /// <summary>The set's version: a different set is a different golden file.</summary>
    public const int Version = 1;

    public sealed record Entry(string Id, string Kind, BuildingRequest Request);

    public static List<Entry> Build(string? samplesPath)
    {
        var list = new List<Entry>();
        foreach (var s in Samples.Load(samplesPath))
            list.Add(new Entry(s.Request.Id, s.Synthetic ? $"synthetic {s.Case}" : $"warsaw {s.Case}", s.Request));
        list.AddRange(GameLike(240));
        list.AddRange(Forced());
        // ids must be unique: the samples have a few footprints twice (two seeds of one case)
        var seen = new Dictionary<string, int>();
        var res = new List<Entry>();
        foreach (var e in list)
        {
            int n = seen.GetValueOrDefault(e.Id);
            seen[e.Id] = n + 1;
            res.Add(n == 0 ? e : e with { Id = $"{e.Id}#{n}" });
        }
        return res;
    }

    /// <summary>A tiny, fixed random number generator (SplitMix64): the set never depends on anyone else's.</summary>
    private sealed class Dice(ulong seed)
    {
        private ulong _s = seed;
        public ulong Next()
        {
            ulong z = _s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        public int Int(int lo, int hi) => lo + (int)(Next() % (ulong)(hi - lo + 1));
        public float Float(float lo, float hi) => MathF.Round((lo + (hi - lo) * (float)((Next() >> 11) * (1.0 / (1UL << 53)))) * 100f) / 100f;
        public bool Chance(int percent) => Int(1, 100) <= percent;
        public T Pick<T>(IReadOnlyList<T> xs) => xs[Int(0, xs.Count - 1)];
    }

    private static float Mm(double v) => (float)(Math.Round(v * 1000.0) / 1000.0);
    private static Ring R(IEnumerable<(double X, double Z)> pts) => new(pts.Select(p => new Vector2(Mm(p.X), Mm(p.Z))).ToList());

    /// <summary>Footprint shapes, around the origin, front (the street side) at +z.</summary>
    private static (Ring Outer, List<Ring> Holes, string Shape) Footprint(Dice d, string shape)
    {
        float w = d.Float(8, 40), dp = d.Float(8, 16);
        List<Ring> none = [];
        switch (shape)
        {
            case "rect": return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2, dp / 2)]), none, shape);
            case "slab":
                w = d.Float(40, 90); dp = d.Float(10, 13);
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2, dp / 2)]), none, shape);
            case "house":
                w = d.Float(7, 13); dp = d.Float(7, 11);
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2, dp / 2)]), none, shape);
            case "small":
                w = d.Float(2.5f, 6); dp = d.Float(2.5f, 6);
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2, dp / 2)]), none, shape);
            case "l":
            {
                float c = MathF.Min(w, dp) * 0.5f;
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2 + c, dp / 2), (-w / 2 + c, -dp / 2 + c), (-w / 2, -dp / 2 + c)]), none, shape);
            }
            case "u":
            {
                w = d.Float(24, 40); dp = d.Float(16, 24);
                float arm = d.Float(7, 9);
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (w / 2 - arm, dp / 2), (w / 2 - arm, -dp / 2 + arm), (-w / 2 + arm, -dp / 2 + arm), (-w / 2 + arm, dp / 2), (-w / 2, dp / 2)]), none, shape);
            }
            case "courtyard":
            {
                w = d.Float(24, 34); dp = d.Float(26, 34);
                float side = d.Float(5, 8), front = d.Float(11, 14), back = d.Float(5, 8);
                var hole = R([(-w / 2 + side, -dp / 2 + back), (-w / 2 + side, dp / 2 - front), (w / 2 - side, dp / 2 - front), (w / 2 - side, -dp / 2 + back)]);
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2, dp / 2)]), [hole], shape);
            }
            case "skewed":
            {
                double a = d.Float(-0.6f, 0.6f), cs = Math.Cos(a), sn = Math.Sin(a);
                return (R(new[] { (-w / 2.0, -dp / 2.0), (w / 2.0, -dp / 2.0), (w / 2.0, dp / 2.0), (-w / 2.0, dp / 2.0) }
                    .Select(p => (p.Item1 * cs - p.Item2 * sn, p.Item1 * sn + p.Item2 * cs))), none, shape);
            }
            case "wedge":
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2 + d.Float(1, 5)), (w / 2, dp / 2), (-w / 2, dp / 2)]), none, shape);
            case "thin":
                w = d.Float(20, 40); dp = d.Float(2.5f, 4);
                return (R([(-w / 2, -dp / 2), (w / 2, -dp / 2), (w / 2, dp / 2), (-w / 2, dp / 2)]), none, shape);
            default: throw new ArgumentException(shape);
        }
    }

    /// <summary>The things a game says about a building (OSM's type and tags, as Baltic Drive's adapter passes them).</summary>
    private sealed record Facts(string? Type, string[] Shapes, int?[] Levels, int?[] Years, string?[] Roofs, string? Religion = null,
        string? Denomination = null, string? Architecture = null, string? Material = null, bool ShopOnBuilding = false);

    private static readonly Facts[] Kinds =
    [
        new("yes", ["rect", "skewed", "wedge", "l", "small"], [null, 1, 2, 4, 5], [null, 1930, 1975], [null, "flat"]),
        new("apartments", ["slab", "rect", "l", "u"], [null, 4, 5, 11], [null, 1965, 1978, 2012], [null, "flat"]),
        new("apartments", ["rect", "courtyard", "l"], [4, 5], [1900, 1910, 1935], [null, "flat"]),
        new("apartments", ["rect", "slab"], [5, 7], [1952, 1955], [null], Architecture: null),
        new("residential", ["rect", "courtyard"], [4, 5], [null, 1905], [null]),
        new("house", ["house", "l", "skewed"], [null, 1, 2, 3], [null, 1930, 1975, 2005], [null, "gabled", "hipped", "flat"]),
        new("detached", ["house"], [null, 2], [null, 1990], [null, "gabled"]),
        new("commercial", ["rect", "slab", "skewed"], [null, 3, 8, 14], [null, 1998, 2015], [null, "flat"], ShopOnBuilding: true),
        new("retail", ["rect", "small"], [null, 1, 2], [null], [null, "flat"]),
        new("office", ["rect", "slab"], [null, 6, 12, 25], [null, 1972, 2008], [null, "flat"]),
        new("industrial", ["rect", "slab", "l"], [null, 1, 2], [null, 1960], [null, "flat", "gabled"]),
        new("warehouse", ["slab", "rect"], [null, 1], [null], [null]),
        new("garage", ["small"], [null, 1], [null], [null]),
        new("garages", ["thin"], [null, 1], [null], [null]),
        new("barn", ["house", "rect"], [null, 1], [null], [null, "gabled"]),
        new("farm_auxiliary", ["house"], [null], [null], [null]),
        new("school", ["l", "rect", "u"], [null, 2, 3], [null, 1965, 1999], [null, "flat"]),
        new("kindergarten", ["rect", "l"], [null, 1, 2], [null], [null]),
        new("hospital", ["slab", "u"], [null, 5], [null], [null]),
        new("townhall", ["rect"], [null, 3], [null, 1890], [null]),
        new("church", ["rect", "l"], [null], [null, 1880, 1985], [null], Religion: "christian"),
        new("church", ["rect"], [null], [null], [null], Religion: "christian", Denomination: "orthodox", Material: null),
        new("mosque", ["rect"], [null], [null], [null], Religion: "muslim"),
        new("apartments", ["slab", "rect"], [null, 5, 11], [1975], [null], Architecture: "brutalist"),
    ];

    /// <summary>Requests as a game sends them, each choosing its own style.</summary>
    private static IEnumerable<Entry> GameLike(int count)
    {
        var d = new Dice(0xBADB1D0001UL);
        for (int i = 0; i < count; i++)
        {
            var f = Kinds[i % Kinds.Length];
            var shape = d.Pick(f.Shapes);
            var (outer, holes, _) = Footprint(d, shape);
            var pts = outer.Points;
            float x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), z0 = pts.Min(p => p.Y), z1 = pts.Max(p => p.Y);
            // neighbours for party walls: a frontage (none, one side or both)
            var neighbours = new List<Ring>();
            int row = shape is "rect" or "courtyard" or "slab" ? d.Int(0, 2) : 0;
            if (row >= 1) neighbours.Add(R([(x0 - 15, z0), (x0, z0), (x0, z1), (x0 - 15, z1)]) with { Top = d.Float(6, 20) });
            if (row >= 2) neighbours.Add(R([(x1, z0), (x1 + 15, z0), (x1 + 15, z1), (x1, z1)]) with { Top = d.Float(6, 20) });
            // a street along the front, most of the time
            var streets = d.Chance(85) ? new List<StreetLine> { new([new(Mm(x0 - 40), Mm(z1 + 8)), new(Mm(x1 + 40), Mm(z1 + 8))], d.Pick(new[] { 3f, 4f, 6f })) } : [];
            // the ground under every corner: flat, or sloping across
            float slope = d.Chance(30) ? d.Float(-0.08f, 0.08f) : 0f, g0 = d.Float(80, 120);
            var ground = pts.Select(p => Mm(g0 + slope * p.X)).ToList();
            string id = $"game:{i:000}";
            var req = new BuildingRequest
            {
                Id = id,
                Seed = d.Next(),
                Outer = outer,
                Holes = holes,
                Type = f.Type,
                Levels = d.Pick(f.Levels),
                StartYear = d.Pick(f.Years),
                Roof = d.Pick(f.Roofs),
                Religion = f.Religion,
                Denomination = f.Denomination,
                Architecture = f.Architecture,
                Material = f.Material,
                ShopOnBuilding = f.ShopOnBuilding && d.Chance(50),
                Heritage = d.Chance(8),
                Preset = d.Chance(6) ? "podlasie" : d.Chance(4) ? "brutalist" : null,
                Neighbours = neighbours,
                Streets = streets,
                Ground = ground,
                StageSeeds = new Dictionary<string, ulong> { ["district"] = (ulong)d.Int(0, 3) + 1000 },
                Decay = d.Chance(10) ? d.Float(0.2f, 0.9f) : 0f,
            };
            yield return new Entry(id, $"game {f.Type}/{shape}", req);
        }
    }

    /// <summary>Every style on four footprints, so each style's code is in the fingerprints.</summary>
    private static IEnumerable<Entry> Forced()
    {
        string[] styles = ["prl_block", "kamienica", "industrial", "office", "house", "farm", "garages", "civic", "apartments",
            "socrealism", "brutalism", "orthodox_church", "mosque", "church", "plain", "shop"];   // (new styles at the end: the ones before keep their dice)
        var d = new Dice(0xBADB1D0002UL);
        foreach (var style in styles)
            foreach (var shape in new[] { "rect", "l", "house", "slab" })
            {
                var (outer, holes, _) = Footprint(d, shape);
                var pts = outer.Points;
                float x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), z1 = pts.Max(p => p.Y);
                string id = $"forced:{style}/{shape}";
                yield return new Entry(id, $"forced {style}/{shape}", new BuildingRequest
                {
                    Id = id, Seed = d.Next(), Outer = outer, Holes = holes, Style = style, FromOsm = false,
                    Streets = [new([new(Mm(x0 - 40), Mm(z1 + 8)), new(Mm(x1 + 40), Mm(z1 + 8))], 4f)],
                });
            }
    }
}
