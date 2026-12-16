using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using BadBuilding.Cli;
using BadBuilding.Generation;
using BadBuilding.Interior;
using BadBuilding.Model;

namespace BadBuilding.Tests;

/// <summary>
/// The safety net (D56): games store no buildings, they generate them from the same requests every time (Baltic
/// Drive: all of Poland), so every change to the generator changes buildings in the game. These tests make that
/// visible: a fingerprint of every building of a fixed set (<see cref="Corpus"/>), exterior and interior, compared
/// with the golden file <c>Golden/buildings.json</c>. A change that is meant (a new style, a fix) is accepted by
/// running the tests with <c>BADBUILDING_GOLDEN=accept</c>, which rewrites the golden file: commit it with the change,
/// and the diff says which buildings it changed.
/// </summary>
public class SafetyNetTests(SafetyNetTests.Net net) : IClassFixture<SafetyNetTests.Net>
{
    /// <summary>The set and its fingerprints, worked out once for the class.</summary>
    public sealed class Net
    {
        public string Root { get; } = Locate();
        public List<Corpus.Entry> Entries { get; }
        public Dictionary<string, Print> Prints { get; }

        public Net()
        {
            Entries = Corpus.Build(Path.Combine(Root, "samples", "warsaw.json"));
            Prints = Entries.ToDictionary(e => e.Id, e => Fingerprint.Of(e));
        }

        private static string Locate([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));
    }

    public sealed record Print(string Kind, string Style, int Triangles, string Exterior, string Interior, int Rooms);

    private string GoldenPath => Path.Combine(net.Root, "tests", "BadBuilding.Tests", "Golden", "buildings.json");

    [Fact]
    public void Every_building_is_the_same_as_in_the_golden_file()
    {
        var accept = Environment.GetEnvironmentVariable("BADBUILDING_GOLDEN") == "accept";
        if (accept || !File.Exists(GoldenPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GoldenPath)!);
            File.WriteAllText(GoldenPath, Golden.Write(net.Prints));
            Assert.True(accept, $"No golden file yet: written to {GoldenPath}. Commit it.");
            return;
        }
        var golden = Golden.Read(File.ReadAllText(GoldenPath));
        var changed = net.Prints.Where(p => !golden.TryGetValue(p.Key, out var g) || g != p.Value).Select(p => p.Key).ToList();
        var gone = golden.Keys.Where(k => !net.Prints.ContainsKey(k)).ToList();
        if (changed.Count == 0 && gone.Count == 0) return;
        var sb = new StringBuilder();
        sb.AppendLine($"{changed.Count} of {net.Prints.Count} buildings changed{(gone.Count > 0 ? $", {gone.Count} left the set" : "")}.");
        sb.AppendLine("Every change to a building is a change in the game (D56). If this one is meant, accept it:");
        sb.AppendLine("  BADBUILDING_GOLDEN=accept dotnet test --filter Every_building_is_the_same");
        sb.AppendLine("and commit Golden/buildings.json with the change. By style:");
        foreach (var g in changed.GroupBy(k => net.Prints[k].Style).OrderByDescending(g => g.Count()))
            sb.AppendLine($"  {g.Key}: {g.Count()}");
        foreach (var k in changed.Take(25))
        {
            var p = net.Prints[k];
            golden.TryGetValue(k, out var was);
            string what = was == null ? "new" : string.Join(", ", new[]
            {
                was.Style != p.Style ? $"style {was.Style} -> {p.Style}" : null,
                was.Triangles != p.Triangles ? $"triangles {was.Triangles} -> {p.Triangles}" : null,
                was.Exterior != p.Exterior ? "exterior" : null,
                was.Interior != p.Interior ? $"interior ({was.Rooms} -> {p.Rooms} rooms)" : null,
            }.Where(x => x != null));
            sb.AppendLine($"  {k} ({p.Kind}): {what}");
        }
        foreach (var k in gone.Take(10)) sb.AppendLine($"  {k}: no longer in the set");
        Assert.Fail(sb.ToString());
    }

    [Fact]
    public void Every_generated_plan_passes_its_own_check()
    {
        // D62: the generator builds its plans without checking them; the check found eight that broke its rules (boxes
        // past an L's inner corner, 1.0 m doors). Every plan the corpus generates must pass it.
        var bad = new ConcurrentBag<string>();
        Parallel.ForEach(net.Entries, e =>
        {
            var s = Shell.Of(BuildingGenerator.Generate(e.Request));
            if (s == null || InteriorGenerator.Plan(s, out _) is not { } plan) return;
            var rep = InteriorGenerator.Check(s, plan);
            if (rep.HasErrors) bad.Add($"{e.Id}: {rep.Issues.First(i => i.Severity == Validation.Severity.Error).Message}");
        });
        Assert.True(bad.IsEmpty, $"{bad.Count} plans fail their own check:\n" + string.Join("\n", bad.OrderBy(x => x).Take(10)));
    }

    [Fact]
    public void Many_threads_make_the_same_buildings_as_one()
    {
        // games generate on worker threads, many buildings at once (Baltic Drive's map streaming)
        var par = new ConcurrentDictionary<string, Print>();
        Parallel.ForEach(net.Entries, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(4, Environment.ProcessorCount) },
            e => par[e.Id] = Fingerprint.Of(e));
        var differ = net.Prints.Where(p => par[p.Key] != p.Value).Select(p => p.Key).ToList();
        Assert.True(differ.Count == 0, $"{differ.Count} buildings came out different on many threads: {string.Join(", ", differ.Take(10))}");
    }

    [Fact]
    public void Furnished_and_bare_interiors_on_many_threads_at_once_dont_mix()
    {
        // Tecton generates bare interiors (room kinds edited, furnished after) while a game furnishes its own: said
        // per call, no shared switch to trip over (D56)
        var shells = net.Entries.Select(e => Shell.Of(BuildingGenerator.Generate(e.Request))).OfType<Shell>().Take(24).ToList();
        var furnished = shells.Select(s => InteriorGenerator.Generate(s, out _, true)?.Furniture.Count ?? -1).ToList();
        Assert.Contains(furnished, n => n > 0);
        var work = Enumerable.Range(0, shells.Count * 4).Select(i => (Shell: shells[i % shells.Count], Furnish: i % 2 == 0, I: i % shells.Count)).ToList();
        var bad = new ConcurrentBag<string>();
        Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(4, Environment.ProcessorCount) }, w =>
        {
            int n = InteriorGenerator.Generate(w.Shell, out _, w.Furnish)?.Furniture.Count ?? -1;
            int want = furnished[w.I] < 0 ? -1 : w.Furnish ? furnished[w.I] : 0;
            if (n != want) bad.Add($"{w.Shell.Id} furnish={w.Furnish}: {n} pieces, not {want}");
        });
        Assert.Empty(bad);
    }

    [Fact]
    public void A_shell_saved_as_json_plans_the_same_interior()
    {
        // Baltic Drive saves a flat safehouse's shell (System.Text.Json, fields included, its D88) and plans the
        // interior again from it after loading
        var opts = new JsonSerializerOptions { IncludeFields = true };
        int n = 0;
        foreach (var e in net.Entries)
        {
            var b = BuildingGenerator.Generate(e.Request);
            if (Shell.Of(b) is not { } shell) continue;
            var back = JsonSerializer.Deserialize<Shell>(JsonSerializer.Serialize(shell, opts), opts)!;
            Assert.Equal(Fingerprint.Interior(shell).Hash, Fingerprint.Interior(back).Hash);
            n++;
        }
        Assert.True(n >= 40, $"only {n} buildings with shells: the set should have plenty");
    }

    [Fact]
    public void The_hash_games_seed_with_stays_the_same()
    {
        // games pick furniture models and loot with it (Baltic Drive: Rng.Fnv1a(item.Id))
        Assert.Equal(0xcbf29ce484222325UL, Rng.Fnv1a(""));
        Assert.Equal(0xaf63dc4c8601ec8cUL, Rng.Fnv1a("a"));
        Assert.Equal(0x85944171f73967e8UL, Rng.Fnv1a("foobar"));
    }

    [Fact]
    public void The_net_covers_every_style_and_every_interior()
    {
        var styles = net.Prints.Values.Select(p => p.Style).ToHashSet();
        foreach (var s in new[] { "prl_block", "kamienica", "industrial", "office", "house", "farm", "garages", "civic", "apartments",
                     "socrealism", "brutalism", "orthodox_church", "mosque", "church", "plain" })
            Assert.Contains(s, styles);
        // and the game-like requests choose many of them on their own
        Assert.True(net.Prints.Where(p => p.Key.StartsWith("game:")).Select(p => p.Value.Style).Distinct().Count() >= 10);
        // interiors of every kind that has them
        foreach (var s in Shell.Styles)
            Assert.Contains(net.Prints.Values, p => p.Style == s && p.Rooms > 0);
    }
}

/// <summary>A building's fingerprint: everything a game reads from it, to the millimetre, hashed (D56).</summary>
internal static class Fingerprint
{
    public static SafetyNetTests.Print Of(Corpus.Entry e)
    {
        var b = BuildingGenerator.Generate(e.Request);
        var h = new Hasher();
        h.S(b.Plan?.Style ?? "-");
        if (b.Plan is { } plan)
        {
            h.I(plan.Levels.Value); h.F(plan.Height.Value); h.S(plan.Roof.Value); h.S(plan.RoofShape.ToString()); h.F(plan.Datum); h.F(plan.StoreyHeight);
        }
        foreach (var i in b.Report.Issues) { h.S(i.Severity.ToString()); h.S(i.Code); }
        int tris = 0;
        foreach (var m in b.Modules)
        {
            h.S(m.Id); h.S(m.Type); h.S(m.Tier.ToString()); h.I(m.Lods); h.S(m.ParentId ?? "-");
            Mesh(h, m.Mesh);
            tris += m.Mesh.TriangleCount;
        }
        foreach (var (role, mat) in b.Materials.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            h.S(role); h.V(mat.Color); h.F(mat.Roughness); h.F(mat.Metallic); h.F(mat.Alpha); h.S(mat.Surface ?? "-");
        }
        foreach (var mk in b.Markers) { h.S(mk.Id); h.S(mk.Kind); h.V(mk.Position); h.V(mk.Direction); h.F(mk.Size.X); h.F(mk.Size.Y); }
        var shell = Shell.Of(b);
        var (inside, rooms) = shell == null ? ("-", 0) : Interior(shell);
        return new SafetyNetTests.Print(e.Kind, b.Plan?.Style ?? "-", tris, h.Hex, inside, rooms);
    }

    public static (string Hash, int Rooms) Interior(Shell shell)
    {
        var m = InteriorGenerator.Generate(shell, out var why);
        if (m == null) return ($"none: {why}", 0);
        var h = new Hasher();
        foreach (var r in m.Rooms)
        {
            h.S(r.Id); h.S(r.Kind); h.I(r.Storey); h.S(r.Flat ?? "-");
            foreach (var q in r.Rects) { h.F(q.Min.X); h.F(q.Min.Y); h.F(q.Max.X); h.F(q.Max.Y); }
        }
        foreach (var d in m.Doors) { h.S(d.Id); h.S(d.From); h.S(d.To); h.V(d.Position); h.V(d.Normal); h.F(d.Width); h.F(d.Height); }
        foreach (var f in m.Furniture)
        {
            h.S(f.Id); h.S(f.Kind); h.S(f.Room); h.F(f.Min.X); h.F(f.Min.Y); h.F(f.Max.X); h.F(f.Max.Y); h.F(f.Height); h.F(f.Facing.X); h.F(f.Facing.Y); h.F(f.Floor);
            Mesh(h, f.Shape);
        }
        foreach (var c in m.Colliders) { h.V(c.Centre); h.V(c.Half); h.V(c.AxisX); h.V(c.AxisY); }
        foreach (var mk in m.Markers) { h.S(mk.Id); h.S(mk.Kind); h.V(mk.Position); h.V(mk.Direction); }
        foreach (var a in m.Apertures) { h.I(a.Storey); h.S(a.Kind); h.F(a.Line); h.F(a.A0); h.F(a.A1); h.F(a.Y0); h.F(a.Y1); }
        foreach (var e in m.Entrances) h.S(e.Id);
        foreach (var e in m.Sealed) h.S(e.Id);
        foreach (var i in m.Report.Issues) { h.S(i.Severity.ToString()); h.S(i.Code); }
        foreach (var (role, mat) in m.Materials.OrderBy(kv => kv.Key, StringComparer.Ordinal)) { h.S(role); h.V(mat.Color); }
        Mesh(h, m.Mesh);
        return (h.Hex, m.Rooms.Count);
    }

    private static void Mesh(Hasher h, Geometry.Mesh mesh)
    {
        h.I(mesh.Positions.Count);
        foreach (var p in mesh.Positions) h.V(p);
        foreach (var n in mesh.Normals) h.V(n);
        foreach (var uv in mesh.Uvs) { h.F(uv.X); h.F(uv.Y); }
        foreach (var (role, idx) in mesh.Groups) { h.S(role); h.I(idx.Count); foreach (var i in idx) h.I(i); }
    }

    /// <summary>FNV-1a over the values, floats to the millimetre (or the thousandth): small enough to read past the last
    /// bit two machines may disagree on, fine enough to see any real change.</summary>
    private sealed class Hasher
    {
        private ulong _h = 0xcbf29ce484222325UL;
        private void B(ulong v) { for (int i = 0; i < 8; i++) { _h ^= (v >> (8 * i)) & 0xff; _h *= 0x100000001b3UL; } }
        public void I(long v) => B((ulong)v);
        // The steps are a millimetre, but their edges sit at x.362 mm, not at the half (D63): buildings are designed in
        // round numbers, so halves are common (a 6.5 cm trim, halved) and the last bit tips them either way.
        public void F(float v) => I(float.IsFinite(v) ? (long)Math.Floor(v * 1000.0 + 0.638) : long.MinValue);
        public void V(Vector3 v) { F(v.X); F(v.Y); F(v.Z); }
        public void S(string s) { I(s.Length); foreach (char c in s) B(c); }
        public string Hex => _h.ToString("x16", CultureInfo.InvariantCulture);
    }
}

/// <summary>The golden file: one line a building, sorted, so a diff reads as "these buildings changed".</summary>
internal static class Golden
{
    public static string Write(Dictionary<string, SafetyNetTests.Print> prints)
    {
        var sb = new StringBuilder();
        sb.Append("{\n  \"corpus\": ").Append(Corpus.Version).Append(",\n  \"buildings\": {\n");
        var keys = prints.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        for (int i = 0; i < keys.Count; i++)
        {
            var p = prints[keys[i]];
            sb.Append("    ").Append(JsonSerializer.Serialize(keys[i])).Append(": ")
              .Append(JsonSerializer.Serialize(new { kind = p.Kind, style = p.Style, triangles = p.Triangles, rooms = p.Rooms, exterior = p.Exterior, interior = p.Interior }))
              .Append(i + 1 < keys.Count ? ",\n" : "\n");
        }
        return sb.Append("  }\n}\n").ToString();
    }

    public static Dictionary<string, SafetyNetTests.Print> Read(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var res = new Dictionary<string, SafetyNetTests.Print>();
        if (doc.RootElement.GetProperty("corpus").GetInt32() != Corpus.Version) return res;   // another set: everything reads as new
        foreach (var b in doc.RootElement.GetProperty("buildings").EnumerateObject())
        {
            var v = b.Value;
            res[b.Name] = new SafetyNetTests.Print(v.GetProperty("kind").GetString()!, v.GetProperty("style").GetString()!, v.GetProperty("triangles").GetInt32(),
                v.GetProperty("exterior").GetString()!, v.GetProperty("interior").GetString()!, v.GetProperty("rooms").GetInt32());
        }
        return res;
    }
}
