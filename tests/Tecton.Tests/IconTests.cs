using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Tecton.Tests;

/// <summary>The app's icons (T45, docs/ICONS.md): Tom's pack, as the app's own icon loader reads it.</summary>
public class IconTests
{
    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    private static string Icons => Path.Combine(Root(), "src", "Tecton.App", "Assets", "icons");

    [Fact]
    public void EveryIconTheAppNamesIsThere()
    {
        var app = Path.Combine(Root(), "src", "Tecton.App");
        var names = new HashSet<string>();
        foreach (var f in Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories).Where(f => (f.EndsWith(".cs") || f.EndsWith(".axaml")) && !f.Contains("/obj/") && !f.Contains("/bin/")))
        {
            var text = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(text, "NameOfIcon=\"([a-z0-9/-]+)\"|Icon\\(\"([a-z0-9/-]+)\"|Icon\\.With\\(\"([a-z0-9/-]+)\"|\"(node-[a-z]+)\""))
                foreach (var g in m.Groups.Values.Skip(1).Where(g => g.Success)) names.Add(g.Value);
            // the floor plan's buttons name their icon last: Btn("…", () => …, "icon")
            if (f.EndsWith("FloorPlanView.cs"))
                foreach (Match m in Regex.Matches(text, "\\), \"([a-z0-9-]+)\"\\)")) names.Add(m.Groups[1].Value);
        }
        names.RemoveWhere(n => n.StartsWith("app/"));
        Assert.True(names.Count >= 30, $"found only {names.Count} icon names in the app's code");
        foreach (var n in names) Assert.True(File.Exists(Path.Combine(Icons, n + ".svg")), $"the app uses an icon '{n}' that isn't in Assets/icons");
        Assert.True(File.Exists(Path.Combine(Root(), "src", "Tecton.App", "Assets", "app", "tecton-app.svg")));
    }

    [Fact]
    public void TheIconsAreWhatTheLoaderReads()
    {
        var files = Directory.GetFiles(Icons, "*.svg");
        Assert.True(files.Length >= 40, $"{files.Length} icons: Tom's pack is 40, and icons added since go beside them (docs/ICONS.md)");
        foreach (var f in files.Append(Path.Combine(Root(), "src", "Tecton.App", "Assets", "app", "tecton-app.svg")))
        {
            var doc = XDocument.Load(f);
            foreach (var e in doc.Descendants())
            {
                Assert.Contains(e.Name.LocalName, new[] { "svg", "path", "circle", "rect", "g" });
                Assert.Null(e.Attribute(XNamespace.Get("http://www.w3.org/1999/xlink") + "href"));
                Assert.Null(e.Attribute("href"));
            }
            if (!f.EndsWith("tecton-app.svg"))
            {
                Assert.Equal("0 0 24 24", doc.Root!.Attribute("viewBox")?.Value);
                Assert.Equal("currentColor", doc.Root.Attribute("stroke")?.Value);
            }
        }
    }

    [Fact]
    public void TheIconsAreTomsPackUnchanged()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "docs", "icons", "manifest.json")));
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var file = Path.Combine(Root(), e.GetProperty("file").GetString()!);
            Assert.Equal(e.GetProperty("sha256").GetString(), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant());
        }
    }
}
