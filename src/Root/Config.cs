using System.Globalization;
using System.Text;

namespace Root;

/// <summary>
/// Settings from config.toml. Settings only the Python version uses (preview_delay_ms,
/// gitignored) are left in the file and ignored here, so both versions can share it.
/// </summary>
internal sealed class Config
{
    public List<string> SearchRoots { get; init; } = [];
    public int MaxResults { get; init; } = 50;
    public int RecentLimit { get; init; } = 10;
    public bool ShowHidden { get; init; }

    /// <summary>The built-in theme <c>theme</c> names, as <see cref="Theme.Name"/> spells
    /// it, or null when the file names none.</summary>
    public string? ThemeName { get; init; }

    /// <summary>The <c>[colors]</c> table: parts of the theme (as <see cref="Theme.Parts"/>
    /// names them) and their colours, in file order.</summary>
    public IReadOnlyList<(string Part, int Colour)> Colors { get; init; } = [];

    public const string DefaultText = """
        # root config file

        # Folders that get expanded one level deep and offered when you type
        # a search. ~ is your user folder, and %VARIABLES% are expanded.
        # Examples:
        #   search_roots = ["~/code/*", "~/Documents/*", "~/projects/*"]
        search_roots = []

        # Most results to show at once.
        max_results = 50

        # How many recent folders the unfiltered list shows.
        recent_limit = 10

        # Whether to show folders whose names start with a dot.
        show_hidden = false

        # The picker's colours: "dark", "light" (for light backgrounds), "mono" (no
        # colour) or "high contrast". With no theme here it's "dark", or "mono" when
        # the NO_COLOR environment variable is set.
        # theme = "dark"

        # Single parts of the theme in your own colours. A colour is one of the
        # terminal's own, which follow its colour scheme (black, red, green, yellow,
        # blue, magenta, cyan, white, grey, and "bright" ones such as "bright blue"),
        # "default" for the terminal's text colour, or an exact "#rrggbb".
        # The parts: text, dim, border, active_border, title, prompt, folder, key,
        # note, error, bookmark, recent, found, subfolder, selection and
        # selection_unfocused (those two colour the highlighted row's background).
        # [colors]
        # folder = "bright blue"
        # border = "#5f87af"

        """;

    /// <summary>Reads config.toml, writing the default one first if there isn't one.</summary>
    public static Config Load(RootPaths paths)
    {
        var file = paths.ConfigFile;
        if (!File.Exists(file))
        {
            paths.EnsureDir();
            File.WriteAllText(file, DefaultText, PathUtil.Utf8NoBom);
            return new Config();
        }
        return Parse(File.ReadAllText(file, Encoding.UTF8), file);
    }

    public static Config Parse(string text, string fileName)
    {
        Dictionary<string, object> t;
        try
        {
            t = MiniToml.Parse(text);
        }
        catch (MiniToml.Error e)
        {
            throw new RootException($"{fileName}, {e.Message}");
        }
        return new Config
        {
            SearchRoots = StringList(t, "search_roots", fileName),
            MaxResults = Math.Max(0, Int(t, "max_results", 50, fileName)),
            RecentLimit = Math.Max(0, Int(t, "recent_limit", 10, fileName)),
            ShowHidden = Bool(t, "show_hidden", false, fileName),
            ThemeName = ThemeSetting(t, fileName),
            Colors = ColorsTable(t, fileName),
        };
    }

    private static string? ThemeSetting(Dictionary<string, object> t, string file) =>
        t.GetValueOrDefault("theme") switch
        {
            null => null,
            string s when Theme.Named(s) is { } theme => theme.Name,
            var other => throw new RootException(
                $"{file}: theme should be {OneOf(Theme.BuiltIn.Select(b => b.Name))}, not {Shown(other)}"),
        };

    /// <summary>[colors], or [colours] for those who spell it so.</summary>
    private static List<(string, int)> ColorsTable(Dictionary<string, object> t, string file)
    {
        var colours = new List<(string, int)>();
        var keys = new[] { "colors", "colours" }.Where(t.ContainsKey).ToList();
        if (keys.Count > 1)
            throw new RootException($"{file}: has both [colors] and [colours]; keep one");
        if (keys.Count == 0)
            return colours;
        var key = keys[0];
        if (t[key] is not Dictionary<string, object> table)
            throw WrongType(file, key, $"a table, [{key}]", t[key]);
        foreach (var (name, value) in table)
        {
            var part = Theme.PartName(name) ?? throw new RootException(
                $"{file}: [{key}] has no part called {Shown(name)}. The parts are {string.Join(", ", Theme.Parts)}.");
            if (value is not string text || Theme.ParseColour(text) is not { } colour)
                throw new RootException(
                    $"{file}: [{key}] {name} should be a colour such as \"bright blue\" or \"#5f87af\", not {Shown(value)}");
            if (colour < 0 && part.StartsWith("selection", StringComparison.Ordinal))
                throw new RootException(
                    $"{file}: [{key}] {name} needs a colour: \"default\" would leave the highlighted row unmarked");
            colours.Add((part, colour));
        }
        return colours;
    }

    private static string OneOf(IEnumerable<string> names)
    {
        var quoted = names.Select(n => $"\"{n}\"").ToList();
        return string.Join(", ", quoted[..^1]) + " or " + quoted[^1];
    }

    private static string Shown(object value) =>
        value is string s ? $"\"{s}\"" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    /// <summary>Search roots with ~ and %VARIABLES% expanded.</summary>
    public IEnumerable<string> ExpandedSearchRoots() =>
        SearchRoots.Select(r => PathUtil.ExpandUser(Environment.ExpandEnvironmentVariables(r)));

    private static int Int(Dictionary<string, object> t, string key, int fallback, string file) =>
        t.GetValueOrDefault(key) switch
        {
            null => fallback,
            long n => (int)Math.Clamp(n, int.MinValue, int.MaxValue),
            double d when double.IsFinite(d) => (int)Math.Clamp(d, int.MinValue, int.MaxValue),
            var other => throw WrongType(file, key, "a whole number", other),
        };

    private static bool Bool(Dictionary<string, object> t, string key, bool fallback, string file) =>
        t.GetValueOrDefault(key) switch
        {
            null => fallback,
            bool b => b,
            var other => throw WrongType(file, key, "true or false", other),
        };

    private static List<string> StringList(Dictionary<string, object> t, string key, string file) =>
        t.GetValueOrDefault(key) switch
        {
            null => [],
            List<object> items when items.All(i => i is string) => items.Cast<string>().ToList(),
            var other => throw WrongType(file, key, "a list of strings", other),
        };

    private static RootException WrongType(string file, string key, string wanted, object got) =>
        new($"{file}: {key} should be {wanted}, not {Convert.ToString(got, CultureInfo.InvariantCulture)}");
}

/// <summary>Named shortcuts in bookmarks.toml: name -> folder.</summary>
internal sealed class Bookmarks
{
    private readonly string? _file;
    private readonly OrderedDictionary<string, string> _entries = new(StringComparer.Ordinal);

    /// <param name="file">Where <see cref="Save"/> writes; null for one that lives in memory.</param>
    public Bookmarks(string? file = null) => _file = file;

    public IReadOnlyDictionary<string, string> Entries => _entries;

    public static Bookmarks Load(string file)
    {
        var bookmarks = new Bookmarks(file);
        if (!File.Exists(file))
            return bookmarks;
        Dictionary<string, object> t;
        try
        {
            t = MiniToml.Parse(File.ReadAllText(file, Encoding.UTF8));
        }
        catch (MiniToml.Error e)
        {
            throw new RootException($"{file}, {e.Message}");
        }
        if (t.GetValueOrDefault("bookmarks") is Dictionary<string, object> table)
        {
            foreach (var (name, value) in table)
                bookmarks._entries[name] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }
        return bookmarks;
    }

    public void Save()
    {
        if (_file is null)
            throw new InvalidOperationException("These bookmarks have no file to save to.");
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var sb = new StringBuilder("[bookmarks]\n");
        foreach (var (name, path) in _entries)
            sb.Append(MiniToml.Key(name)).Append(" = ").Append(MiniToml.Quote(path)).Append('\n');
        PathUtil.WriteAllTextAtomic(_file, sb.ToString());
    }

    /// <summary>Adds or replaces <paramref name="name"/>, storing the folder fully resolved.</summary>
    public void Add(string name, string path) => _entries[name] = PathUtil.Resolve(path);

    public bool Remove(string name) => _entries.Remove(name);

    public string? Get(string name) => _entries.GetValueOrDefault(name);

    /// <summary>Every bookmark, sorted by name.</summary>
    public List<(string Name, string Path)> Items() =>
        _entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => (e.Key, e.Value)).ToList();
}
