namespace Root;

/// <summary>Where a row in the folder list came from.</summary>
internal enum Source
{
    Bookmark,
    Recent,
    Tree,
    Search,
}

/// <summary>One row of the folder list.</summary>
internal sealed class Candidate(string path, Source source, string label)
{
    public string Path { get; } = path;
    public Source Source { get; } = source;
    public string Label { get; } = label;
    public double Score { get; set; }
    public IReadOnlyList<string> MatchFields { get; init; } = [];

    /// <summary>The text the search is matched against.</summary>
    public IEnumerable<string> Fields => [Label, Path, .. MatchFields];

    /// <summary>The ".." row: going up a level.</summary>
    public bool IsParentEntry => Source == Source.Tree && Label == "..";

    /// <summary>The "." row: choosing the folder being browsed.</summary>
    public bool IsSelfEntry => Source == Source.Tree && Label == ".";

    public bool IsSpecial => IsSelfEntry || IsParentEntry;

    public char Icon => Source switch
    {
        Source.Bookmark => '*',
        Source.Recent => '~',
        Source.Tree => '>',
        _ => '?',
    };

    public override string ToString() => $"{Icon} {Label} ({Path})";
}

/// <summary>
/// Builds the folder list from four sources: bookmarks, frecent history, the subfolders
/// of the folder being browsed (<see cref="Cwd"/>), and, while searching, the folders
/// that the config's search_roots expand to.
/// </summary>
/// <remarks>
/// With no search text the list is: "." (choose this folder), ".." (go up, except at a
/// drive root), bookmarks, recent folders, subfolders. With search text every source is
/// scored and ranked together, a folder appears once (as its highest-priority source),
/// and "." and ".." are left out.
/// </remarks>
internal sealed class CandidateContext(Config config, Bookmarks bookmarks, History history, string cwd)
{
    private static readonly EnumerationOptions EveryEntry = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
    };

    private static readonly EnumerationOptions GlobMatch = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
        MatchCasing = MatchCasing.CaseInsensitive,
    };

    private List<string>? _searchRootFolders;

    /// <summary>The folder being browsed.</summary>
    public string Cwd { get; set; } = cwd;

    public Config Config => config;

    public List<Candidate> Collect(string query) => query.Length == 0 ? DefaultView() : Search(query);

    private List<Candidate> DefaultView()
    {
        var rows = new List<Candidate> { new(Cwd, Source.Tree, ".") };
        var parent = PathUtil.Parent(Cwd);
        if (!PathUtil.Same(parent, Cwd))
            rows.Add(new Candidate(parent, Source.Tree, ".."));
        rows.AddRange(BookmarkRows());
        foreach (var (path, _) in history.Ranked(config.RecentLimit))
        {
            // A recent folder that's already on screen (as a bookmark, or as "." / "..")
            // isn't listed twice.
            if (rows.Any(c => PathUtil.Same(c.Path, path)))
                continue;
            rows.Add(new Candidate(path, Source.Recent, path));
        }
        rows.AddRange(TreeRows());
        return rows;
    }

    private List<Candidate> Search(string query)
    {
        var pool = new List<Candidate>(BookmarkRows());
        pool.AddRange(history.Ranked().Select(r => new Candidate(r.Path, Source.Recent, r.Path)));
        pool.AddRange(TreeRows());
        pool.AddRange(SearchRootFolders().Select(f => new Candidate(f, Source.Search, PathUtil.Name(f))));

        // One row per folder. Insertion order is kept, so equal scores stay in source order.
        var byPath = new OrderedDictionary<string, Candidate>(PathUtil.Comparer);
        foreach (var cand in pool)
        {
            var s = Matcher.BestScore(query, cand.Fields);
            if (double.IsNegativeInfinity(s))
                continue;
            cand.Score = s;
            var key = PathUtil.TrimEnd(cand.Path);
            if (!byPath.TryGetValue(key, out var existing))
            {
                byPath[key] = cand;
            }
            else if (Priority(cand.Source) > Priority(existing.Source))
            {
                cand.Score = Math.Max(cand.Score, existing.Score);
                byPath[key] = cand;
            }
            else
            {
                existing.Score = Math.Max(existing.Score, cand.Score);
            }
        }

        return byPath.Values
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => Priority(c.Source))
            .Take(config.MaxResults)
            .ToList();
    }

    private static int Priority(Source source) => source switch
    {
        Source.Bookmark => 4,
        Source.Recent => 3,
        Source.Search => 2,
        _ => 1,
    };

    private IEnumerable<Candidate> BookmarkRows() =>
        bookmarks.Items().Select(b => new Candidate(b.Path, Source.Bookmark, b.Name) { MatchFields = [b.Path] });

    private IEnumerable<Candidate> TreeRows() =>
        Subfolders(Cwd, config.ShowHidden).Select(d => new Candidate(d, Source.Tree, PathUtil.Name(d)));

    /// <summary>A folder's subfolders, sorted by name; none when it can't be read.</summary>
    public static List<string> Subfolders(string folder, bool showHidden)
    {
        try
        {
            var dirs = Directory.EnumerateDirectories(folder, "*", EveryEntry)
                .Where(d => showHidden || !PathUtil.Name(d).StartsWith('.'))
                .ToList();
            dirs.Sort((a, b) => PathUtil.CompareNames(PathUtil.Name(a), PathUtil.Name(b)));
            return dirs;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>
    /// The folders search_roots name. A pattern's last part may hold * and ?
    /// ("~/code/*"); anything else is taken as one folder. Worked out once per list,
    /// not on every keystroke.
    /// </summary>
    private List<string> SearchRootFolders()
    {
        if (_searchRootFolders is not null)
            return _searchRootFolders;
        var seen = new HashSet<string>(PathUtil.Comparer);
        var found = new List<string>();
        foreach (var raw in config.ExpandedSearchRoots())
        {
            foreach (var folder in ExpandSearchRoot(raw))
            {
                var key = PathUtil.TrimEnd(folder);
                if (seen.Add(key))
                    found.Add(key);
            }
        }
        return _searchRootFolders = found;
    }

    private static IEnumerable<string> ExpandSearchRoot(string raw)
    {
        string full;
        try
        {
            full = Path.GetFullPath(raw);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            return [];
        }
        if (raw.IndexOfAny(['*', '?', '[']) < 0)
            return Directory.Exists(full) ? [full] : [];

        var parent = Path.GetDirectoryName(full);
        var pattern = Path.GetFileName(full);
        if (string.IsNullOrEmpty(parent) || parent.IndexOfAny(['*', '?']) >= 0 || pattern.Length == 0)
            return [];
        try
        {
            return Directory.EnumerateDirectories(parent, pattern, GlobMatch).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }
}

/// <summary>Records a folder chosen in the picker.</summary>
internal static class Commit
{
    public static void Folder(History history, string path)
    {
        history.Visit(path);
        history.Save();
    }
}
