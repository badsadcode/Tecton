using System.Reflection;

namespace Tecton.Procedural;

/// <summary>A style BadBuilding can build, by the name a project uses for it.</summary>
public sealed record StyleInfo(string Name, string Description);

/// <summary>
/// The styles available for <c>style=</c>. Read from BadBuilding itself, so a style added there shows up here without
/// touching Tecton; the descriptions are Tecton's, for the style browser and <c>tecton styles</c>. External style
/// libraries (concept §8) will join this list later.
/// </summary>
public static class StyleCatalog
{
    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.Ordinal)
    {
        ["plain"] = "The safe fallback: simple walls, windows and a roof for anything else.",
        ["prl_block"] = "PRL panel block: panel joints, stacked balconies, glass-block stairwells, flat roof.",
        ["kamienica"] = "Pre-war tenement in a street frontage: dressed street front, plain yard side, gate passages, shops.",
        ["house"] = "Single-family house, pitched roof, extensions over time.",
        ["apartments"] = "Contemporary block of flats.",
        ["shop"] = "Free-standing shops and supermarkets: glazed front, sign band, service door at the back.",
        ["office"] = "Office building: curtain walls and bands of windows.",
        ["industrial"] = "Industrial halls, sheds and warehouses.",
        ["farm"] = "Farm buildings: barns, cowsheds, stores.",
        ["garages"] = "Rows of lock-up garages.",
        ["civic"] = "Schools, offices of the state and other public buildings.",
        ["socrealism"] = "Socialist realism of the early fifties: sandstone, columns, grand cornices.",
        ["brutalism"] = "Brutalism: board-formed concrete, overhangs, fins and monumental stairs.",
        ["church"] = "Catholic and other Western churches and chapels.",
        ["orthodox_church"] = "Orthodox church (cerkiew) with onion domes.",
        ["mosque"] = "Mosque with dome and minaret.",
    };

    public static IReadOnlyList<StyleInfo> All { get; } = Discover();

    public static bool Exists(string name) => All.Any(s => s.Name == name);

    private static List<StyleInfo> Discover()
    {
        var iStyle = typeof(BadBuilding.Generation.BuildingGenerator).Assembly.GetType("BadBuilding.Styles.IStyle");
        return typeof(BadBuilding.Generation.BuildingGenerator).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && iStyle != null && iStyle.IsAssignableFrom(t))
            .Select(t => t.GetField("Name", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string)
            .OfType<string>()
            .Distinct()
            .OrderBy(n => n == "plain" ? "" : n, StringComparer.Ordinal)
            .Select(n => new StyleInfo(n, Descriptions.GetValueOrDefault(n, "")))
            .ToList();
    }
}
