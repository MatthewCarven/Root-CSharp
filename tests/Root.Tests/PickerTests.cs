using Root;

namespace Root.Tests;

/// <summary>The picker's keys and drawing, without a console. The console itself is in
/// PickerConsoleTests.</summary>
public class PickerTests
{
    private sealed class Setup : IDisposable
    {
        public TempDir Tmp { get; } = new();
        public List<string> Opened { get; } = [];
        public string? OpenError { get; set; }

        public Bookmarks Bookmarks => Bookmarks.Load(Tmp.Paths.BookmarksFile);
        public History History => History.Load(Tmp.Paths.HistoryFile);

        public Picker Picker(string? start = null, Theme? theme = null, Config? config = null) =>
            new(config ?? new Config(), Bookmarks, History, start ?? Tmp.Root, path =>
            {
                Opened.Add(path);
                return OpenError;
            }, theme);

        public void Dispose() => Tmp.Dispose();
    }

    private static void Type(Picker p, string text)
    {
        foreach (var ch in text)
            p.Handle(KeyPress.Text(ch));
    }

    private static void Press(Picker p, int vk, int times = 1, bool shift = false)
    {
        for (var i = 0; i < times; i++)
            p.Handle(KeyPress.Of(vk, shift));
    }

    private static string Screen(Picker p, int width = 80, int height = 20)
    {
        var c = new Canvas(width, height);
        p.Render(c);
        return string.Join("\n", Enumerable.Range(0, height).Select(c.Row));
    }

    [Fact]
    public void The_highlight_starts_on_the_first_real_row()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        s.Tmp.Dir("beta");
        var p = s.Picker();
        Assert.Equal([".", "..", "alpha", "beta"], p.Rows.Select(r => r.Label));
        Assert.Equal("alpha", p.Current!.Label);
    }

    [Fact]
    public void After_browsing_elsewhere_the_highlight_starts_on_dot()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        Press(p, KeyPress.Left);
        Assert.Equal(PathUtil.Parent(s.Tmp.Root), p.BrowseDir);
        Assert.True(p.Current!.IsSelfEntry);
    }

    [Fact]
    public void Enter_goes_to_the_highlighted_folder_and_records_the_visit()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        var p = s.Picker();
        Press(p, KeyPress.Enter);
        Assert.True(p.Done);
        Assert.Equal(alpha, p.Chosen);
        Assert.True(s.History.Entries.ContainsKey(alpha));
    }

    [Fact]
    public void Typing_filters_the_list_and_enter_takes_the_best_match()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var beta = s.Tmp.Dir("beta");
        var p = s.Picker();
        Type(p, "bet");
        Assert.Equal("bet", p.Query);
        Assert.Equal(beta, p.Current!.Path);
        Press(p, KeyPress.Enter);
        Assert.Equal(beta, p.Chosen);
    }

    [Fact]
    public void Enter_on_dotdot_browses_up_instead_of_choosing()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        Press(p, KeyPress.Up);
        Assert.True(p.Current!.IsParentEntry);
        Press(p, KeyPress.Enter);
        Assert.False(p.Done);
        Assert.Equal(PathUtil.Parent(s.Tmp.Root), p.BrowseDir);
    }

    [Fact]
    public void Enter_on_dot_chooses_the_folder_being_browsed()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        s.Tmp.Dir("alpha", "inner");
        var p = s.Picker();
        Press(p, KeyPress.Right); // into alpha: the highlight is now on "."
        Assert.Equal(alpha, p.BrowseDir);
        Press(p, KeyPress.Enter);
        Assert.Equal(alpha, p.Chosen);
    }

    [Fact]
    public void Right_at_the_end_of_the_search_browses_into_the_folder()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        s.Tmp.Dir("alpha", "inner");
        var p = s.Picker();
        Type(p, "alp");
        Press(p, KeyPress.Right);
        Assert.Equal(alpha, p.BrowseDir);
        Assert.Equal("", p.Query);
        Assert.Contains(p.Rows, r => r.Label == "inner");
    }

    [Fact]
    public void Left_and_right_inside_the_search_text_move_the_caret()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        Type(p, "alp");
        Press(p, KeyPress.Left, 3);
        Assert.Equal(s.Tmp.Root, p.BrowseDir); // the caret moved; nothing was browsed
        Press(p, KeyPress.Right);
        Assert.Equal(s.Tmp.Root, p.BrowseDir);
        Press(p, KeyPress.Left, 2); // back to the start, then one more goes up
        Assert.Equal(PathUtil.Parent(s.Tmp.Root), p.BrowseDir);
        Assert.Equal("", p.Query);
    }

    [Fact]
    public void Shift_arrows_only_move_the_caret()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        Press(p, KeyPress.Left, shift: true);
        Press(p, KeyPress.Right, shift: true);
        Assert.Equal(s.Tmp.Root, p.BrowseDir);
    }

    [Fact]
    public void Up_down_and_paging_stay_inside_the_list()
    {
        using var s = new Setup();
        for (var i = 0; i < 30; i++)
            s.Tmp.Dir($"d{i:00}");
        var p = s.Picker();
        Press(p, KeyPress.Up, 5);
        Assert.Equal(0, p.Selected);
        Press(p, KeyPress.PageDown, 10);
        Assert.Equal(p.Rows.Count - 1, p.Selected);
        Assert.Contains("d29", Screen(p, 80, 12)); // scrolled so the highlight shows
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Esc_or_ctrl_c_quits_without_choosing(bool ctrlC)
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        p.Handle(ctrlC ? KeyPress.CtrlKey('c') : KeyPress.Of(KeyPress.Escape));
        Assert.True(p.Done);
        Assert.Null(p.Chosen);
        Assert.False(File.Exists(s.Tmp.Paths.HistoryFile));
    }

    [Fact]
    public void Ctrl_b_names_and_saves_a_bookmark()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        var p = s.Picker();
        p.Handle(KeyPress.CtrlKey('b'));
        Assert.Equal(alpha, p.BookmarkPath);
        Assert.Equal("alpha", p.BookmarkName);
        Assert.Contains("name: alpha", Screen(p));
        Type(p, "2");
        Press(p, KeyPress.Enter);
        Assert.Null(p.BookmarkPath);
        Assert.Equal(alpha, s.Bookmarks.Get("alpha2"));
        Assert.Contains(p.Rows, r => r.Source == Source.Bookmark && r.Label == "alpha2");
    }

    [Fact]
    public void Esc_while_naming_a_bookmark_cancels_the_bookmark_not_the_picker()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        p.Handle(KeyPress.CtrlKey('b'));
        Press(p, KeyPress.Escape);
        Assert.Null(p.BookmarkPath);
        Assert.False(p.Done);
        Assert.False(File.Exists(s.Tmp.Paths.BookmarksFile));
    }

    [Fact]
    public void Ctrl_b_on_a_bookmark_says_it_is_one_already()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        var b = s.Bookmarks;
        b.Add("a", alpha);
        b.Save();
        var p = s.Picker();
        Assert.Equal(Source.Bookmark, p.Current!.Source);
        p.Handle(KeyPress.CtrlKey('b'));
        Assert.Null(p.BookmarkPath);
        Assert.Contains("already a bookmark", p.Message);
    }

    [Fact]
    public void Ctrl_d_removes_a_bookmark_then_forgets_a_recent_folder()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        var beta = s.Tmp.Dir("beta");
        var b = s.Bookmarks;
        b.Add("a", alpha);
        b.Save();
        var h = s.History;
        h.Visit(beta);
        h.Save();
        var p = s.Picker();
        Assert.Equal(["*a", "~" + beta], p.Rows.Skip(2).Take(2).Select(r => $"{r.Icon}{r.Label}"));

        p.Handle(KeyPress.CtrlKey('d'));
        Assert.Null(s.Bookmarks.Get("a"));
        Assert.Equal(Source.Recent, p.Current!.Source); // the highlight stays in place

        p.Handle(KeyPress.CtrlKey('h')); // the same, by its other name
        Assert.False(s.History.Entries.ContainsKey(beta));
        Assert.False(p.Done);
    }

    [Fact]
    public void Ctrl_d_on_a_subfolder_explains_what_it_removes()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        p.Handle(KeyPress.CtrlKey('d'));
        Assert.Contains("nothing to remove", p.Message);
        Assert.True(Directory.Exists(Path.Join(s.Tmp.Root, "alpha")));
    }

    [Fact]
    public void Backspace_is_not_ctrl_h()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        var h = s.History;
        h.Visit(alpha);
        h.Save();
        var p = s.Picker();
        Type(p, "al");
        Press(p, KeyPress.Back);
        Assert.Equal("a", p.Query);
        Assert.True(s.History.Entries.ContainsKey(alpha));
    }

    private static (Setup S, string Alpha, string Notes) PaneSetup()
    {
        var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        s.Tmp.Dir("alpha", "sub");
        var notes = Path.Join(alpha, "notes.txt");
        File.WriteAllText(notes, "x");
        s.Tmp.Dir("beta");
        return (s, alpha, notes);
    }

    [Fact]
    public void The_pane_lists_the_highlighted_folder_folders_first()
    {
        var (s, alpha, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        var screen = Screen(p);
        Assert.Equal(alpha, p.ListingFolder);
        Assert.Equal(["sub/", "notes.txt"], p.Listing.Select(e => e.Name));
        Assert.Contains(@"sub\", screen);
        Assert.Contains("notes.txt", screen);
    }

    [Fact]
    public void Tab_into_the_pane_and_enter_opens_a_file_and_stays_open()
    {
        var (s, alpha, notes) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Assert.Equal(PickerFocus.Pane, p.Focus);
        Press(p, KeyPress.Down);
        Press(p, KeyPress.Enter);
        Assert.Equal([notes], s.Opened);
        Assert.False(p.Done);
        Assert.Contains("Opened notes.txt", p.Message);
        var h = s.History;
        Assert.True(h.Launches.ContainsKey(notes));
        Assert.True(h.Entries.ContainsKey(alpha));
    }

    [Fact]
    public void A_file_that_will_not_open_shows_why()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        s.OpenError = "No application is associated";
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Press(p, KeyPress.End);
        Press(p, KeyPress.Enter);
        Assert.True(p.MessageIsError);
        Assert.Contains("No application is associated", p.Message);
        Assert.False(File.Exists(s.Tmp.Paths.HistoryFile));
    }

    [Fact]
    public void Opening_a_file_tells_electron_programs_not_to_write_on_the_picker()
    {
        // VS Code opens .md files on Matthew's laptop and wrote on the picker's console. A
        // missing file fails at once, with no dialog, so nothing opens here.
        using var tmp = new TempDir();
        Assert.NotNull(Launcher.Open(Path.Join(tmp.Root, "missing.md")));
        Assert.Equal("1", Environment.GetEnvironmentVariable("ELECTRON_NO_ATTACH_CONSOLE"));
    }

    [Fact]
    public void Enter_on_a_folder_in_the_pane_goes_there()
    {
        var (s, alpha, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Press(p, KeyPress.Enter);
        Assert.True(p.Done);
        Assert.Equal(Path.Join(alpha, "sub"), p.Chosen);
    }

    [Fact]
    public void Right_on_a_folder_in_the_pane_browses_into_it()
    {
        var (s, alpha, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Press(p, KeyPress.Right);
        Assert.Equal(Path.Join(alpha, "sub"), p.BrowseDir);
        Assert.Equal(PickerFocus.Search, p.Focus);
        Assert.Empty(s.Opened);
    }

    [Theory]
    [InlineData(KeyPress.Left)]
    [InlineData(KeyPress.Tab)]
    public void Left_or_tab_in_the_pane_goes_back(int key)
    {
        var (s, alpha, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Press(p, key);
        Assert.Equal(PickerFocus.Search, p.Focus);
        Assert.Equal(s.Tmp.Root, p.BrowseDir);
        Assert.Equal(alpha, p.Current!.Path);
    }

    [Fact]
    public void Typing_in_the_pane_goes_back_to_the_search()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Type(p, "be");
        Assert.Equal(PickerFocus.Search, p.Focus);
        Assert.Equal("be", p.Query);
    }

    [Fact]
    public void Tab_on_an_empty_folder_stays_in_the_list()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Down); // beta, which is empty
        Press(p, KeyPress.Tab);
        Assert.Equal(PickerFocus.Search, p.Focus);
        Assert.NotNull(p.Message);
    }

    [Fact]
    public void Choosing_a_bookmark_whose_folder_is_gone_says_so()
    {
        using var s = new Setup();
        var gone = s.Tmp.Dir("gone");
        var b = s.Bookmarks;
        b.Add("g", gone);
        b.Save();
        Directory.Delete(gone);
        var p = s.Picker();
        Assert.Equal("g", p.Current!.Label);
        Press(p, KeyPress.Enter);
        Assert.False(p.Done);
        Assert.True(p.MessageIsError);
        Assert.Contains("isn't there any more", p.Message);
    }

    [Fact]
    public void The_screen_has_the_search_box_the_list_the_pane_and_the_keys()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        var c = new Canvas(80, 16);
        p.Render(c);
        Assert.StartsWith("┌─ root ─", c.Row(0));
        Assert.Contains("type to search", c.Row(1));
        Assert.Contains("this folder", c.Row(4));
        Assert.Contains("up a level", c.Row(5));
        Assert.Contains(@"> alpha\", c.Row(6));
        Assert.Contains("─ alpha ─", c.Row(3)); // the pane's title
        Assert.Contains("Enter go", c.Row(15));
        // The highlight is on alpha, drawn in reverse video.
        var x = c.Row(6).IndexOf("alpha", StringComparison.Ordinal);
        Assert.True(c.CellStyle(x, 6).Reverse);
        Assert.False(c.CellStyle(x, 7).Reverse);
    }

    [Fact]
    public void The_cursor_follows_the_search_text()
    {
        using var s = new Setup();
        s.Tmp.Dir("alpha");
        var p = s.Picker();
        Screen(p);
        Assert.Equal((4, 1), p.Cursor);
        Type(p, "al");
        Screen(p);
        Assert.Equal((6, 1), p.Cursor);
        Press(p, KeyPress.Home);
        Screen(p);
        Assert.Equal((4, 1), p.Cursor);
    }

    [Fact]
    public void A_tiny_window_asks_for_more_room()
    {
        using var s = new Setup();
        var p = s.Picker();
        Assert.Contains("window too small", Screen(p, 20, 5));
    }

    [Fact]
    public void Long_paths_keep_their_end_in_view()
    {
        using var s = new Setup();
        var deep = s.Tmp.Dir("a-rather-long-folder-name", "another-long-one", "the-end");
        var b = s.Bookmarks;
        b.Add("deep", deep);
        b.Save();
        var screen = Screen(s.Picker(), 60, 12);
        Assert.Contains(@"…", screen);
        Assert.Contains(@"\the-end", screen);
    }

    // ---- the mouse ----

    /// <summary>Renders, as the picker loop does before reading input, and returns where
    /// <paramref name="text"/> is drawn.</summary>
    private static (int X, int Y) Find(Picker p, string text, int width = 80, int height = 20)
    {
        var c = new Canvas(width, height);
        p.Render(c);
        for (var y = 0; y < height; y++)
        {
            var x = c.Row(y).IndexOf(text, StringComparison.Ordinal);
            if (x >= 0)
                return (x, y);
        }
        Assert.Fail($"\"{text}\" isn't on the screen:\n{string.Join("\n", Enumerable.Range(0, height).Select(c.Row))}");
        return default;
    }

    private static void Click(Picker p, (int X, int Y) at) => p.Handle(new MouseInput(MouseAction.Click, at.X, at.Y));

    /// <summary>A double-click as the console reports it: a click, then a press marked double.</summary>
    private static void DoubleClick(Picker p, (int X, int Y) at)
    {
        Click(p, at);
        p.Handle(new MouseInput(MouseAction.DoubleClick, at.X, at.Y));
    }

    private static void Wheel(Picker p, (int X, int Y) at, bool down, int notches = 1)
    {
        for (var i = 0; i < notches; i++)
            p.Handle(new MouseInput(down ? MouseAction.WheelDown : MouseAction.WheelUp, at.X, at.Y));
    }

    [Fact]
    public void A_click_highlights_a_folder_and_the_pane_shows_it()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var beta = Path.Join(s.Tmp.Root, "beta");
        var p = s.Picker();
        Click(p, Find(p, @"beta\"));
        Assert.Equal(beta, p.Current!.Path);
        Assert.False(p.Done);
        Assert.Contains("<empty>", Screen(p)); // beta's contents
        Assert.Equal(beta, p.ListingFolder);

        Click(p, Find(p, "up a level"));
        Assert.True(p.Current!.IsParentEntry);
        Assert.Equal(s.Tmp.Root, p.BrowseDir); // only highlighted
    }

    [Fact]
    public void A_double_click_goes_to_the_folder()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var beta = Path.Join(s.Tmp.Root, "beta");
        var p = s.Picker();
        DoubleClick(p, Find(p, @"beta\"));
        Assert.True(p.Done);
        Assert.Equal(beta, p.Chosen);
        Assert.True(s.History.Entries.ContainsKey(beta));
    }

    [Fact]
    public void A_double_click_on_dotdot_browses_up_like_enter()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        DoubleClick(p, Find(p, "up a level"));
        Assert.False(p.Done);
        Assert.Equal(PathUtil.Parent(s.Tmp.Root), p.BrowseDir);
    }

    [Fact]
    public void A_double_click_acts_only_on_the_row_its_first_click_highlighted()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Click(p, Find(p, @"alpha\"));
        var beta = Find(p, @"beta\");
        p.Handle(new MouseInput(MouseAction.DoubleClick, beta.X, beta.Y));
        Assert.False(p.Done);
        Assert.Equal("beta", p.Current!.Label);
    }

    [Fact]
    public void A_click_in_the_pane_highlights_a_file_and_a_double_click_opens_it()
    {
        var (s, alpha, notes) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        var at = Find(p, "notes.txt");
        Click(p, at);
        Assert.Equal(PickerFocus.Pane, p.Focus);
        Assert.Equal("notes.txt", p.Listing[p.PaneSelected].Name);
        Assert.Empty(s.Opened);

        p.Handle(new MouseInput(MouseAction.DoubleClick, at.X, at.Y));
        Assert.Equal([notes], s.Opened);
        Assert.False(p.Done);
        Assert.Contains("Opened notes.txt", p.Message);
        Assert.True(s.History.Launches.ContainsKey(notes));
        Assert.Equal(alpha, p.ListingFolder);
    }

    [Fact]
    public void A_click_in_the_folder_list_takes_the_focus_back_from_the_pane()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Tab);
        Assert.Equal(PickerFocus.Pane, p.Focus);
        Click(p, Find(p, @"beta\"));
        Assert.Equal(PickerFocus.Search, p.Focus);
        Assert.Equal("beta", p.Current!.Label);
        Press(p, KeyPress.Up); // the arrows move in the list again
        Assert.Equal("alpha", p.Current!.Label);
    }

    [Fact]
    public void A_double_click_on_a_folder_in_the_pane_goes_there()
    {
        var (s, alpha, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        DoubleClick(p, Find(p, @"sub\"));
        Assert.True(p.Done);
        Assert.Equal(Path.Join(alpha, "sub"), p.Chosen);
        Assert.Empty(s.Opened);
    }

    [Fact]
    public void A_click_on_an_empty_folders_pane_stays_in_the_list_and_the_next_click_clears_the_note()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Press(p, KeyPress.Down); // beta, which is empty
        Click(p, Find(p, "<empty>"));
        Assert.Equal(PickerFocus.Search, p.Focus);
        Assert.Equal("Nothing in this folder to open.", p.Message);
        Wheel(p, Find(p, @"alpha\"), down: true);
        Assert.NotNull(p.Message); // the wheel leaves it
        Click(p, Find(p, @"alpha\"));
        Assert.Null(p.Message);
    }

    [Fact]
    public void A_click_in_the_search_box_brings_typing_back_with_the_caret_where_it_landed()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        Type(p, "alp");
        Press(p, KeyPress.Tab);
        Assert.Equal(PickerFocus.Pane, p.Focus);
        var (x, y) = Find(p, "alp");
        Assert.Equal(1, y);
        Click(p, (x + 1, y)); // on the "l"
        Assert.Equal(PickerFocus.Search, p.Focus);
        Screen(p);
        Assert.Equal((x + 1, 1), p.Cursor);
        Type(p, "-");
        Assert.Equal("a-lp", p.Query);

        Click(p, (70, 1)); // past the end of the text
        Type(p, "!");
        Assert.Equal("a-lp!", p.Query);
    }

    [Fact]
    public void Clicks_on_borders_and_empty_space_do_nothing()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        var alpha = Find(p, @"alpha\");
        foreach (var at in new[] { (0, alpha.Y), (alpha.X, 3), (alpha.X, 15), (alpha.X, 19), (60, 3) })
        {
            DoubleClick(p, at);
            Assert.Equal("alpha", p.Current!.Label);
            Assert.Equal(PickerFocus.Search, p.Focus);
            Assert.False(p.Done);
        }
    }

    [Fact]
    public void The_wheel_scrolls_the_list_and_leaves_the_highlight_until_the_next_key()
    {
        using var s = new Setup();
        for (var i = 0; i < 30; i++)
            s.Tmp.Dir($"d{i:00}");
        var p = s.Picker();
        Assert.Equal("d00", p.Current!.Label);
        var list = Find(p, @"d00\", 80, 12); // 6 rows show: ".", "..", d00-d03
        Wheel(p, list, down: true);
        var screen = Screen(p, 80, 12);
        Assert.Contains(@"d01\", screen);
        Assert.Contains(@"d06\", screen);
        Assert.DoesNotContain(@"d00\", screen);
        Assert.Equal("d00", p.Current!.Label); // the highlight stays, out of view

        Wheel(p, list, down: true, notches: 20); // stops at the end
        screen = Screen(p, 80, 12);
        Assert.Contains(@"d29\", screen);
        Assert.Contains(@"d24\", screen);
        Wheel(p, list, down: false);
        Assert.Contains(@"d21\", Screen(p, 80, 12));

        Press(p, KeyPress.Down); // the key moves from the highlight, and the view follows it
        Assert.Equal("d01", p.Current!.Label);
        screen = Screen(p, 80, 12);
        Assert.Contains(@"d01\", screen);
        Assert.DoesNotContain(@"d29\", screen);

        Wheel(p, list, down: false, notches: 20); // and stops at the start
        Assert.Contains("this folder", Screen(p, 80, 12));
    }

    [Fact]
    public void The_wheel_over_the_pane_scrolls_the_pane()
    {
        using var s = new Setup();
        var alpha = s.Tmp.Dir("alpha");
        for (var i = 0; i < 30; i++)
            File.WriteAllText(Path.Join(alpha, $"f{i:00}.txt"), "");
        var p = s.Picker();
        var pane = Find(p, "f00.txt", 80, 12);
        Wheel(p, pane, down: true, notches: 2);
        var screen = Screen(p, 80, 12);
        Assert.DoesNotContain("f05.txt", screen);
        Assert.Contains("f06.txt", screen);
        Assert.Contains("f11.txt", screen);
        Assert.Contains(@"> alpha\", screen); // the list didn't move
        Assert.Equal("alpha", p.Current!.Label);

        Click(p, Find(p, "f08.txt", 80, 12));
        Assert.Equal("f08.txt", p.Listing[p.PaneSelected].Name);
        Assert.Contains("f06.txt", Screen(p, 80, 12)); // a click doesn't move the view
    }

    private static Canvas Draw(Picker p, int width = 80, int height = 16)
    {
        var c = new Canvas(width, height);
        p.Render(c);
        return c;
    }

    private static Style StyleAt(Canvas c, string text, int y = -1)
    {
        for (var row = 0; row < c.Height; row++)
        {
            if (y >= 0 && row != y)
                continue;
            var x = c.Row(row).IndexOf(text, StringComparison.Ordinal);
            if (x >= 0)
                return c.CellStyle(x, row);
        }
        throw new Xunit.Sdk.XunitException($"{text} isn't on the screen");
    }

    [Fact]
    public void Without_a_theme_the_picker_draws_in_dark()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var c = Draw(s.Picker());
        Assert.Equal(Theme.Dark.ActiveBorder, c.CellStyle(0, 0));
        Assert.Equal(Theme.Dark.Title, StyleAt(c, "root", 0));
        Assert.Equal(Theme.Highlight(Theme.Dark.Subfolder, Theme.Dark.Selection), StyleAt(c, @"> alpha\"));
    }

    [Fact]
    public void The_picker_draws_in_its_theme_and_heavy_lines_mark_the_focus()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var t = Theme.HighContrast;
        var p = s.Picker(theme: t);
        var c = Draw(p);
        Assert.StartsWith("┏━ root ━", c.Row(0));
        Assert.StartsWith("┏━", c.Row(3)); // the list has focus with the search box
        Assert.Contains("┌─ alpha ─", c.Row(3)); // the pane hasn't
        Assert.Equal(t.ActiveBorder, c.CellStyle(0, 0));
        Assert.Equal(t.Border, StyleAt(c, "┌─ alpha"));
        Assert.Equal(t.Title, StyleAt(c, "root", 0));
        Assert.Equal(t.Prompt, StyleAt(c, "›"));
        Assert.Equal(t.Dim, StyleAt(c, "type to search"));
        Assert.Equal(t.Strong, StyleAt(c, "..")); // the ".." row
        Assert.Equal(t.Dim, StyleAt(c, "up a level"));
        Assert.Equal(Theme.Highlight(t.Subfolder, t.Selection), StyleAt(c, @"> alpha\"));
        Assert.Equal(Theme.Highlight(t.Text, t.Selection), StyleAt(c, @"alpha\", 6));
        Assert.Equal(t.Subfolder, StyleAt(c, @"> beta\"));
        Assert.Equal(t.Text, StyleAt(c, @"beta\"));
        Assert.Equal(t.Folder, StyleAt(c, @"sub\"));
        Assert.Equal(t.Text, StyleAt(c, "notes.txt"));
        Assert.Equal(t.Key, StyleAt(c, "Enter", 15));
        Assert.Equal(t.Dim, StyleAt(c, "go", 15));

        Press(p, KeyPress.Tab); // focus to the pane
        c = Draw(p);
        Assert.StartsWith("┌─ root ─", c.Row(0));
        Assert.StartsWith("┌─", c.Row(3));
        Assert.Contains("┏━ alpha ━", c.Row(3));
        Assert.Equal(t.ActiveBorder, StyleAt(c, "┏━ alpha"));
        Assert.Equal(Theme.Highlight(t.Subfolder, t.SelectionUnfocused), StyleAt(c, @"> alpha\"));
        Assert.Equal(Theme.Highlight(t.Folder, t.Selection), StyleAt(c, @"sub\"));
        Assert.Equal(t.Text, StyleAt(c, "notes.txt"));
    }

    [Fact]
    public void Mono_draws_without_colour_and_underlines_the_list_while_the_pane_has_focus()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker(theme: Theme.Mono);
        foreach (var focusPane in new[] { false, true })
        {
            if (focusPane)
                Press(p, KeyPress.Tab);
            var c = Draw(p);
            for (var y = 0; y < c.Height; y++)
            for (var x = 0; x < c.Width; x++)
            {
                Assert.Equal(-1, c.CellStyle(x, y).Fg);
                Assert.Equal(-1, c.CellStyle(x, y).Bg);
            }
        }
        var after = Draw(p);
        Assert.True(StyleAt(after, @"> alpha\").Underline);
        Assert.True(StyleAt(after, @"sub\").Reverse);
    }

    [Fact]
    public void Each_kind_of_folder_has_its_own_mark_colour()
    {
        using var s = new Setup();
        var code = s.Tmp.Dir("code");
        s.Tmp.Dir("code", "found-me");
        var b = s.Bookmarks;
        b.Add("mark", s.Tmp.Dir("bookmarked"));
        b.Save();
        var h = s.History;
        h.Visit(s.Tmp.Dir("visited"));
        h.Save();
        var t = Theme.Dark.With("bookmark", Style.Rgb(1)).With("recent", Style.Rgb(2))
            .With("found", Style.Rgb(3)).With("subfolder", Style.Rgb(4));
        var p = s.Picker(theme: t, config: new Config { SearchRoots = [Path.Join(code, "*")] });
        var c = Draw(p, 120, 20);
        Assert.Equal(Style.Rgb(1), StyleAt(c, "* mark").Fg);
        Assert.Equal(Style.Rgb(2), StyleAt(c, "~ ").Fg);
        Assert.Equal(Style.Rgb(4), StyleAt(c, @"> code\").Fg);
        Type(p, "found");
        c = Draw(p, 120, 20);
        Assert.Equal(Style.Rgb(3), StyleAt(c, "? ").Fg);
    }

    [Fact]
    public void A_selection_colour_from_the_file_fills_the_highlighted_row()
    {
        var (s, _, _) = PaneSetup();
        using var _s = s;
        var t = Theme.Dark.With("selection", Style.Rgb(0x203040));
        var c = Draw(s.Picker(theme: t));
        var y = c.Row(6).Contains(@"> alpha\") ? 6 : throw new InvalidOperationException(c.Row(6));
        Assert.All(Enumerable.Range(1, 46), x => Assert.Equal(Style.Rgb(0x203040), c.CellStyle(x, y).Bg));
        Assert.False(c.CellStyle(5, y).Reverse);
        Assert.Equal(-1, c.CellStyle(5, y + 1).Bg);
    }

    [Fact]
    public void Messages_are_drawn_as_notes_or_errors()
    {
        using var s = new Setup();
        var b = s.Bookmarks;
        b.Add("here", s.Tmp.Dir("here"));
        b.Add("gone", s.Tmp.Dir("gone"));
        b.Save();
        Directory.Delete(Path.Join(s.Tmp.Root, "gone"));
        var t = Theme.Dark.With("note", Style.Rgb(5)).With("error", Style.Rgb(6));
        var p = s.Picker(theme: t);
        Type(p, "here");
        p.Handle(KeyPress.CtrlKey('b'));
        Assert.False(p.MessageIsError);
        Assert.Equal(Style.Rgb(5), StyleAt(Draw(p), "already a bookmark", 15).Fg);
        p = s.Picker(theme: t);
        Type(p, "gone");
        Press(p, KeyPress.Enter);
        Assert.True(p.MessageIsError);
        Assert.Equal(Style.Rgb(6), StyleAt(Draw(p), p.Message![..5], 15).Fg);
    }

    [Fact]
    public void The_mouse_does_nothing_while_a_bookmark_is_named()
    {
        var (s, alpha, _) = PaneSetup();
        using var _s = s;
        var p = s.Picker();
        var beta = Find(p, @"beta\");
        p.Handle(KeyPress.CtrlKey('b'));
        DoubleClick(p, beta);
        Wheel(p, beta, down: true);
        Assert.Equal(alpha, p.BookmarkPath);
        Assert.Equal("alpha", p.Current!.Label);
        Assert.False(p.Done);
    }
}
