using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using BB = BadBuilding;
using Tecton.Model;
using Tecton.Serialization;

namespace Tecton.Procedural;

/// <summary>One exported asset and where it goes in the project.</summary>
public sealed record ExportedAsset(
    string NodeId, string Name, string Kind, Guid AssetId, string Origin, string? Replaces, string? PartOf,
    string Folder, string Model, string Manifest, Vector3 Position, float Rotation, string Status, int Triangles)
{
    /// <summary>The interior's model and plan (relative paths), when the building has one.</summary>
    public string? InteriorModel { get; init; }
    public string? InteriorPlan { get; init; }
    /// <summary>Why an interior was asked for but not made.</summary>
    public string? InteriorNote { get; init; }
}

/// <summary>
/// Writes game-ready files (T7). Each building goes out as BadBuilding's Noor Interchange set (GLB with LODs,
/// collision and markers, plus recipe, metadata, validation and the .noor.json manifest) in its own folder. One
/// <c>&lt;project&gt;.tecton-export.json</c> beside them says where every asset goes, which real-world feature it
/// replaces and under which licence: everything a game needs to place them or swap its own buildings for them,
/// without knowing anything about Tecton.
/// </summary>
public static class Exporter
{
    public const string ManifestFormat = "tecton.export";
    public const int ManifestVersion = 1;

    public static readonly JsonSerializerOptions Json = new(ProjectFile.Options) { UnmappedMemberHandling = default };

    /// <summary>Exports the visible buildings of the project (or under one node). Buildings that fail to generate are
    /// listed with status "error" and no files.</summary>
    public static (string ManifestPath, List<ExportedAsset> Assets, List<Generated> Results) Export(Project p, string outDir, Node? under = null, Catalogue.Catalogue? catalogue = null)
    {
        Directory.CreateDirectory(outDir);
        var assets = new List<ExportedAsset>();
        var results = new List<Generated>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in Bridge.Buildings(p, under))
        {
            var g = Bridge.Generate(p, b);
            results.Add(g);
            var slug = Unique(Slug(b.Name, b.Id), used);
            var id = Ids.AssetId(p, b);
            var origin = b.Source.Origin.ToString().ToLowerInvariant();
            var replaces = b.Source.Osm is { } o ? $"osm:{o.Type}/{o.Id}" : null;
            // a building:part also names the OSM building it is part of (games often know only the outline)
            var partOf = b.Tags.GetValueOrDefault("osm:part_of") is { } po ? $"osm:{po}" : null;
            if (!g.Ok)
            {
                assets.Add(new(b.Id, b.Name, "building", id, origin, replaces, partOf, slug, "", "", Vector3.Zero, 0, "error", 0));
                continue;
            }
            var folder = Path.Combine(outDir, slug);
            BB.Export.BuildingFiles.Save(g.Building, folder, slug, created: DateTimeOffset.UnixEpoch);
            // The GLB's origin is BadBuilding's pivot, in the building's own space: carry it into project space.
            var pivot = BB.Export.Noor.Pivot(g.Building);
            var xz = p.ToProjectSpace(b)(new Vector2(pivot.X, pivot.Z));
            var pos = new Vector3(xz.X, p.BaseHeight(b) + pivot.Y, xz.Y);
            var (interiorModel, interiorPlan, note) = b.Interior != null ? WriteInterior(p, b, g.Building, folder, slug, pivot, catalogue) : (null, null, null);
            assets.Add(new(b.Id, b.Name, "building", id, origin, replaces, partOf, slug, $"{slug}/{slug}.glb", $"{slug}/{slug}.noor.json",
                pos, p.TotalRotation(b), g.Building.Report.Status, g.Triangles)
            { InteriorModel = interiorModel, InteriorPlan = interiorPlan, InteriorNote = note });
        }

        var attribution = new List<string>(p.Geo?.Attribution ?? []);
        if (assets.Any(a => a.Replaces != null || a.PartOf != null) && !attribution.Any(a => a.Contains("OpenStreetMap")))
            attribution.Add("Map data © OpenStreetMap contributors, ODbL 1.0");

        var manifest = new
        {
            Format = ManifestFormat,
            FormatVersion = ManifestVersion,
            Generator = $"tecton {Version} + badbuilding {BB.Generation.BuildingGenerator.Version}",
            Project = new { p.Id, p.Name },
            p.Units,
            p.Axes,
            Placement = "position is where each model's origin goes in project space; rotation turns it about +Y (degrees, counter-clockwise from above)",
            Geo = p.Geo,
            Attribution = attribution,
            Assets = assets.Select(a => new
            {
                a.NodeId, a.Name, a.Kind, AssetId = a.AssetId.ToString("D"), a.Origin, a.Replaces, a.PartOf, a.Status,
                Model = a.Model == "" ? null : a.Model, Manifest = a.Manifest == "" ? null : a.Manifest,
                Interior = a.InteriorModel == null && a.InteriorNote == null ? null : new { Model = a.InteriorModel, Plan = a.InteriorPlan, Note = a.InteriorNote },
                a.Position, a.Rotation, a.Triangles,
            }),
        };
        var path = Path.Combine(outDir, Slug(p.Name, "project") + ".tecton-export.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, Json) + "\n", new UTF8Encoding(false));
        return (path, assets, results);
    }

    /// <summary>
    /// The interior as its own GLB (the same origin as the exterior's, so both go at the same position) and a plan file:
    /// rooms, doorways and furniture in that same space (DECISIONS T24).
    /// </summary>
    private static (string? Model, string? Plan, string? Note) WriteInterior(Project p, BuildingNode b, BB.Model.Building exterior, string folder, string slug, Vector3 pivot, Catalogue.Catalogue? catalogue)
    {
        var (model, why) = Interiors.Generate(b, exterior, catalogue, out _, out var generatedKinds);
        if (model == null) return (null, null, why);
        var id = Ids.UuidV5(Ids.Namespace, $"{p.Id:D}/{b.Id}/interior");
        File.WriteAllBytes(Path.Combine(folder, slug + ".interior.glb"), BB.Export.GlbWriter.Write(Interiors.AsBuilding(model, exterior), markers: false, assetId: id));
        var plan = Interiors.Plan(model, Matrix4x4.CreateTranslation(-pivot), b.Interior, generatedKinds);
        static Vector2 R(Vector2 v) => new(MathF.Round(v.X, 3) + 0f, MathF.Round(v.Y, 3) + 0f);
        static Vector2[] Q(Vector2[] q) => [.. q.Select(R)];
        var json = new
        {
            Format = "tecton.interior", FormatVersion = 1, AssetId = id.ToString("D"),
            Space = "the interior model's own space: x east, y up, z south, origin at the exterior's pivot",
            plan.Levels, plan.StoreyHeight, plan.FirstFloor,
            Rooms = plan.Rooms.Select(r => new { r.Id, r.Kind, r.Name, r.Storey, r.Flat, Area = MathF.Round(r.Area, 2), Floor = MathF.Round(plan.FloorOf(r.Storey), 3), Polygons = r.Quads.Select(Q) }),
            Doorways = plan.Doors.Select(d => new { d.Storey, Position = R(d.Position), Normal = R(d.Normal), Width = MathF.Round(d.Width, 3), d.From, d.To }),
            Furniture = plan.Furniture.Select(f => new { f.Id, f.Storey, f.Kind, Item = f.Added ? b.Interior!.Added.FirstOrDefault(a => Interiors.AddedPrefix + a.Id == f.Id)?.Item : null, f.Room, Footprint = Q(f.Quad), Facing = R(f.Facing) }),
        };
        File.WriteAllText(Path.Combine(folder, slug + ".interior.json"), JsonSerializer.Serialize(json, Json) + "\n", new UTF8Encoding(false));
        return ($"{slug}/{slug}.interior.glb", $"{slug}/{slug}.interior.json", null);
    }

    public static string Version => typeof(Exporter).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>A file-system-safe name: letters, digits, '-' and '_' (Polish letters folded: ł → l).</summary>
    public static string Slug(string name, string fallback)
    {
        var folded = name.Replace('ł', 'l').Replace('Ł', 'L').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in folded)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }
        var s = sb.ToString().Trim('_');
        while (s.Contains("__")) s = s.Replace("__", "_");
        return s.Length == 0 ? fallback : s;
    }

    private static string Unique(string slug, HashSet<string> used)
    {
        var s = slug;
        for (var i = 2; !used.Add(s); i++) s = $"{slug}_{i}";
        return s;
    }
}
