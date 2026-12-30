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
    public void Reads_the_theme_and_its_colours()
    {
        var cfg = Config.Parse("""
            theme = "High-Contrast"

            [colors]
            folder = "bright blue"
            Active_Border = "#5f87af"
            """, "config.toml");
        Assert.Equal("high contrast", cfg.ThemeName);
        Assert.Equal([("folder", Style.BrightBlue), ("active_border", Style.Rgb(0x5F87AF))], cfg.Colors);
    }

    [Fact]
    public void Colours_can_be_spelt_the_british_way()
    {
        var cfg = Config.Parse("[colours]\nnote = \"cyan\"\n", "config.toml");
        Assert.Equal([("note", Style.Cyan)], cfg.Colors);
        Assert.Null(cfg.ThemeName);
    }

    [Fact]
    public void Without_them_there_is_no_theme_and_no_colours()
    {
        var cfg = Config.Parse("show_hidden = false\n", "c");
        Assert.Null(cfg.ThemeName);
        Assert.Empty(cfg.Colors);
    }

    [Fact]
    public void The_default_files_theme_example_works_once_uncommented()
    {
        var text = Config.DefaultText
            .Replace("# theme = ", "theme = ")
            .Replace("# [colors]", "[colors]")
            .Replace("# folder = ", "folder = ")
            .Replace("# border = ", "border = ");
        var cfg = Config.Parse(text, "config.toml");
        Assert.Equal("dark", cfg.ThemeName);
        Assert.Equal([("folder", Style.BrightBlue), ("border", Style.Rgb(0x5F87AF))], cfg.Colors);
        Assert.Equal(50, cfg.MaxResults); // and the settings above [colors] are still read
    }

    [Theory]
    [InlineData("theme = \"neon\"", "config.toml: theme should be \"dark\", \"light\", \"mono\" or \"high contrast\", not \"neon\"")]
    [InlineData("theme = 2", "config.toml: theme should be \"dark\", \"light\", \"mono\" or \"high contrast\", not 2")]
    [InlineData("colors = \"cyan\"", "config.toml: colors should be a table, [colors]")]
    [InlineData("[colors]\nbackground = \"blue\"", "config.toml: [colors] has no part called \"background\". The parts are text, dim, border,")]
    [InlineData("[colors]\nfolder = \"pink\"", "config.toml: [colors] folder should be a colour such as \"bright blue\" or \"#5f87af\", not \"pink\"")]
    [InlineData("[colours]\nfolder = 4", "config.toml: [colours] folder should be a colour such as")]
    [InlineData("[colors]\nselection = \"default\"", "config.toml: [colors] selection needs a colour")]
    [InlineData("[colors]\nSelection_Unfocused = \"default\"", "config.toml: [colors] Selection_Unfocused needs a colour")]
    [InlineData("[colors]\nfolder = \"red\"\n[colours]\nnote = \"red\"", "config.toml: has both [colors] and [colours]")]
    public void A_theme_or_colour_root_cant_use_is_named(string text, string start)
    {
        var e = Assert.Throws<RootException>(() => Config.Parse(text, "config.toml"));
        Assert.StartsWith(start, e.Message);
    }

    [Fact]
    public void Default_is_a_colour_for_everything_but_the_selection() =>
        Assert.Equal([("text", -1)], Config.Parse("[colors]\ntext = \"default\"\n", "c").Colors);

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
