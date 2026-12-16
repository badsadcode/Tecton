using System.Globalization;
using System.Net.Http.Headers;

namespace Tecton.Geo;

/// <summary>
/// Fetches OpenStreetMap data for an area: from the main OSM API's <c>map</c> call (default; fine for a site, it
/// returns everything in the box) or from an Overpass server (buildings, parts, streets and entrances only; better
/// for bigger areas). Both identify themselves as Tecton, as the OSM usage policies ask, and nothing else.
/// </summary>
public static class OsmDownload
{
    public const string OsmApi = "https://api.openstreetmap.org/api/0.6/map";
    public const string Overpass = "https://overpass-api.de/api/interpreter";
    /// <summary>The OSM API refuses areas over 0.25 square degrees; Tecton stays far below that.</summary>
    public const double MaxRadius = 1000;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Tecton", typeof(OsmDownload).Assembly.GetName().Version?.ToString(3) ?? "0"));
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(architectural authoring studio)"));
        return c;
    }

    /// <param name="server">"osm" (default), "overpass", or a URL of an Overpass interpreter.</param>
    public static async Task<OsmData> FetchAsync(GeoBox box, string server = "osm", CancellationToken ct = default)
    {
        HttpResponseMessage response;
        if (server == "osm")
            response = await Http.GetAsync($"{OsmApi}?bbox={box.ToBbox()}", ct);
        else
        {
            var url = server == "overpass" ? Overpass : server;
            var b = string.Create(CultureInfo.InvariantCulture, $"{box.MinLat:0.#######},{box.MinLon:0.#######},{box.MaxLat:0.#######},{box.MaxLon:0.#######}");
            var query = $"[out:xml][timeout:90];(way[building]({b});relation[building]({b});way[\"building:part\"]({b});relation[\"building:part\"]({b});way[highway]({b});node[entrance]({b}););(._;>;);out meta;";
            response = await Http.PostAsync(url, new FormUrlEncodedContent([new("data", query)]), ct);
        }
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"OpenStreetMap answered {(int)response.StatusCode} {response.ReasonPhrase}: {body.Trim().Split('\n')[0]}");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var data = OsmData.Read(stream);
        data.Bounds ??= (box.MinLat, box.MinLon, box.MaxLat, box.MaxLon);   // Overpass doesn't echo the box
        return data;
    }
}
