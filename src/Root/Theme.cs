using System.Globalization;

namespace Root;

/// <summary>
/// The picker's colours: a built-in theme, picked with <c>theme</c> in config.toml, with
/// single parts changed by its <c>[colors]</c> table. Colours are the terminal's own 16
/// unless an exact "#rrggbb" is given, so a theme follows the terminal's colour scheme.
/// </summary>
internal sealed record Theme
{
    public required string Name { get; init; }

    /// <summary>Folder names and paths, file names and the search text.</summary>
    public Style Text { get; init; }

    /// <summary>Hints, the paths beside bookmarks, "this folder", "nothing here".</summary>
    public Style Dim { get; init; }

    public Style Border { get; init; }

    /// <summary>The border of the box that has focus.</summary>
    public Style ActiveBorder { get; init; }

    /// <summary>Heavy lines for the box that has focus, where colour alone won't show it.</summary>
    public bool HeavyActiveBorder { get; init; }

    public Style Title { get; init; }

    /// <summary>The › before the search text.</summary>
    public Style Prompt { get; init; }

    /// <summary>Folders in the files pane.</summary>
    public Style Folder { get; init; }

    /// <summary>Key names in the hints on the bottom line.</summary>
    public Style Key { get; init; }

    /// <summary>Messages on the bottom line.</summary>
    public Style Note { get; init; }

    public Style Error { get; init; }

    // The marks before each folder in the list: * bookmark, ~ recent, ? found by the search,
    // > subfolder of the folder being browsed.
    public Style Bookmark { get; init; }
    public Style Recent { get; init; }
    public Style Found { get; init; }
    public Style Subfolder { get; init; }

    /// <summary>What marks the highlighted row in the list or pane that has focus: reverse
    /// video, an underline, or a background colour.</summary>
    public Style Selection { get; init; }

    /// <summary>What marks the folder list's highlighted row while the files pane has focus.</summary>
    public Style SelectionUnfocused { get; init; }

    /// <summary>Bookmark names, and the "." and ".." rows.</summary>
    public Style Strong => Text with { Bold = true };

    /// <summary><paramref name="s"/> on a row marked with <paramref name="mark"/>.</summary>
    public static Style Highlight(Style s, Style mark) => s with
    {
        Bold = s.Bold || mark.Bold,
        Reverse = s.Reverse || mark.Reverse,
        Underline = s.Underline || mark.Underline,
        Bg = mark.Bg >= 0 ? mark.Bg : s.Bg,
    };

    /// <summary>For dark backgrounds; the default.</summary>
    public static readonly Theme Dark = new()
    {
        Name = "dark",
        Text = Style.Plain,
        Dim = new(Style.Grey),
        Border = new(Style.Grey),
        ActiveBorder = new(Style.Cyan),
        Title = new(Style.BrightWhite, Bold: true),
        Prompt = new(Style.Cyan, Bold: true),
        Folder = new(Style.BrightBlue),
        Key = new(Style.BrightWhite, Bold: true),
        Note = new(Style.Yellow),
        Error = new(Style.BrightRed),
        Bookmark = new(Style.Yellow, Bold: true),
        Recent = new(Style.Cyan, Bold: true),
        Found = new(Style.Magenta, Bold: true),
        Subfolder = new(Style.Blue, Bold: true),
        Selection = new(Reverse: true),
        SelectionUnfocused = new(Bg: Style.Grey),
    };

    /// <summary>For light backgrounds: nothing in bright white, and darker colours.</summary>
    public static readonly Theme Light = new()
    {
        Name = "light",
        Text = Style.Plain,
        Dim = new(Style.Grey),
        Border = new(Style.Grey),
        ActiveBorder = new(Style.Blue),
        Title = new(Style.Black, Bold: true),
        Prompt = new(Style.Blue, Bold: true),
        Folder = new(Style.Blue),
        Key = new(Style.Black, Bold: true),
        Note = new(Style.Magenta),
        Error = new(Style.Red),
        Bookmark = new(Style.Magenta, Bold: true),
        Recent = new(Style.Cyan, Bold: true),
        Found = new(Style.Green, Bold: true),
        Subfolder = new(Style.Blue, Bold: true),
        Selection = new(Reverse: true),
        SelectionUnfocused = new(Bg: Style.White),
    };

    /// <summary>No colour: bold, heavy lines, reverse video and underline instead.</summary>
    public static readonly Theme Mono = new()
    {
        Name = "mono",
        Text = Style.Plain,
        Dim = Style.Plain,
        Border = Style.Plain,
        ActiveBorder = new(Bold: true),
        HeavyActiveBorder = true,
        Title = new(Bold: true),
        Prompt = new(Bold: true),
        Folder = new(Bold: true),
        Key = new(Bold: true),
        Note = Style.Plain,
        Error = new(Bold: true),
        Bookmark = new(Bold: true),
        Recent = new(Bold: true),
        Found = new(Bold: true),
        Subfolder = new(Bold: true),
        Selection = new(Reverse: true),
        SelectionUnfocused = new(Underline: true),
    };

    /// <summary>Bright colours only, on a dark background, and heavy lines round the box
    /// that has focus.</summary>
    public static readonly Theme HighContrast = new()
    {
        Name = "high contrast",
        Text = new(Style.BrightWhite),
        Dim = new(Style.White),
        Border = new(Style.White),
        ActiveBorder = new(Style.BrightYellow, Bold: true),
        HeavyActiveBorder = true,
        Title = new(Style.BrightWhite, Bold: true),
        Prompt = new(Style.BrightYellow, Bold: true),
        Folder = new(Style.BrightCyan, Bold: true),
        Key = new(Style.BrightYellow, Bold: true),
        Note = new(Style.BrightYellow),
        Error = new(Style.BrightRed, Bold: true),
        Bookmark = new(Style.BrightYellow, Bold: true),
        Recent = new(Style.BrightCyan, Bold: true),
        Found = new(Style.BrightMagenta, Bold: true),
        Subfolder = new(Style.BrightGreen, Bold: true),
        Selection = new(Reverse: true),
        SelectionUnfocused = new(Bg: Style.Blue),
    };

    public static readonly Theme[] BuiltIn = [Dark, Light, Mono, HighContrast];

    /// <summary>The parts <c>[colors]</c> can change, as config.toml names them.</summary>
    public static readonly string[] Parts =
    [
        "text", "dim", "border", "active_border", "title", "prompt", "folder", "key", "note", "error",
        "bookmark", "recent", "found", "subfolder", "selection", "selection_unfocused",
    ];

    /// <summary>The built-in theme called <paramref name="name"/>; case, spaces, hyphens
    /// and underscores don't matter. Null if there isn't one.</summary>
    public static Theme? Named(string name) =>
        BuiltIn.FirstOrDefault(t => Squash(t.Name) == Squash(name));

    /// <summary><paramref name="name"/> as it appears in <see cref="Parts"/>, or null.</summary>
    public static string? PartName(string name) =>
        Parts.FirstOrDefault(p => Squash(p) == Squash(name));

    /// <summary>
    /// A colour from config.toml: one of the terminal's 16 by name ("cyan", "bright blue",
    /// "grey"), "default" for the terminal's own text or background colour, or an exact
    /// "#rrggbb". Null if it's none of those.
    /// </summary>
    public static int? ParseColour(string text)
    {
        var t = text.Trim();
        if (t.Length == 7 && t[0] == '#'
            && int.TryParse(t.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            return Style.Rgb(rgb);
        return Squash(t) switch
        {
            "default" => -1,
            "black" => Style.Black,
            "red" => Style.Red,
            "green" => Style.Green,
            "yellow" => Style.Yellow,
            "blue" => Style.Blue,
            "magenta" or "purple" => Style.Magenta,
            "cyan" => Style.Cyan,
            "white" => Style.White,
            "grey" or "gray" or "brightblack" => Style.Grey,
            "brightred" => Style.BrightRed,
            "brightgreen" => Style.BrightGreen,
            "brightyellow" => Style.BrightYellow,
            "brightblue" => Style.BrightBlue,
            "brightmagenta" or "brightpurple" => Style.BrightMagenta,
            "brightcyan" => Style.BrightCyan,
            "brightwhite" => Style.BrightWhite,
            _ => null,
        };
    }

    /// <summary>The theme config.toml asks for. With no <c>theme</c> there it's dark, or mono
    /// when <paramref name="noColor"/> (the NO_COLOR environment variable) is set: a setting
    /// in the file wins over NO_COLOR, as no-color.org asks.</summary>
    public static Theme For(Config config, string? noColor)
    {
        var theme = config.ThemeName is { } name
            ? Named(name) ?? Dark
            : string.IsNullOrEmpty(noColor) ? Dark : Mono;
        foreach (var (part, colour) in config.Colors)
            theme = theme.With(part, colour);
        return theme;
    }

    /// <summary>This theme with <paramref name="part"/> (from <see cref="Parts"/>) in
    /// <paramref name="colour"/>. Text keeps its bold; the selection parts become a
    /// background colour in place of reverse video or an underline.</summary>
    public Theme With(string part, int colour) => part switch
    {
        "text" => this with { Text = Text with { Fg = colour } },
        "dim" => this with { Dim = Dim with { Fg = colour } },
        "border" => this with { Border = Border with { Fg = colour } },
        "active_border" => this with { ActiveBorder = ActiveBorder with { Fg = colour } },
        "title" => this with { Title = Title with { Fg = colour } },
        "prompt" => this with { Prompt = Prompt with { Fg = colour } },
        "folder" => this with { Folder = Folder with { Fg = colour } },
        "key" => this with { Key = Key with { Fg = colour } },
        "note" => this with { Note = Note with { Fg = colour } },
        "error" => this with { Error = Error with { Fg = colour } },
        "bookmark" => this with { Bookmark = Bookmark with { Fg = colour } },
        "recent" => this with { Recent = Recent with { Fg = colour } },
        "found" => this with { Found = Found with { Fg = colour } },
        "subfolder" => this with { Subfolder = Subfolder with { Fg = colour } },
        "selection" => this with { Selection = new Style(Bg: colour) },
        "selection_unfocused" => this with { SelectionUnfocused = new Style(Bg: colour) },
        _ => throw new ArgumentException($"no part called {part}", nameof(part)),
    };

    private static string Squash(string s) =>
        string.Concat(s.Where(ch => ch is not (' ' or '_' or '-'))).ToLowerInvariant();
}
