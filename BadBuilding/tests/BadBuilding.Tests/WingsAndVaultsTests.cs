using System.Numerics;
using System.Text.RegularExpressions;
using BadBuilding.Cli;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>The closed arms of odd shapes opened up, and churches vaulted into their roofs (D69).</summary>
public class WingsAndVaultsTests
{
    private static Ring R(params (float X, float Y)[] p) => new(p.Select(q => new Vector2(q.X, q.Y)).ToList());
    private static Ring Rect(float w, float d) => R((-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2));

    private static BuildingRequest Req(string style, string type, Ring outer, int? levels, ulong seed = 1) => new()
    {
        Id = $"test:wing{seed}", Seed = seed, Outer = outer, Style = style, Type = type, Levels = levels,
    };

    private static (Building B, Shell S, InteriorModel M) Make(BuildingRequest r)
    {
        var b = BuildingGenerator.Generate(r);
        var s = Shell.Of(b)!;
        var m = InteriorGenerator.Generate(s, out var why);
        Assert.True(m != null, why);
        Assert.False(m!.Report.HasErrors, string.Join("; ", m.Report.Issues.Select(i => i.Message)));
        Assert.False(InteriorGenerator.Check(s, m.Plan!).HasErrors);
        return (b, s, m);
    }

    private static float Covered(Shell s, AuthoredPlan p) =>
        p.Sections.Sum(x => (x.Box.U1 - x.Box.U0) * (x.Box.V1 - x.Box.V0)) / (Polygon.Area(s.Outer) - s.Yards.Sum(y => Polygon.Area(y)));

    private static bool OfWing(string id) => Regex.IsMatch(id, "/w[0-9]+/");

    [Fact]
    public void A_hospitals_corridor_goes_on_into_both_its_wings()
    {
        var (_, s, m) = Make(Req("plain", "hospital", R((0, 0), (37, 0), (37, 21), (29.5f, 21), (29.5f, 7.6f), (7.6f, 7.6f), (7.6f, 21), (0, 21)), 2));
        Assert.True(Covered(s, m.Plan!) > 0.98f, $"{Covered(s, m.Plan!):P0} of it");
        for (int st = 0; st < 2; st++)
        {
            var rooms = m.Rooms.Where(r => r.Storey == st && OfWing(r.Id)).ToList();
            Assert.Equal(2, rooms.Count(r => r.Kind == "corridor"));
            Assert.True(rooms.Count(r => r.Kind == "ward") >= 6);
            Assert.All(rooms.Where(r => r.Kind == "ward"), r => Assert.InRange(r.Area, 10f, 60f));
        }
    }

    [Fact]
    public void A_flats_wing_is_the_flats_own_and_no_bigger_than_it_should_be()
    {
        var (_, _, m) = Make(Req("prl_block", "apartments", R((0, 0), (30, 0), (30, 40), (18, 40), (18, 12), (0, 12)), 4));
        var wing = m.Rooms.Where(r => OfWing(r.Id) && r.Storey == 1).ToList();
        Assert.NotEmpty(wing);
        Assert.All(wing, r => Assert.NotNull(r.Flat));
        foreach (var flat in wing.GroupBy(r => r.Flat)) Assert.True(flat.Sum(r => r.Area) <= 121f, $"{flat.Key}: {flat.Sum(r => r.Area):0} m² more");
    }

    [Fact]
    public void No_plan_reaches_across_open_ground()
    {
        // the mouth of a U: a box over it has all its sides in order and the yard in its middle
        var u = R((0, 0), (24, 0), (24, 22), (16, 22), (16, 8.4f), (8.4f, 8.4f), (8.4f, 22), (0, 22));
        foreach (var (style, type) in new[] { ("plain", "hospital"), ("house", "house"), ("prl_block", "apartments"), ("office", "office"), ("civic", "school") })
            for (ulong seed = 1; seed <= 3; seed++)
            {
                var s = Shell.Of(BuildingGenerator.Generate(Req(style, type, u, 2, seed) with { Streets = [new([new(-50, 30), new(80, 30)], 4f)] }));
                if (s == null || InteriorGenerator.Plan(s, out _) is not { } p) continue;
                var f = new Frame(new(p.Frame.OriginX, p.Frame.OriginZ), new(p.Frame.UX, p.Frame.UZ), new(p.Frame.UZ, -p.Frame.UX));
                foreach (var q in p.Sections.SelectMany(x => x.Storeys).SelectMany(x => x.Rooms).SelectMany(x => x.Rects))
                    Assert.True(Polygon.Contains(u.Points, f.Plan((q.U0 + q.U1) * 0.5f, (q.V0 + q.V1) * 0.5f)), $"{style}: a room outdoors");
            }
        // and the check says so of a plan that does
        var shell = Shell.Of(BuildingGenerator.Generate(Req("plain", "hospital", u, 2)))!;
        var bad = InteriorGenerator.Plan(shell, out _)!;
        var fr = new Frame(new(bad.Frame.OriginX, bad.Frame.OriginZ), new(bad.Frame.UX, bad.Frame.UZ), new(bad.Frame.UZ, -bad.Frame.UX));
        var (a, b) = (fr.Local(new Vector2(0, 8.4f)), fr.Local(new Vector2(24, 22)));
        bad.Sections[0].Box = new PlanRect(MathF.Min(a.U, b.U), MathF.Min(a.V, b.V), MathF.Max(a.U, b.U), MathF.Max(a.V, b.V));
        Assert.Contains(InteriorGenerator.Check(shell, bad).Issues, i => i.Code == "plan.outside");
    }

    [Fact]
    public void Most_of_every_building_is_rooms()
    {
        double all = 0, used = 0;
        foreach (var e in Corpus.Build(null))
            if (Shell.Of(BuildingGenerator.Generate(e.Request)) is { } s && InteriorGenerator.Plan(s, out _) is { } p)
            {
                double area = Polygon.Area(s.Outer) - s.Yards.Sum(y => Polygon.Area(y));
                all += area;
                used += area * Covered(s, p);
                Assert.True(Covered(s, p) < 1.02f, $"{e.Id}: {Covered(s, p):P0} of its own ground");
            }
        Assert.True(used / all > 0.9, $"{used / all:P1}");
    }

    [Theory]
    [InlineData("brick", "church", 40, 21)]
    [InlineData("wood", "church", 24, 9)]
    [InlineData(null, "monastery", 34, 12.5f)]
    [InlineData(null, "chapel", 9, 6)]
    public void A_church_is_vaulted_into_its_roof_and_never_through_it(string? material, string type, float w, float d)
    {
        var (b, s, m) = Make(Req("church", type, Rect(w, d), null, 3) with { Material = material });
        Assert.NotNull(s.Roof);
        Assert.Contains("vault", m.Mesh.Groups.Keys);
        float eaves = s.Datum + s.StoreyHeight, crown = float.MinValue;
        var along = Vector2.Normalize(s.Roof!.East - s.Roof.West);
        foreach (int i in m.Mesh.Groups["vault"])
        {
            var p = m.Mesh.Positions[i];
            crown = MathF.Max(crown, p.Y);
            var rel = new Vector2(p.X, p.Z) - s.Roof.West;
            float off = MathF.Abs(rel.X * along.Y - rel.Y * along.X), roof = eaves + s.Roof.Rise * MathF.Max(0, 1 - off / s.Roof.HalfW);
            Assert.True(p.Y < roof, $"the vault is at {p.Y:0.00} where the roof is at {roof:0.00}");
        }
        Assert.True(crown > eaves + 0.5f, $"its crown is only at {crown - eaves:0.0} m over the eaves");
        // the slab that closes the roof off at the eaves has an opening under it: no triangle of it over the nave's middle
        var mid = (s.Roof.West + s.Roof.East) * 0.5f + along * (s.Roof.Tower * 0.5f);
        var roofMesh = b.Modules.Single(x => x.Type == "roof").Mesh;
        foreach (var (role, idx) in roofMesh.Groups)
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                var tri = new[] { roofMesh.Positions[idx[t]], roofMesh.Positions[idx[t + 1]], roofMesh.Positions[idx[t + 2]] };
                if (tri.Any(q => MathF.Abs(q.Y - eaves) > 0.2f)) continue;
                Assert.False(Polygon.Contains(tri.Select(q => new Vector2(q.X, q.Z)).ToList(), mid), $"{role} closes the roof off over the nave");
            }
    }

    [Fact]
    public void A_modern_church_keeps_its_flat_ceiling()
    {
        var (_, s, m) = Make(Req("church", "church", Rect(30, 16), null) with { Material = "concrete" });
        Assert.Null(s.Roof);
        Assert.DoesNotContain("vault", m.Mesh.Groups.Keys);
    }
}
