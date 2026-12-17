using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Tecton.Model;
using Tecton.Operations;

namespace Tecton.Geo;

/// <summary>An area in latitude and longitude.</summary>
public readonly record struct GeoBox(double MinLat, double MinLon, double MaxLat, double MaxLon)
{
    public (double Lat, double Lon) Centre => ((MinLat + MaxLat) / 2, (MinLon + MaxLon) / 2);
    public bool Contains(double lat, double lon) => lat >= MinLat && lat <= MaxLat && lon >= MinLon && lon <= MaxLon;

    /// <summary>A square of about <paramref name="radius"/> metres around a point.</summary>
    public static GeoBox Around(double lat, double lon, double radius)
    {
        double dLat = radius / 111_320.0, dLon = radius / (111_320.0 * Math.Cos(lat * Math.PI / 180));
        return new GeoBox(lat - dLat, lon - dLon, lat + dLat, lon + dLon);
    }

    public string ToBbox() => string.Create(CultureInfo.InvariantCulture, $"{MinLon:0.#######},{MinLat:0.#######},{MaxLon:0.#######},{MaxLat:0.#######}");

    public static GeoBox ParseBbox(string s)
    {
        var a = s.Split(',').Select(x => double.Parse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        if (a.Length != 4 || a[0] >= a[2] || a[1] >= a[3]) throw new FormatException($"'{s}' is not minlon,minlat,maxlon,maxlat");
        return new GeoBox(a[1], a[0], a[3], a[2]);
    }
}

public sealed record OsmImportOptions
{
    /// <summary>The site's name; default from the area.</summary>
    public string? Name { get; init; }
    /// <summary>Only features whose centre is inside; default the data's own bounds.</summary>
    public GeoBox? Area { get; init; }
    /// <summary>A PROJ string for a project that has no projection yet; default a local transverse Mercator.</summary>
    public string? Projection { get; init; }
    public bool Streets { get; init; } = true;
    /// <summary>Fences and walls from barrier ways, with their gates (T57); like streets, only into a new site.</summary>
    public bool Fences { get; init; } = true;
    /// <summary>Import into this existing site instead of a new one (a refresh adding new buildings).</summary>
    public string? IntoSite { get; init; }
    /// <summary>Features to leave out ("way/123"): already in the project.</summary>
    public IReadOnlySet<string>? Skip { get; init; }
}

public sealed record OsmImportReport(string SiteId, int Buildings, int Parts, int Streets, List<string> Skipped, string Projection)
{
    /// <summary>Fences and walls (T57).</summary>
    public int Fences { get; init; }
}

/// <summary>
/// Turns OpenStreetMap data into a site of buildings (concept §10, DECISIONS T17):
/// <list type="bullet">
/// <item>buildings (ways and multipolygon relations) with their tags as facts and their OSM identity kept;</item>
/// <item>building:part features grouped under the outline they belong to (the outline itself isn't built: the
/// parts are the building, as every OSM 3D renderer does);</item>
/// <item>entrance=* nodes on an outline as doors;</item>
/// <item>streets as context, so facades face them (T18).</item>
/// </list>
/// Everything lands in project space through the project's projection, which is set on the first import.
/// </summary>
public static class OsmImport
{
    public const string Attribution = "Map data © OpenStreetMap contributors, ODbL 1.0";

    private static readonly Dictionary<string, float> StreetWidths = new(StringComparer.Ordinal)
    {
        ["motorway"] = 12, ["trunk"] = 10, ["primary"] = 8, ["secondary"] = 7, ["tertiary"] = 6, ["unclassified"] = 4.5f,
        ["residential"] = 4.5f, ["living_street"] = 3.5f, ["pedestrian"] = 4, ["service"] = 3,
        ["motorway_link"] = 5, ["trunk_link"] = 5, ["primary_link"] = 5, ["secondary_link"] = 4.5f, ["tertiary_link"] = 4,
    };

    /// <summary>Plan coordinates for a project (sets nothing): its projection and origin, or what an import would choose.</summary>
    public static (GeoReference Geo, bool New) GeoFor(Project p, (double Lat, double Lon) centre, string? projection)
    {
        var existing = p.Geo?.Projection;
        if (existing != null && p.Geo!.Latitude != null) return (p.Geo, false);
        var proj = existing ?? projection ?? Geo.Projection.Local(centre.Lat, centre.Lon);
        var pr = Geo.Projection.Parse(proj);
        // The project's (0, 0) near the site, on a round number: coordinates stay small (float precision) and readable.
        var (e, n) = pr.Forward(centre.Lat, centre.Lon);
        double ox = Math.Round(e / 10) * 10, on = Math.Round(n / 10) * 10;
        var (lat, lon) = pr.Inverse(ox, on);
        var geo = new GeoReference
        {
            Projection = proj,
            Origin = new Vector2((float)ox + 0f, (float)-on + 0f),   // + 0: no "-0" in the file
            Latitude = Math.Round(lat, 8), Longitude = Math.Round(lon, 8),
            Attribution = [.. p.Geo?.Attribution ?? []],
        };
        return (geo, true);
    }

    /// <summary>A function from latitude/longitude to project plan space (x east, z south).</summary>
    public static Func<double, double, Vector2> ToPlan(GeoReference geo)
    {
        var pr = Geo.Projection.Parse(geo.Projection!);
        return (lat, lon) =>
        {
            var (e, n) = pr.Forward(lat, lon);
            return new Vector2((float)(e - geo.Origin.X), (float)(-n - geo.Origin.Y));
        };
    }

    /// <summary>The inverse of <see cref="ToPlan"/>.</summary>
    public static Func<Vector2, (double Lat, double Lon)> ToGeo(GeoReference geo)
    {
        var pr = Geo.Projection.Parse(geo.Projection!);
        return v => pr.Inverse(v.X + (double)geo.Origin.X, -(v.Y + (double)geo.Origin.Y));
    }

    /// <summary>
    /// A short fingerprint of a building's shape exactly as stored: its position and its outline, to the last bit. An
    /// import computes it for what it writes; a refresh compares it with the building as it is now (unchanged means
    /// nobody edited the shape) and with what the new data would import (unchanged means OSM didn't move it).
    /// </summary>
    public static string Fingerprint(BuildingNode b)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{b.Transform.Position.X:R},{b.Transform.Position.Z:R},{b.Transform.Rotation:R}|");
        foreach (var q in b.Footprint.Outer) sb.Append(CultureInfo.InvariantCulture, $"{q.X:R},{q.Y:R};");
        foreach (var h in b.Footprint.Holes) { sb.Append('|'); foreach (var q in h) sb.Append(CultureInfo.InvariantCulture, $"{q.X:R},{q.Y:R};"); }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16].ToLowerInvariant();
    }

    public static string Key(string type, long id) => $"{type}/{id}";

    public static (IOperation Op, OsmImportReport Report) Import(Project p, OsmData d, OsmImportOptions o)
    {
        var area = o.Area ?? (d.Bounds is { } b ? new GeoBox(b.MinLat, b.MinLon, b.MaxLat, b.MaxLon) : Extent(d));
        var (geo, newGeo) = GeoFor(p, area.Centre, o.Projection);
        if (!geo.Attribution.Contains(Attribution)) { geo = Clone(geo); geo.Attribution.Add(Attribution); newGeo = true; }
        var plan = ToPlan(geo);
        var skipped = new List<string>();
        var taken = new HashSet<string>(p.Walk().Select(e => e.Node.Id));
        string NewId(string kind) { var id = Ids.New(kind, taken.Contains); taken.Add(id); return id; }

        // ---- features: outlines and parts, each with its rings in plan space
        var features = new List<Feature>();
        foreach (var w in d.Ways.Values)
        {
            var kind = Kind(w.Tags);
            if (kind == null) continue;
            if (!w.Closed) { skipped.Add($"way/{w.Id}: outline is not closed"); continue; }
            var ring = Ring(d, w.Nodes, plan);
            if (ring == null) { skipped.Add($"way/{w.Id}: some of its points are missing from the data"); continue; }
            features.Add(new Feature("way", w.Id, kind, w.Tags, w.Version, [ring], [], w.Nodes));
        }
        foreach (var r in d.Relations.Values)
        {
            if (r.Tags.GetValueOrDefault("type") != "multipolygon") continue;
            var kind = Kind(r.Tags);
            if (kind == null) continue;
            var outers = Assemble(d, r.Members.Where(m => m.Type == "way" && m.Role is "outer" or "").Select(m => d.Ways.GetValueOrDefault(m.Ref)).OfType<OsmWay>(), plan);
            var inners = Assemble(d, r.Members.Where(m => m.Type == "way" && m.Role == "inner").Select(m => d.Ways.GetValueOrDefault(m.Ref)).OfType<OsmWay>(), plan);
            if (outers.Count == 0) { skipped.Add($"relation/{r.Id}: no complete outer ring"); continue; }
            features.Add(new Feature("relation", r.Id, kind, r.Tags, r.Version, outers, inners, []));
        }
        var toGeo = ToGeo(geo);
        features = features.Where(f =>
        {
            if (o.Skip?.Contains(Key(f.Type, f.Id)) == true) return false;
            var (lat, lon) = toGeo(Centroid(f.Outers[0]));
            return area.Contains(lat, lon);
        }).ToList();

        // ---- parts belong to the outline that holds their centre
        var outlines = features.Where(f => f.Kind == "building").ToList();
        var parts = features.Where(f => f.Kind == "part").ToList();
        var partsOf = new Dictionary<Feature, List<Feature>>();
        var loose = new List<Feature>();
        foreach (var part in parts)
        {
            var c = Centroid(part.Outers[0]);
            var owner = outlines.FirstOrDefault(ol => ol.Outers.Any(r => Geometry.Plan.Contains(r, c)));
            if (owner == null) loose.Add(part); else (partsOf.TryGetValue(owner, out var l) ? l : partsOf[owner] = []).Add(part);
        }

        // ---- the site
        var site = o.IntoSite != null ? p.Find(o.IntoSite) ?? throw new OperationException($"no node '{o.IntoSite}'") : null;
        var newSite = site == null;
        site ??= new SiteNode
        {
            Id = NewId("site"),
            Name = o.Name ?? string.Create(CultureInfo.InvariantCulture, $"OpenStreetMap {area.Centre.Lat:0.0000}, {area.Centre.Lon:0.0000}"),
            Source = new Provenance { Origin = Origin.Osm, Note = Attribution },
            Tags = { ["osm:bbox"] = area.ToBbox() },
        };
        var toSite = newSite ? (Func<Vector2, Vector2>)(v => v) : p.ToNodeSpace(site);
        // ---- shops: where the map has any, every building learns which it has (none counts too); where it has none,
        // the generator keeps guessing (BadBuilding D10)
        var shopPoints = d.Nodes.Values.Where(n => IsShop(n.Tags)).Select(n => plan(n.Lat, n.Lon)).ToList();
        void AddShops(BuildingNode bn)
        {
            if (shopPoints.Count == 0) return;
            var ring = bn.Footprint.Outer.Select(q => q + new Vector2(bn.Transform.Position.X, bn.Transform.Position.Z)).ToList();
            bn.Shops = shopPoints.Select(toSite)
                .Where(q => Geometry.Plan.Contains(ring, q) || Geometry.Plan.DistanceToRing(ring, q) < 4)
                .Select(q => Round3(q - new Vector2(bn.Transform.Position.X, bn.Transform.Position.Z))).ToList();
        }

        var add = new List<Node>();
        int buildings = 0, partCount = 0;

        foreach (var f in outlines)
        {
            if (partsOf.TryGetValue(f, out var ps))
            {
                var group = new GroupNode
                {
                    Id = NewId("group"), Name = OsmFacts.Name(f.Tags, $"Building {f.Type}/{f.Id}"),
                    Source = OsmSource(f, null),
                };
                var number = 0;
                foreach (var part in ps.OrderByDescending(x => Geometry.Plan.Area(x.Outers[0])))
                {
                    var pb = MakeBuilding(part, NewId("building"), toSite, d, plan);
                    AddShops(pb);
                    pb.Tags["osm:part_of"] = Key(f.Type, f.Id);
                    number++;
                    if (pb.Name.StartsWith("Part ")) pb.Name = $"{group.Name} · part {number}";
                    group.Children.Add(pb);
                    partCount++;
                }
                add.Add(group);
                buildings++;
            }
            else
            {
                for (var i = 0; i < f.Outers.Count; i++)
                {
                    var single = f with { Outers = [f.Outers[i]], Inners = f.Inners.Where(h => Geometry.Plan.Contains(f.Outers[i], h[0])).ToList() };
                    var bn = MakeBuilding(single, NewId("building"), toSite, d, plan);
                    AddShops(bn);
                    if (f.Outers.Count > 1) { bn.Name += $" ({i + 1})"; if (i > 0) { bn.Source.Osm = null; bn.Source.Note = $"another part of {Key(f.Type, f.Id)}"; } }
                    add.Add(bn);
                }
                buildings++;
            }
        }
        foreach (var part in loose) { var lb = MakeBuilding(part, NewId("building"), toSite, d, plan); AddShops(lb); add.Add(lb); partCount++; }

        // ---- streets, as context
        var streets = 0;
        if (o.Streets && newSite)
        {
            var group = new GroupNode { Id = NewId("group"), Name = "Streets", Source = new Provenance { Origin = Origin.Osm, Note = Attribution } };
            var near = Expand(area, 60);
            foreach (var w in d.Ways.Values)
            {
                if (w.Tags.GetValueOrDefault("highway") is not { } hw || !StreetWidths.TryGetValue(hw, out var half)) continue;
                if (w.Tags.GetValueOrDefault("area") == "yes") continue;
                var nodes = d.NodesOf(w);
                if (nodes.Count < 2 || !nodes.Any(n => near.Contains(n.Lat, n.Lon))) continue;
                if (TryMetres(w.Tags.GetValueOrDefault("width")) is { } width) half = width / 2;
                group.Children.Add(new StreetNode
                {
                    Id = NewId("street"),
                    Name = w.Tags.GetValueOrDefault("name") ?? hw.Replace('_', ' '),
                    Points = nodes.Select(n => Round(toSite(plan(n.Lat, n.Lon)))).ToList(),
                    HalfWidth = half,
                    Source = new Provenance { Origin = Origin.Osm, Osm = new OsmRef { Type = "way", Id = w.Id, Version = w.Version, Tags = new(w.Tags.ToDictionary(), StringComparer.Ordinal) } },
                });
                streets++;
            }
            if (group.Children.Count > 0) add.Add(group);
        }

        // ---- fences and walls (T57): barrier ways near the area, their gates from the barrier nodes on them
        var fences = 0;
        if (o.Fences && newSite)
        {
            var group = new GroupNode { Id = NewId("group"), Name = "Fences", Source = new Provenance { Origin = Origin.Osm, Note = Attribution } };
            var near = Expand(area, 30);
            foreach (var w in d.Ways.Values)
            {
                if (w.Tags.GetValueOrDefault("barrier") is not { } barrier || FenceStyleOf(barrier, w.Tags) is not { } style) continue;
                var nodes = d.NodesOf(w);
                if (nodes.Count < 2 || !nodes.Any(n => near.Contains(n.Lat, n.Lon))) continue;
                var pts = nodes.Select(n => Round(toSite(plan(n.Lat, n.Lon)))).ToList();
                bool closed = nodes.Count > 3 && nodes[0].Id == nodes[^1].Id;
                if (closed) pts.RemoveAt(pts.Count - 1);
                var start = pts[0];
                var gates = new List<GateDef>();
                float at = 0;
                for (var i = 0; i < nodes.Count; i++)
                {
                    if (i > 0) at += Vector2.Distance(pts[(i - 1) % pts.Count], pts[i % pts.Count]);
                    var gb = nodes[i].Tags.GetValueOrDefault("barrier");
                    if (gb is "gate" or "swing_gate" or "sliding_gate" or "wicket_gate" or "entrance" or "kissing_gate")
                    {
                        var wd = TryMetres(nodes[i].Tags.GetValueOrDefault("width")) ?? (gb is "wicket_gate" or "kissing_gate" or "entrance" ? 1.0f : 3.5f);
                        gates.Add(new GateDef { At = MathF.Round(at, 2), Width = Math.Clamp(wd, 0.6f, 12f), Kind = gb == "entrance" ? "opening" : wd < 1.6f ? "wicket" : "gate" });
                    }
                }
                var id = NewId("fence");
                group.Children.Add(new FenceNode
                {
                    Id = id,
                    Name = w.Tags.GetValueOrDefault("name") ?? $"{barrier.Replace('_', ' ')} {w.Id}",
                    Transform = new Transform { Position = new Vector3(start.X, 0, start.Y) },
                    Points = pts.Select(q => q - start).ToList(),
                    Closed = closed,
                    Style = style,
                    Height = TryMetres(w.Tags.GetValueOrDefault("height")) is { } fh ? Math.Clamp(fh, 0.4f, 4f) : null,
                    Seed = Ids.SeedFor(id),
                    Gates = gates,
                    Source = new Provenance { Origin = Origin.Osm, Osm = new OsmRef { Type = "way", Id = w.Id, Version = w.Version, Tags = new(w.Tags.ToDictionary(), StringComparer.Ordinal) } },
                });
                fences++;
            }
            if (group.Children.Count > 0) add.Add(group);
        }

        var ops = new List<IOperation>();
        if (newGeo) ops.Add(new SetGeo(geo));
        if (newSite) { foreach (var n in add) site.Children.Add(n); ops.Add(new AddNode(site)); }
        else ops.AddRange(add.Select(n => (IOperation)new AddNode(n, site.Id)));
        return (new Batch("import from OpenStreetMap", ops), new OsmImportReport(site.Id, buildings, partCount, streets, skipped, geo.Projection!) { Fences = fences });
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The fence style for an OSM barrier (T57): fence_type and material when tagged, else the commonest kind
    /// here. Null for barriers that aren't fences (hedges, kerbs, bollards: not ours to build).</summary>
    public static string? FenceStyleOf(string barrier, IReadOnlyDictionary<string, string> tags)
    {
        var type = tags.GetValueOrDefault("fence_type") ?? "";
        var material = tags.GetValueOrDefault("material") ?? "";
        return barrier switch
        {
            "fence" => type switch
            {
                "chain_link" or "chain" or "wire" or "barbed_wire" or "mesh" or "electric" => "chain_link",
                "pales" or "palisade" or "split_rail" or "rail" when material is "metal" or "steel" or "iron" => "metal_railing",
                "pales" or "palisade" or "picket" => "wooden_picket",
                "wood" or "boards" or "board" or "panel" when material is not ("concrete" or "metal") => "wooden_boards",
                "concrete" or "panel" when material == "concrete" => "concrete_panel",
                "railing" or "metal" or "bars" or "metal_bars" => "metal_railing",
                _ => material switch
                {
                    "wood" => "wooden_picket", "concrete" => "concrete_panel", "metal" or "steel" or "iron" => "metal_railing",
                    "brick" => "brick_wall", "stone" or "plaster" => "plaster_wall", _ => "chain_link",
                },
            },
            "wall" or "city_wall" => material switch
            {
                "brick" => "brick_wall", "concrete" when tags.GetValueOrDefault("wall") is "concrete_panel" or "panel" => "concrete_panel", _ => "plaster_wall",
            },
            "railing" => "metal_railing",
            _ => null,
        };
    }

    internal sealed record Feature(string Type, long Id, string Kind, IReadOnlyDictionary<string, string> Tags, int? Version,
        List<List<Vector2>> Outers, List<List<Vector2>> Inners, IReadOnlyList<long> WayNodes);

    private static readonly HashSet<string> ShopAmenities = ["pharmacy", "cafe", "restaurant", "bank", "bar", "pub", "fast_food", "post_office", "bureau_de_change", "ice_cream"];

    /// <summary>A shop on the map: shop=*, or a shop-like amenity (a café, a pharmacy, a bank, a kantor…).</summary>
    internal static bool IsShop(IReadOnlyDictionary<string, string> t) =>
        (t.TryGetValue("shop", out var s) && s != "no" && s != "vacant") || (t.TryGetValue("amenity", out var a) && ShopAmenities.Contains(a));

    /// <summary>"building", "part", or null for anything else (building=no is not a building).</summary>
    internal static string? Kind(IReadOnlyDictionary<string, string> t) =>
        t.TryGetValue("building", out var b) && b != "no" ? "building"
        : t.TryGetValue("building:part", out var bp) && bp != "no" ? "part" : null;

    private static Provenance OsmSource(Feature f, string? geometry) => new()
    {
        Origin = Origin.Osm,
        Osm = new OsmRef { Type = f.Type, Id = f.Id, Version = f.Version, Geometry = geometry, Tags = new(f.Tags.ToDictionary(), StringComparer.Ordinal) },
    };

    internal static BuildingNode MakeBuilding(Feature f, string id, Func<Vector2, Vector2> toSite, OsmData d, Func<double, double, Vector2> plan)
    {
        var outer = f.Outers[0].Select(toSite).ToList();
        Vector2 min = outer.Aggregate(Vector2.Min), max = outer.Aggregate(Vector2.Max);
        var centre = Round((min + max) / 2);
        var b = new BuildingNode
        {
            Id = id,
            Name = OsmFacts.Name(f.Tags, $"{(f.Kind == "part" ? "Part" : "Building")} {f.Type}/{f.Id}"),
            Transform = new Model.Transform { Position = new Vector3(centre.X, 0, centre.Y) },
            Footprint = new Footprint
            {
                Outer = outer.Select(q => Round3(q - centre)).ToList(),
                Holes = f.Inners.Select(h => h.Select(toSite).Select(q => Round3(q - centre)).ToList()).ToList(),
            },
            Generator = new GeneratorSettings { Seed = Ids.SeedFor($"osm:{f.Type}/{f.Id}") },
            Source = OsmSource(f, null),
        };
        b.Source.Osm!.Geometry = Fingerprint(b);
        foreach (var (key, value) in OsmFacts.FromTags(f.Tags))
            if (value != null) Properties.Find(key)!.Set(b, value);
        // entrances: entrance=* nodes on the outline
        foreach (var nid in f.WayNodes.Distinct())
            if (d.Nodes.GetValueOrDefault(nid) is { } n && n.Tags.TryGetValue("entrance", out var e) && e != "no")
                b.Entrances.Add(new EntranceDef
                {
                    Position = Round3(toSite(plan(n.Lat, n.Lon)) - centre),
                    Kind = e switch { "service" or "staircase" or "emergency" => "service", "garage" => "garage", _ => "main" },
                });
        return b;
    }

    private static List<Vector2>? Ring(OsmData d, IReadOnlyList<long> ids, Func<double, double, Vector2> plan)
    {
        var pts = new List<Vector2>();
        foreach (var id in ids)
        {
            if (!d.Nodes.TryGetValue(id, out var n)) return null;
            pts.Add(plan(n.Lat, n.Lon));
        }
        if (pts.Count > 1 && pts[0] == pts[^1]) pts.RemoveAt(pts.Count - 1);
        return pts.Count >= 3 ? pts : null;
    }

    /// <summary>Joins a relation's ways end to end into closed rings; incomplete rings are dropped.</summary>
    internal static List<List<Vector2>> Assemble(OsmData d, IEnumerable<OsmWay> ways, Func<double, double, Vector2> plan)
    {
        var rings = new List<List<Vector2>>();
        var open = new List<List<long>>();
        foreach (var w in ways)
        {
            if (w.Closed) { if (Ring(d, w.Nodes, plan) is { } r) rings.Add(r); }
            else if (w.Nodes.Count >= 2) open.Add([.. w.Nodes]);
        }
        while (open.Count > 0)
        {
            var chain = open[0];
            open.RemoveAt(0);
            var grew = true;
            while (chain[0] != chain[^1] && grew)
            {
                grew = false;
                for (var i = 0; i < open.Count; i++)
                {
                    var w = open[i];
                    if (w[0] == chain[^1]) chain.AddRange(w.Skip(1));
                    else if (w[^1] == chain[^1]) chain.AddRange(Enumerable.Reverse(w).Skip(1));
                    else if (w[^1] == chain[0]) chain.InsertRange(0, w.Take(w.Count - 1));
                    else if (w[0] == chain[0]) chain.InsertRange(0, Enumerable.Reverse(w).Take(w.Count - 1));
                    else continue;
                    open.RemoveAt(i);
                    grew = true;
                    break;
                }
            }
            if (chain.Count >= 4 && chain[0] == chain[^1] && Ring(d, chain, plan) is { } ring) rings.Add(ring);
        }
        return rings.OrderByDescending(r => Geometry.Plan.Area(r)).ToList();
    }

    internal static Vector2 Centroid(IReadOnlyList<Vector2> ring)
    {
        // area centroid; falls back to the vertex mean for degenerate rings
        double a = 0, cx = 0, cy = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var cr = (double)ring[j].X * ring[i].Y - (double)ring[i].X * ring[j].Y;
            a += cr; cx += (ring[j].X + ring[i].X) * cr; cy += (ring[j].Y + ring[i].Y) * cr;
        }
        if (Math.Abs(a) < 1e-9) return ring.Aggregate(Vector2.Zero, (s, q) => s + q) / ring.Count;
        return new Vector2((float)(cx / (3 * a)), (float)(cy / (3 * a)));
    }

    private static GeoBox Extent(OsmData d)
    {
        if (d.Nodes.Count == 0) throw new FormatException("the OpenStreetMap data has no nodes");
        return new GeoBox(d.Nodes.Values.Min(n => n.Lat), d.Nodes.Values.Min(n => n.Lon), d.Nodes.Values.Max(n => n.Lat), d.Nodes.Values.Max(n => n.Lon));
    }

    private static GeoBox Expand(GeoBox b, double metres)
    {
        double dLat = metres / 111_320.0, dLon = metres / (111_320.0 * Math.Cos(b.Centre.Lat * Math.PI / 180));
        return new GeoBox(b.MinLat - dLat, b.MinLon - dLon, b.MaxLat + dLat, b.MaxLon + dLon);
    }

    private static float? TryMetres(string? v) =>
        float.TryParse(v?.Replace("m", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 1 && f < 80 ? f : null;

    private static Vector2 Round(Vector2 v) => new(MathF.Round(v.X, 2), MathF.Round(v.Y, 2));
    private static Vector2 Round3(Vector2 v) => new(MathF.Round(v.X, 3), MathF.Round(v.Y, 3));

    private static GeoReference Clone(GeoReference g) => new()
    {
        Projection = g.Projection, Origin = g.Origin, Latitude = g.Latitude, Longitude = g.Longitude, Attribution = [.. g.Attribution],
    };
}
