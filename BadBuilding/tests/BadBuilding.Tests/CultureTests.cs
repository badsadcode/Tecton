using System.Globalization;
using BadBuilding.Cli;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>The same building whatever language the PC speaks (D63).</summary>
public class CultureTests
{
    [Theory]
    [InlineData("pl-PL")]   // 12,8
    [InlineData("sv-SE")]   // a minus sign of its own
    public void A_building_is_the_same_in_every_culture(string culture)
    {
        // some of each kind: refusals with numbers in them (interiors), ids with numbers in them (offices, industry)
        var entries = Corpus.Build(null).Where(e => e.Id.StartsWith("forced:")).ToList();
        Assert.NotEmpty(entries);
        // and one sure to be refused: "too small for a room (2.4 x 2.2 m)"
        entries.Add(new Corpus.Entry("shed", "shed", new BuildingRequest { Id = "shed", Seed = 1, Type = "garage", Outer = new Ring([new(0, 0), new(2.4f, 0), new(2.4f, 2.2f), new(0, 2.2f)]) }));
        var invariant = In(CultureInfo.InvariantCulture, () => entries.Select(Everything).ToList());
        var here = In(CultureInfo.GetCultureInfo(culture), () => entries.Select(Everything).ToList());
        Assert.Contains(invariant, t => t.Contains("(2.4 x 2.2 m)"));
        Assert.Equal(invariant, here);
    }

    [Fact]
    public void The_callers_culture_is_put_back()
    {
        var pl = CultureInfo.GetCultureInfo("pl-PL");
        In(pl, () =>
        {
            foreach (var e in Corpus.Build(null).Where(e => e.Id.StartsWith("forced:")).Take(4)) Everything(e);
            Assert.Equal(pl, CultureInfo.CurrentCulture);
            return 0;
        });
    }

    /// <summary>The fingerprint, every id and every message of a building and its interior.</summary>
    private static string Everything(Corpus.Entry e)
    {
        var b = BuildingGenerator.Generate(e.Request);
        var why = "";
        if (Shell.Of(b) is { } s) InteriorGenerator.Generate(s, out why);
        return string.Join("\n", b.Modules.Select(m => m.Id).Concat(b.Markers.Select(m => m.Id))
            .Concat(b.Report.Issues.Select(i => i.Message)).Append(why).Append(Fingerprint.Of(e).ToString()));
    }

    private static T In<T>(CultureInfo culture, Func<T> f)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try { return f(); }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
