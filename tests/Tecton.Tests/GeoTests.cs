using Tecton.Geo;

namespace Tecton.Tests;

/// <summary>Expected values from pyproj 3.8 (PROJ), the reference Baltic Drive's importer uses.</summary>
public class ProjectionTests
{
    [Theory]
    [InlineData(52.2297, 21.0122, 69269.4184, -639731.0742)]     // Warsaw
    [InlineData(58.0, 20.0, 0, 0)]                                // the origin
    [InlineData(56.9496, 24.1052, 248189.7717, -108518.4996)]    // Riga
    [InlineData(54.352, 18.6466, -87775.2398, -403291.9606)]     // Gdańsk
    public void LambertConformalConicMatchesPyproj(double lat, double lon, double e, double n)
    {
        var p = Projection.Parse(Projection.BalticDrive);
        var (x, y) = p.Forward(lat, lon);
        Assert.Equal(e, x, 0.002);
        Assert.Equal(n, y, 0.002);
        var (la, lo) = p.Inverse(x, y);
        Assert.Equal(lat, la, 1e-8);
        Assert.Equal(lon, lo, 1e-8);
    }

    [Theory]
    [InlineData(52.2297, 21.0122, 150.3171, -33.3792)]
    [InlineData(52.25, 21.05, 2731.7912, 2226.1922)]
    [InlineData(52.1, 20.9, -7537.7357, -14459.4536)]
    public void TransverseMercatorMatchesPyproj(double lat, double lon, double e, double n)
    {
        var p = Projection.Parse("+proj=tmerc +lat_0=52.23 +lon_0=21.01 +k=1 +x_0=0 +y_0=0 +ellps=WGS84 +units=m");
        var (x, y) = p.Forward(lat, lon);
        Assert.Equal(e, x, 0.002);
        Assert.Equal(n, y, 0.002);
        var (la, lo) = p.Inverse(x, y);
        Assert.Equal(lat, la, 1e-8);
        Assert.Equal(lon, lo, 1e-8);
    }

    [Theory]
    [InlineData("+proj=merc +ellps=WGS84")]
    [InlineData("+proj=lcc +lat_1=53 +lat_2=67 +ellps=GRS80")]
    [InlineData("+proj=tmerc +lat_0=52 +units=ft")]
    [InlineData("+proj=tmerc +lat_0=52 +towards=mars")]
    [InlineData("proj=tmerc")]
    public void RefusesWhatItCantDoFaithfully(string proj) => Assert.Throws<FormatException>(() => Projection.Parse(proj));

    [Fact]
    public void LocalIsCentredAndReadable()
    {
        var s = Projection.Local(52.236912345, 21.0039);
        Assert.Equal("+proj=tmerc +lat_0=52.236912 +lon_0=21.0039 +k=1 +x_0=0 +y_0=0 +ellps=WGS84 +units=m +no_defs", s);
        var (x, y) = Projection.Parse(s).Forward(52.236912, 21.0039);
        Assert.Equal(0, x, 1e-6); Assert.Equal(0, y, 1e-6);
    }
}
