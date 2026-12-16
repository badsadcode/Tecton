using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>What materials are made of (D47): every material resolves to a known surface; styles tag their choices.</summary>
public class SurfacesTests
{
    private static Ring Rect(float w, float d) => new([new(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2)]);

    private static BuildingRequest Req(string type, ulong seed, int levels = 2, float decay = 0) => new()
    {
        Id = $"test:surf{type}{seed}", Seed = seed, Outer = Rect(14, 11), Type = type, Levels = levels, FromOsm = false, Decay = decay,
        Streets = [new StreetLine([new(-40, -12), new(40, -12)])],
    };

    [Theory]
    [InlineData("house")] [InlineData("barn")] [InlineData("shed")] [InlineData("industrial")] [InlineData("school")]
    [InlineData("apartments")] [InlineData("church")] [InlineData("garage")]
    public void Every_material_resolves_to_a_known_surface(string type)
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var b = BuildingGenerator.Generate(Req(type, seed, decay: seed > 3 ? 0.9f : 0));
            foreach (var d in b.Materials.Values)
            {
                var s = Surfaces.Of(d);
                Assert.True(s == Surfaces.None || Surfaces.All.Contains(s), $"{type}: {d.Role} → '{s}'");
            }
            Assert.NotEqual(Surfaces.None, Surfaces.Of(b.Materials["roof"]));
        }
    }

    [Fact]
    public void Walls_glass_and_roofs_get_sensible_defaults()
    {
        static MaterialDef M(string role, string hex, float metal = 0) => Kit.Mat(role, hex, 0.9f, metal);
        Assert.Equal(Surfaces.Plaster, Surfaces.Of(M("wall", "e6d6a2")));
        Assert.Equal(Surfaces.None, Surfaces.Of(M("glass", "2a3640")));
        Assert.Equal(Surfaces.RoofTiles, Surfaces.Of(M("roof", "8a3b2c")));
        Assert.Equal(Surfaces.FibreCement, Surfaces.Of(M("roof", "7b7b74")));
        Assert.Equal(Surfaces.Metal, Surfaces.Of(M("roof", "3b3d40")));
        Assert.Equal(Surfaces.Metal, Surfaces.Of(M("roof", "4a4c4e", 0.3f)));
        Assert.Equal(Surfaces.Brick, Surfaces.Of(Kit.Mat("wall", "e6d6a2", surface: Surfaces.Brick)));
    }

    [Fact]
    public void Plank_cottages_have_wooden_walls()
    {
        int wood = 0, plaster = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var b = BuildingGenerator.Generate(Req("house", seed, 1) with { StartYear = 1920 });
            var s = Surfaces.Of(b.Materials["wall"]);
            if (s == Surfaces.Wood) wood++; else if (s == Surfaces.Plaster) plaster++;
        }
        Assert.True(wood > 0 && plaster > 0, $"wood {wood}, plaster {plaster}");
    }
}
