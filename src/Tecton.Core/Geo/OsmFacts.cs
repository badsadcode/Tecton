using System.Globalization;
using System.Text.RegularExpressions;

namespace Tecton.Geo;

/// <summary>
/// What OSM tags say about a building, in the property table's keys and text formats (T6), so an import, a refresh
/// and the CLI's <c>set</c> all speak the same language. Values OSM doesn't give stay out: the generator infers them.
/// </summary>
public static partial class OsmFacts
{
    /// <summary>The facts a refresh may update; anything else on the building belongs to the author.</summary>
    public static readonly string[] Keys = ["type", "levels", "height", "min_height", "roof", "roof_height", "start_year", "heritage", "architecture", "material", "house_number"];

    public static Dictionary<string, string?> FromTags(IReadOnlyDictionary<string, string> t)
    {
        var f = Keys.ToDictionary(k => k, _ => (string?)null);
        var type = t.GetValueOrDefault("building") ?? t.GetValueOrDefault("building:part");
        f["type"] = type is null or "yes" or "part" ? null : type;   // "yes" says nothing; the generator infers
        f["levels"] = Int(t.GetValueOrDefault("building:levels"), 1);
        f["height"] = Metres(t.GetValueOrDefault("height"));
        f["min_height"] = Metres(t.GetValueOrDefault("min_height"));
        f["roof"] = t.GetValueOrDefault("roof:shape");
        f["roof_height"] = Metres(t.GetValueOrDefault("roof:height"));
        f["start_year"] = Year(t.GetValueOrDefault("start_date") ?? t.GetValueOrDefault("building:start_date"));
        f["heritage"] = t.ContainsKey("heritage") || t.GetValueOrDefault("historic") is "building" or "monument" ? "true" : null;
        f["architecture"] = t.GetValueOrDefault("building:architecture");
        f["material"] = t.GetValueOrDefault("building:material");
        f["house_number"] = t.GetValueOrDefault("addr:housenumber");
        // min_level only (no min_height): a part that starts at a storey; assume 3 m storeys
        if (f["min_height"] == null && Int(t.GetValueOrDefault("building:min_level"), 1) is { } ml)
            f["min_height"] = (int.Parse(ml, CultureInfo.InvariantCulture) * 3).ToString(CultureInfo.InvariantCulture);
        return f;
    }

    /// <summary>A name people recognise: the building's name, else its address, else its type and OSM id.</summary>
    public static string Name(IReadOnlyDictionary<string, string> t, string fallback)
    {
        if (t.GetValueOrDefault("name") is { Length: > 0 } n) return n;
        var street = t.GetValueOrDefault("addr:street");
        var number = t.GetValueOrDefault("addr:housenumber");
        if (street != null && number != null) return $"{street} {number}";
        if (number != null) return $"No. {number}";
        return fallback;
    }

    private static string? Int(string? v, int min) =>
        v != null && Regex.Match(v, @"^\s*(\d+)") is { Success: true } m && int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) is var i && i >= min
            ? i.ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>"12", "12.5 m", "12,5" → metres; feet and other units are not guessed.</summary>
    private static string? Metres(string? v)
    {
        if (v == null) return null;
        var m = MetresPattern().Match(v);
        if (!m.Success) return null;
        var d = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return d > 0 && d < 1000 ? Math.Round(d, 2).ToString(CultureInfo.InvariantCulture) : null;
    }

    /// <summary>"1905", "1905-03-01", "~1900", "C19" (19th century → 1850), "1890..1900" → the first year.</summary>
    private static string? Year(string? v)
    {
        if (v == null) return null;
        var y = Regex.Match(v, @"(1[0-9]{3}|20[0-9]{2})");
        if (y.Success) return y.Value;
        var c = Regex.Match(v, @"^C(\d{2})$");
        return c.Success ? ((int.Parse(c.Groups[1].Value, CultureInfo.InvariantCulture) - 1) * 100 + 50).ToString(CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"^\s*([0-9]+(?:[.,][0-9]+)?)\s*(m|metres|meters)?\s*$")]
    private static partial Regex MetresPattern();
}
