using Root;

namespace Root.Tests;

// Ported from the Python version's tests/test_config.py, plus file-format checks.
public class ConfigTests
{
    [Fact]
    public void First_load_writes_the_default_file_and_uses_defaults()
    {
        using var tmp = new TempDir();
        var cfg = Config.Load(tmp.Paths);
        Assert.Empty(cfg.SearchRoots);
        Assert.Equal(50, cfg.MaxResults);
        Assert.Equal(10, cfg.RecentLimit);
        Assert.False(cfg.ShowHidden);
        Assert.True(File.Exists(tmp.Paths.ConfigFile));

        var again = Config.Load(tmp.Paths); // the written default reads back the same
        Assert.Empty(again.SearchRoots);
        Assert.Equal(50, again.MaxResults);
    }

    [Fact]
    public void Reads_settings_and_ignores_ones_only_the_python_version_uses()
    {
        var cfg = Config.Parse("""
            search_roots = ["~/code/*", "~/projects/*"]
            max_results = 25
            recent_limit = 3
            show_hidden = true
            preview_delay_ms = 333
            gitignored = "dim"
            """, "config.toml");
        Assert.Equal(["~/code/*", "~/projects/*"], cfg.SearchRoots);
        Assert.Equal(25, cfg.MaxResults);
        Assert.Equal(3, cfg.RecentLimit);
        Assert.True(cfg.ShowHidden);
    }

    [Fact]
    public void Missing_settings_take_their_defaults() =>
        Assert.Equal(50, Config.Parse("show_hidden = false\n", "c").MaxResults);

    [Fact]
    public void Negative_counts_become_zero() =>
        Assert.Equal(0, Config.Parse("max_results = -5\n", "c").MaxResults);

    [Theory]
    [InlineData("max_results = \"lots\"", "max_results should be a whole number")]
    [InlineData("show_hidden = 1", "show_hidden should be true or false")]
    [InlineData("search_roots = \"~/code/*\"", "search_roots should be a list of strings")]
    public void A_setting_of_the_wrong_kind_is_named(string text, string fragment)
    {
        var e = Assert.Throws<RootException>(() => Config.Parse(text, "config.toml"));
        Assert.Contains(fragment, e.Message);
    }

    [Fact]
    public void Broken_toml_names_the_file_and_line()
    {
        var e = Assert.Throws<RootException>(() => Config.Parse("a = 1\nsearch_roots = [\"C:\\code\"]\n", @"X:\config.toml"));
        Assert.StartsWith(@"X:\config.toml, line 2:", e.Message);
    }

    [Fact]
    public void Search_roots_expand_home_and_variables()
    {
        Environment.SetEnvironmentVariable("ROOT_TEST_SEARCH_ROOT", @"D:\work");
        var cfg = new Config { SearchRoots = ["~/code/*", "%ROOT_TEST_SEARCH_ROOT%\\*", @"E:\plain"] };
        Assert.Equal(
            [Path.Join(PathUtil.Home, "code/*"), @"D:\work\*", @"E:\plain"],
            cfg.ExpandedSearchRoots());
    }

    [Fact]
    public void Bookmarks_add_save_load_and_remove()
    {
        using var tmp = new TempDir();
        var target = tmp.Dir("work");
        var bm = new Bookmarks(tmp.Paths.BookmarksFile);
        bm.Add("work", target);
        bm.Save();

        var loaded = Bookmarks.Load(tmp.Paths.BookmarksFile);
        Assert.Equal(PathUtil.Resolve(target), loaded.Get("work"));
        Assert.True(loaded.Remove("work"));
        Assert.False(loaded.Remove("work"));
        loaded.Save();
        Assert.Empty(Bookmarks.Load(tmp.Paths.BookmarksFile).Entries);
    }

    [Fact]
    public void Bookmarks_are_listed_by_name()
    {
        using var tmp = new TempDir();
        var bm = new Bookmarks();
        foreach (var name in new[] { "zoo", "apple", "Mango" })
            bm.Add(name, tmp.Dir(name));
        Assert.Equal(["Mango", "apple", "zoo"], bm.Items().Select(i => i.Name)); // Python's sorted(): ordinal
    }

    [Fact]
    public void Bookmark_names_are_stored_resolved_in_on_disk_case()
    {
        using var tmp = new TempDir();
        var target = tmp.Dir("MixedCase");
        var bm = new Bookmarks();
        bm.Add("m", target.ToLowerInvariant() + @"\");
        Assert.Equal(target, bm.Get("m"));
    }

    [Fact]
    public void Reads_and_writes_the_python_versions_bookmarks_file_byte_for_byte()
    {
        using var tmp = new TempDir();
        var target = tmp.Dir("-=Projects=-");
        var pythonWrote = "[bookmarks]\n" + MiniToml.Key("-=Projects=-") + " = " + MiniToml.Quote(target) + "\n";
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.BookmarksFile, pythonWrote);

        var bm = Bookmarks.Load(tmp.Paths.BookmarksFile);
        Assert.Equal(target, bm.Get("-=Projects=-"));
        bm.Save();
        Assert.Equal(pythonWrote, File.ReadAllText(tmp.Paths.BookmarksFile));
        Assert.StartsWith("[bookmarks]\n\"-=Projects=-\" = \"C:\\\\", pythonWrote);
    }

    [Fact]
    public void A_broken_bookmarks_file_is_reported_not_emptied()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.BookmarksFile, "[bookmarks]\nwork = C:\\x\n");
        var e = Assert.Throws<RootException>(() => Bookmarks.Load(tmp.Paths.BookmarksFile));
        Assert.Contains("line 2", e.Message);
        Assert.Equal("[bookmarks]\nwork = C:\\x\n", File.ReadAllText(tmp.Paths.BookmarksFile));
    }

    [Fact]
    public void The_real_config_folder_is_local_app_data_root() =>
        Assert.Equal(
            Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "root"),
            RootPaths.DefaultConfigDir);
}
