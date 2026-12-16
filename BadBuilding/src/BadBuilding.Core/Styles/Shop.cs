using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Geometry;
using BadBuilding.Model;

namespace BadBuilding.Styles;

/// <summary>
/// Free-standing shops (D64), which the plain style stood in for until now:
/// * <b>store</b>: the village or estate shop of one to three storeys: the whole ground floor of its front is glass
///   between slim piers, a glazed door in one bay, a sign band over it; plain sides, high small windows and a service
///   door at the back. With storeys over the shop, their staircase has a street door of its own at one end of the
///   front, so the rooms upstairs don't go through the shop;
/// * <b>supermarket</b>: one tall hall, glazed along the middle of its front, a deep sign band, a portal in the sign's
///   colour round the door, a loading door at the back and cooling units on the roof.
/// Who: OSM retail, commercial, supermarket and the like (and an unnamed building with a shop tag) up to three storeys,
/// after every other style has had its say: only what used to come out plain.
/// </summary>
public sealed class Shop : IStyle
{
    public const string Name = "shop";
    public string Id => Name;

    /// <summary>The part of the front that belongs to the staircase up to the storeys over the shop, and how far from the
    /// building's end its door stands (room for the staircase's wall beside it).</summary>
    private const float StairStrip = 4.0f, StairDoor = 2.3f;

    private readonly bool _super;

    public Shop(BuildingGenerator.Context c) =>
        _super = c.Request.Levels is null or 1 && c.Request.Height is null or < 9f && (c.Request.Type == "supermarket" || c.Site.Area >= 450f);

    private static bool ShopType(string? t) => t is "retail" or "commercial" or "supermarket" or "shop" or "department_store" or "mall";

    public static bool Fits(BuildingGenerator.Context c)
    {
        var r = c.Request;
        return !r.Raised && !c.Site.Small && c.Site.Depth >= 4f && c.Site.Area >= 25f && r.Holes.Count == 0
            && r.Levels is null or <= 3 && r.Height is null or < 13f
            && (ShopType(r.Type) || r.Type is null or "yes" && r.ShopOnBuilding);
    }

    public float Plinth => 0.1f;   // level with the pavement, as near as makes no difference to a trolley
    public float RoofExtra => 0.5f;

    public int InferLevels(BuildingGenerator.Context c) => _super || c.Site.Area > 300f ? 1 : c.PlanRng.Weighted<int>([(1, 3), (2, 2)]);

    public float StoreyHeight(BuildingGenerator.Context c) => _super ? 4.8f : 3.6f;

    public string InferRoof(BuildingGenerator.Context c) => _super || c.Site.Area > 250f ? "flat" : c.PlanRng.Weighted<string>([("flat", 5), ("gabled", 2), ("hipped", 1)]);

    public float RoofPitch(BuildingGenerator.Context c) => c.PlanRng.Range(18f, 30f);

    public void Materials(BuildingGenerator.Context c)
    {
        var L = c.Look;
        var m = c.Building.Materials;
        var (name, wall) = L.Weighted<(string, string)>([(("white", "e8e6df"), 3), (("cream", "e6dcc0"), 2), (("grey", "b9bab7"), 2), (("sand", "d3bf98"), 1)]);
        var sign = L.Weighted<string>([("b3272d", 3), ("1f5fa8", 3), ("2f7d43", 2), ("d9a21b", 2), ("d9622b", 1), ("444a50", 1)]);
        c.Plan = c.Plan with { Palette = $"{(_super ? "supermarket" : "store")}, {name}" };
        c.Building.Plan = c.Plan;
        m["wall"] = Kit.Mat("wall", wall, 0.9f);
        m["wall_alt"] = Kit.Mat("wall_alt", _super ? "8d9194" : wall, 0.8f);
        m["plinth"] = Kit.Mat("plinth", "6f6d68", 0.95f);
        m["reveal"] = Kit.Mat("reveal", "8a857c", 0.9f);
        m["glass"] = Kit.Mat("glass", "2a3640", 0.08f, 0.1f);
        m["shopfront"] = Kit.Mat("shopfront", "2d3b45", 0.05f, 0.1f);
        m["frame"] = Kit.Mat("frame", L.Weighted<string>([("3a3d40", 3), ("d8d8d4", 2)]), 0.5f, 0.4f);
        m["door"] = Kit.Mat("door", "5c6166", 0.6f);
        m["roller"] = Kit.Mat("roller", "a9adaf", 0.55f, 0.4f);
        m["sign"] = Kit.Mat("sign", sign, 0.55f);
        m["canopy"] = Kit.Mat("canopy", "7d8184", 0.6f, 0.3f);
        m["steps"] = Kit.Mat("steps", "8c877e", 0.95f);
        m["metal"] = Kit.Mat("metal", "9da2a5", 0.5f, 0.6f);
        m["roof"] = Kit.Mat("roof", c.Plan.RoofShape == RoofShape.Flat ? "4c4d4e" : L.Weighted<string>([("8a3b2c", 2), ("5a4a42", 1), ("3d3f40", 2)]), 0.9f);
        m["soffit"] = Kit.Mat("soffit", "6a5a48", 0.9f);
    }

    public void Build(BuildingGenerator.Context c)
    {
        var plan = c.Plan;
        var b = c.Building;
        int levels = plan.Levels.Value;
        float sh = plan.StoreyHeight, datum = plan.Datum, top = c.RoofLevel, ground = plan.GroundLow;

        // the front: the wall with the way in (mapped, or the longest one on the street); the back: the wall facing away
        float bay = _super ? 5.0f : 3.6f;
        var doors = Entrances.Place(c, _ => 1, bay).Where(d => plan.Edges[d.Edge].Ring == 0).ToList();
        int front = doors.Count > 0 ? doors[0].Edge : -1;
        int back = -1;
        if (front >= 0)
            for (int i = 0; i < plan.Edges.Count; i++)
            {
                var e = plan.Edges[i];
                if (e.Ring != 0 || i == front || e.Exposure is Exposure.Party or Exposure.Sliver || e.Length < 3f || Vector2.Dot(e.Out, plan.Edges[front].Out) > -0.7f) continue;
                if (back < 0 || e.Length > plan.Edges[back].Length) back = i;
            }
        bool stairs = front >= 0 && levels > 1 && plan.Edges[front].Length >= StairStrip + 4f;

        for (int ei = 0; ei < plan.Edges.Count; ei++)
        {
            var e = plan.Edges[ei];
            var f = Kit.Frame.Of(e);
            float len = e.Length;
            var wall = b.Add(c.Id($"wall.e{e.Ring}.{e.Index}"), "wall", ModuleTier.Primary);
            wall.Extras = new() { ["exposure"] = e.Exposure.ToString().ToLowerInvariant(), ["length"] = MathF.Round(len, 2) };
            var trim = b.Add(c.Id($"trim.e{e.Ring}.{e.Index}"), "facade_trim", ModuleTier.Secondary, wall.Id);
            Kit.Wall(wall.Mesh, "plinth", f, 0, len, ground - 0.5f, datum);
            if (e.Exposure is Exposure.Party or Exposure.Sliver || len < 1.8f) Kit.Wall(wall.Mesh, "wall", f, 0, len, datum, top);
            else if (ei == front) Front(c, e, f, wall.Mesh, trim.Mesh, doors.Where(d => d.Edge == ei).Select(d => d.U).ToList(), stairs, bay);
            else Quiet(c, e, f, wall.Mesh, trim.Mesh, ei == back, stairs);
            if (plan.RoofShape == RoofShape.Flat) Kit.Wall(wall.Mesh, "wall_alt", f, 0, len, top, top + 0.1f);
        }

        var roof = b.Add(c.Id("roof"), "roof", ModuleTier.Primary);
        if (plan.RoofShape is RoofShape.Gabled or RoofShape.Hipped or RoofShape.Pyramidal)
        {
            Roofs.Pitched(roof.Mesh, "roof", "soffit", "wall", plan, top, 0.4f * plan.Eaves);
            Kit.Slab(roof.Mesh, "soffit", c.Site.Outer, c.Site.Holes, top - 0.05f, top, sides: false);
            return;
        }
        Kit.Slab(roof.Mesh, "roof", c.Site.Outer, c.Site.Holes, top - 0.2f, top + 0.1f, sides: false);
        Kit.Parapet(roof.Mesh, "wall_alt", c.Site.Outer, top + 0.1f, top + 0.5f, 0.2f);
        if (_super) Coolers(c, top + 0.1f);
    }

    /// <summary>The shop front: glass from pier to pier, the door in the bay nearest the mapped one, the sign over it;
    /// the staircase's own door at the end farther from the shop's; windows in the storeys above.</summary>
    private void Front(BuildingGenerator.Context c, WallEdge e, Kit.Frame f, Mesh wall, Mesh trim, List<float> doorsAt, bool stairs, float bay)
    {
        var plan = c.Plan;
        float len = e.Length, sh = plan.StoreyHeight, y0 = plan.Datum, y1 = y0 + sh;
        float s0 = 0, s1 = len;   // the shop's part of the front
        if (stairs)
        {
            bool atEnd = doorsAt[0] < len * 0.5f || MathF.Abs(doorsAt[0] - len * 0.5f) < 0.6f && c.Facade.Chance(0.5);
            float a = atEnd ? len - StairStrip : 0, z = a + StairStrip, uc = atEnd ? len - StairDoor : StairDoor;
            if (atEnd) s1 = a; else s0 = z;
            Kit.WallWithOpening(wall, "wall", "reveal", "door", f, a, z, y0, y1, uc - 0.55f, uc + 0.55f, y0, y0 + 2.3f, 0.15f);
            Kit.Box(trim, "canopy", f, uc - 0.85f, uc + 0.85f, y0 + 2.42f, y0 + 2.52f, 0, 0.7f);
            c.Building.Markers.Add(new Marker(c.Id($"entrance.e{e.Ring}.{e.Index}"), "entrance", f.P(uc, y0, 0.05f), f.Out));
            Steps(c, trim, f, uc, 0.8f);
            for (int s = 1; s < plan.Levels.Value; s++) Window(wall, trim, f, a, z, uc, y0 + s * sh, sh);
        }

        int n = Math.Max(1, (int)MathF.Round((s1 - s0) / bay));
        float bw = (s1 - s0) / n;
        var doorBays = doorsAt.Select(u => Math.Clamp((int)((u - s0) / bw), 0, n - 1)).Distinct().ToList();
        // a supermarket's long front is glass round the door (two bays either side of it), wall toward its ends
        bool Glazed(int bi) => !_super || doorBays.Any(d => Math.Abs(d - bi) <= 2);
        float head = MathF.Min(sh - 0.6f, _super ? 3.2f : 2.85f);
        for (int bi = 0; bi < n; bi++)
        {
            float u0 = s0 + bi * bw, u1 = u0 + bw, uc = (u0 + u1) * 0.5f;
            if (!Glazed(bi)) { Kit.Wall(wall, "wall", f, u0, u1, y0, y1); continue; }
            // piers between the panes; thicker at the building's corners, where the side walls stand behind them
            float a = u0 + (u0 < 0.01f ? 0.45f : 0.2f), z = u1 - (u1 > len - 0.01f ? 0.45f : 0.2f);
            Kit.WallWithOpening(wall, "wall", "reveal", "shopfront", f, u0, u1, y0, y1, a, z, y0 + 0.08f, y0 + head, 0.12f);
            bool door = doorBays.Contains(bi);
            // the frames: the panes' uprights (clear of the door) and a transom at the door's head
            int panes = Math.Max(2, (int)MathF.Round((z - a) / 1.3f));
            for (int k = 1; k < panes; k++)
            {
                float u = a + (z - a) * k / panes;
                if (!door || MathF.Abs(u - uc) > 0.75f) Bar(u - 0.03f, u + 0.03f, 0.08f, head);
            }
            Bar(a, z, 2.35f, 2.42f);
            if (!door) continue;
            Bar(uc - 0.65f, uc - 0.58f, 0, 2.35f);
            Bar(uc + 0.58f, uc + 0.65f, 0, 2.35f);
            c.Building.Markers.Add(new Marker(c.Id($"shop.e{e.Ring}.{e.Index}.{bi}"), "shop_entrance", f.P(uc, y0, 0.05f), f.Out));
            Steps(c, trim, f, uc, 1.0f);
            if (_super)
            {
                // the portal: the sign's colour round the door, up past the roof's edge
                float pw = MathF.Min(bw * 0.5f, 2.6f), up = c.RoofLevel + 0.9f;
                Kit.Box(trim, "sign", f, uc - pw, uc - pw + 0.35f, y0, up, 0, 0.9f);
                Kit.Box(trim, "sign", f, uc + pw - 0.35f, uc + pw, y0, up, 0, 0.9f);
                Kit.Box(trim, "sign", f, uc - pw + 0.35f, uc + pw - 0.35f, y0 + head + 0.15f, up, 0, 0.9f);
            }
            else Kit.Box(trim, "canopy", f, u0 + 0.1f, u1 - 0.1f, y0 + head + 0.02f, y0 + head + 0.1f, 0, 0.9f);

        }
        // the sign band over the glass
        var lit = Enumerable.Range(0, n).Where(Glazed).ToList();
        float g0 = y0 + head + 0.14f, g1 = MathF.Min(y1 - 0.08f, g0 + (_super ? 1.0f : 0.55f));
        if (g1 - g0 > 0.2f) Kit.Box(trim, "sign", f, s0 + lit[0] * bw + 0.15f, s0 + (lit[^1] + 1) * bw - 0.15f, g0, g1, 0, 0.1f);

        // the storeys above: a window to each 3.2 m or so
        int w = Math.Max(1, (int)MathF.Round((s1 - s0) / 3.2f));
        float ww = (s1 - s0) / w;
        for (int s = 1; s < plan.Levels.Value; s++)
            for (int k = 0; k < w; k++) Window(wall, trim, f, s0 + k * ww, s0 + (k + 1) * ww, s0 + (k + 0.5f) * ww, y0 + s * sh, sh);

        void Bar(float u0, float u1, float b0, float b1) => Kit.Box(trim, "frame", f, u0, u1, y0 + b0, y0 + b1, -0.11f, -0.05f);
    }

    /// <summary>The sides and the back: plain wall with small high windows (a supermarket has none), the service door
    /// or loading door at the back, and windows at the back of the storeys above.</summary>
    private void Quiet(BuildingGenerator.Context c, WallEdge e, Kit.Frame f, Mesh wall, Mesh trim, bool back, bool stairs)
    {
        var plan = c.Plan;
        int levels = plan.Levels.Value;
        float len = e.Length, sh = plan.StoreyHeight, y0 = plan.Datum;
        int n = Math.Max(1, (int)MathF.Round(len / 3.6f));
        float bw = len / n;
        for (int bi = 0; bi < n; bi++)
        {
            float u0 = bi * bw, u1 = u0 + bw, uc = (u0 + u1) * 0.5f;
            if (back && bi == 0)
            {
                // goods come in here. With a staircase at the front it's only a door in the wall: the plan's ways in are
                // at the front, and two main walls would be one too many
                Kit.WallWithOpening(wall, "wall", "reveal", "door", f, u0, u1, y0, y0 + sh, uc - 0.6f, uc + 0.6f, y0, y0 + 2.3f, 0.12f);
                if (!stairs) c.Building.Markers.Add(new Marker(c.Id($"entrance.service.e{e.Ring}.{e.Index}"), "entrance", f.P(uc, y0, 0.05f), f.Out));
                Steps(c, trim, f, uc, 0.8f);
            }
            else if (back && _super && bi == 1 && bw >= 3.2f)
            {
                Kit.WallWithOpening(wall, "wall", "reveal", "roller", f, u0, u1, y0, y0 + sh, uc - 1.4f, uc + 1.4f, y0, y0 + MathF.Min(3.2f, sh - 0.5f), 0.12f);
                Kit.Box(trim, "canopy", f, uc - 1.8f, uc + 1.8f, y0 + MathF.Min(3.35f, sh - 0.35f), y0 + MathF.Min(3.5f, sh - 0.2f), 0, 1.4f);
                c.Building.Markers.Add(new Marker(c.Id($"dock.e{e.Ring}.{e.Index}"), "loading_dock", f.P(uc, y0, 0.05f), f.Out));
            }
            else if (!_super && bw >= 1.8f && (back || bi % 2 == 1) && sh >= 3f)
            {
                Kit.WallWithOpening(wall, "wall", "reveal", "glass", f, u0, u1, y0, y0 + sh, uc - 0.5f, uc + 0.5f, y0 + 1.9f, y0 + 2.6f, 0.15f);
            }
            else Kit.Wall(wall, "wall", f, u0, u1, y0, y0 + sh);
            for (int s = 1; s < levels; s++)
            {
                if (back && bw >= 1.8f) Window(wall, trim, f, u0, u1, uc, y0 + s * sh, sh);
                else Kit.Wall(wall, "wall", f, u0, u1, y0 + s * sh, y0 + (s + 1) * sh);
            }
        }
        if (_super) Kit.Box(trim, "wall_alt", f, 0, len, c.RoofLevel - 0.7f, c.RoofLevel + 0.1f, 0, 0.06f);   // a cladding band round the top
    }

    private static void Window(Mesh wall, Mesh trim, Kit.Frame f, float u0, float u1, float uc, float y0, float sh)
    {
        float hw = MathF.Min(0.75f, (u1 - u0) * 0.3f), ys = y0 + 0.9f, yh = y0 + MathF.Min(sh - 0.5f, 2.4f);
        Kit.WallWithOpening(wall, "wall", "reveal", "glass", f, u0, u1, y0, y0 + sh, uc - hw, uc + hw, ys, yh, 0.15f);
        Kit.Box(trim, "frame", f, uc - 0.03f, uc + 0.03f, ys, yh, -0.14f, -0.1f);
        Kit.Box(trim, "reveal", f, uc - hw - 0.05f, uc + hw + 0.05f, ys - 0.05f, ys, 0, 0.07f);
    }

    /// <summary>Steps up to a door where the ground has fallen away from the floor.</summary>
    private static void Steps(BuildingGenerator.Context c, Mesh trim, Kit.Frame f, float uc, float hw)
    {
        float low = c.Plan.GroundLow, rise = c.Plan.Datum - low;
        int n = Math.Clamp((int)MathF.Round(rise / 0.16f), 0, 5);
        for (int k = 0; k < n; k++)
            Kit.Box(trim, "steps", f, uc - hw, uc + hw, low - 0.2f, c.Plan.Datum - k * (rise / n), 0, MathF.Min(1.4f, 0.3f * (k + 1)));
    }

    /// <summary>A supermarket's cooling units: two or three boxes on the roof, off its middle line.</summary>
    private static void Coolers(BuildingGenerator.Context c, float y)
    {
        var r = c.Plan.RoofRect;
        var m = c.Building.Add(c.Id("coolers"), "roof_unit", ModuleTier.Secondary).Mesh;
        int n = c.Detail.Chance(0.5) ? 2 : 3;
        for (int k = 0; k < n; k++)
        {
            var p = r.At(r.HalfL * (-0.45f + 0.28f * k), r.HalfW * 0.35f);
            var half = new Vector2(1.1f, 0.8f);
            bool inside = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) }.All(q => Polygon.Contains(c.Site.Outer, p + q * (half + new Vector2(0.4f))));
            if (inside) Kit.BoxXZ(m, "metal", new Vector3(p.X - half.X, y, p.Y - half.Y), new Vector3(p.X + half.X, y + 1.2f, p.Y + half.Y));
        }
    }
}
