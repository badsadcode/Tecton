using System.Text.Json;
using Tecton.Cli;

namespace Tecton.Tests;

public class CliTests
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tecton-cli").FullName;
    private string P => Path.Combine(_dir, "p.tct");

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = Cli.Cli.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    private static JsonElement Json(params string[] args)
    {
        var (_, o, _) = Run([.. args, "--json"]);
        return JsonDocument.Parse(o).RootElement;
    }

    [Fact]
    public void AgentWorkflow()
    {
        Assert.True(Json("new", P, "--name", "Działka").GetProperty("ok").GetBoolean());
        var site = Json("add", "site", P, "--name", "Plot").GetProperty("id").GetString()!;
        var house = Json("add", "building", P, "--parent", site, "--rect", "10x8", "--type", "house", "--levels", "2", "--name", "Dacha");
        var id = house.GetProperty("id").GetString()!;
        Assert.StartsWith("b_", id);

        var set = Json("set", P, "Dacha", "roof=gabled", "decay=0.3", "style=");
        Assert.Equal("gabled", set.GetProperty("node").GetProperty("properties").GetProperty("roof").GetString());

        var info = Json("info", P);
        Assert.Equal(id, info.GetProperty("nodes")[0].GetProperty("children")[0].GetProperty("id").GetString());

        var gen = Json("generate", P);
        var b = gen.GetProperty("buildings")[0];
        Assert.True(b.GetProperty("ok").GetBoolean());
        Assert.Equal("house", b.GetProperty("style").GetString());
        Assert.Equal("gabled", b.GetProperty("roof").GetString());

        Assert.Equal(Exit.Ok, Run("validate", P, "--generate").Code);
        var (code, _, _) = Run("export", P, "--out", Path.Combine(_dir, "out"));
        Assert.Equal(Exit.Ok, code);
        Assert.True(File.Exists(Path.Combine(_dir, "out", "Dacha", "Dacha.glb")));

        Assert.Equal(Exit.Ok, Run("remove", P, id).Code);
        Assert.Equal(0, Json("info", P).GetProperty("nodes")[0].GetProperty("children").GetArrayLength());
    }

    [Fact]
    public void ErrorsHaveExitCodesAndJson()
    {
        Assert.Equal(Exit.NotFound, Run("info", Path.Combine(_dir, "missing.tct")).Code);
        Assert.Equal(Exit.Usage, Run("frobnicate").Code);
        Run("new", P);
        Assert.Equal(Exit.Refused, Run("new", P).Code);                                  // exists, no --force
        Assert.Equal(Exit.Usage, Run("add", "building", P).Code);                        // no footprint
        Assert.Equal(Exit.Usage, Run("add", "building", P, "--rect", "5x5", "--levles", "3").Code);   // typo
        Run("add", "building", P, "--rect", "5x5", "--name", "A");
        var before = File.ReadAllText(P);
        var refused = Json("set", P, "A", "levels=0");
        Assert.False(refused.GetProperty("ok").GetBoolean());
        Assert.Equal(Exit.Refused, refused.GetProperty("error").GetProperty("exit_code").GetInt32());
        Assert.Equal(before, File.ReadAllText(P));                                       // nothing saved
        Assert.Equal(Exit.NotFound, Run("get", P, "Nobody").Code);

        File.WriteAllText(P, "{ \"format\": \"tecton.project\", \"oops\": 1 }");
        Assert.Equal(Exit.BadFile, Run("info", P).Code);
    }

    [Fact]
    public void ValidateFailsOnBadGeometry()
    {
        Run("new", P);
        Run("add", "building", P, "--footprint", "0,0 10,10 10,0 0,10", "--name", "Bowtie");
        var v = Json("validate", P);
        Assert.Equal("error", v.GetProperty("status").GetString());
        Assert.Equal(Exit.Failed, Run("validate", P).Code);
        Assert.Equal(Exit.Failed, Run("export", P, "--out", Path.Combine(_dir, "o")).Code);
    }

    [Fact]
    public void DiscoveryCommands()
    {
        var help = Json("help");
        Assert.True(help.GetProperty("commands").GetArrayLength() >= 10);
        var props = Json("properties", "--kind", "building").GetProperty("properties").EnumerateArray().Select(p => p.GetProperty("key").GetString()).ToList();
        Assert.Contains("levels", props);
        Assert.Contains("name", props);
        Assert.Contains(Json("styles").GetProperty("styles").EnumerateArray(), s => s.GetProperty("name").GetString() == "kamienica");
        Assert.Equal(Exit.Ok, Run("add", "--help").Code);
    }

    [Fact]
    public void DuplicateAndReferences()
    {
        Run("new", P);
        var id = Json("add", "building", P, "--rect", "10x8", "--name", "Dom").GetProperty("id").GetString()!;
        var dup = Json("duplicate", P, "Dom", "--offset", "15,0", "--variants");
        var copy = dup.GetProperty("copies")[0];
        Assert.Equal("Dom copy", copy.GetProperty("name").GetString());
        var props = Json("get", P, copy.GetProperty("id").GetString()!).GetProperty("node").GetProperty("properties");
        Assert.Equal("15,0,0", props.GetProperty("position").GetString());
        Assert.NotEqual(Json("get", P, id).GetProperty("node").GetProperty("properties").GetProperty("seed").GetString(), props.GetProperty("seed").GetString());

        var r = Json("add", "reference", P, "--image", "plan.png", "--width", "80", "--name", "Plan");
        Assert.StartsWith("r_", r.GetProperty("id").GetString());
        var v = Json("validate", P);
        Assert.Contains(v.GetProperty("issues").EnumerateArray(), i => i.GetProperty("code").GetString() == "reference.missing_image");
        Assert.Equal(Exit.Usage, Run("add", "reference", P, "--image", "x.png").Code);   // no width

        // a flag never swallows the next word: both nodes are duplicated
        Run("add", "building", P, "--rect", "6x6", "--name", "Shed", "--at", "0,30");
        var two = Json("duplicate", P, "--variants", "Dom", "Shed");
        Assert.Equal(2, two.GetProperty("copies").GetArrayLength());
    }

    [Fact]
    public void OsmImportRefreshAndGeo()
    {
        Run("new", P);
        var osm = Path.Combine(_dir, "street.osm");
        var data = OsmFixture.Street();
        // write the fixture as a file the CLI can read
        File.WriteAllText(osm, Xml(data));
        var r = Json("osm", "import", P, "--osm", osm, "--name", "Próżna", "--baltic-drive");
        Assert.True(r.GetProperty("ok").GetBoolean(), r.ToString());
        Assert.Equal(3, r.GetProperty("buildings").GetInt32());
        Assert.StartsWith("+proj=lcc", r.GetProperty("projection").GetString());
        var g = Json("geo", P, "--latlon", "52.23,21.0");
        var back = Json("geo", P, "--xz", $"{g.GetProperty("x").GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture)},{g.GetProperty("z").GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        Assert.Equal(52.23, back.GetProperty("lat").GetDouble(), 1e-6);
        var refresh = Json("osm", "refresh", P, "--osm", osm);
        Assert.Equal(0, refresh.GetProperty("updated").GetInt32());
        File.WriteAllText(osm, "<html>not osm</html>");
        Assert.Equal(Exit.BadFile, Run("osm", "refresh", P, "--osm", osm).Code);
        Assert.Equal(Exit.Usage, Run("osm", "import", P, "--around", "152,21").Code);
    }

    private static string Xml(OsmFixture f)
    {
        // OsmFixture builds OsmData; for the CLI test we need its XML, so rebuild it the same way
        var d = f.Data();
        var sb = new System.Text.StringBuilder("<?xml version=\"1.0\"?><osm version=\"0.6\">");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (d.Bounds is { } b) sb.Append(string.Format(inv, "<bounds minlat=\"{0}\" minlon=\"{1}\" maxlat=\"{2}\" maxlon=\"{3}\"/>", b.MinLat, b.MinLon, b.MaxLat, b.MaxLon));
        static string T(IReadOnlyDictionary<string, string> t) => string.Concat(t.Select(kv => $"<tag k=\"{System.Security.SecurityElement.Escape(kv.Key)}\" v=\"{System.Security.SecurityElement.Escape(kv.Value)}\"/>"));
        foreach (var n in d.Nodes.Values) sb.Append(string.Format(inv, "<node id=\"{0}\" lat=\"{1:R}\" lon=\"{2:R}\">{3}</node>", n.Id, n.Lat, n.Lon, T(n.Tags)));
        foreach (var w in d.Ways.Values) sb.Append($"<way id=\"{w.Id}\">{string.Concat(w.Nodes.Select(x => $"<nd ref=\"{x}\"/>"))}{T(w.Tags)}</way>");
        foreach (var r in d.Relations.Values) sb.Append($"<relation id=\"{r.Id}\">{string.Concat(r.Members.Select(m => $"<member type=\"{m.Type}\" ref=\"{m.Ref}\" role=\"{m.Role}\"/>"))}{T(r.Tags)}</relation>");
        return sb.Append("</osm>").ToString();
    }

    [Fact]
    public void PlanEditsFromTheCommandLine()
    {
        Run("new", P);
        Run("add", "building", P, "--rect", "10x8", "--name", "Dom", "--type", "house", "--style", "house", "--levels", "1", "--interior", "generated");
        var inside = Json("interior", P, "Dom");
        var rooms = inside.GetProperty("storeys")[0].GetProperty("rooms").EnumerateArray().ToList();
        var bedroom = rooms.First(r => r.GetProperty("kind").GetString() == "bedroom").GetProperty("id").GetString()!;
        var piece = inside.GetProperty("storeys")[0].GetProperty("furniture")[0].GetProperty("id").GetString()!;
        Assert.Equal(Exit.Ok, Run("plan", P, "Dom", "room", bedroom.Split('/').Last(), "--kind", "kitchen", "--name", "Kuchnia").Code);
        Assert.Equal(Exit.Ok, Run("plan", P, "Dom", "furniture", piece, "--move", "0.5,0", "--turn", "1").Code);
        var after = Json("interior", P, "Dom").GetProperty("storeys")[0];
        var room = after.GetProperty("rooms").EnumerateArray().Single(r => r.GetProperty("id").GetString() == bedroom);
        Assert.Equal("Kuchnia", room.GetProperty("name").GetString());
        Assert.Equal("bedroom", room.GetProperty("generated_kind").GetString());
        Assert.Equal(Exit.Ok, Run("plan", P, "Dom", "reset").Code);
        Assert.Equal(Exit.NotFound, Run("plan", P, "Dom", "room", "nope").Code);
        Assert.Equal(Exit.Usage, Run("plan", P, "Dom", "room", bedroom).Code);   // nothing to change
    }

    [Fact]
    public void RenderWritesAPicture()
    {
        Run("new", P);
        Run("add", "building", P, "--rect", "10x8", "--name", "A");
        var png = Path.Combine(_dir, "pics", "a.png");
        var r = Json("render", P, "--out", png, "--width", "120", "--height", "80", "--top");
        Assert.True(r.GetProperty("ok").GetBoolean());
        Assert.Equal(1, r.GetProperty("buildings").GetInt32());
        Assert.True(new FileInfo(png).Length > 100);
        Assert.Equal(Exit.Usage, Run("render", P, "--out", png, "--width", "0").Code);
    }

    [Fact]
    public void ProjectGeoSettings()
    {
        Run("new", P);
        var r = Json("project", P, "projection=+proj=lcc +lat_1=53 +lat_2=67 +lat_0=58 +lon_0=20", "origin=1500,-3200", "latitude=52.23");
        Assert.Equal(1500, r.GetProperty("geo").GetProperty("origin")[0].GetSingle());
        Assert.StartsWith("+proj=lcc", Json("info", P).GetProperty("geo").GetProperty("projection").GetString());
    }
}
