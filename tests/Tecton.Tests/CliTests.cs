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
