using Root;

namespace Root.Tests;

// Ported from the Python version's tests/test_candidates.py.
public class CandidatesTests
{
    private static CandidateContext Context(string cwd, Config? config = null, Bookmarks? bookmarks = null,
        History? history = null) =>
        new(config ?? new Config(), bookmarks ?? new Bookmarks(), history ?? new History(), cwd);

    private static string DriveRoot(TempDir tmp) => Path.GetPathRoot(tmp.Root)!;

    [Fact]
    public void Default_view_order_is_self_parent_bookmarks_recents_subfolders()
    {
        using var tmp = new TempDir();
        var alpha = tmp.Dir("alpha");
        var beta = tmp.Dir("beta");
        tmp.Dir("gamma");
        var bookmarks = new Bookmarks();
        bookmarks.Add("alpha-bm", alpha);
        var history = new History();
        history.Visit(beta);

        var rows = Context(tmp.Root, bookmarks: bookmarks, history: history).Collect("");

        Assert.True(rows[0].IsSelfEntry);
        Assert.True(rows[1].IsParentEntry);
        var sources = rows.Where(c => !c.IsSpecial).Select(c => c.Source).ToList();
        Assert.Equal(
            [Source.Bookmark, Source.Recent, Source.Tree, Source.Tree, Source.Tree],
            sources);
        Assert.Equal(["alpha", "beta", "gamma"], rows.Where(c => c.Source == Source.Tree && !c.IsSpecial).Select(c => c.Label));
    }

    [Fact]
    public void A_recent_folder_already_shown_is_not_listed_twice()
    {
        using var tmp = new TempDir();
        var work = tmp.Dir("work");
        var bookmarks = new Bookmarks();
        bookmarks.Add("work", work);
        var history = new History();
        history.Visit(work);
        history.Visit(tmp.Root); // the browse folder itself: already the "." row

        var rows = Context(tmp.Root, bookmarks: bookmarks, history: history).Collect("");
        Assert.DoesNotContain(rows, c => c.Source == Source.Recent);
    }

    [Fact]
    public void Recent_limit_caps_the_recent_rows()
    {
        using var tmp = new TempDir();
        var history = new History();
        foreach (var name in new[] { "a", "b", "c", "d" })
            history.Visit(tmp.Dir("elsewhere", name));
        var rows = Context(tmp.Dir("here"), new Config { RecentLimit = 2 }, history: history).Collect("");
        Assert.Equal(2, rows.Count(c => c.Source == Source.Recent));
    }

    [Fact]
    public void Search_covers_every_source()
    {
        using var tmp = new TempDir();
        var one = tmp.Dir("one");
        tmp.Dir("two");
        var three = tmp.Dir("three");
        var bookmarks = new Bookmarks();
        bookmarks.Add("apple", one);
        var history = new History();
        history.Visit(tmp.Dir("two"));
        var ctx = Context(tmp.Root, bookmarks: bookmarks, history: history);

        Assert.Contains(ctx.Collect("ree"), c => c.Path == three);
        Assert.Contains(ctx.Collect("app"), c => c.Source == Source.Bookmark && c.Label == "apple");
    }

    [Fact]
    public void A_folder_found_by_several_sources_shows_once_as_the_strongest()
    {
        using var tmp = new TempDir();
        var shared = tmp.Dir("shared");
        var bookmarks = new Bookmarks();
        bookmarks.Add("shared-bm", shared);
        var history = new History();
        history.Visit(shared);

        var matches = Context(tmp.Root, bookmarks: bookmarks, history: history).Collect("shared")
            .Where(c => PathUtil.Same(c.Path, shared)).ToList();
        Assert.Equal(Source.Bookmark, Assert.Single(matches).Source);
    }

    [Fact]
    public void Search_roots_are_expanded_when_searching()
    {
        using var tmp = new TempDir();
        var alpha = tmp.Dir("code", "alpha-service");
        var beta = tmp.Dir("code", "beta-service");
        var cfg = new Config { SearchRoots = [Path.Join(tmp.Root, "code", "*")] };

        var rows = Context(tmp.Dir("elsewhere"), cfg).Collect("alpha");
        Assert.Contains(rows, c => c.Path == alpha && c.Source == Source.Search);
        var paths = rows.Select(c => c.Path).ToList();
        if (paths.Contains(beta))
            Assert.True(paths.IndexOf(alpha) < paths.IndexOf(beta));
    }

    [Fact]
    public void Search_roots_without_a_wildcard_name_one_folder()
    {
        using var tmp = new TempDir();
        var proj = tmp.Dir("projects", "special");
        var cfg = new Config { SearchRoots = [proj, Path.Join(tmp.Root, "missing")] };
        var rows = Context(tmp.Dir("elsewhere"), cfg).Collect("spec");
        Assert.Equal(proj, Assert.Single(rows, c => c.Source == Source.Search).Path);
    }

    [Fact]
    public void Search_root_patterns_ignore_case_and_skip_files()
    {
        using var tmp = new TempDir();
        var app = tmp.Dir("code", "MyApp");
        tmp.File(Path.Join("code", "myapp-notes.txt"));
        var cfg = new Config { SearchRoots = [Path.Join(tmp.Root, "CODE", "my*")] };
        var rows = Context(tmp.Dir("elsewhere"), cfg).Collect("my");
        Assert.True(PathUtil.Same(app, Assert.Single(rows, c => c.Source == Source.Search).Path));
    }

    [Fact]
    public void Search_results_are_capped_at_max_results()
    {
        using var tmp = new TempDir();
        for (var i = 0; i < 10; i++)
            tmp.Dir($"item{i}");
        var rows = Context(tmp.Root, new Config { MaxResults = 4 }).Collect("item");
        Assert.Equal(4, rows.Count);
    }

    [Fact]
    public void Dot_folders_are_hidden_unless_show_hidden()
    {
        using var tmp = new TempDir();
        tmp.Dir(".git");
        tmp.Dir("src");
        string[] Tree(bool show) => Context(tmp.Root, new Config { ShowHidden = show }).Collect("")
            .Where(c => c.Source == Source.Tree && !c.IsSpecial).Select(c => c.Label).ToArray();
        Assert.Equal(["src"], Tree(false));
        Assert.Equal([".git", "src"], Tree(true));
    }

    [Fact]
    public void Subfolders_sort_like_pythons_lower_case_order()
    {
        using var tmp = new TempDir();
        foreach (var name in new[] { "beta", "_private", "Alpha", "alpha2" })
            tmp.Dir(name);
        // Python's key=name.lower() puts "_" (0x5F) before letters (0x61 and up).
        Assert.Equal(["_private", "Alpha", "alpha2", "beta"],
            CandidateContext.Subfolders(tmp.Root, false).Select(PathUtil.Name));
    }

    [Fact]
    public void Self_row_is_always_there_even_at_a_drive_root()
    {
        using var tmp = new TempDir();
        var deep = tmp.Dir("deep");
        var self = Assert.Single(Context(deep).Collect(""), c => c.IsSelfEntry);
        Assert.Equal(deep, self.Path);
        Assert.Equal(".", self.Label);
        Assert.Contains(Context(DriveRoot(tmp)).Collect(""), c => c.IsSelfEntry);
    }

    [Fact]
    public void Parent_row_points_at_the_parent()
    {
        using var tmp = new TempDir();
        var deep = tmp.Dir("a", "b", "c");
        var parent = Assert.Single(Context(deep).Collect(""), c => c.IsParentEntry);
        Assert.Equal(Path.Join(tmp.Root, "a", "b"), parent.Path);
        Assert.Equal(Source.Tree, parent.Source);
        Assert.Equal("..", parent.Label);
    }

    [Fact]
    public void Parent_row_is_hidden_at_a_drive_root()
    {
        using var tmp = new TempDir();
        var rows = Context(DriveRoot(tmp)).Collect("");
        Assert.DoesNotContain(rows, c => c.IsParentEntry);
        Assert.Contains(rows, c => c.IsSelfEntry);
    }

    [Fact]
    public void Self_and_parent_rows_leave_when_searching()
    {
        using var tmp = new TempDir();
        var child = tmp.Dir("child");
        tmp.Dir("child", "alpha");
        var rows = Context(child).Collect("alpha");
        Assert.DoesNotContain(rows, c => c.IsSpecial);
        Assert.NotEmpty(rows);
    }

    [Fact]
    public void An_unreadable_browse_folder_just_has_no_subfolders()
    {
        using var tmp = new TempDir();
        var rows = Context(Path.Join(tmp.Root, "gone")).Collect("");
        Assert.DoesNotContain(rows, c => c.Source == Source.Tree && !c.IsSpecial);
    }

    [Fact]
    public void Commit_records_a_visit_and_saves()
    {
        using var tmp = new TempDir();
        var h = new History(tmp.Paths.HistoryFile);
        Commit.Folder(h, tmp.Root);
        Assert.Single(History.Load(tmp.Paths.HistoryFile).Entries);
    }
}

// Ported from the preview_entries tests in tests/test_candidates.py.
public class FolderListingTests
{
    private static List<string> Names(List<ListingEntry> rows) => rows.Select(r => r.Name).ToList();

    [Fact]
    public void Folders_first_then_files_each_by_name()
    {
        using var tmp = new TempDir();
        tmp.Dir("zeta");
        tmp.Dir("Alpha");
        tmp.File("notes.txt");
        tmp.File("BUILD");
        var rows = FolderListing.List(tmp.Root, showHidden: false);
        Assert.Equal(["Alpha/", "zeta/", "BUILD", "notes.txt"], Names(rows));
        Assert.True(rows[0].IsDir);
        Assert.Equal(Path.Join(tmp.Root, "Alpha"), rows[0].Path);
        Assert.False(rows[3].IsDir);
        Assert.Equal(Path.Join(tmp.Root, "notes.txt"), rows[3].Path);
        Assert.DoesNotContain(rows, r => r.IsMarker);
    }

    [Fact]
    public void Files_only_when_folders_are_left_out()
    {
        using var tmp = new TempDir();
        tmp.Dir("sub");
        tmp.File("a.txt");
        Assert.Equal(["a.txt"], Names(FolderListing.List(tmp.Root, false, includeFolders: false)));
    }

    [Fact]
    public void Dot_names_are_hidden_unless_show_hidden()
    {
        using var tmp = new TempDir();
        tmp.Dir(".git");
        tmp.File(".env");
        tmp.Dir("src");
        Assert.Equal(["src/"], Names(FolderListing.List(tmp.Root, showHidden: false)));
        Assert.Equal([".git/", "src/", ".env"], Names(FolderListing.List(tmp.Root, showHidden: true)));
    }

    [Fact]
    public void An_empty_folder_says_so()
    {
        using var tmp = new TempDir();
        var rows = FolderListing.List(tmp.Root, false);
        Assert.Equal(["<empty>"], Names(rows));
        Assert.True(rows[0].IsMarker);
    }

    [Fact]
    public void A_long_listing_ends_with_a_more_row()
    {
        using var tmp = new TempDir();
        for (var i = 0; i < 45; i++)
            tmp.File($"f{i:00}");
        var rows = FolderListing.List(tmp.Root, false, limit: 40);
        Assert.Equal(41, rows.Count);
        Assert.Equal("… +5 more", rows[^1].Name);
        Assert.True(rows[^1].IsMarker);
        Assert.Equal("f00", rows[0].Name);
    }

    [Fact]
    public void A_missing_folder_does_not_throw()
    {
        using var tmp = new TempDir();
        var rows = FolderListing.List(Path.Join(tmp.Root, "nope"), false);
        Assert.StartsWith("<unreadable:", Assert.Single(rows).Name);
        Assert.True(rows[0].IsMarker);
    }
}
