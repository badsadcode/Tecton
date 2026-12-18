using System.Numerics;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>A building's openings read back from its walls don't depend on which way it faces (D71).</summary>
public class TurnedShellTests
{
    [Theory]
    [InlineData("warehouse", 30f, 16f, 1)]
    [InlineData("church", 34f, 14f, 1)]
    [InlineData("apartments", 40f, 12f, 5)]
    [InlineData("garages", 24f, 6f, 1)]
    public void Openings_are_as_wide_whichever_way_the_building_faces(string type, float w, float d, int levels)
    {
        List<Opening> At(int degrees)
        {
            var turn = Matrix3x2.CreateRotation(degrees * MathF.PI / 180f);
            var ring = new[] { new Vector2(-w / 2, -d / 2), new(w / 2, -d / 2), new(w / 2, d / 2), new(-w / 2, d / 2) }.Select(p => Vector2.Transform(p, turn)).ToList();
            var b = BuildingGenerator.Generate(new BuildingRequest { Id = "turned", Seed = 5, Outer = new Ring(ring), Type = type, Levels = levels });
            return Shell.OpeningsOf(b);
        }
        static float[] Widths(List<Opening> o) => [.. o.Select(x => Vector2.Distance(x.A, x.B)).Order()];

        var straight = Widths(At(0));
        Assert.NotEmpty(straight);
        for (int degrees = 15; degrees < 360; degrees += 15)
        {
            var turned = Widths(At(degrees));
            Assert.True(straight.Length == turned.Length, $"{type} at {degrees}°: {turned.Length} openings, {straight.Length} unturned");
            for (int i = 0; i < straight.Length; i++)
                Assert.True(MathF.Abs(straight[i] - turned[i]) < 0.05f, $"{type} at {degrees}°: an opening {turned[i]:0.00} m wide, {straight[i]:0.00} m unturned");
        }
    }
}
