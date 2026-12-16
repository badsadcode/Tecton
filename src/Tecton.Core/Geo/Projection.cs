using System.Globalization;

namespace Tecton.Geo;

/// <summary>
/// A map projection from latitude/longitude (WGS84, degrees) to metres east and north. Tecton reads the PROJ strings
/// a project stores (T5) and understands the two it needs, without depending on PROJ itself:
/// <list type="bullet">
/// <item><c>+proj=lcc</c>: Lambert conformal conic, two standard parallels (Baltic Drive's map, its Projection.cs).</item>
/// <item><c>+proj=tmerc</c>: transverse Mercator; centred on a site it is Tecton's default "local" projection,
/// distortion under 1 mm per kilometre near the centre.</item>
/// </list>
/// Both are ellipsoidal (WGS84), and checked against pyproj to the millimetre in the tests.
/// </summary>
public abstract class Projection
{
    protected const double A = 6378137.0, F = 1 / 298.257223563;
    protected static readonly double E2 = F * (2 - F), E = Math.Sqrt(E2);
    protected const double Deg = Math.PI / 180;

    /// <summary>The PROJ string this was made from, normalised.</summary>
    public abstract string Proj { get; }

    public abstract (double East, double North) Forward(double lat, double lon);

    /// <summary>The inverse, by Newton's method on <see cref="Forward"/>: simple, and accurate to well under a millimetre.</summary>
    public virtual (double Lat, double Lon) Inverse(double east, double north)
    {
        double lat = 0, lon = 0;
        // a first guess from the projection's own centre
        (lat, lon) = Centre;
        for (var i = 0; i < 30; i++)
        {
            var (e, n) = Forward(lat, lon);
            double de = east - e, dn = north - n;
            if (Math.Abs(de) < 1e-6 && Math.Abs(dn) < 1e-6) break;
            const double h = 1e-6;
            var (e1, n1) = Forward(lat + h, lon);
            var (e2, n2) = Forward(lat, lon + h);
            double a = (e1 - e) / h, b = (e2 - e) / h, c = (n1 - n) / h, d = (n2 - n) / h;
            var det = a * d - b * c;
            if (Math.Abs(det) < 1e-12) break;
            lat += (d * de - b * dn) / det;
            lon += (-c * de + a * dn) / det;
        }
        return (lat, lon);
    }

    protected abstract (double Lat, double Lon) Centre { get; }

    /// <summary>A transverse Mercator centred on a point: Tecton's default for projects without a projection.</summary>
    public static string Local(double lat, double lon) => Inv($"+proj=tmerc +lat_0={lat:0.######} +lon_0={lon:0.######} +k=1 +x_0=0 +y_0=0 +ellps=WGS84 +units=m +no_defs");

    /// <summary>Baltic Drive's map projection (its Projection.cs and tools/osm_import/common.py).</summary>
    public const string BalticDrive = "+proj=lcc +lat_1=53 +lat_2=67 +lat_0=58 +lon_0=20 +ellps=WGS84 +units=m +no_defs";

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>Reads a PROJ string. Throws <see cref="FormatException"/> for anything Tecton can't do faithfully.</summary>
    public static Projection Parse(string proj)
    {
        var p = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in proj.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!part.StartsWith('+')) throw new FormatException($"'{part}' is not a +key=value PROJ parameter");
            var eq = part.IndexOf('=');
            p[eq < 0 ? part[1..] : part[1..eq]] = eq < 0 ? "" : part[(eq + 1)..];
        }
        double Num(string key, double fallback = 0) =>
            p.TryGetValue(key, out var v) ? double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture) : fallback;
        if (p.TryGetValue("ellps", out var ellps) && ellps != "WGS84" || p.TryGetValue("datum", out var datum) && datum != "WGS84")
            throw new FormatException("only the WGS84 ellipsoid is supported");
        if (p.TryGetValue("units", out var units) && units != "m") throw new FormatException("only metres are supported");
        foreach (var k in p.Keys)
            if (k is not ("proj" or "lat_0" or "lat_1" or "lat_2" or "lon_0" or "k" or "k_0" or "x_0" or "y_0" or "ellps" or "datum" or "units" or "no_defs" or "type" or "towgs84"))
                throw new FormatException($"the PROJ parameter +{k} is not supported");
        return p.GetValueOrDefault("proj") switch
        {
            "lcc" => new Lcc(Num("lat_1"), Num("lat_2", Num("lat_1")), Num("lat_0"), Num("lon_0"), Num("x_0"), Num("y_0"), proj),
            "tmerc" => new TransverseMercator(Num("lat_0"), Num("lon_0"), Num("k", Num("k_0", 1)), Num("x_0"), Num("y_0"), proj),
            var other => throw new FormatException($"projection '{other ?? "(none)"}' is not supported (lcc and tmerc are)"),
        };
    }

    private sealed class Lcc : Projection
    {
        private readonly double _n, _f, _rho0, _lon0, _x0, _y0, _lat0;
        private readonly string _proj;
        public override string Proj => _proj;
        protected override (double Lat, double Lon) Centre => (_lat0, _lon0 / Deg);

        public Lcc(double lat1, double lat2, double lat0, double lon0, double x0, double y0, string proj)
        {
            static double M(double phi) => Math.Cos(phi) / Math.Sqrt(1 - E2 * Math.Sin(phi) * Math.Sin(phi));
            double p1 = lat1 * Deg, p2 = lat2 * Deg, p0 = lat0 * Deg;
            double m1 = M(p1), m2 = M(p2), t1 = T(p1), t2 = T(p2), t0 = T(p0);
            _n = Math.Abs(p1 - p2) < 1e-12 ? Math.Sin(p1) : (Math.Log(m1) - Math.Log(m2)) / (Math.Log(t1) - Math.Log(t2));
            _f = m1 / (_n * Math.Pow(t1, _n));
            _rho0 = A * _f * Math.Pow(t0, _n);
            (_lon0, _x0, _y0, _lat0, _proj) = (lon0 * Deg, x0, y0, lat0, proj);
        }

        private static double T(double phi)
        {
            var s = E * Math.Sin(phi);
            return Math.Tan(Math.PI / 4 - phi / 2) / Math.Pow((1 - s) / (1 + s), E / 2);
        }

        public override (double East, double North) Forward(double lat, double lon)
        {
            var rho = A * _f * Math.Pow(T(lat * Deg), _n);
            var theta = _n * (lon * Deg - _lon0);
            return (_x0 + rho * Math.Sin(theta), _y0 + _rho0 - rho * Math.Cos(theta));
        }
    }

    /// <summary>Krüger's series to the 4th order of n (Karney 2011): sub-millimetre within a few thousand km.</summary>
    private sealed class TransverseMercator : Projection
    {
        private static readonly double N = F / (2 - F);
        private static readonly double Ar = A / (1 + N) * (1 + N * N / 4 + Math.Pow(N, 4) / 64);
        private static readonly double[] Alpha =
        [
            N / 2 - 2 * N * N / 3 + 5 * Math.Pow(N, 3) / 16 + 41 * Math.Pow(N, 4) / 180,
            13 * N * N / 48 - 3 * Math.Pow(N, 3) / 5 + 557 * Math.Pow(N, 4) / 1440,
            61 * Math.Pow(N, 3) / 240 - 103 * Math.Pow(N, 4) / 140,
            49561 * Math.Pow(N, 4) / 161280,
        ];
        private readonly double _lat0, _lon0, _k0, _x0, _y0, _xi0;
        private readonly string _proj;
        public override string Proj => _proj;
        protected override (double Lat, double Lon) Centre => (_lat0, _lon0);

        public TransverseMercator(double lat0, double lon0, double k0, double x0, double y0, string proj)
        {
            (_lat0, _lon0, _k0, _x0, _y0, _proj) = (lat0, lon0, k0, x0, y0, proj);
            _xi0 = Xi(lat0 * Deg, 0).Xi;
        }

        private static (double Xi, double Eta) Xi(double phi, double dl)
        {
            var t = Math.Sinh(Math.Atanh(Math.Sin(phi)) - E * Math.Atanh(E * Math.Sin(phi)));
            var xiP = Math.Atan2(t, Math.Cos(dl));
            var etaP = Math.Atanh(Math.Sin(dl) / Math.Sqrt(1 + t * t));
            double xi = xiP, eta = etaP;
            for (var j = 1; j <= 4; j++)
            {
                xi += Alpha[j - 1] * Math.Sin(2 * j * xiP) * Math.Cosh(2 * j * etaP);
                eta += Alpha[j - 1] * Math.Cos(2 * j * xiP) * Math.Sinh(2 * j * etaP);
            }
            return (xi, eta);
        }

        public override (double East, double North) Forward(double lat, double lon)
        {
            var (xi, eta) = Xi(lat * Deg, (lon - _lon0) * Deg);
            return (_x0 + _k0 * Ar * eta, _y0 + _k0 * Ar * (xi - _xi0));
        }
    }
}
