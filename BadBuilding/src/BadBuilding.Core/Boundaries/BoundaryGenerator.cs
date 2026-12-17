using System.Globalization;
using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Model;
using BadBuilding.Export;
using BadBuilding.Validation;

namespace BadBuilding.Boundaries;

/// <summary>A gap in a fence, <paramref name="At"/> metres along its path (to the gap's middle), <paramref name="Width"/>
/// wide: a <c>gate</c> (one leaf, two over 2.4 m), a <c>wicket</c> (a person's gate) or an <c>opening</c> (nothing in it).</summary>
public sealed record Gate(float At, float Width, string Kind = "gate");

/// <summary>What a fence or a wall is to be (D70): its line, plan points in metres in its own space; its style; its
/// height when the author or the map says; the ground under each point (empty: flat at 0); its gates.</summary>
public sealed record BoundaryRequest
{
    public string Id { get; init; } = "fence";
    public Guid? AssetId { get; init; }
    public required ulong Seed { get; init; }
    public required IReadOnlyList<Vector2> Path { get; init; }
    /// <summary>The path goes round: its last point joins its first (a fenced yard).</summary>
    public bool Closed { get; init; }
    /// <summary>One of <see cref="BoundaryGenerator.Styles"/>.</summary>
    public string Style { get; init; } = "chain_link";
    public float? Height { get; init; }
    public IReadOnlyList<float> Ground { get; init; } = [];
    public IReadOnlyList<Gate> Gates { get; init; } = [];
    /// <summary>0 kept .. 1 falling down: posts leaning, pickets, bars and panels missing, rust.</summary>
    public float Decay { get; init; }
    public bool FromOsm { get; init; }
}

/// <summary>
/// Fences and walls (D70; Tecton's concept §6): the Polish mix, each built as it is put up.
/// * <b>wooden_picket</b>, sztachety: square posts, two rails, pointed pickets with gaps; follows the slope.
/// * <b>wooden_boards</b>: posts and close vertical boards, a solid screen 1.8 m high; follows the slope.
/// * <b>chain_link</b>, siatka: thin metal posts, a top rail, the mesh (role <c>mesh</c>, see-through); follows the slope.
/// * <b>metal_railing</b>: posts, two rails and upright bars, often on a low concrete base; follows the slope.
/// * <b>concrete_panel</b>, the PRL panel fence: grooved posts every 2 m, stacked panels; stepped on a slope.
/// * <b>brick_wall</b> and <b>plaster_wall</b>: a wall on a footing, piers every 4 m, a coping; stepped on a slope.
/// Gates hang between stronger posts, as parts of their own (type <c>gate</c>) with what a game needs to swing them.
/// </summary>
public static class BoundaryGenerator
{
    public static readonly IReadOnlyList<string> Styles = ["wooden_picket", "wooden_boards", "chain_link", "metal_railing", "concrete_panel", "brick_wall", "plaster_wall"];

    private sealed record Look(float Height, float Spacing, float Post, bool Stepped, float Thick);

    private static Look LookOf(string style) => style switch
    {
        "wooden_picket" => new(1.2f, 2.4f, 0.1f, false, 0.04f),
        "wooden_boards" => new(1.8f, 2.4f, 0.12f, false, 0.03f),
        "metal_railing" => new(1.4f, 2.5f, 0.07f, false, 0.03f),
        "concrete_panel" => new(2.0f, 2.0f, 0.16f, true, 0.06f),
        "brick_wall" => new(1.8f, 4.0f, 0.38f, true, 0.25f),
        "plaster_wall" => new(2.0f, 4.0f, 0.36f, true, 0.24f),
        _ => new(1.5f, 2.8f, 0.05f, false, 0.01f),
    };

    /// <summary>A fence or a wall as a building's parts (so it is exported as one, D14): its posts and panels, its gates,
    /// the bare mass that doubles as its collision shape, markers at its gates.</summary>
    public static Building Generate(BoundaryRequest r)
    {
        using var _ = new InvariantText();
        string style = Styles.Contains(r.Style) ? r.Style : "chain_link";
        var path = r.Path.ToList();
        var b = new Building
        {
            Request = new BuildingRequest
            {
                Id = r.Id, AssetId = r.AssetId, Seed = r.Seed, Outer = new Ring(path), Type = "fence", FromOsm = r.FromOsm,
                Ground = r.Ground, Decay = r.Decay, Style = style,
            },
        };
        if (!Styles.Contains(r.Style)) b.Report.Add(Severity.Warn, "fence.style", $"no fence style '{r.Style}': chain link", "chain_link");
        if (r.Closed && path.Count > 2) path.Add(path[0]);
        float total = 0;
        for (int i = 0; i + 1 < path.Count; i++) total += Vector2.Distance(path[i], path[i + 1]);
        if (path.Count < 2 || total < 0.3f) { b.Report.Add(Severity.Error, "fence.path", "a fence needs a line of two points or more, 0.3 m long at least.", "nothing"); return b; }

        var look = LookOf(style);
        float h = Math.Clamp(r.Height ?? look.Height, 0.4f, 4f);
        var rng = Rng.Stream(r.Seed, "fence");
        var ground = Ground(r, path, total);
        var m = b.Materials;
        Materials(m, style, rng, r.Decay);
        m["mass"] = Kit.Mat("mass", "8c877e", 0.9f);
        var pivot = Noor.Pivot(b);   // (where the export puts the origin: the gates' hinges are measured from it)
        var body = b.Add($"{r.Id}/fence", "fence", ModuleTier.Primary);
        var detail = b.Add($"{r.Id}/fence.detail", "fence_detail", ModuleTier.Secondary, body.Id, lods: 0b001);
        var far = b.Add($"{r.Id}/fence.far", "fence_far", ModuleTier.Secondary, body.Id, lods: 0b010);   // what stands in for the detail at a distance
        var mass = b.Add($"{r.Id}/mass", "mass", ModuleTier.Primary, lods: 0b100);

        // the gaps: each gate's span along the path, clear of the ends and of each other
        var gates = r.Gates.Where(g => g.Width >= 0.6f && g.At - g.Width * 0.5f > 0.1f && g.At + g.Width * 0.5f < total - 0.1f)
            .OrderBy(g => g.At).Aggregate(new List<Gate>(), (acc, g) => { if (acc.Count == 0 || g.At - g.Width * 0.5f > acc[^1].At + acc[^1].Width * 0.5f + 0.3f) acc.Add(g); return acc; });
        bool InGap(float s) => gates.Any(g => s > g.At - g.Width * 0.5f + 1e-3f && s < g.At + g.Width * 0.5f - 1e-3f);

        // where the posts stand: every corner, every gate's two sides, and evenly between at most a spacing apart
        var stops = new SortedSet<float> { 0, total };
        float run = 0;
        for (int i = 1; i + 1 < path.Count; i++) { run += Vector2.Distance(path[i - 1], path[i]); stops.Add(run); }
        foreach (var g in gates) { stops.Add(g.At - g.Width * 0.5f); stops.Add(g.At + g.Width * 0.5f); }
        var posts = new List<float>();
        var marks = stops.ToList();
        for (int k = 0; k + 1 < marks.Count; k++)
        {
            float a = marks[k], z = marks[k + 1];
            posts.Add(a);
            if (InGap((a + z) * 0.5f)) continue;
            int n = Math.Max(1, (int)MathF.Ceiling((z - a) / look.Spacing - 0.05f));
            for (int j = 1; j < n; j++) posts.Add(a + (z - a) * j / n);
        }
        posts.Add(total);

        Vector2 At(float s, out Vector2 dir)
        {
            float acc = 0;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                float len = Vector2.Distance(path[i], path[i + 1]);
                if (s <= acc + len || i + 2 == path.Count)
                {
                    dir = len > 1e-4f ? (path[i + 1] - path[i]) / len : Vector2.UnitX;
                    return path[i] + dir * Math.Clamp(s - acc, 0, len);
                }
                acc += len;
            }
            dir = Vector2.UnitX;
            return path[^1];
        }

        // the panels between posts, then the posts over them
        for (int k = 0; k + 1 < posts.Count; k++)
        {
            float s0 = posts[k], s1 = posts[k + 1];
            if (s1 - s0 < 0.05f || InGap((s0 + s1) * 0.5f)) continue;
            // (a panel doesn't turn a corner: posts stand at every corner)
            var p0 = At(s0 + 1e-3f, out var d);
            var p1 = p0 + d * (s1 - s0);
            float g0 = ground(s0), g1 = ground(s1);
            if (r.Decay > 0 && rng.Chance(r.Decay * 0.25)) continue;   // a section gone
            Panel(body.Mesh, detail.Mesh, far.Mesh, mass.Mesh, style, look, rng, r.Decay, p0, p1, g0, g1, h, look.Post * 0.5f);
        }
        for (int k = 0; k < posts.Count; k++)
        {
            float s = posts[k];
            var p = At(s, out var d);
            bool byGate = gates.Any(g => MathF.Abs(s - (g.At - g.Width * 0.5f)) < 0.01f || MathF.Abs(s - (g.At + g.Width * 0.5f)) < 0.01f);
            float lean = r.Decay > 0 && rng.Chance(r.Decay * 0.5) ? rng.Range(-0.12f, 0.12f) * r.Decay : 0;
            Post(body.Mesh, mass.Mesh, style, look, p, d, ground(s), h, byGate, lean);
        }

        // the gates
        int gi = 0;
        foreach (var g in gates)
        {
            if (g.Kind == "opening") continue;
            var p0 = At(g.At - g.Width * 0.5f + 1e-3f, out var d);
            float s0 = g.At - g.Width * 0.5f, s1 = g.At + g.Width * 0.5f;
            float gy = MathF.Max(ground(s0), ground(s1));
            var module = b.Add($"{r.Id}/gate.{gi}", "gate", ModuleTier.Secondary, body.Id);
            float leafH = MathF.Min(h, style is "brick_wall" or "plaster_wall" or "concrete_panel" ? h - 0.1f : h), inset = look.Post * 0.5f + 0.02f;
            int leaves = g.Width > 2.4f && g.Kind == "gate" ? 2 : 1;
            float lw = (g.Width - 2 * inset) / leaves;
            var hinges = new List<object>();
            for (int l = 0; l < leaves; l++)
            {
                float a = inset + l * lw;
                Leaf(module.Mesh, style, p0 + d * a, d, lw - 0.02f, gy + 0.06f, gy + leafH - 0.06f);
                // which end hangs on its post, and which way (into the yard, the left of the path)
                var hinge = l == 0 ? p0 + d * a : p0 + d * (a + lw);
                hinges.Add(new Dictionary<string, object>
                {
                    ["hinge"] = new[] { R(hinge.X - pivot.X), R(gy - pivot.Y), R(hinge.Y - pivot.Z) }, ["axis"] = new[] { 0f, 1f, 0f },
                    ["shut_direction"] = new[] { R(l == 0 ? d.X : -d.X), 0f, R(l == 0 ? d.Y : -d.Y) },
                    ["width"] = R(lw), ["height"] = R(leafH),
                });
            }
            module.Extras = new() { ["gate"] = new Dictionary<string, object> { ["kind"] = g.Kind, ["width"] = R(g.Width), ["leaves"] = hinges } };
            var mid = p0 + d * (g.Width * 0.5f);
            var outward = new Vector2(d.Y, -d.X);
            b.Markers.Add(new Marker($"{r.Id}/{(g.Kind == "wicket" ? "wicket" : "gate")}.{gi}", g.Kind == "wicket" ? "wicket" : "gate", new Vector3(mid.X, gy, mid.Y), new Vector3(outward.X, 0, outward.Y), new Vector2(g.Width, leafH)));
            gi++;
        }
        b.Report.Metrics["length"] = MathF.Round(total, 2);
        b.Report.Metrics["posts"] = posts.Count;
        b.Report.Metrics["gates"] = gates.Count;
        return b;
    }

    private static float R(float v) => MathF.Round(v, 3) + 0f;

    /// <summary>The ground along the path, metres from its start: between the given heights, flat at 0 without.</summary>
    private static Func<float, float> Ground(BoundaryRequest r, List<Vector2> path, float total)
    {
        if (r.Ground.Count < r.Path.Count) return _ => 0;
        var hs = r.Ground.Take(r.Path.Count).ToList();
        if (r.Closed && path.Count > r.Path.Count) hs.Add(hs[0]);
        var at = new List<float> { 0 };
        for (int i = 0; i + 1 < path.Count; i++) at.Add(at[^1] + Vector2.Distance(path[i], path[i + 1]));
        return s =>
        {
            for (int i = 0; i + 1 < at.Count; i++)
                if (s <= at[i + 1] || i + 2 == at.Count)
                    return at[i + 1] - at[i] < 1e-4f ? hs[i] : hs[i] + (hs[i + 1] - hs[i]) * Math.Clamp((s - at[i]) / (at[i + 1] - at[i]), 0, 1);
            return hs[^1];
        };
    }

    private static void Materials(Dictionary<string, MaterialDef> m, string style, Rng rng, float decay)
    {
        string Rust(string hex) => decay > 0.3f ? "7a4a32" : hex;
        switch (style)
        {
            case "wooden_picket" or "wooden_boards":
                string wood = rng.Pick(new[] { "8a6a48", "6e5038", "a38a62", "4f4a3e", "3f5b3a", "7a4a32" });
                m["post"] = Kit.Mat("post", wood, 0.9f);
                m["rail"] = Kit.Mat("rail", wood, 0.9f);
                m["picket"] = Kit.Mat("picket", wood, 0.9f);
                m["gate"] = Kit.Mat("gate", wood, 0.85f);
                m["metal"] = Kit.Mat("metal", "3a3d40", 0.5f, 0.6f);
                break;
            case "chain_link":
                m["post"] = Kit.Mat("post", Rust(rng.Pick(new[] { "6f7a6f", "8a8f8c", "3f5b3a" })), 0.5f, 0.6f);
                m["rail"] = m["post"] with { Role = "rail" };
                m["mesh"] = Kit.Mat("mesh", decay > 0.3f ? "6e5a46" : "9aa3a6", 0.5f, 0.6f, 0.45f);
                m["wire"] = m["mesh"] with { Role = "wire", Alpha = 1f };
                m["gate"] = m["post"] with { Role = "gate" };
                m["concrete"] = Kit.Mat("concrete", "a8a59d", 0.95f);
                break;
            case "metal_railing":
                m["post"] = Kit.Mat("post", Rust(rng.Pick(new[] { "2b2d30", "3f5b3a", "5a5e62", "3e4f6a" })), 0.45f, 0.6f);
                m["rail"] = m["post"] with { Role = "rail" };
                m["bar"] = m["post"] with { Role = "bar" };
                m["gate"] = m["post"] with { Role = "gate" };
                m["concrete"] = Kit.Mat("concrete", "a8a59d", 0.95f);
                break;
            case "concrete_panel":
                m["concrete"] = Kit.Mat("concrete", rng.Pick(new[] { "a8a59d", "9a978e", "b5b1a6" }), 0.95f);
                m["post"] = m["concrete"] with { Role = "post" };
                m["gate"] = Kit.Mat("gate", rng.Pick(new[] { "3f5b3a", "2b2d30", "5a5e62" }), 0.5f, 0.5f);
                break;
            default:
                bool brick = style == "brick_wall";
                m["wall"] = Kit.Mat("wall", brick ? rng.Pick(new[] { "8a4532", "7a3d2e", "94553a" }) : rng.Pick(new[] { "d9d2c2", "c9c0a8", "b8b2a4" }), 0.9f);
                if (brick) m["brick"] = m["wall"] with { Role = "brick" };
                m["coping"] = Kit.Mat("coping", "8c877e", 0.9f);
                m["gate"] = Kit.Mat("gate", rng.Pick(new[] { "2b2d30", "3f5b3a", "4a3a2c" }), 0.5f, 0.5f);
                break;
        }
    }

    /// <summary>A frame along a stretch: u along it from p0, w across it (its left, as you walk the path, is +w).</summary>
    private static Kit.Frame Along(Vector2 p0, Vector2 d) => new(new Vector3(p0.X, 0, p0.Y), new Vector3(d.X, 0, d.Y), new Vector3(-d.Y, 0, d.X));

    /// <summary>A box along a stretch whose bottom and top run from (u0: y0b, y0t) to (u1: y1b, y1t): follows a slope.</summary>
    private static void Sloped(Mesh m, string role, Kit.Frame f, float u0, float u1, float y0b, float y0t, float y1b, float y1t, float w0, float w1)
    {
        Vector3 P(float u, float y, float w) => f.P(u, y, w);
        m.AddQuad(role, P(u0, y0b, w1), P(u1, y1b, w1), P(u1, y1t, w1), P(u0, y0t, w1), f.Out);
        m.AddQuad(role, P(u1, y1b, w0), P(u0, y0b, w0), P(u0, y0t, w0), P(u1, y1t, w0), -f.Out);
        m.AddQuad(role, P(u0, y0t, w0), P(u0, y0t, w1), P(u1, y1t, w1), P(u1, y1t, w0), Vector3.UnitY);
        m.AddQuad(role, P(u0, y0b, w0), P(u1, y1b, w0), P(u1, y1b, w1), P(u0, y0b, w1), -Vector3.UnitY);
        m.AddQuad(role, P(u0, y0b, w0), P(u0, y0b, w1), P(u0, y0t, w1), P(u0, y0t, w0), -f.U);
        m.AddQuad(role, P(u1, y1b, w1), P(u1, y1b, w0), P(u1, y1t, w0), P(u1, y1t, w1), f.U);
    }

    private static void Panel(Mesh m, Mesh detail, Mesh far, Mesh mass, string style, Look look, Rng rng, float decay, Vector2 p0, Vector2 p1, float g0, float g1, float h, float half)
    {
        var d = Vector2.Normalize(p1 - p0);
        var f = Along(p0, d);
        float len = Vector2.Distance(p0, p1), a = half, z = len - half;
        if (z - a < 0.02f) return;
        float G(float u) => g0 + (g1 - g0) * u / len;
        if (look.Stepped)
        {
            // stepped: level, from below the lower end's ground to the higher end's height
            float lo = MathF.Min(g0, g1) - 0.15f, top = MathF.Max(g0, g1) + h;
            if (style == "concrete_panel")
            {
                int rows = Math.Max(1, (int)MathF.Round(h / 0.5f));
                float rh = (top - lo - 0.05f) / rows;
                for (int k = 0; k < rows; k++)
                {
                    if (decay > 0 && k == rows - 1 && rng.Chance(decay * 0.4)) break;   // the top panel fallen out
                    Kit.Box(m, "concrete", f, a, z, lo + k * rh + 0.02f, lo + (k + 1) * rh, -0.03f, 0.03f);
                    // the panel's pattern: a raised border
                    Kit.Box(detail, "concrete", f, a + 0.08f, z - 0.08f, lo + k * rh + 0.1f, lo + (k + 1) * rh - 0.08f, 0.03f, 0.045f);
                }
            }
            else
            {
                Kit.Box(m, "wall", f, a, z, lo - 0.1f, top, -look.Thick * 0.5f, look.Thick * 0.5f);
                Kit.Box(m, "coping", f, a, z, top, top + 0.08f, -look.Thick * 0.5f - 0.04f, look.Thick * 0.5f + 0.04f);
            }
            Kit.Box(mass, "mass", f, a, z, lo, top, -MathF.Max(0.05f, look.Thick * 0.5f), MathF.Max(0.05f, look.Thick * 0.5f));
            return;
        }
        // following the slope
        float y0 = G(a), y1 = G(z);
        Sloped(mass, "mass", f, a, z, y0, y0 + h, y1, y1 + h, -0.05f, 0.05f);
        switch (style)
        {
            case "wooden_picket":
            {
                foreach (float r in new[] { 0.25f, h - 0.3f })
                    Sloped(m, "rail", f, a, z, y0 + r, y0 + r + 0.08f, y1 + r, y1 + r + 0.08f, -0.05f, -0.01f);
                const float pw = 0.08f, gap = 0.06f;
                for (float u = a + 0.04f; u + pw <= z - 0.02f; u += pw + gap)
                {
                    if (decay > 0 && rng.Chance(decay * 0.3)) continue;
                    float yb = G(u) + 0.08f, yt = G(u) + h - 0.06f;
                    Kit.Box(detail, "picket", f, u, u + pw, yb, yt, -0.01f, 0.012f);
                    detail.AddPolygon("picket", [f.P(u, yt, 0.012f), f.P(u + pw, yt, 0.012f), f.P(u + pw * 0.5f, yt + 0.07f, 0.012f)], f.Out);
                    detail.AddPolygon("picket", [f.P(u + pw, yt, -0.01f), f.P(u, yt, -0.01f), f.P(u + pw * 0.5f, yt + 0.07f, -0.01f)], -f.Out);
                }
                // the far view: the pickets as one board
                Sloped(far, "picket", f, a, z, y0 + 0.1f, y0 + h - 0.05f, y1 + 0.1f, y1 + h - 0.05f, -0.002f, 0.002f);
                break;
            }
            case "wooden_boards":
                foreach (float r in new[] { 0.3f, h - 0.35f })
                    Sloped(m, "rail", f, a, z, y0 + r, y0 + r + 0.1f, y1 + r, y1 + r + 0.1f, -0.06f, -0.015f);
                Sloped(m, "picket", f, a, z, y0 + 0.05f, y0 + h, y1 + 0.05f, y1 + h, -0.015f, 0.015f);
                // the boards' joints
                for (float u = a + 0.15f; u < z - 0.05f; u += 0.15f)
                    Kit.Box(detail, "rail", f, u - 0.004f, u + 0.004f, G(u) + 0.08f, G(u) + h - 0.03f, 0.015f, 0.018f);
                break;
            case "metal_railing":
            {
                Sloped(m, "concrete", f, a - half, z + half, y0 - 0.2f, y0 + 0.25f, y1 - 0.2f, y1 + 0.25f, -0.1f, 0.1f);   // the base
                foreach (float r in new[] { 0.35f, h - 0.08f })
                    Sloped(m, "rail", f, a, z, y0 + r, y0 + r + 0.04f, y1 + r, y1 + r + 0.04f, -0.02f, 0.02f);
                for (float u = a + 0.08f; u < z - 0.04f; u += 0.13f)
                {
                    if (decay > 0 && rng.Chance(decay * 0.2)) continue;
                    Kit.Box(detail, "bar", f, u - 0.01f, u + 0.01f, G(u) + 0.25f, G(u) + h, -0.01f, 0.01f);
                }
                Sloped(far, "bar", f, a, z, y0 + 0.4f, y0 + h - 0.1f, y1 + 0.4f, y1 + h - 0.1f, -0.002f, 0.002f);   // the far view
                break;
            }
            default:   // chain link
                Sloped(m, "rail", f, a, z, y0 + h - 0.04f, y0 + h, y1 + h - 0.04f, y1 + h, -0.02f, 0.02f);
                // the mesh, both sides (a single see-through sheet), sagging where the fence is old
                float sag = decay * 0.2f;
                // close up, the wires themselves; far off, a see-through sheet (role mesh: a game may texture it)
                Lattice(detail, f, a, z, G, 0.05f, h - 0.1f, sag, 0.12f);
                Vector3[] sheet = [f.P(a, y0 + 0.05f, 0), f.P(z, y1 + 0.05f, 0), f.P(z, y1 + h - 0.05f, 0), f.P((a + z) * 0.5f, (y0 + y1) * 0.5f + h - 0.05f - sag, 0), f.P(a, y0 + h - 0.05f, 0)];
                far.AddPolygon("mesh", sheet, f.Out);
                far.AddPolygon("mesh", sheet.Reverse().ToArray(), -f.Out);
                break;
        }
    }

    private static void Post(Mesh m, Mesh mass, string style, Look look, Vector2 p, Vector2 d, float g, float h, bool byGate, float lean)
    {
        float s = look.Post * (byGate && look.Post < 0.2f ? 1.4f : 1f), top = g + h + (style is "brick_wall" or "plaster_wall" ? 0.15f : style == "wooden_picket" ? 0.05f : 0);
        var f = Along(p - d * (s * 0.5f), d);
        string role = style is "brick_wall" or "plaster_wall" ? "wall" : "post";
        if (lean == 0) Kit.Box(m, role, f, 0, s, g - 0.3f, top, -s * 0.5f, s * 0.5f);
        else Sloped(m, role, new Kit.Frame(f.Origin, f.Out, -f.U), -s * 0.5f, s * 0.5f, g - 0.3f, top + lean * 3f, g - 0.3f, top - lean * 3f, 0, s);   // (a crude lean: the top higher one side)
        if (style is "brick_wall" or "plaster_wall") Kit.Box(m, "coping", f, -0.04f, s + 0.04f, top, top + 0.1f, -s * 0.5f - 0.04f, s * 0.5f + 0.04f);
        if (style == "concrete_panel") Kit.Box(m, "post", f, -0.02f, s + 0.02f, top, top + 0.06f, -s * 0.5f - 0.02f, s * 0.5f + 0.02f);
        Kit.Box(mass, "mass", f, 0, s, g - 0.3f, top, -s * 0.5f, s * 0.5f);
    }

    /// <summary>Chain-link wire: two sets of diagonals <paramref name="step"/> apart between u0 and u1, from
    /// <paramref name="lift"/> over the ground to that plus <paramref name="height"/> (less the sag mid-span), each wire a
    /// thin strip seen from both sides.</summary>
    private static void Lattice(Mesh m, Kit.Frame f, float u0, float u1, Func<float, float> ground, float lift, float height, float sag, float step)
    {
        const float half = 0.006f;
        float mid = (u0 + u1) * 0.5f, span = MathF.Max(0.01f, (u1 - u0) * 0.5f);
        float Top(float u) => height - sag * (1 - MathF.Abs(u - mid) / span);
        Vector3 P(float u, float v, float w) => f.P(u, ground(u) + lift + v, w);
        for (int dir = -1; dir <= 1; dir += 2)
            for (float c = -height; c < u1 - u0 + height; c += step)
            {
                // a wire across [u0 + c, u0 + c + height], rising (dir 1) or falling, clipped to the panel
                float s0 = MathF.Max(u0, u0 + c), s1 = MathF.Min(u1, u0 + c + height);
                if (s1 - s0 < 0.02f) continue;
                float V(float u) => dir > 0 ? u - (u0 + c) : height - (u - (u0 + c));
                // shorten the ends that would rise over the sagging top
                float va = Math.Clamp(V(s0), 0, Top(s0)), vb = Math.Clamp(V(s1), 0, Top(s1));
                Vector3 A = P(s0, va, 0), B = P(s1, vb, 0);
                var up = Vector3.UnitY * half;
                m.AddQuad("wire", A - up, B - up, B + up, A + up, f.Out);
                m.AddQuad("wire", B - up, A - up, A + up, B + up, -f.Out);
            }
    }

    /// <summary>A gate's leaf, shut: a frame and the style's infill.</summary>
    private static void Leaf(Mesh m, string style, Vector2 p0, Vector2 d, float w, float y0, float y1)
    {
        var f = Along(p0, d);
        const float t = 0.04f;
        Kit.Box(m, "gate", f, 0, t, y0, y1, -0.025f, 0.025f);
        Kit.Box(m, "gate", f, w - t, w, y0, y1, -0.025f, 0.025f);
        Kit.Box(m, "gate", f, 0, w, y0, y0 + t, -0.025f, 0.025f);
        Kit.Box(m, "gate", f, 0, w, y1 - t, y1, -0.025f, 0.025f);
        switch (style)
        {
            case "wooden_picket" or "wooden_boards":
                for (float u = 0.06f; u < w - 0.08f; u += style == "wooden_picket" ? 0.14f : 0.12f)
                    Kit.Box(m, "gate", f, u, u + (style == "wooden_picket" ? 0.08f : 0.115f), y0 + t, y1 - t, -0.012f, 0.012f);
                break;
            case "chain_link":
                Lattice(m, f, t, w - t, _ => y0, t, y1 - y0 - 2 * t, 0, 0.12f);
                break;
            default:
                for (float u = 0.12f; u < w - 0.05f; u += 0.12f) Kit.Box(m, "gate", f, u - 0.01f, u + 0.01f, y0 + t, y1 - t, -0.01f, 0.01f);
                Kit.Box(m, "gate", f, 0, w, (y0 + y1) * 0.5f - 0.02f, (y0 + y1) * 0.5f + 0.02f, -0.02f, 0.02f);
                break;
        }
    }
}
