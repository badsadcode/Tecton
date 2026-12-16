namespace Tecton.Cli;

/// <summary>A command line was wrong: exit code 2, with a message saying what to type instead.</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>
/// Positional words and --options. "--key value", "--key=value" and bare "--flag" all work; "--" ends options.
/// Unknown options are an error, never ignored: an agent that misspells one finds out at once.
/// </summary>
public sealed class Args
{
    public List<string> Positional { get; } = [];
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);

    /// <summary>Options that never take a value.</summary>
    private static readonly HashSet<string> Flags = ["json", "help", "force", "generate", "quiet", "top", "variants", "baltic-drive", "no-streets", "download", "add-new", "terrain", "remove", "restore", "other-way", "free", "against-wall", "turn-round", "quarter-turn"];

    public static Args Parse(IEnumerable<string> argv)
    {
        var a = new Args();
        var list = argv.ToList();
        var optionsDone = false;
        for (var i = 0; i < list.Count; i++)
        {
            var s = list[i];
            if (!optionsDone && s == "--") { optionsDone = true; continue; }
            if (!optionsDone && (s.StartsWith("--") || s == "-h"))
            {
                var name = s == "-h" ? "help" : s[2..];
                string? value = null;
                var eq = name.IndexOf('=');
                if (eq >= 0) (name, value) = (name[..eq], name[(eq + 1)..]);
                else if (!Flags.Contains(name) && i + 1 < list.Count && !list[i + 1].StartsWith("--")) value = list[++i];
                a._options[name] = value;
            }
            else a.Positional.Add(s);
        }
        return a;
    }

    public bool Flag(string name) { _read.Add(name); return _options.ContainsKey(name); }

    public string? Option(string name)
    {
        _read.Add(name);
        if (!_options.TryGetValue(name, out var v)) return null;
        return v ?? throw new UsageException($"--{name} needs a value");
    }

    public string Required(string name) => Option(name) ?? throw new UsageException($"--{name} is required");

    public string At(int i, string what) => i < Positional.Count ? Positional[i] : throw new UsageException($"missing {what}");

    /// <summary>Call after reading every option a command knows: anything left over is a mistake.</summary>
    public void RejectUnknown()
    {
        var unknown = _options.Keys.Where(k => !_read.Contains(k)).ToList();
        if (unknown.Count > 0) throw new UsageException($"unknown option{(unknown.Count > 1 ? "s" : "")}: {string.Join(", ", unknown.Select(u => "--" + u))}");
    }
}
