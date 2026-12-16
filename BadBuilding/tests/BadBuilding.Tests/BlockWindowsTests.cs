using System.Runtime.CompilerServices;
using BadBuilding.Cli;
using BadBuilding.Generation;
using BadBuilding.Interior;

namespace BadBuilding.Tests;

/// <summary>The block's walls between rooms miss the windows (D58), as the tenement's always did (D49).</summary>
public class BlockWindowsTests
{
    private static string Samples([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "samples", "warsaw.json"));

    [Theory]
    [InlineData("osm:w32792751")]   // the long PRL slab, 17 storeys
    [InlineData("osm:w31400111")]   // post-war infill
    public void A_real_Warsaw_blocks_walls_miss_its_windows(string id)
    {
        var sample = Cli.Samples.Load(Samples()).First(x => x.Request.Id == id);
        var b = BuildingGenerator.Generate(sample.Request);
        var s = Shell.Of(b);
        Assert.NotNull(s);
        var m = InteriorGenerator.Generate(s!, out var why);
        Assert.True(m != null, why);
        Assert.Equal("block", m!.Plan!.Archetype);
        var blocked = InteriorGenerator.Check(s!, m.Plan).Issues.Where(i => i.Code == "plan.window_blocked").Select(i => i.Message).ToList();
        Assert.True(blocked.Count == 0, string.Join("\n", blocked.Take(5)));
    }

    [Theory]
    [InlineData("syn:slab", 60)]        // was 415 walls into windows before D58
    [InlineData("game:169", 30)]        // was 195
    [InlineData("osm:w25896112", 10)]   // a real Warsaw block, was 59
    // D62: these three read 0 before only because their boxes reached outside the footprint and the check stopped
    // there; fitted inside it, their back walls are seen (and their balcony doors), and these are what's left: walls
    // the staircase fixes meeting the end walls' balcony doors, a back room's wall with no clear place
    // (33 since D69: a wing opened at its end, whose dividing wall meets one window on each of 11 storeys)
    [InlineData("osm:w28759009", 33)]   // the long PRL slab, 11 storeys: 452 rooms
    [InlineData("osm:w33760221", 20)]   // post-war infill: 143 rooms
    [InlineData("osm:w25896113", 8)]    // a five-storey PRL block: 100 rooms
    public void Blocks_whose_walls_ran_into_windows_now_mostly_miss_them(string id, int most)
    {
        var e = Corpus.Build(Samples()).First(x => x.Id == id);
        var b = BuildingGenerator.Generate(e.Request);
        var s = Shell.Of(b)!;
        var m = InteriorGenerator.Generate(s, out var why);
        Assert.True(m != null, why);
        Assert.DoesNotContain(m!.Report.Issues, i => i.Severity == Validation.Severity.Error);
        int blocked = InteriorGenerator.Check(s, m.Plan!).Issues.Count(i => i.Code == "plan.window_blocked");
        Assert.True(blocked <= most, $"{blocked} walls run into windows (at most {most})");
    }
}
