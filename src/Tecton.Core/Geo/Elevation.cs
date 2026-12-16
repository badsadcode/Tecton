using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Tecton.Model;
using Tecton.Operations;

namespace Tecton.Geo;

/// <summary>
/// Terrain heights from an elevation service (DECISIONS T21). The default is OpenTopoData's public API with EU-DEM
/// (25 m, Europe) and SRTM (30 m, most of the world) as fallback; any OpenTopoData-compatible server works. The public
/// API takes 100 points a request, one request a second, so a grid is capped at <see cref="MaxPoints"/> samples
/// (the spacing grows to fit) and requests are paced.
/// </summary>
public static class Elevation
{
    public const string DefaultServer = "https://api.opentopodata.org/v1";
    public const string DefaultDatasets = "eudem25m,srtm30m";
    public const int MaxPoints = 2500;
    private const int Batch = 100;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    static Elevation()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Tecton/{typeof(Elevation).Assembly.GetName().Version?.ToString(3) ?? "0"} (architectural authoring studio)");
    }

    /// <summary>The grid that covers a project-space rectangle at a spacing (widened to stay under the cap).</summary>
    public static (Vector2 Corner, float Spacing, int Columns, int Rows) Grid(Vector2 min, Vector2 max, float spacing)
    {
        spacing = MathF.Max(spacing, 1);
        while (true)
        {
            var cols = (int)MathF.Ceiling((max.X - min.X) / spacing) + 1;
            var rows = (int)MathF.Ceiling((max.Y - min.Y) / spacing) + 1;
            cols = Math.Max(cols, 2); rows = Math.Max(rows, 2);
            if (cols * rows <= MaxPoints) return (new Vector2(MathF.Floor(min.X / spacing) * spacing, MathF.Floor(min.Y / spacing) * spacing), spacing, cols + 1, rows + 1);
            spacing *= 1.25f;
        }
    }

    /// <summary>
    /// Downloads heights for a project-space rectangle and makes a terrain node from them, plus the operation that adds
    /// it (and sets the project's datum, if it has none, to the lowest height rounded down to a metre).
    /// </summary>
    public static async Task<(IOperation Op, TerrainNode Terrain)> DownloadAsync(Project p, Vector2 min, Vector2 max, float spacing = 20,
        string server = DefaultServer, string datasets = DefaultDatasets, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (p.Geo?.Projection == null || p.Geo.Latitude == null)
            throw new OperationException("the project has no place on Earth yet: import from OpenStreetMap first, or set its projection");
        var (corner, step, cols, rows) = Grid(min, max, spacing);
        var toGeo = OsmImport.ToGeo(p.Geo);
        var points = new List<(double Lat, double Lon)>(cols * rows);
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
                points.Add(toGeo(corner + new Vector2(c * step, r * step)));

        var heights = new double[points.Count];
        for (var i = 0; i < points.Count; i += Batch)
        {
            if (i > 0) await Task.Delay(1100, ct);   // the public API's pace
            progress?.Report($"Heights {i + 1}–{Math.Min(i + Batch, points.Count)} of {points.Count}…");
            var chunk = points.Skip(i).Take(Batch).ToList();
            var locations = string.Join('|', chunk.Select(q => string.Create(CultureInfo.InvariantCulture, $"{q.Lat:0.######},{q.Lon:0.######}")));
            var response = await Http.PostAsync($"{server.TrimEnd('/')}/{datasets}",
                new FormUrlEncodedContent([new("locations", locations), new("interpolation", "bilinear")]), ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"the elevation service answered {(int)response.StatusCode}: {body.Trim().Split('\n')[0]}");
            using var doc = JsonDocument.Parse(body);
            var results = doc.RootElement.GetProperty("results");
            if (results.GetArrayLength() != chunk.Count) throw new HttpRequestException("the elevation service returned the wrong number of heights");
            var k = 0;
            foreach (var res in results.EnumerateArray())
            {
                var e = res.GetProperty("elevation");
                if (e.ValueKind != JsonValueKind.Number) throw new HttpRequestException($"no elevation data here in {datasets} (the sea, or outside the datasets)");
                heights[i + k++] = e.GetDouble();
            }
        }

        var datum = p.Geo.Elevation ?? Math.Floor(heights.Min());
        var terrain = new TerrainNode
        {
            Id = Ids.New("terrain", id => p.Find(id) != null),
            Name = "Terrain",
            Corner = corner, Spacing = step, Columns = cols, Rows = rows,
            Heights = heights.Select(h => (float)Math.Round(h - datum, 2)).ToArray(),
            Dataset = $"{datasets} via {new Uri(server).Host}, {DateTime.UtcNow:yyyy-MM-dd}",
        };
        var ops = new List<IOperation>();
        if (p.Geo.Elevation == null)
        {
            var geo = new GeoReference
            {
                Projection = p.Geo.Projection, Origin = p.Geo.Origin, Latitude = p.Geo.Latitude, Longitude = p.Geo.Longitude,
                Attribution = [.. p.Geo.Attribution], Elevation = datum,
            };
            ops.Add(new SetGeo(geo));
        }
        ops.Add(new AddNode(terrain));
        return (new Operations.Batch("add terrain", ops), terrain);
    }

    /// <summary>The rectangle (project space) covering every building, with a margin. Streets don't count: imported
    /// roads run on for kilometres past the site.</summary>
    public static (Vector2 Min, Vector2 Max)? Extent(Project p, float margin = 30)
    {
        var pts = new List<Vector2>();
        foreach (var (n, _) in p.Walk())
            if (n is BuildingNode b) pts.AddRange(b.Footprint.Outer.Select(p.ToProjectSpace(b)));
        if (pts.Count == 0) return null;
        return (pts.Aggregate(Vector2.Min) - new Vector2(margin), pts.Aggregate(Vector2.Max) + new Vector2(margin));
    }
}
