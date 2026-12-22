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
        };
    }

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
