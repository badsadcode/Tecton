using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Tecton.Geometry;
using Tecton.Model;
using Tecton.Operations;
using Tecton.Procedural;
using Tecton.Serialization;
using Tecton.Validation;

namespace Tecton.Cli;

/// <summary>Exit codes (docs/CLI.md). Stable: scripts and agents branch on them.</summary>
public static class Exit
{
    public const int Ok = 0;
    /// <summary>The command ran, and what it checked has errors (validation, generation).</summary>
    public const int Failed = 1;
    public const int Usage = 2;
    public const int NotFound = 3;
    /// <summary>The project file can't be read.</summary>
    public const int BadFile = 4;
    /// <summary>The project refused the change (a locked node, a bad value…); nothing was saved.</summary>
    public const int Refused = 5;
    /// <summary>A bug in Tecton.</summary>
    public const int Internal = 10;
}

/// <summary>
/// The tecton command (T6). Every command that changes a project loads it, applies one operation (the same ones the
/// desktop app uses), and saves it; nothing is saved when anything fails. With --json every command prints exactly
/// one JSON object on stdout, errors included, so agents never have to parse prose.
/// </summary>
public static class Cli
{
    private sealed record Command(string Name, string Usage, string Summary, Func<Args, Ctx, int> Run);

    private sealed class Ctx(TextWriter @out, TextWriter err, bool json)
    {
        public TextWriter Out => @out;
        public TextWriter Err => err;
        public bool Json => json;
        public void Line(string s = "") { if (!json) @out.WriteLine(s); }
        public void Emit(object o) { if (json) @out.WriteLine(JsonSerializer.Serialize(o, Exporter.Json)); }
    }

    private static readonly List<Command> Commands =
    [
        new("new", "tecton new <file.tct> [--name <name>] [--force]", "Create an empty project", New),
        new("info", "tecton info <file.tct> [--json]", "Show the project and its node tree", Info),
        new("project", "tecton project <file.tct> [key=value ...] [--json]", "Show or set project settings: name, projection, origin, latitude, longitude, attribution", ProjectCmd),
        new("add", "tecton add <site|group|building|reference> <file.tct> [--name <n>] [--parent <node>] [--at x,z|x,y,z] [--rotation <deg>]\n" +
                   "             building: --footprint \"x,z x,z ...\" | --rect <width>x<depth>, and any property as --<key> <value>\n" +
                   "             fence: --path \"x,z x,z ...\" [--style <s>] [--height <m>] [--closed true] [--gates \"at:width:kind; ...\"] [--decay 0..1]\n" +
                   "             reference: --image <picture> --width <metres> [--opacity 0..1]",
            "Add a node; prints its id", Add),
        new("duplicate", "tecton duplicate <file.tct> <node> [<node> ...] [--offset x,z] [--variants] [--json]",
            "Copy nodes beside the originals (new ids; --variants also gives buildings new seeds); prints the new ids", Duplicate),
        new("set", "tecton set <file.tct> <node> key=value [key=value ...] [--json]", "Change properties (one undo step in the app); key= unsets", Set),
        new("get", "tecton get <file.tct> <node> [--json]", "Show a node's properties", Get),
        new("remove", "tecton remove <file.tct> <node> [--json]", "Remove a node and everything under it", Remove),
        new("move", "tecton move <file.tct> <node> (--to <parent> | --top) [--json]", "Move a node under another (or to the top level)", Move),
        new("validate", "tecton validate <file.tct> [--generate] [--json]", "Check the project; --generate also runs the generator's own checks", ValidateCmd),
        new("generate", "tecton generate <file.tct> [<node>] [--json]", "Generate buildings and report what came out (writes nothing)", Generate),
        new("export", "tecton export <file.tct> --out <dir> [--node <node>] [--json]", "Write game-ready files: GLB + LODs + Noor manifests + placement manifest", ExportCmd),
        new("interior", "tecton interior <file.tct> <node> [--storey <n>] [--json]",
            "Generate a building's interior (set interior=generated first) and list its rooms, storey by storey", InteriorCmd),
        new("plan", "tecton plan <file.tct> <building> room <room-id> [--kind <kind>] [--name <text>]\n" +
                    "       tecton plan <file.tct> <building> furniture <piece-id> [--move dx,dz] [--turn <quarter turns>] [--remove | --restore]\n" +
                    "       tecton plan <file.tct> <building> add <library/item> --at x,z [--storey n] [--angle deg] [--free]\n" +
                    "       tecton plan <file.tct> <building> furniture added/<id> --against-wall\n" +
                    "       tecton plan <file.tct> <building> reset [room <id> | furniture <id>]\n" +
                    "       tecton plan <file.tct> <building> wall <room> <room> --by <metres into the second>\n" +
                    "       tecton plan <file.tct> <building> split <room> [--at 0..1] [--other-way]\n" +
                    "       tecton plan <file.tct> <building> merge <room> <room>\n" +
                    "       tecton plan <file.tct> <building> door add|remove|swing <room> <room>\n" +
                    "       tecton plan <file.tct> <building> door leaf <room> <room> on|off\n" +
                    "       tecton plan <file.tct> <building> stairs [<n>] [--move dx,dz] [--turn-round] [--quarter-turn]\n" +
                    "       tecton plan <file.tct> <building> generated",
            "Edit a floor plan: room kinds and names, furniture moved, turned, removed or added; walls moved, rooms split and merged, doorways added and removed (ids from tecton interior --json; a unique ending will do)", PlanCmd),
        new("render", "tecton render <file.tct> --out <picture.png> [--width 1600] [--height 900] [--top] [--yaw 35] [--pitch 28] [--node <node>] [--cut <storey>] [--json]",
            "Draw a picture of the project (no GPU or window needed)", RenderCmd),
        new("osm", "tecton osm import <file.tct> (--osm <data.osm> | --around <lat,lon> [--radius 150] | --bbox <minlon,minlat,maxlon,maxlat>)\n" +
                   "             [--name <site>] [--projection \"<PROJ>\" | --baltic-drive] [--no-streets] [--terrain] [--server osm|overpass|<url>] [--json]\n" +
                   "       tecton osm refresh <file.tct> (--osm <data.osm> | --download) [--add-new] [--server ...] [--json]",
            "Import real buildings and streets from OpenStreetMap, or bring imported ones up to date without losing edits", Osm),
        new("terrain", "tecton terrain <file.tct> [--spacing 20] [--margin 30] [--server <opentopodata url>] [--datasets eudem25m,srtm30m] [--json]",
            "Download ground heights for the project's area (needs its place on Earth); buildings then stand on the slope", TerrainCmd),
        new("geo", "tecton geo <file.tct> (--latlon <lat,lon> | --xz <x,z>) [--json]", "Convert between latitude/longitude and project coordinates", GeoCmd),
        new("styles", "tecton styles [--json]", "List the building styles", Styles),
        new("catalogue", "tecton catalogue [--project <file.tct>] [--json]", "List the furniture catalogue: built-in, yours, and a project's own catalogues folder", CatalogueCmd),
        new("properties", "tecton properties [--kind <site|group|building>] [--json]", "List the properties 'set' understands", PropertiesCmd),
    ];

    public static int Run(string[] argv, TextWriter stdout, TextWriter stderr)
    {
        Args args;
        try { args = Args.Parse(argv); }
        catch (UsageException e) { stderr.WriteLine($"tecton: {e.Message}"); return Exit.Usage; }
        var json = args.Flag("json");
        var ctx = new Ctx(stdout, stderr, json);

        if (args.Positional.Count == 0 || args.Positional[0] is "help")
        {
            var topic = args.Positional.Count > 1 ? args.Positional[1] : null;
            return Help(ctx, topic);
        }
        var name = args.Positional[0];
        var cmd = Commands.FirstOrDefault(c => c.Name == name);
        if (cmd == null) return Fail(ctx, Exit.Usage, "usage", $"unknown command '{name}' (try: tecton help)");
        if (args.Flag("help")) return Help(ctx, name);
        args.Positional.RemoveAt(0);
        try { return cmd.Run(args, ctx); }
        catch (UsageException e) { return Fail(ctx, Exit.Usage, "usage", $"{e.Message}\nusage: {cmd.Usage}"); }
        catch (FileNotFoundException e) { return Fail(ctx, Exit.NotFound, "not_found", e.Message); }
        catch (DirectoryNotFoundException e) { return Fail(ctx, Exit.NotFound, "not_found", e.Message); }
        catch (NodeNotFound e) { return Fail(ctx, Exit.NotFound, "node_not_found", e.Message); }
        catch (ProjectFormatException e) { return Fail(ctx, Exit.BadFile, "bad_file", e.Message); }
        catch (OperationException e) { return Fail(ctx, Exit.Refused, "refused", e.Message); }
        catch (ArgumentException e) { return Fail(ctx, Exit.Refused, "refused", e.Message); }
        catch (NotSupportedException e) { return Fail(ctx, Exit.Refused, "refused", e.Message); }
        catch (IOException e) { return Fail(ctx, Exit.BadFile, "io", e.Message); }
        catch (FormatException e) { return Fail(ctx, Exit.BadFile, "bad_data", e.Message); }
        catch (UnauthorizedAccessException e) { return Fail(ctx, Exit.BadFile, "io", e.Message); }
        catch (Exception e) { return Fail(ctx, Exit.Internal, "internal", $"internal error, please report: {e}"); }
    }

    private sealed class NodeNotFound(string message) : Exception(message);

    private static int Fail(Ctx c, int code, string kind, string message)
    {
        if (c.Json) c.Emit(new { Ok = false, Error = new { Kind = kind, ExitCode = code, Message = message } });
        else c.Err.WriteLine($"tecton: {message}");
        return code;
    }

    private static int Help(Ctx c, string? topic)
    {
        if (topic != null && Commands.FirstOrDefault(x => x.Name == topic) is { } cmd)
        {
            if (c.Json) c.Emit(new { cmd.Name, cmd.Usage, cmd.Summary });
            else { c.Out.WriteLine(cmd.Usage); c.Out.WriteLine(); c.Out.WriteLine(cmd.Summary); }
            return Exit.Ok;
        }
        if (c.Json)
        {
            c.Emit(new { Tool = "tecton", Version = Exporter.Version, Commands = Commands.Select(x => new { x.Name, x.Usage, x.Summary }), ExitCodes = new { Exit.Ok, Exit.Failed, Exit.Usage, Exit.NotFound, Exit.BadFile, Exit.Refused, Exit.Internal } });
            return Exit.Ok;
        }
        c.Out.WriteLine($"Tecton {Exporter.Version}: architectural authoring studio, command line.");
        c.Out.WriteLine();
        foreach (var x in Commands) c.Out.WriteLine($"  {x.Name,-11} {x.Summary}");
        c.Out.WriteLine();
        c.Out.WriteLine("Every command takes --json (one JSON object on stdout) and --help.");
        c.Out.WriteLine("Nodes are named by id (b_3f9a01c2) or by a name only one node has.");
        c.Out.WriteLine("Exit codes: 0 ok, 1 checks failed, 2 usage, 3 not found, 4 unreadable file, 5 change refused, 10 internal error.");
        return Exit.Ok;
    }

    // ----- helpers -----

    private static Project Load(string path) => ProjectFile.Load(path);

    /// <summary>The catalogue a project sees: built-in, the user's, and the project's own catalogues folder.</summary>
    private static Catalogue.Catalogue CatalogueFor(string path) => Catalogue.Catalogue.For(Path.GetDirectoryName(Path.GetFullPath(path)));

    private static Node Resolve(Project p, string idOrName) =>
        p.Resolve(idOrName, out var err) ?? throw new NodeNotFound(err!);

    /// <summary>Applies one operation and saves; the file is untouched if the operation throws.</summary>
    private static void Change(Project p, string path, IOperation op)
    {
        new History(p).Execute(op);
        ProjectFile.Save(p, path);
    }

    private static IEnumerable<(string Key, string? Value)> KeyValues(IEnumerable<string> words) => words.Select(w =>
    {
        var eq = w.IndexOf('=');
        if (eq <= 0) throw new UsageException($"'{w}' is not key=value");
        var v = w[(eq + 1)..];
        return (w[..eq], v.Length == 0 ? null : v);
    });

    private static object NodeJson(Project p, Node n) => new
    {
        n.Id, n.Kind, n.Name,
        Properties = Properties.For(n).ToDictionary(d => d.Key, d => d.Get(n)),
        Children = n.Children.Select(ch => ch.Id),
        Parent = p.ParentOf(n.Id)?.Id,
    };

    private static object IssueJson(Issue i) => new { Severity = i.Severity.ToString().ToLowerInvariant(), i.Code, Node = i.NodeId, i.Message };

    // ----- commands -----

    private static int New(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var name = a.Option("name");
        var force = a.Flag("force");
        a.RejectUnknown();
        if (File.Exists(path) && !force) throw new OperationException($"'{path}' exists (use --force to replace it)");
        var p = new Project { Name = name ?? Path.GetFileNameWithoutExtension(path) };
        ProjectFile.Save(p, path);
        c.Emit(new { Ok = true, Path = path, Project = new { p.Id, p.Name } });
        c.Line($"Created {path} ({p.Name})");
        return Exit.Ok;
    }

    private static int Info(Args a, Ctx c)
    {
        var p = Load(a.At(0, "the project file"));
        a.RejectUnknown();
        if (c.Json)
        {
            object Tree(Node n) => new { n.Id, n.Kind, n.Name, n.Visible, n.Locked, Origin = n.Source.Origin, Children = n.Children.Select(Tree) };
            c.Emit(new { Ok = true, p.Id, p.Name, p.FormatVersion, p.Units, p.Axes, p.Geo, Counts = p.Walk().GroupBy(e => e.Node.Kind).ToDictionary(g => g.Key, g => g.Count()), Nodes = p.Nodes.Select(Tree) });
            return Exit.Ok;
        }
        c.Out.WriteLine($"{p.Name}  ({p.Id})");
        if (p.Geo?.Projection is { } proj) c.Out.WriteLine($"  geo: {proj}, origin {p.Geo.Origin.X},{p.Geo.Origin.Y}");
        if (p.Nodes.Count == 0) c.Out.WriteLine("  (empty: tecton add building ... to start)");
        void Print(Node n, string indent)
        {
            var extra = n is BuildingNode b ? $"  {b.Generator.Style ?? "auto"}, {b.Facts.Levels?.ToString() ?? "?"} fl, {Plan.Area(b.Footprint.Outer):0} m²" : "";
            var flags = (n.Visible ? "" : " [hidden]") + (n.Locked ? " [locked]" : "") + (n.Source.Origin != Origin.Handcrafted ? $" [{n.Source.Origin.ToString().ToLowerInvariant()}]" : "");
            c.Out.WriteLine($"{indent}{n.Kind,-8} {n.Id}  {n.Name}{extra}{flags}");
            foreach (var ch in n.Children) Print(ch, indent + "  ");
        }
        foreach (var n in p.Nodes) Print(n, "  ");
        return Exit.Ok;
    }

    private static int ProjectCmd(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        a.RejectUnknown();
        var p = Load(path);
        var changes = KeyValues(a.Positional.Skip(1)).ToList();
        foreach (var (k, v) in changes)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (k)
            {
                case "name": p.Name = v ?? throw new OperationException("a project needs a name"); break;
                case "projection": (p.Geo ??= new()).Projection = v; break;
                case "origin":
                    var o = Properties.ParsePosition(v, Vector3.Zero);
                    (p.Geo ??= new()).Origin = new Vector2(o.X, o.Z); break;
                case "latitude": (p.Geo ??= new()).Latitude = v == null ? null : double.Parse(v, inv); break;
                case "longitude": (p.Geo ??= new()).Longitude = v == null ? null : double.Parse(v, inv); break;
                case "attribution": (p.Geo ??= new()).Attribution = v == null ? [] : [.. v.Split('|', StringSplitOptions.TrimEntries)]; break;
                default: throw new UsageException($"unknown project setting '{k}' (name, projection, origin, latitude, longitude, attribution)");
            }
        }
        if (changes.Count > 0) ProjectFile.Save(p, path);
        c.Emit(new { Ok = true, p.Id, p.Name, p.Geo });
        c.Line($"{p.Name} ({p.Id})");
        if (p.Geo != null) c.Line($"  projection {p.Geo.Projection ?? "-"}, origin {p.Geo.Origin.X},{p.Geo.Origin.Y}, lat/lon {p.Geo.Latitude?.ToString() ?? "-"}/{p.Geo.Longitude?.ToString() ?? "-"}");
        return Exit.Ok;
    }

    private static int Add(Args a, Ctx c)
    {
        var kind = a.At(0, "what to add (site, group, building, fence or reference)");
        var path = a.At(1, "the project file");
        var name = a.Option("name");
        var parent = a.Option("parent");
        var at = a.Option("at");
        var rotation = a.Option("rotation");
        var footprint = a.Option("footprint");
        var rect = a.Option("rect");
        var p = Load(path);
        var ids = p.Walk().Select(e => e.Node.Id).ToHashSet();
        Node node = kind switch
        {
            "site" => new SiteNode { Id = Ids.New("site", ids.Contains) },
            "group" => new GroupNode { Id = Ids.New("group", ids.Contains) },
            "building" => new BuildingNode { Id = Ids.New("building", ids.Contains) },
            "reference" => new ReferenceNode { Id = Ids.New("reference", ids.Contains) },
            "fence" => new FenceNode { Id = Ids.New("fence", ids.Contains) },
            _ => throw new UsageException($"can't add a '{kind}' (site, group, building, fence or reference)"),
        };
        node.Name = name ?? $"{char.ToUpperInvariant(kind[0])}{kind[1..]} {p.Walk().Count(e => e.Node.Kind == kind) + 1}";

        var sets = new List<(string, string?)>();
        if (at != null) sets.Add(("position", at));
        if (rotation != null) sets.Add(("rotation", rotation));
        if (node is BuildingNode b)
        {
            if (footprint != null && rect != null) throw new UsageException("give --footprint or --rect, not both");
            if (rect != null)
            {
                var wd = rect.ToLowerInvariant().Split('x');
                if (wd.Length != 2 || Properties.ParseFloat(wd[0]) is not { } w || Properties.ParseFloat(wd[1]) is not { } d) throw new UsageException($"--rect wants <width>x<depth>, e.g. 20x12, not '{rect}'");
                b.Footprint.Outer = Plan.Rectangle(w, d);
            }
            else if (footprint != null) sets.Add(("footprint", footprint));
            else throw new UsageException("a building needs --footprint \"x,z x,z ...\" or --rect <width>x<depth>");
            // A seed from the id unless one is given: stable, and different for every building.
            b.Generator.Seed = Ids.SeedFor(b.Id);
            foreach (var def in Properties.All.Where(d => d.AppliesTo(b) && d.Key is not ("footprint" or "position" or "rotation" or "name")))
                if (a.Option(def.Key.Replace('_', '-')) is { } v1) sets.Add((def.Key, v1));
                else if (def.Key.Contains('_') && a.Option(def.Key) is { } v2) sets.Add((def.Key, v2));
        }
        if (node is FenceNode fn)
        {
            if (footprint != null || rect != null) throw new UsageException("a fence has a line, not a footprint: give --path \"x,z x,z ...\"");
            sets.Add(("path", a.Required("path")));
            fn.Seed = Ids.SeedFor(fn.Id);
            foreach (var key in new[] { "style", "height", "closed", "gates", "decay", "seed" })
                if (a.Option(key) is { } v) sets.Add((key, v));
        }
        if (node is ReferenceNode r)
        {
            if (footprint != null || rect != null) throw new UsageException("a reference has no footprint: give --image and --width");
            r.Image = a.Required("image");
            sets.Add(("width", a.Required("width")));
            if (a.Option("opacity") is { } op) sets.Add(("opacity", op));
        }
        a.RejectUnknown();

        var ops = new List<IOperation> { new AddNode(node, parent == null ? null : Resolve(p, parent).Id) };
        ops.AddRange(sets.Select(s => (IOperation)new SetProperty(node.Id, s.Item1, s.Item2)));
        Change(p, path, new Batch($"add {kind}", ops));
        c.Emit(new { Ok = true, node.Id, node.Kind, node.Name });
        c.Line($"Added {kind} {node.Id} ({node.Name})");
        return Exit.Ok;
    }

    private static int Duplicate(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var offsetText = a.Option("offset");
        var variants = a.Flag("variants");
        a.RejectUnknown();
        if (a.Positional.Count < 2) throw new UsageException("give at least one node to duplicate");
        var p = Load(path);
        var nodes = a.Positional.Skip(1).Select(n => Resolve(p, n)).ToList();
        var o = offsetText == null ? Vector3.Zero : Properties.ParsePosition(offsetText, Vector3.Zero);
        Change(p, path, Copies.Duplicate(p, nodes, new Vector2(o.X, o.Z), variants, out var copies));
        c.Emit(new { Ok = true, Copies = copies.Select(x => new { x.Id, x.Kind, x.Name }) });
        foreach (var x in copies) c.Line($"Added {x.Kind} {x.Id} ({x.Name})");
        return Exit.Ok;
    }

    private static int Set(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var target = a.At(1, "the node");
        a.RejectUnknown();
        var changes = KeyValues(a.Positional.Skip(2)).ToList();
        if (changes.Count == 0) throw new UsageException("nothing to set: give key=value");
        var p = Load(path);
        var n = Resolve(p, target);
        Change(p, path, new Batch($"set {string.Join(", ", changes.Select(x => x.Key))}", changes.Select(x => (IOperation)new SetProperty(n.Id, x.Key, x.Value)).ToList()));
        c.Emit(new { Ok = true, Node = NodeJson(p, n) });
        foreach (var (k, _) in changes) c.Line($"{n.Name}: {Properties.Find(k)!.Key} = {Properties.Find(k)!.Get(n) ?? "(auto)"}");
        return Exit.Ok;
    }

    private static int Get(Args a, Ctx c)
    {
        var p = Load(a.At(0, "the project file"));
        var n = Resolve(p, a.At(1, "the node"));
        a.RejectUnknown();
        c.Emit(new { Ok = true, Node = NodeJson(p, n) });
        c.Line($"{n.Kind} {n.Id}  {n.Name}");
        foreach (var d in Properties.For(n)) c.Line($"  {d.Key,-13} {d.Get(n) ?? "(auto)"}");
        if (n.Source.Osm is { } o) c.Line($"  {"osm",-13} {o}  ({o.Tags.Count} tags)");
        return Exit.Ok;
    }

    private static int Remove(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var p = Load(path);
        var n = Resolve(p, a.At(1, "the node"));
        a.RejectUnknown();
        Change(p, path, new RemoveNode(n.Id));
        c.Emit(new { Ok = true, Removed = n.Id });
        c.Line($"Removed {n.Kind} {n.Id} ({n.Name})");
        return Exit.Ok;
    }

    private static int Move(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var to = a.Option("to");
        var top = a.Flag("top");
        a.RejectUnknown();
        if ((to == null) == !top) throw new UsageException("give --to <parent> or --top");
        var p = Load(path);
        var n = Resolve(p, a.At(1, "the node"));
        var parent = to == null ? null : Resolve(p, to);
        Change(p, path, new MoveNode(n.Id, parent?.Id));
        c.Emit(new { Ok = true, n.Id, Parent = parent?.Id });
        c.Line($"Moved {n.Name} to {parent?.Name ?? "the top level"}");
        return Exit.Ok;
    }

    private static int ValidateCmd(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var p = Load(path);
        var generate = a.Flag("generate");
        a.RejectUnknown();
        var issues = Validator.Check(p, Path.GetDirectoryName(Path.GetFullPath(path)));
        if (generate && !issues.Any(i => i.Severity == Severity.Error))
            foreach (var b in Bridge.Buildings(p)) issues.AddRange(Bridge.Generate(p, b).Issues);
        var errors = issues.Count(i => i.Severity == Severity.Error);
        var status = errors > 0 ? "error" : issues.Any(i => i.Severity == Severity.Warning) ? "warning" : "pass";
        c.Emit(new { Ok = errors == 0, Status = status, Issues = issues.Select(IssueJson) });
        foreach (var i in issues) c.Line($"{i.Severity.ToString().ToLowerInvariant(),-7} {i.Code,-30} {i.Message}");
        c.Line(status == "pass" ? "All good." : $"{errors} error(s), {issues.Count - errors} other finding(s).");
        return errors > 0 ? Exit.Failed : Exit.Ok;
    }

    private static int Generate(Args a, Ctx c)
    {
        var p = Load(a.At(0, "the project file"));
        var under = a.Positional.Count > 1 ? Resolve(p, a.Positional[1]) : null;
        a.RejectUnknown();
        var results = Bridge.Buildings(p, under).Select(b => Bridge.Generate(p, b)).ToList();
        c.Emit(new
        {
            Ok = results.All(r => r.Ok),
            Buildings = results.Select(r => new { r.Node.Id, r.Node.Name, r.Ok, r.Style, r.Levels, r.Height, r.Roof, r.Triangles, Status = r.Building.Report.Status, Issues = r.Issues.Select(IssueJson) }),
        });
        foreach (var r in results)
        {
            c.Line($"{r.Node.Id}  {r.Node.Name}: {(r.Ok ? $"{r.Style}, {r.Levels} storeys, {r.Height:0.#} m, {r.Roof} roof, {r.Triangles:N0} triangles" : "FAILED")}");
            foreach (var i in r.Issues.Where(i => i.Severity != Severity.Info)) c.Line($"    {i.Severity.ToString().ToLowerInvariant()}: {i.Message}");
        }
        if (results.Count == 0) c.Line("No visible buildings.");
        return results.All(r => r.Ok) ? Exit.Ok : Exit.Failed;
    }

    private static int ExportCmd(Args a, Ctx c)
    {
        var file = a.At(0, "the project file");
        var p = Load(file);
        var outDir = a.Required("out");
        var nodeArg = a.Option("node");
        a.RejectUnknown();
        var under = nodeArg == null ? null : Resolve(p, nodeArg);
        var errors = Validator.Check(p).Where(i => i.Severity == Severity.Error).ToList();
        if (errors.Count > 0)
        {
            c.Emit(new { Ok = false, Status = "error", Issues = errors.Select(IssueJson) });
            foreach (var i in errors) c.Err.WriteLine($"tecton: {i.Message}");
            return Exit.Failed;
        }
        var (manifest, assets, _) = Exporter.Export(p, outDir, under, CatalogueFor(file));
        var ok = assets.All(x => x.Status != "error");
        c.Emit(new { Ok = ok, Manifest = manifest, Assets = assets.Select(x => new { x.NodeId, x.Name, x.Status, x.Model, x.Triangles }) });
        foreach (var x in assets) c.Line($"{x.Status,-6} {x.Name} -> {(x.Model == "" ? "(nothing)" : x.Model)}");
        c.Line($"Manifest: {manifest}");
        return ok ? Exit.Ok : Exit.Failed;
    }

    private static int RenderCmd(Args a, Ctx c)
    {
        var file = a.At(0, "the project file");
        var p = Load(file);
        var outPath = a.Required("out");
        int Int(string name, int def, int min, int max)
        {
            var v = a.Option(name);
            if (v == null) return def;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= min && i <= max ? i : throw new UsageException($"--{name} must be a whole number from {min} to {max}");
        }
        float Float(string name, float def) => a.Option(name) is { } v
            ? (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : throw new UsageException($"--{name} must be a number"))
            : def;
        var o = new RenderOptions
        {
            Width = Int("width", 1600, 16, 8192), Height = Int("height", 900, 16, 8192), Top = a.Flag("top"),
            Yaw = Float("yaw", a.Flag("top") ? 0 : 35), Pitch = Float("pitch", 28),   // a plan faces north unless asked
            Frame = a.Option("node") is { } n ? Resolve(p, n).Id : null,
            Catalogue = CatalogueFor(file),
            Cut = a.Option("cut") is { } cut ? (int.TryParse(cut, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ci) && ci >= 0 ? ci : throw new UsageException("--cut must be a storey number, 0 for the ground floor")) : null,
        };
        a.RejectUnknown();
        var (png, meshes) = Renderer.Render(p, o);
        var dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
        if (dir != null) Directory.CreateDirectory(dir);
        File.WriteAllBytes(outPath, png);
        c.Emit(new { Ok = true, Path = outPath, o.Width, o.Height, Buildings = meshes.Count, Triangles = meshes.Sum(m => m.TriangleCount) });
        c.Line($"Rendered {meshes.Count} building(s) and fence(s) to {outPath} ({o.Width}×{o.Height}).");
        return Exit.Ok;
    }

    private static (double, double) LatLon(string s)
    {
        var a = s.Split(',');
        if (a.Length != 2 || !double.TryParse(a[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(a[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180)
            throw new UsageException($"'{s}' is not lat,lon (e.g. 52.2369,21.0040)");
        return (lat, lon);
    }

    private static Geo.OsmData FetchOrRead(Args a, Geo.GeoBox? box, Ctx c)
    {
        var file = a.Option("osm");
        var server = a.Option("server") ?? "osm";
        if (file != null) return Geo.OsmData.Read(file);
        if (box == null) throw new UsageException("give --osm <file>, or an area to download");
        c.Line($"Downloading {box.Value.ToBbox()} from {(server == "osm" ? "the OpenStreetMap API" : server)}…");
        try { return Geo.OsmDownload.FetchAsync(box.Value, server).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new IOException($"download failed: {e.Message}", e); }
    }

    private static int Osm(Args a, Ctx c)
    {
        var sub = a.At(0, "import or refresh");
        var path = a.At(1, "the project file");
        var p = Load(path);
        if (sub == "import")
        {
            var around = a.Option("around"); var bbox = a.Option("bbox"); var radiusText = a.Option("radius");
            var name = a.Option("name"); var projection = a.Option("projection"); var bd = a.Flag("baltic-drive"); var noStreets = a.Flag("no-streets");
            var withTerrain = a.Flag("terrain");
            Geo.GeoBox? box = null;
            if (around != null)
            {
                var (lat, lon) = LatLon(around);
                var radius = radiusText == null ? 150 : double.Parse(radiusText, CultureInfo.InvariantCulture);
                if (radius <= 0 || radius > Geo.OsmDownload.MaxRadius) throw new UsageException($"--radius must be above 0 and at most {Geo.OsmDownload.MaxRadius} m");
                box = Geo.GeoBox.Around(lat, lon, radius);
            }
            else if (bbox != null) box = Geo.GeoBox.ParseBbox(bbox);
            if (bd) projection = Geo.Projection.BalticDrive;
            if (projection != null) Geo.Projection.Parse(projection);   // refuse a bad one before downloading
            var data = FetchOrRead(a, box, c);
            a.RejectUnknown();
            var (op, r) = Geo.OsmImport.Import(p, data, new Geo.OsmImportOptions { Name = name, Area = box, Projection = projection, Streets = !noStreets });
            Change(p, path, op);
            if (withTerrain) DownloadTerrain(p, path, c, 20, 30, Geo.Elevation.DefaultServer, Geo.Elevation.DefaultDatasets);
            c.Emit(new { Ok = true, Site = r.SiteId, r.Buildings, r.Parts, r.Streets, r.Skipped, r.Projection, Geo = p.Geo });
            c.Line($"Imported {r.Buildings} building(s) ({r.Parts} part(s)), {r.Streets} street(s) and {r.Fences} fence(s) or wall(s) into site {r.SiteId}.");
            c.Line($"Projection: {r.Projection}");
            foreach (var sk in r.Skipped.Take(10)) c.Line($"  skipped {sk}");
            if (r.Skipped.Count > 10) c.Line($"  … and {r.Skipped.Count - 10} more skipped");
            c.Line(Geo.OsmImport.Attribution);
            return Exit.Ok;
        }
        if (sub == "refresh")
        {
            var download = a.Flag("download"); var addNew = a.Flag("add-new");
            Geo.GeoBox? box = null;
            if (download)
            {
                var site = p.Walk().Select(e => e.Node).OfType<SiteNode>().FirstOrDefault(s => s.Tags.ContainsKey("osm:bbox"))
                    ?? throw new OperationException("no site imported from OpenStreetMap remembers its area; use --osm <file>");
                box = Geo.GeoBox.ParseBbox(site.Tags["osm:bbox"]);
            }
            var data = FetchOrRead(a, box, c);
            a.RejectUnknown();
            var (op, r) = Geo.OsmRefresh.Refresh(p, data, addNew);
            Change(p, path, op);
            c.Emit(new { Ok = true, r.Checked, r.Updated, r.Changes, r.Conflicts, r.Missing, r.NewInOsm });
            c.Line($"Checked {r.Checked} building(s): {r.Updated} updated, {r.Conflicts.Count} conflict(s), {r.Missing.Count} gone from OSM, {r.NewInOsm.Count} new in OSM{(addNew && r.NewInOsm.Count > 0 ? " (imported)" : "")}.");
            foreach (var x in r.Changes) c.Line($"  updated   {x}");
            foreach (var x in r.Conflicts) c.Line($"  conflict  {x}");
            foreach (var x in r.Missing) c.Line($"  gone      {x}");
            foreach (var x in r.NewInOsm.Take(20)) c.Line($"  new       {x}");
            return Exit.Ok;
        }
        throw new UsageException($"'{sub}' is not import or refresh");
    }

    private static Model.TerrainNode DownloadTerrain(Project p, string path, Ctx c, float spacing, float margin, string server, string datasets)
    {
        var extent = Geo.Elevation.Extent(p, margin) ?? throw new OperationException("nothing in the project to put terrain under");
        var progress = new Progress<string>(m => c.Line(m));
        try
        {
            var (op, t) = Geo.Elevation.DownloadAsync(p, extent.Min, extent.Max, spacing, server, datasets, progress).GetAwaiter().GetResult();
            Change(p, path, op);
            c.Line(string.Create(CultureInfo.InvariantCulture, $"Terrain {t.Id}: {t.Columns} × {t.Rows} heights every {t.Spacing:0.#} m, {t.Heights.Min():0.0} to {t.Heights.Max():0.0} m above the datum ({p.Geo!.Elevation:0} m above sea level)."));
            return t;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new IOException($"elevation download failed: {e.Message}", e); }
    }

    private static int TerrainCmd(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var p = Load(path);
        float F(string name, float def) => a.Option(name) is { } v
            ? (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 0 ? f : throw new UsageException($"--{name} must be a positive number"))
            : def;
        var spacing = F("spacing", 20); var margin = F("margin", 30);
        var server = a.Option("server") ?? Geo.Elevation.DefaultServer; var datasets = a.Option("datasets") ?? Geo.Elevation.DefaultDatasets;
        a.RejectUnknown();
        var t = DownloadTerrain(p, path, c, spacing, margin, server, datasets);
        c.Emit(new { Ok = true, t.Id, t.Columns, t.Rows, t.Spacing, Min = t.Heights.Min(), Max = t.Heights.Max(), Datum = p.Geo!.Elevation, t.Dataset });
        return Exit.Ok;
    }

    private static int GeoCmd(Args a, Ctx c)
    {
        var p = Load(a.At(0, "the project file"));
        var ll = a.Option("latlon"); var xz = a.Option("xz");
        a.RejectUnknown();
        if (p.Geo?.Projection == null) throw new OperationException("the project has no geographic placement (import from OpenStreetMap, or set projection= with tecton project)");
        var geo = p.Geo;
        if (ll != null)
        {
            var (lat, lon) = LatLon(ll);
            var v = Geo.OsmImport.ToPlan(geo)(lat, lon);
            c.Emit(new { Ok = true, Lat = lat, Lon = lon, X = Math.Round(v.X, 3), Z = Math.Round(v.Y, 3) });
            c.Line(string.Create(CultureInfo.InvariantCulture, $"{lat}, {lon} → x {v.X:0.###}, z {v.Y:0.###}"));
        }
        else if (xz != null)
        {
            var q = Properties.ParsePosition(xz, Vector3.Zero);
            var (lat, lon) = Geo.OsmImport.ToGeo(geo)(new Vector2(q.X, q.Z));
            c.Emit(new { Ok = true, X = q.X, Z = q.Z, Lat = Math.Round(lat, 8), Lon = Math.Round(lon, 8) });
            c.Line(string.Create(CultureInfo.InvariantCulture, $"x {q.X}, z {q.Z} → {lat:0.########}, {lon:0.########}"));
        }
        else throw new UsageException("give --latlon <lat,lon> or --xz <x,z>");
        return Exit.Ok;
    }

    private static int InteriorCmd(Args a, Ctx c)
    {
        var file = a.At(0, "the project file");
        var p = Load(file);
        var node = Resolve(p, a.At(1, "the building"));
        var storeyText = a.Option("storey");
        a.RejectUnknown();
        if (node is not BuildingNode b) throw new OperationException($"'{node.Name}' is a {node.Kind}, not a building");
        if (b.Interior == null) throw new OperationException($"'{b.Name}' is an exterior only: tecton set <file> \"{b.Name}\" interior=generated");
        int? only = storeyText == null ? null : int.TryParse(storeyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var st) ? st : throw new UsageException("--storey must be a number");
        var m = Scene.Build(p, b, "", CatalogueFor(file));
        if (m.Plan is not { } plan)
        {
            var why = m.Issues.FirstOrDefault(i => i.Code == "interior.unavailable")?.Message ?? "the building couldn't be generated";
            c.Emit(new { Ok = false, Error = new { Kind = "no_interior", ExitCode = Exit.Failed, Message = why } });
            c.Err.WriteLine($"tecton: {why}");
            return Exit.Failed;
        }
        var storeys = Enumerable.Range(0, plan.Levels).Where(s => only == null || s == only).ToList();
        c.Emit(new
        {
            Ok = true, b.Id, plan.Levels, plan.StoreyHeight,
            Storeys = storeys.Select(s => new
            {
                Storey = s, Floor = Math.Round(plan.FloorOf(s), 2),
                Rooms = plan.Rooms.Where(r => r.Storey == s).Select(r => new { r.Id, r.Kind, r.Name, r.GeneratedKind, r.Flat, Area = Math.Round(r.Area, 1) }),
                Doors = plan.Doors.Count(d => d.Storey == s),
                Stairs = plan.Stairs.Where(x => x.Storeys.Contains(s)).Select(x => new { x.Index, x.Kind }),
                Furniture = plan.Furniture.Where(f => f.Storey == s).Select(f => new { f.Id, f.Kind, f.Room, f.Edited, f.Added }),
            }),
        });
        c.Line($"{b.Name}: {m.Summary}");
        foreach (var s in storeys)
        {
            var rooms = plan.Rooms.Where(r => r.Storey == s).ToList();
            c.Line($"  storey {s} (floor at {plan.FloorOf(s):0.0} m): {rooms.Count} rooms, {plan.Doors.Count(d => d.Storey == s)} doorways, {plan.Furniture.Count(f => f.Storey == s)} pieces of furniture");
            foreach (var g in rooms.GroupBy(r => r.Flat ?? "common"))
                c.Line($"    {(g.Key == "common" ? "shared" : "flat " + string.Join("/", g.Key.Split('/').TakeLast(2)))}: {string.Join(", ", g.Select(r => $"{r.Name ?? r.Kind}{(r.Name != null ? $" ({r.Kind})" : "")} {r.Area:0.#} m²"))}");
        }
        return Exit.Ok;
    }

    /// <summary>A room or piece id from its full id or a unique ending ("L/bedroom1").</summary>
    private static string PlanId(IEnumerable<string> ids, string given, string what)
    {
        var all = ids.ToList();
        if (all.Contains(given)) return given;
        var hits = all.Where(i => i.EndsWith(given, StringComparison.Ordinal) || i.EndsWith("/" + given, StringComparison.Ordinal)).ToList();
        return hits.Count switch
        {
            1 => hits[0],
            0 => throw new NodeNotFound($"no {what} '{given}' in the plan (see tecton interior --json)"),
            _ => throw new UsageException($"'{given}' matches {hits.Count} {what}s: give more of the id"),
        };
    }

    private static int PlanCmd(Args a, Ctx c)
    {
        var path = a.At(0, "the project file");
        var p = Load(path);
        var node = Resolve(p, a.At(1, "the building"));
        var what = a.At(2, "room, furniture or reset");
        if (node is not BuildingNode b || b.Interior == null) throw new OperationException($"'{node.Name}' has no interior: tecton set <file> \"{node.Name}\" interior=generated");
        var catalogue = CatalogueFor(path);
        var scene = Scene.Build(p, b, "", catalogue);
        if (scene.Plan is not { } plan) throw new OperationException(scene.Issues.FirstOrDefault(i => i.Code == "interior.unavailable")?.Message ?? "no interior could be generated");
        var settings = b.Interior.Clone();
        string done;
        switch (what)
        {
            case "room":
            {
                var id = PlanId(plan.Rooms.Select(r => r.Id), a.At(3, "the room id"), "room");
                var kind = a.Option("kind"); var name = a.Option("name");
                a.RejectUnknown();
                if (kind == null && name == null) throw new UsageException("give --kind and/or --name");
                if (plan.Rooms.First(r => r.Id == id).Kind == "stair" && kind != null) throw new OperationException("a staircase stays a staircase");
                var e = settings.Rooms.FirstOrDefault(r => r.Id == id) ?? new RoomEdit { Id = id };
                if (!settings.Rooms.Contains(e)) settings.Rooms.Add(e);
                if (kind != null) e.Kind = kind.Length == 0 ? null : kind.Trim().ToLowerInvariant();
                if (name != null) e.Name = name.Length == 0 ? null : name.Trim();
                if (e.Kind == null && e.Name == null) settings.Rooms.Remove(e);
                done = $"room {id}: {(e.Kind ?? "kind as generated")}{(e.Name != null ? $", \"{e.Name}\"" : "")}";
                break;
            }
            case "furniture":
            {
                var id = PlanId(plan.Furniture.Select(f => f.Id).Concat(settings.Furniture.Where(f => f.Removed).Select(f => f.Id)), a.At(3, "the piece id"), "piece of furniture");
                var move = a.Option("move"); var turn = a.Option("turn"); var remove = a.Flag("remove"); var restore = a.Flag("restore");
                var againstWall = a.Flag("against-wall");
                a.RejectUnknown();
                if (againstWall && !id.StartsWith(Interiors.AddedPrefix, StringComparison.Ordinal))
                    throw new UsageException("--against-wall is for pieces added from the catalogue");
                if (id.StartsWith(Interiors.AddedPrefix, StringComparison.Ordinal))
                {
                    // a piece the author added: edits change the piece itself, and removing it deletes it
                    var piece = settings.Added.First(x => Interiors.AddedPrefix + x.Id == id);
                    if (restore) throw new OperationException("an added piece that was removed is gone: add it again");
                    if (move != null)
                    {
                        var d = Properties.ParsePosition(move, Vector3.Zero);
                        piece.Position += Geometry.Plan.Inverse(new Model.Transform { Rotation = p.TotalRotation(b) }, new Vector2(d.X, d.Z));
                    }
                    if (turn != null) piece.Angle = Turned(piece.Angle, int.TryParse(turn, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qt) ? qt : throw new UsageException("--turn must be a whole number of quarter turns"));
                    if (againstWall)
                    {
                        if (catalogue.Find(piece.Item) is not { } pit) throw new OperationException($"{piece.Item} isn't in the catalogue");
                        if (!pit.AgainstWall) throw new OperationException($"a {pit.Name.ToLowerInvariant()} stands free, not against a wall");
                        if (!Interiors.SnapToWall(p, b, plan, piece, pit, null)) throw new OperationException("no wall in its room it fits against (doorways or other furniture are in the way)");
                    }
                    if (remove) settings.Added.Remove(piece);
                    done = remove ? $"{id} removed" : $"{id}: at {piece.Position.X:0.##},{piece.Position.Y:0.##}, facing {piece.Angle:0.#}°";
                    break;
                }
                var e = settings.Furniture.FirstOrDefault(f => f.Id == id) ?? new FurnitureEdit { Id = id };
                if (!settings.Furniture.Contains(e)) settings.Furniture.Add(e);
                if (move != null)
                {
                    var d = Properties.ParsePosition(move, Vector3.Zero);
                    // the offset is in the building's own plan: turn the project-space move back by the building's rotation
                    var local = Geometry.Plan.Inverse(new Model.Transform { Rotation = p.TotalRotation(b) }, new Vector2(d.X, d.Z));
                    e.Offset += local;
                }
                if (turn != null) e.Turns = (e.Turns + (int.TryParse(turn, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ? t : throw new UsageException("--turn must be a whole number of quarter turns"))) % 4;
                if (remove) e.Removed = true;
                if (restore) e.Removed = false;
                if (e.Offset == Vector2.Zero && e.Turns == 0 && !e.Removed) settings.Furniture.Remove(e);
                done = $"furniture {id}: {(e.Removed ? "removed" : $"moved {e.Offset.X:0.##},{e.Offset.Y:0.##} m, {e.Turns} quarter turn(s)")}";
                break;
            }
            case "add":
            {
                var itemId = a.At(3, "the catalogue item (tecton catalogue lists them)");
                var storeyText = a.Option("storey"); var at = a.Option("at"); var angleText = a.Option("angle");
                var free = a.Flag("free");
                a.RejectUnknown();
                var item = catalogue.Find(itemId) ?? catalogue.Find("tecton/" + itemId) ?? throw new NodeNotFound($"no catalogue item '{itemId}' (see tecton catalogue)");
                var fullId = catalogue.Items.First(x => x.Item == item).Id;
                var storey = storeyText == null ? 0 : int.TryParse(storeyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv) && sv >= 0 && sv < plan.Levels ? sv : throw new UsageException($"--storey must be 0 to {plan.Levels - 1}");
                if (at == null) throw new UsageException("give --at x,z (project metres, where the piece's middle goes)");
                var pos = Properties.ParsePosition(at, Vector3.Zero);
                float? angle = angleText == null ? null : float.TryParse(angleText, NumberStyles.Float, CultureInfo.InvariantCulture, out var av) ? av : throw new UsageException("--angle must be degrees");
                var piece = Interiors.NewPiece(settings, fullId, storey, Interiors.ToBuilding(p, b, new Vector2(pos.X, pos.Z)), angle, scene.Plan);
                // things that belong against a wall go to the nearest one, unless placed exactly (--angle) or --free
                var snapped = !free && angle == null && Interiors.SnapToWall(p, b, plan, piece, item, null);
                settings.Added.Add(piece);
                done = $"added {item.Name} as {Interiors.AddedPrefix}{piece.Id} on storey {storey}{(snapped ? $", against the wall at {piece.Position.X:0.##},{piece.Position.Y:0.##}" : "")}";
                break;
            }
            case "stairs":
            {
                // a staircase (T33): by its number among the plan's stairs (tecton interior --json lists them), moved in
                // project metres; BadBuilding checks the result like any drawn plan
                var which = a.Positional.Count > 3 ? a.Positional[3] : "0";
                var move = a.Option("move");
                var turnRound = a.Flag("turn-round");
                var quarter = a.Flag("quarter-turn");
                a.RejectUnknown();
                if (move == null && !turnRound && !quarter) throw new UsageException("give --move dx,dz, --turn-round and/or --quarter-turn");
                var index = int.TryParse(which, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ix) && ix >= 0 && ix < plan.Stairs.Count ? ix
                    : throw new UsageException(plan.Stairs.Count == 0 ? "this interior has no staircase" : $"stairs are numbered 0 to {plan.Stairs.Count - 1}");
                var d = move == null ? Vector3.Zero : Properties.ParsePosition(move, Vector3.Zero);
                var by = new Vector2(Vector2.Dot(new Vector2(d.X, d.Z), plan.FrameU), Vector2.Dot(new Vector2(d.X, d.Z), plan.FrameIn));
                if (Interiors.EditPlan(p, b, (pl, _) => (move == null ? null : PlanEdits.MoveStairs(pl, index, by)) ?? (turnRound ? PlanEdits.TurnStairs(pl, index) : null) ?? (quarter ? PlanEdits.QuarterTurn(pl, index) : null), out var json) is { } refused)
                    throw new OperationException($"can't: {refused}");
                settings.Mode = InteriorMode.Authored;
                settings.Plan = json;
                var noun = plan.Stairs[index].Kind == "dogleg" ? "staircase" : "stairs";
                done = string.Join(" and ", new[] { move != null ? $"moved the {noun} {d.X:0.##},{d.Z:0.##} m" : null, turnRound ? $"turned the {noun} round" : null, quarter ? $"turned the {noun} a quarter" : null }.OfType<string>());
                break;
            }
            case "wall" or "split" or "merge" or "door":
            {
                // the drawn plan (T29): every change goes through BadBuilding's check, or nothing is saved
                string Room(int i, string what) => PlanId(plan.Rooms.Select(r => r.Id), a.At(i, what), "room");
                Func<BadBuilding.Interior.AuthoredPlan, Interiors.PlanContext, string?> edit;
                Func<string>? later = null;
                switch (what)
                {
                    case "wall":
                    {
                        var r1 = Room(3, "the first room"); var r2 = Room(4, "the second room");
                        var by = a.Required("by");
                        a.RejectUnknown();
                        var m = float.TryParse(by, NumberStyles.Float, CultureInfo.InvariantCulture, out var mv) ? mv : throw new UsageException("--by must be metres");
                        edit = (pl, _) => PlanEdits.MoveWall(pl, r1, r2, m);
                        done = $"moved the wall between {Short(r1)} and {Short(r2)} {Math.Abs(m):0.##} m into {Short(m >= 0 ? r2 : r1)}";
                        break;
                    }
                    case "split":
                    {
                        var r = Room(3, "the room");
                        var atText = a.Option("at"); var other = a.Flag("other-way");
                        a.RejectUnknown();
                        var at = atText == null ? 0.5f : float.TryParse(atText, NumberStyles.Float, CultureInfo.InvariantCulture, out var av) && av > 0 && av < 1 ? av : throw new UsageException("--at is a fraction, between 0 and 1");
                        var room = plan.Rooms.First(x => x.Id == r);
                        var newId = "";
                        edit = (pl, ctx) =>
                        {
                            // across the room's longer side (squarer halves), unless asked the other way
                            var q = PlanEdits.Find(pl, r)?.Room.Rects.OrderByDescending(x => (x.U1 - x.U0) * (x.V1 - x.V0)).FirstOrDefault();
                            var alongU = q != null && (q.V1 - q.V0 > q.U1 - q.U0) != other;
                            return PlanEdits.Split(pl, r, alongU, at, ctx.Ways, out newId);
                        };
                        done = "";
                        later = () => $"split {Short(r)} in two: the new room is {Short(newId)}";
                        break;
                    }
                    case "merge":
                    {
                        var r1 = Room(3, "the first room"); var r2 = Room(4, "the second room");
                        a.RejectUnknown();
                        edit = (pl, _) => PlanEdits.Merge(pl, r1, r2);
                        done = $"{Short(r2)} is part of {Short(r1)} now";
                        break;
                    }
                    default:
                    {
                        var how = a.At(3, "add, remove, leaf or swing");
                        var r1 = Room(4, "the first room"); var r2 = Room(5, "the second room");
                        var on = how == "leaf" ? a.At(6, "on or off") : null;
                        a.RejectUnknown();
                        edit = how switch
                        {
                            "add" => (pl, _) => PlanEdits.AddDoor(pl, r1, r2, null),
                            "remove" => (pl, _) => PlanEdits.RemoveDoor(pl, r1, r2),
                            "leaf" => on is "on" or "off" ? (pl, _) => PlanEdits.SetLeaf(pl, r1, r2, null, on == "on") : throw new UsageException("door leaf <room> <room> on|off"),
                            "swing" => (pl, _) => PlanEdits.SwapSwing(pl, r1, r2, null),
                            _ => throw new UsageException("door add, remove, leaf or swing"),
                        };
                        done = how switch
                        {
                            "add" => $"a doorway between {Short(r1)} and {Short(r2)}",
                            "remove" => $"no doorway between {Short(r1)} and {Short(r2)}",
                            "leaf" => on == "on" ? $"a door in the doorway between {Short(r1)} and {Short(r2)}" : $"an open doorway between {Short(r1)} and {Short(r2)}",
                            _ => $"the door between {Short(r1)} and {Short(r2)} swings the other way",
                        };
                        break;
                    }
                }
                if (Interiors.EditPlan(p, b, edit, out var json) is { } refused)
                    throw new OperationException($"can't: {refused}");
                if (later != null) done = later();
                settings.Mode = InteriorMode.Authored;
                settings.Plan = json;
                break;
            }
            case "generated":
            {
                a.RejectUnknown();
                settings.Mode = InteriorMode.Generated;
                settings.Plan = null;
                done = "back to the generator's rooms (room names, kinds and furniture edits kept)";
                break;
            }
            case "reset":
            {
                var kindOf = a.Positional.Count > 3 ? a.Positional[3] : null;
                var target = a.Positional.Count > 4 ? a.Positional[4] : null;
                a.RejectUnknown();
                if (kindOf == null) { settings.Rooms.Clear(); settings.Furniture.Clear(); settings.Added.Clear(); done = "every plan edit cleared, added furniture too"; }
                else if (kindOf == "room" && target != null) { var id = PlanId(settings.Rooms.Select(r => r.Id), target, "edited room"); settings.Rooms.RemoveAll(r => r.Id == id); done = $"room {id} as generated"; }
                else if (kindOf == "furniture" && target != null) { var id = PlanId(settings.Furniture.Select(f => f.Id), target, "edited piece"); settings.Furniture.RemoveAll(f => f.Id == id); done = $"{id} as generated"; }
                else throw new UsageException("reset, reset room <id> or reset furniture <id>");
                break;
            }
            default: throw new UsageException($"'{what}' is not room, furniture, add, reset, wall, split, merge, door, stairs or generated");
        }
        Change(p, path, new SetInterior(b.Id, settings, "edit the floor plan"));
        c.Emit(new { Ok = true, b.Id, Done = done, Edits = new { Rooms = settings.Rooms.Count, Furniture = settings.Furniture.Count, Added = settings.Added.Count } });
        c.Line($"{b.Name}: {done}.");
        return Exit.Ok;
    }

    /// <summary>A room id as people read it: "s0/living0".</summary>
    private static string Short(string id) => id.Contains("/interior/") ? id[(id.IndexOf("/interior/", StringComparison.Ordinal) + 10)..] : id;

    private static float Turned(float angle, int quarters) => ((angle + quarters * 90) % 360 + 360) % 360;

    private static int CatalogueCmd(Args a, Ctx c)
    {
        var folder = a.Option("project") is { } f ? Path.GetDirectoryName(Path.GetFullPath(f)) : null;
        a.RejectUnknown();
        var cat = Catalogue.Catalogue.For(folder);
        c.Emit(new
        {
            Ok = cat.Problems.Count == 0, Libraries = cat.Libraries.Select(l => new { l.Name, l.Description, Items = l.Items.Count }),
            Items = cat.Items.Select(x => new { x.Id, x.Item.Name, x.Item.NamePl, x.Item.Category, x.Item.Size, x.Item.AgainstWall }),
            cat.Problems,
        });
        foreach (var g in cat.Items.GroupBy(x => x.Item.Category))
        {
            c.Line($"{g.Key}:");
            foreach (var (id, item) in g) c.Line($"  {id,-28} {item.Name}{(item.NamePl != null ? $" ({item.NamePl})" : "")}, {item.Width:0.##}×{item.Depth:0.##}×{item.Height:0.##} m");
        }
        foreach (var pr in cat.Problems) c.Err.WriteLine($"tecton: {pr}");
        return cat.Problems.Count == 0 ? Exit.Ok : Exit.Failed;
    }

    private static int Styles(Args a, Ctx c)
    {
        a.RejectUnknown();
        c.Emit(new { Ok = true, Styles = StyleCatalog.All });
        foreach (var s in StyleCatalog.All) c.Line($"  {s.Name,-16} {s.Description}");
        return Exit.Ok;
    }

    private static int PropertiesCmd(Args a, Ctx c)
    {
        var kind = a.Option("kind");
        a.RejectUnknown();
        var defs = Properties.All.Where(d => kind == null || d.Kinds.Count == 0 || d.Kinds.Contains(kind)).ToList();
        c.Emit(new { Ok = true, Properties = defs.Select(d => new { d.Key, d.Type, d.Description, Kinds = d.Kinds.Count == 0 ? ["any"] : d.Kinds }) });
        foreach (var d in defs) c.Line($"  {d.Key,-13} {d.Type,-28} {d.Description}{(d.Kinds.Count == 0 ? "" : $"  [{string.Join(", ", d.Kinds)}]")}");
        return Exit.Ok;
    }
}
