using Root;

namespace Root.Tests;

public class ThemeTests
{
    [Theory]
    [InlineData("cyan", Style.Cyan)]
    [InlineData("Bright Blue", Style.BrightBlue)]
    [InlineData("bright_blue", Style.BrightBlue)]
    [InlineData("bright-blue", Style.BrightBlue)]
    [InlineData("BRIGHTBLUE", Style.BrightBlue)]
    [InlineData("grey", Style.Grey)]
    [InlineData("gray", Style.Grey)]
    [InlineData("bright black", Style.Grey)]
    [InlineData("purple", Style.Magenta)]
    [InlineData("bright purple", Style.BrightMagenta)]
    [InlineData("black", Style.Black)]
    [InlineData("bright white", Style.BrightWhite)]
    [InlineData("default", -1)]
    [InlineData("  red  ", Style.Red)]
    public void Colours_by_name(string text, int colour) => Assert.Equal(colour, Theme.ParseColour(text));

    [Fact]
    public void Every_one_of_the_sixteen_has_a_name()
    {
        string[] names =
        [
            "black", "red", "green", "yellow", "blue", "magenta", "cyan", "white",
            "grey", "bright red", "bright green", "bright yellow", "bright blue", "bright magenta",
            "bright cyan", "bright white",
        ];
        Assert.Equal(Enumerable.Range(0, 16), names.Select(n => Theme.ParseColour(n)!.Value));
    }

    [Fact]
    public void Exact_colours_are_hash_and_six_hex_digits()
    {
        Assert.Equal(Style.Rgb(0x5F87AF), Theme.ParseColour("#5f87af"));
        Assert.Equal(Style.Rgb(0x5F87AF), Theme.ParseColour("#5F87AF"));
        Assert.Equal(Style.Rgb(0), Theme.ParseColour("#000000"));
        Assert.NotEqual(Style.Black, Style.Rgb(0)); // exact black isn't the terminal's black
    }

    [Theory]
    [InlineData("")]
    [InlineData("pink")]
    [InlineData("bright")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#gggggg")]
    [InlineData("#-12345")]
    [InlineData("#+12345")]
    [InlineData("5f87af")]
    [InlineData("8")]
    public void Anything_else_isnt_a_colour(string text) => Assert.Null(Theme.ParseColour(text));

    [Theory]
    [InlineData("dark", "dark")]
    [InlineData("Light", "light")]
    [InlineData("MONO", "mono")]
    [InlineData("high contrast", "high contrast")]
    [InlineData("high-contrast", "high contrast")]
    [InlineData("High_Contrast", "high contrast")]
    [InlineData("highcontrast", "high contrast")]
    public void Themes_by_name(string text, string name) => Assert.Equal(name, Theme.Named(text)?.Name);

    [Fact]
    public void An_unknown_theme_is_null() => Assert.Null(Theme.Named("neon"));

    [Fact]
    public void Part_names_ignore_case_and_separators()
    {
        Assert.Equal("active_border", Theme.PartName("Active Border"));
        Assert.Equal("active_border", Theme.PartName("active-border"));
        Assert.Equal("selection_unfocused", Theme.PartName("selectionunfocused"));
        Assert.Null(Theme.PartName("background"));
    }

    [Fact]
    public void Each_part_changes_its_own_piece_of_the_theme()
    {
        foreach (var basis in Theme.BuiltIn)
        {
            var changed = Theme.Parts.Select(p => basis.With(p, Style.Rgb(0x123456))).ToList();
            Assert.DoesNotContain(basis, changed);
            Assert.Equal(changed.Count, changed.Distinct().Count());
        }
    }

    [Fact]
    public void A_part_keeps_its_bold_when_its_colour_changes()
    {
        var t = Theme.HighContrast.With("folder", Style.Red);
        Assert.Equal(new Style(Style.Red, Bold: true), t.Folder);
        Assert.Equal(Theme.HighContrast.Text, t.Text);
    }

    [Fact]
    public void A_selection_colour_is_a_background_in_place_of_reverse_video()
    {
        var t = Theme.Dark.With("selection", Style.Blue).With("selection_unfocused", Style.Rgb(0x203040));
        Assert.Equal(new Style(Bg: Style.Blue), t.Selection);
        Assert.Equal(new Style(Bg: Style.Rgb(0x203040)), t.SelectionUnfocused);
    }

    [Fact]
    public void Highlight_adds_the_mark_to_a_style()
    {
        var folder = new Style(Style.BrightBlue, Bold: true);
        Assert.Equal(folder with { Reverse = true }, Theme.Highlight(folder, new Style(Reverse: true)));
        Assert.Equal(folder with { Underline = true }, Theme.Highlight(folder, new Style(Underline: true)));
        Assert.Equal(folder with { Bg = Style.Grey }, Theme.Highlight(folder, new Style(Bg: Style.Grey)));
        Assert.Equal(folder, Theme.Highlight(folder, Style.Plain));
        var onRed = new Style(Bg: Style.Red);
        Assert.Equal(onRed, Theme.Highlight(onRed, new Style(Reverse: false)));
    }

    [Fact]
    public void Without_a_theme_in_the_file_its_dark_or_mono_under_NO_COLOR()
    {
        var none = new Config();
        Assert.Same(Theme.Dark, Theme.For(none, null));
        Assert.Same(Theme.Dark, Theme.For(none, ""));
        Assert.Same(Theme.Mono, Theme.For(none, "1"));
    }

    [Fact]
    public void A_theme_in_the_file_wins_over_NO_COLOR()
    {
        var light = new Config { ThemeName = "light" };
        Assert.Same(Theme.Light, Theme.For(light, null));
        Assert.Same(Theme.Light, Theme.For(light, "1"));
        Assert.Same(Theme.HighContrast, Theme.For(new Config { ThemeName = "high contrast" }, null));
    }

    [Fact]
    public void Colours_from_the_file_go_on_top_of_the_theme_in_order()
    {
        var cfg = new Config
        {
            ThemeName = "mono",
            Colors = [("folder", Style.Green), ("border", Style.Rgb(0x5F87AF)), ("folder", Style.Cyan)],
        };
        var t = Theme.For(cfg, null);
        Assert.Equal(Theme.Mono with
        {
            Folder = Theme.Mono.Folder with { Fg = Style.Cyan },
            Border = new Style(Style.Rgb(0x5F87AF)),
        }, t);
        // Under NO_COLOR too: the file's colours win.
        var noTheme = new Config { Colors = cfg.Colors };
        Assert.Equal(Theme.Mono.Folder with { Fg = Style.Cyan }, Theme.For(noTheme, "1").Folder);
    }

    [Fact]
    public void Dark_is_the_look_root_had_before_themes()
    {
        var d = Theme.Dark;
        Assert.Equal(new Style(Style.Grey), d.Border);
        Assert.Equal(new Style(Style.Cyan), d.ActiveBorder);
        Assert.Equal(new Style(Style.BrightWhite, Bold: true), d.Title);
        Assert.Equal(new Style(Style.BrightBlue), d.Folder);
        Assert.Equal(new Style(Reverse: true), d.Selection);
        Assert.Equal(new Style(Bg: Style.Grey), d.SelectionUnfocused);
        Assert.False(d.HeavyActiveBorder);
    }

    [Fact]
    public void Light_has_nothing_in_bright_white_and_mono_has_no_colour_at_all()
    {
        foreach (var s in Styles(Theme.Light))
            Assert.NotEqual(Style.BrightWhite, s.Fg);
        foreach (var s in Styles(Theme.Mono))
        {
            Assert.Equal(-1, s.Fg);
            Assert.Equal(-1, s.Bg);
        }
        Assert.True(Theme.Mono.HeavyActiveBorder);
        Assert.True(Theme.HighContrast.HeavyActiveBorder);
    }

    [Fact]
    public void High_contrast_uses_no_dim_colours()
    {
        Assert.All(Styles(Theme.HighContrast).Where(s => s.Fg >= 0),
            s => Assert.True(s.Fg is Style.White or >= Style.BrightRed, $"colour {s.Fg}"));
    }

    private static IEnumerable<Style> Styles(Theme t) =>
    [
        t.Text, t.Dim, t.Border, t.ActiveBorder, t.Title, t.Prompt, t.Folder, t.Key, t.Note, t.Error,
        t.Bookmark, t.Recent, t.Found, t.Subfolder, t.Selection, t.SelectionUnfocused,
    ];
}
