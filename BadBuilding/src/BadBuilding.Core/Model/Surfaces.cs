using System.Numerics;

namespace BadBuilding.Model;

/// <summary>
/// What a material is made of (D47): plaster, brick, wood… A renderer that has textures uses this to pick one for the
/// material's pattern and relief, while the colour stays the material's own. Styles tag a material where they choose its
/// finish (<see cref="MaterialDef.Surface"/>); everything else gets the default for its role. <see cref="None"/>: no
/// texture (glass, thin trims, signs, fabric).
/// </summary>
public static class Surfaces
{
    public const string None = "";
    public const string Plaster = "plaster";
    public const string Brick = "brick";
    public const string Wood = "wood";
    public const string RoofTiles = "roof_tiles";
    public const string FibreCement = "fibre_cement";
    public const string Metal = "metal";
    public const string Concrete = "concrete";
    public const string Felt = "felt";
    public const string Floorboards = "floorboards";
    public const string Tiles = "tiles";
    public const string Wallpaper = "wallpaper";
    public const string Lino = "lino";
    public const string Stone = "stone";

    public static readonly string[] All = [Plaster, Brick, Wood, RoofTiles, FibreCement, Metal, Concrete, Felt, Floorboards, Tiles, Wallpaper, Lino, Stone];

    /// <summary>The material's surface: its own tag, or the default for its role.</summary>
    public static string Of(MaterialDef d) => d.Surface ?? Default(d);

    public static string Default(MaterialDef d) => d.Role switch
    {
        "roof" => RoofByColour(d),
        "wall" or "wall_alt" or "wall_yard" or "wall_ground" or "stair_wall" or "stair_paint" or "plaster" or "band"
            or "reveal" or "ceiling" or "soffit" or "accent" or "relief" => Plaster,
        "brick" or "chimney" => Brick,
        "stone" or "rustic" or "rubble" or "sandstone" => Stone,
        "timber" or "boards" or "boards_old" or "batten" or "patch_planks" or "door" or "door_leaf" or "shutter" or "post"
            or "corner" or "panel" or "lamperia" or "stair" or "rafter" or "f_wood" or "f_wood_dark" => Wood,
        "parquet" => Floorboards,
        "concrete" or "concrete_board" or "plinth" or "steps" or "pier" or "rib" or "terrazzo" or "canopy" or "sill"
            or "balcony_front" or "loggia_floor" or "fascia" or "seam" => Concrete,
        "metal" or "cladding" or "roller" or "railing" or "rail" or "vent" or "patch_sheet" or "louvre" or "f_metal"
            or "spire" or "dome" or "cross" or "finial" => Metal,
        "floor_tile" or "tile" or "kitchen" or "bathroom" => Tiles,
        "wallpaper" or "wallpaper_b" => Wallpaper,
        "lino" => Lino,
        _ => None,
    };

    /// <summary>
    /// A roof nobody tagged, by its colour: metal sheet if metallic or dark, clay tiles if reddish, else the grey
    /// asbestos-cement (eternit) of the region's old roofs.
    /// </summary>
    public static string RoofByColour(MaterialDef d)
    {
        if (d.Metallic >= 0.1f) return Metal;
        var c = d.Color;
        if (c.X > c.Y * 1.35f && c.X > c.Z * 1.35f) return RoofTiles;
        float luma = Vector3.Dot(c, new Vector3(0.2126f, 0.7152f, 0.0722f));
        return luma < 0.06f ? Metal : FibreCement;   // linear 0.06 ≈ sRGB 70
    }
}
