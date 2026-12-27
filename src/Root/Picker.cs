using System.Diagnostics;

namespace Root;

/// <summary>Opens files with their usual program, as double-clicking them would.</summary>
internal static class Launcher
{
    /// <summary>Returns null, or why the file couldn't be opened.</summary>
    public static string? Open(string path)
    {
        // The program starts as our child. VS Code and other Electron programs attach to
        // their parent's console and write on it, over the picker, unless told not to. VS
        // Code's own `code` command tells it this way.
        Environment.SetEnvironmentVariable("ELECTRON_NO_ATTACH_CONSOLE", "1");
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
            });
            return null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return e.Message;
        }
    }
}

/// <summary>A one-line text box: the search, or a bookmark's name.</summary>
internal sealed class TextBox
{
    public string Text { get; private set; } = "";

    /// <summary>The caret, as an index into <see cref="Text"/>.</summary>
    public int Caret { get; private set; }

    public bool AtStart => Caret == 0;
    public bool AtEnd => Caret == Text.Length;

    public void Set(string text)
    {
        Text = text;
        Caret = text.Length;
    }

    /// <summary>Puts the caret at <paramref name="index"/>, which should be at the start of a
    /// character, not inside a surrogate pair.</summary>
    public void MoveCaret(int index) => Caret = Math.Clamp(index, 0, Text.Length);

    /// <summary>
    /// Applies an editing key. Returns false if <paramref name="key"/> isn't one, and says
    /// in <paramref name="changed"/> whether the text changed.
    /// </summary>
    public bool Edit(KeyPress key, out bool changed)
    {
        changed = false;
        var before = Text;
        switch (key.Vk)
        {
            case KeyPress.Left:
                Caret = Step(Caret, -1);
                return true;
            case KeyPress.Right:
                Caret = Step(Caret, +1);
                return true;
            case KeyPress.Home:
                Caret = 0;
                return true;
            case KeyPress.End:
                Caret = Text.Length;
                return true;
            case KeyPress.Back:
            {
                var from = key.Ctrl ? WordStart(Caret) : Step(Caret, -1);
                Text = Text[..from] + Text[Caret..];
                Caret = from;
                break;
            }
            case KeyPress.Delete:
                Text = Text[..Caret] + Text[Step(Caret, +1)..];
                break;
            default:
                if (key.IsCtrl('w'))
                {
                    var from = WordStart(Caret);
                    Text = Text[..from] + Text[Caret..];
                    Caret = from;
                }
                else if (key.IsText)
                {
                    Text = Text[..Caret] + key.Char + Text[Caret..];
                    Caret++;
                }
                else
                {
                    return false;
                }
                break;
        }
        changed = Text != before;
        return true;
    }

    /// <summary>One character left or right, never stopping inside a surrogate pair.</summary>
    private int Step(int i, int dir)
    {
        i = Math.Clamp(i + dir, 0, Text.Length);
        if (i > 0 && i < Text.Length && char.IsLowSurrogate(Text[i]) && char.IsHighSurrogate(Text[i - 1]))
            i += dir;
        return i;
    }

    /// <summary>The start of the word before <paramref name="i"/>: words end at spaces and slashes.</summary>
    private int WordStart(int i)
    {
        static bool Gap(char c) => c is ' ' or '\\' or '/';
        while (i > 0 && Gap(Text[i - 1]))
            i--;
        while (i > 0 && !Gap(Text[i - 1]))
            i--;
        return i;
    }
}

internal enum PickerFocus
{
    /// <summary>Typing goes to the search; the arrows move in the folder list.</summary>
    Search,

    /// <summary>The arrows move in the right-hand pane.</summary>
    Pane,
}

/// <summary>
/// The folder picker: a search box across the top, the folder list on the left (bookmarks,
/// recent folders, subfolders) and the highlighted folder's contents on the right. Keys go
/// in through <see cref="Handle"/>; <see cref="Render"/> draws the screen. Nothing here
/// touches the console, so it can be driven in tests.
/// </summary>
/// <remarks>
/// Keys, as in the Python version:
/// <list type="bullet">
/// <item>Up/Down, PgUp/PgDn: move in the list.</item>
/// <item>Enter: go to the highlighted folder. On "..", go up a level instead.</item>
/// <item>Right, with the caret at the end of the search: browse into the folder. Left, with
/// the caret at the start: browse up a level. Elsewhere they move the caret.</item>
/// <item>Tab: into the right-hand pane and back. There Enter opens a file (the picker stays
/// open) or goes to a folder; Right browses into a folder; Left goes back.</item>
/// <item>Ctrl+B: bookmark the highlighted folder. Ctrl+D (or Ctrl+H): remove a bookmark, or
/// forget a recent folder.</item>
/// <item>Esc or Ctrl+C: quit without going anywhere.</item>
/// </list>
/// With an empty search, the highlight starts on the first real row (not "." or "..") so
/// that Enter takes you somewhere new; once you've browsed elsewhere it starts on ".", so
/// Enter goes to the folder you're looking at.
/// <para>
/// The mouse (<see cref="Handle(MouseInput)"/>), as Matthew chose it (2026-12-27): a click
/// highlights a row in either list, and a double-click does what Enter does there. The wheel
/// scrolls the list under the pointer and leaves the highlight where it is; the next key
/// brings the highlight back into view. A click in the search box puts typing back there,
/// with the caret where it landed.
/// </para>
/// </remarks>
internal sealed class Picker
{
    /// <summary>Most rows the right-hand pane lists.</summary>
    public const int PaneLimit = 1000;

    /// <summary>Rows one notch of the wheel scrolls.</summary>
    public const int WheelRows = 3;

    /// <summary>A rectangle of cells.</summary>
    private readonly record struct Area(int X, int Y, int Width, int Height)
    {
        public bool Contains(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
    }

    private readonly Config _config;
    private readonly Bookmarks _bookmarks;
    private readonly History _history;
    private readonly Func<string, string?> _open;
    private readonly CandidateContext _context;
    private readonly TextBox _search = new();
    private readonly TextBox _bookmarkName = new();
    private int _top;
    private int _paneTop;
    private int _listRows = 10;
    private int _paneRows = 10;

    // Where the last Render put things, for the mouse.
    private Area _searchBox;
    private Area _listArea;
    private Area _paneBox;
    private Area _paneArea;
    private int _searchTextX;
    private int _searchTextFrom;

    // The wheel moved a list's view away from its highlight; the next key brings it back.
    private bool _listScrolled;
    private bool _paneScrolled;

    // The row the last click landed on: a double-click acts only on the row it highlighted.
    private (bool Pane, int Index)? _lastClick;

    /// <param name="open">Opens a file with its usual program; returns an error message or null.</param>
    public Picker(Config config, Bookmarks bookmarks, History history, string startDir, Func<string, string?> open)
    {
        _config = config;
        _bookmarks = bookmarks;
        _history = history;
        _open = open;
        StartDir = startDir;
        BrowseDir = startDir;
        _context = new CandidateContext(config, bookmarks, history, startDir);
        Refresh();
    }

    public string StartDir { get; }

    /// <summary>The folder being browsed: its subfolders are in the list.</summary>
    public string BrowseDir { get; private set; }

    public string Query => _search.Text;
    public List<Candidate> Rows { get; private set; } = [];

    /// <summary>Index of the highlighted row, or -1 when the list is empty.</summary>
    public int Selected { get; private set; } = -1;

    public Candidate? Current => Selected >= 0 && Selected < Rows.Count ? Rows[Selected] : null;

    public PickerFocus Focus { get; private set; }

    /// <summary>What the right-hand pane shows, and for which folder.</summary>
    public List<ListingEntry> Listing { get; private set; } = [];

    public string? ListingFolder { get; private set; }
    public int PaneSelected { get; private set; }

    /// <summary>The folder being bookmarked while its name is typed; null otherwise.</summary>
    public string? BookmarkPath { get; private set; }

    public string BookmarkName => _bookmarkName.Text;

    /// <summary>A note for the bottom line, until the next key.</summary>
    public string? Message { get; private set; }

    public bool MessageIsError { get; private set; }

    /// <summary>Something that went wrong without stopping the pick, to report afterwards.</summary>
    public string? Warning { get; private set; }

    public bool Done { get; private set; }

    /// <summary>The folder chosen, once <see cref="Done"/>; null if the picker was quit.</summary>
    public string? Chosen { get; private set; }

    /// <summary>Where the text cursor goes after <see cref="Render"/>; null to hide it.</summary>
    public (int X, int Y)? Cursor { get; private set; }

    // ---- keys ----

    public void Handle(KeyPress key)
    {
        if (Done)
            return;
        Message = null;
        MessageIsError = false;
        _listScrolled = false;
        _paneScrolled = false;
        _lastClick = null;
        if (BookmarkPath is not null)
        {
            HandleBookmarkName(key);
            return;
        }
        if (key.Vk == KeyPress.Escape || key.IsCtrl('c'))
        {
            Done = true;
            Chosen = null;
            return;
        }
        if (key.IsCtrl('b'))
        {
            StartBookmark();
            return;
        }
        if (key.IsCtrl('d') || key.IsCtrl('h'))
        {
            RemoveRow();
            return;
        }
        if (key.Vk == KeyPress.Tab)
        {
            if (Focus == PickerFocus.Pane || key.Shift)
                Focus = PickerFocus.Search;
            else
                EnterPane();
            return;
        }
        if (Focus == PickerFocus.Pane)
            HandlePane(key);
        else
            HandleSearch(key);
    }

    private void HandleSearch(KeyPress key)
    {
        switch (key.Vk)
        {
            case KeyPress.Enter:
                Choose();
                return;
            case KeyPress.Up:
                Move(-1);
                return;
            case KeyPress.Down:
                Move(+1);
                return;
            case KeyPress.PageUp:
                Move(-Math.Max(1, _listRows - 1));
                return;
            case KeyPress.PageDown:
                Move(+Math.Max(1, _listRows - 1));
                return;
            case KeyPress.Left when _search.AtStart && !key.Shift:
                Ascend();
                return;
            case KeyPress.Right when _search.AtEnd && !key.Shift:
                Descend();
                return;
        }
        if (_search.Edit(key, out var changed) && changed)
            Refresh();
    }

    private void HandlePane(KeyPress key)
    {
        var entry = PaneSelected >= 0 && PaneSelected < Listing.Count ? Listing[PaneSelected] : null;
        switch (key.Vk)
        {
            case KeyPress.Up:
                MovePane(-1);
                return;
            case KeyPress.Down:
                MovePane(+1);
                return;
            case KeyPress.PageUp:
                MovePane(-Math.Max(1, _paneRows - 1));
                return;
            case KeyPress.PageDown:
                MovePane(+Math.Max(1, _paneRows - 1));
                return;
            case KeyPress.Home:
                MovePane(-Listing.Count);
                return;
            case KeyPress.End:
                MovePane(+Listing.Count);
                return;
            case KeyPress.Left:
                Focus = PickerFocus.Search;
                return;
            case KeyPress.Enter:
                if (entry is { IsMarker: false, IsDir: true })
                    ChooseFolder(entry.Path!);
                else if (entry is { IsMarker: false })
                    OpenFile(entry.Path!);
                return;
            case KeyPress.Right:
                if (entry is { IsMarker: false, IsDir: true })
                {
                    Focus = PickerFocus.Search;
                    BrowseTo(entry.Path!);
                }
                else if (entry is { IsMarker: false })
                {
                    OpenFile(entry.Path!);
                }
                return;
        }
        // Typing goes back to the search.
        if (key.IsText || key.Vk is KeyPress.Back or KeyPress.Delete)
        {
            Focus = PickerFocus.Search;
            HandleSearch(key);
        }
    }

    private void HandleBookmarkName(KeyPress key)
    {
        if (key.Vk == KeyPress.Escape || key.IsCtrl('c'))
        {
            BookmarkPath = null;
            Message = "Not bookmarked.";
            return;
        }
        if (key.Vk == KeyPress.Enter)
        {
            var name = _bookmarkName.Text.Trim();
            var path = BookmarkPath!;
            BookmarkPath = null;
            if (name.Length == 0)
            {
                Message = "Not bookmarked: it needs a name.";
                return;
            }
            var replaced = _bookmarks.Get(name) is not null;
            _bookmarks.Add(name, path);
            if (!TrySave(_bookmarks.Save, "bookmarks"))
                return;
            Message = replaced ? $"Bookmarked {path} as {name}, replacing the old {name}." : $"Bookmarked {path} as {name}.";
            _search.Set("");
            Refresh();
            return;
        }
        _bookmarkName.Edit(key, out _);
    }

    // ---- the mouse ----

    /// <summary>A click or a turn of the wheel, at a cell of the screen last rendered.
    /// While a bookmark is being named, the mouse does nothing.</summary>
    public void Handle(MouseInput mouse)
    {
        if (Done || BookmarkPath is not null)
            return;
        var (x, y) = (mouse.X, mouse.Y);
        if (mouse.Action is MouseAction.WheelUp or MouseAction.WheelDown)
        {
            Scroll(_paneBox.Contains(x, y), mouse.Action == MouseAction.WheelUp ? -WheelRows : WheelRows);
            return;
        }
        Message = null;
        MessageIsError = false;
        var row = RowAt(x, y);
        var twice = mouse.Action == MouseAction.DoubleClick && row is not null && row == _lastClick;
        _lastClick = row;
        if (_searchBox.Contains(x, y))
        {
            Focus = PickerFocus.Search;
            if (y == 1 && x >= _searchTextX)
                _search.MoveCaret(CaretAt(x));
            return;
        }
        if (row is not var (pane, index))
            return;
        if (twice)
            _lastClick = null; // a third click starts again
        if (!pane)
        {
            Focus = PickerFocus.Search;
            Selected = index;
            _listScrolled = false;
            if (twice)
                Choose();
            return;
        }
        if (!Listing.Exists(e => !e.IsMarker))
        {
            Message = "Nothing in this folder to open.";
            return;
        }
        Focus = PickerFocus.Pane;
        PaneSelected = index;
        _paneScrolled = false;
        if (twice)
            HandlePane(KeyPress.Of(KeyPress.Enter));
    }

    /// <summary>The row of either list drawn at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private (bool Pane, int Index)? RowAt(int x, int y)
    {
        if (_listArea.Contains(x, y) && _top + y - _listArea.Y < Rows.Count)
            return (false, _top + y - _listArea.Y);
        if (_paneArea.Contains(x, y) && _paneTop + y - _paneArea.Y < Listing.Count)
            return (true, _paneTop + y - _paneArea.Y);
        return null;
    }

    /// <summary>Where in the search text a click at column <paramref name="x"/> puts the caret:
    /// before the character drawn there, or after it on the right half of a wide one.</summary>
    private int CaretAt(int x)
    {
        var text = _search.Text;
        var column = _searchTextX;
        var i = _searchTextFrom;
        while (i < text.Length)
        {
            System.Text.Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var length);
            var width = TextWidth.Of(rune);
            if (x < column + width)
                return x > column ? i + length : i;
            column += width;
            i += length;
        }
        return text.Length;
    }

    private void Scroll(bool pane, int delta)
    {
        _lastClick = null; // the rows have moved under the pointer
        if (pane)
        {
            _paneTop = Math.Clamp(_paneTop + delta, 0, Math.Max(0, Listing.Count - _paneRows));
            _paneScrolled = true;
        }
        else
        {
            _top = Math.Clamp(_top + delta, 0, Math.Max(0, Rows.Count - _listRows));
            _listScrolled = true;
        }
    }

    // ---- actions ----

    private void Refresh()
    {
        _context.Cwd = BrowseDir;
        Rows = _context.Collect(_search.Text);
        Selected = DefaultSelection();
        _top = 0;
        _listScrolled = false;
        _lastClick = null;
    }

    private int DefaultSelection()
    {
        if (Rows.Count == 0)
            return -1;
        if (_search.Text.Length > 0 || !PathUtil.Same(BrowseDir, StartDir))
            return 0;
        var first = Rows.FindIndex(c => !c.IsSpecial);
        return first < 0 ? 0 : first;
    }

    private void Move(int delta)
    {
        if (Rows.Count > 0)
            Selected = Math.Clamp(Selected + delta, 0, Rows.Count - 1);
    }

    private void MovePane(int delta)
    {
        if (Listing.Count > 0)
            PaneSelected = Math.Clamp(PaneSelected + delta, 0, Listing.Count - 1);
    }

    private static string Resolve(string path)
    {
        try
        {
            return PathUtil.Resolve(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return path;
        }
    }

    private void Choose()
    {
        var cand = Current;
        if (cand is null)
            return;
        if (cand.IsParentEntry)
        {
            Ascend();
            return;
        }
        ChooseFolder(cand.Path);
    }

    private void ChooseFolder(string path)
    {
        var resolved = Resolve(path);
        if (!Directory.Exists(resolved))
        {
            Error($"{resolved} isn't there any more.");
            return;
        }
        try
        {
            Commit.Folder(_history, resolved);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warning = $"couldn't save history: {e.Message}";
        }
        Chosen = resolved;
        Done = true;
    }

    private void Ascend()
    {
        var parent = PathUtil.Parent(BrowseDir);
        if (PathUtil.Same(parent, BrowseDir))
            return;
        BrowseDir = parent;
        _search.Set("");
        Refresh();
    }

    private void Descend()
    {
        var cand = Current;
        if (cand is null || cand.IsSelfEntry)
            return;
        BrowseTo(cand.Path);
    }

    private void BrowseTo(string path)
    {
        if (!Directory.Exists(path))
            return;
        BrowseDir = Resolve(path);
        _search.Set("");
        Refresh();
    }

    private void EnterPane()
    {
        UpdateListing();
        var first = Listing.FindIndex(e => !e.IsMarker);
        if (first < 0)
        {
            Message = ListingFolder is null ? "Nothing to look at here." : "Nothing in this folder to open.";
            return;
        }
        Focus = PickerFocus.Pane;
        PaneSelected = first;
    }

    private void OpenFile(string path)
    {
        var name = PathUtil.Name(path);
        var error = _open(path);
        if (error is not null)
        {
            Error($"Couldn't open {name}: {error}");
            return;
        }
        // As the Python version: the folder counts as a visit, the file goes in "launches".
        _history.Visit(PathUtil.Parent(path));
        _history.RecordLaunch(path);
        if (TrySave(_history.Save, "history"))
            Message = $"Opened {name}. The picker stays open; Esc to quit.";
    }

    private void StartBookmark()
    {
        var cand = Current;
        if (cand is null)
            return;
        if (cand.Source == Source.Bookmark)
        {
            Message = $"{cand.Label} is already a bookmark. Ctrl+D removes it.";
            return;
        }
        var path = Resolve(cand.Path);
        BookmarkPath = path;
        // A drive's root has no name: suggest its letter.
        var name = PathUtil.Name(path);
        _bookmarkName.Set(name.Length > 0 ? name : path.TrimEnd('\\', '/', ':'));
    }

    private void RemoveRow()
    {
        var cand = Current;
        if (cand is null)
            return;
        var keep = Selected;
        if (cand.Source == Source.Bookmark)
        {
            if (_bookmarks.Remove(cand.Label) && TrySave(_bookmarks.Save, "bookmarks"))
                Message = $"Removed the bookmark {cand.Label}.";
        }
        else if (cand.Source == Source.Recent)
        {
            if (_history.Forget(cand.Path) && TrySave(_history.Save, "history"))
                Message = $"Forgot {cand.Path}.";
        }
        else
        {
            Message = "Ctrl+D removes bookmarks (*) and recent folders (~); there's nothing to remove on this row.";
            return;
        }
        Refresh();
        if (Rows.Count > 0)
            Selected = Math.Clamp(keep, 0, Rows.Count - 1);
    }

    private bool TrySave(Action save, string what)
    {
        try
        {
            save();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error($"Couldn't save {what}: {e.Message}");
            return false;
        }
    }

    private void Error(string message)
    {
        Message = message;
        MessageIsError = true;
    }

    /// <summary>Lists the highlighted folder for the right-hand pane, if it changed.</summary>
    public void UpdateListing()
    {
        var path = Current?.Path;
        if (path is not null && !Directory.Exists(path))
            path = null;
        if (path == ListingFolder && (path is null || Listing.Count > 0))
            return;
        ListingFolder = path;
        Listing = path is null ? [] : FolderListing.List(path, _config.ShowHidden, PaneLimit);
        PaneSelected = 0;
        _paneTop = 0;
        _paneScrolled = false;
        if (_lastClick is { Pane: true })
            _lastClick = null;
        if (Focus == PickerFocus.Pane)
            Focus = PickerFocus.Search;
    }

    // ---- drawing ----

    private static readonly Style Dim = new(Style.Grey);
    private static readonly Style Border = new(Style.Grey);
    private static readonly Style ActiveBorder = new(Style.Cyan);
    private static readonly Style Title = new(Style.BrightWhite, Bold: true);
    private static readonly Style Bold = new(Bold: true);
    private static readonly Style FolderName = new(Style.BrightBlue);
    private static readonly Style KeyName = new(Style.BrightWhite, Bold: true);
    private static readonly Style Note = new(Style.Yellow);
    private static readonly Style Problem = new(Style.BrightRed);

    private static Style IconStyle(Candidate c) => c.Source switch
    {
        Source.Bookmark => new Style(Style.Yellow, Bold: true),
        Source.Recent => new Style(Style.Cyan, Bold: true),
        Source.Search => new Style(Style.Magenta, Bold: true),
        _ => new Style(Style.Blue, Bold: true),
    };

    /// <summary>Draws the whole picker onto <paramref name="c"/> and sets <see cref="Cursor"/>.</summary>
    public void Render(Canvas c)
    {
        UpdateListing();
        Cursor = null;
        _searchBox = _listArea = _paneBox = _paneArea = default;
        int w = c.Width, h = c.Height;
        if (w < 30 || h < 8)
        {
            c.Put(0, 0, "window too small", Problem, w);
            return;
        }

        // Search box: rows 0-2.
        var naming = BookmarkPath is not null;
        _searchBox = new Area(0, 0, w, 3);
        c.Box(0, 0, w, 3, Focus == PickerFocus.Search || naming ? ActiveBorder : Border,
            naming ? "bookmark" : "root", Title);
        if (naming)
        {
            var x = c.Put(2, 1, "name: ", Dim, w - 2);
            DrawTextBox(c, _bookmarkName, x, 1, w - 2, showCaret: true);
        }
        else
        {
            var x = c.Put(2, 1, "› ", new Style(Style.Cyan, Bold: true), w - 2);
            var count = _search.Text.Length > 0 ? $"{Rows.Count} found" : "";
            var right = w - 3 - TextWidth.Of(count);
            if (count.Length > 0)
                c.Put(right + 1, 1, count, Dim, w - 2);
            _searchTextX = x;
            _searchTextFrom = 0;
            if (_search.Text.Length == 0)
            {
                c.Put(x, 1, "type to search, or browse with the arrow keys", Dim, right);
                if (Focus == PickerFocus.Search)
                    Cursor = (x, 1);
            }
            else
            {
                _searchTextFrom = DrawTextBox(c, _search, x, 1, right, showCaret: Focus == PickerFocus.Search);
            }
        }

        // The two panes: rows 3 to h-2.
        var paneTop = 3;
        var paneHeight = h - 4;
        var leftWidth = Math.Max(20, w * 3 / 5);
        var rightWidth = w - leftWidth;
        _listRows = Math.Max(1, paneHeight - 2);
        _paneRows = _listRows;
        c.Box(0, paneTop, leftWidth, paneHeight, Focus == PickerFocus.Search && !naming ? ActiveBorder : Border,
            BrowseDir, Title, Clip.Start);
        _listArea = new Area(1, paneTop + 1, leftWidth - 2, _listRows);
        DrawList(c, 1, paneTop + 1, leftWidth - 2);
        if (rightWidth >= 8)
        {
            var name = ListingFolder is null ? "" : PathUtil.Name(ListingFolder) is { Length: > 0 } n ? n : ListingFolder;
            c.Box(leftWidth, paneTop, rightWidth, paneHeight, Focus == PickerFocus.Pane ? ActiveBorder : Border,
                name, Title);
            _paneBox = new Area(leftWidth, paneTop, rightWidth, paneHeight);
            _paneArea = new Area(leftWidth + 1, paneTop + 1, rightWidth - 2, _paneRows);
            DrawPane(c, leftWidth + 1, paneTop + 1, rightWidth - 2);
        }

        DrawBottomLine(c, h - 1, naming);
    }

    /// <summary>Draws a text box's text from column <paramref name="x"/>; returns the index of
    /// the first character shown.</summary>
    private int DrawTextBox(Canvas c, TextBox box, int x, int y, int right, bool showCaret)
    {
        // Keep the caret in view: drop text from the start until it fits.
        var room = right - x - 1;
        var start = 0;
        while (start < box.Caret && TextWidth.Of(box.Text[start..box.Caret]) > room)
            start += char.IsHighSurrogate(box.Text[start]) ? 2 : 1;
        var caretX = x + TextWidth.Of(box.Text[start..box.Caret]);
        c.Put(x, y, box.Text[start..], Plain, right);
        if (showCaret)
            Cursor = (Math.Min(caretX, right - 1), y);
        return start;
    }

    private static readonly Style Plain = Style.Plain;

    private void DrawList(Canvas c, int x, int y, int width)
    {
        var rows = _listRows;
        if (Rows.Count == 0)
        {
            c.Put(x + 1, y, Query.Length > 0 ? "no folders match" : "nothing here", Dim, x + width);
            return;
        }
        if (!_listScrolled)
        {
            if (Selected < _top)
                _top = Selected;
            if (Selected >= _top + rows)
                _top = Selected - rows + 1;
        }
        _top = Math.Clamp(_top, 0, Math.Max(0, Rows.Count - rows));

        for (var i = 0; i < rows && _top + i < Rows.Count; i++)
        {
            var index = _top + i;
            var cand = Rows[index];
            var selected = index == Selected;
            var focused = Focus == PickerFocus.Search && BookmarkPath is null;
            var bar = selected ? (focused ? new Style(Reverse: true) : new Style(Bg: Style.Grey)) : Plain;
            Style Tint(Style s) => selected ? (focused ? s with { Reverse = true } : s with { Bg = Style.Grey }) : s;

            c.Fill(x, y + i, width, 1, bar);
            var right = x + width - 1;
            var cx = x + 1;
            if (cand.IsSpecial)
            {
                cx = c.Put(cx, y + i, cand.Label.PadRight(4), Tint(Bold), right);
                c.Put(cx, y + i, cand.IsSelfEntry ? "this folder" : "up a level", Tint(Dim), right);
                continue;
            }
            cx = c.Put(cx, y + i, $"{cand.Icon} ", Tint(IconStyle(cand)), right);
            switch (cand.Source)
            {
                case Source.Bookmark:
                    cx = c.Put(cx, y + i, cand.Label, Tint(Bold), right);
                    c.Put(cx + 2, y + i, cand.Path, Tint(Dim), right, Clip.Start);
                    break;
                case Source.Tree:
                    c.Put(cx, y + i, cand.Label + "\\", Tint(Plain), right);
                    break;
                default:
                    c.Put(cx, y + i, cand.Path, Tint(Plain), right, Clip.Start);
                    break;
            }
        }
    }

    private void DrawPane(Canvas c, int x, int y, int width)
    {
        var rows = _paneRows;
        if (Listing.Count == 0)
            return;
        if (!_paneScrolled)
        {
            if (PaneSelected < _paneTop)
                _paneTop = PaneSelected;
            if (PaneSelected >= _paneTop + rows)
                _paneTop = PaneSelected - rows + 1;
        }
        _paneTop = Math.Clamp(_paneTop, 0, Math.Max(0, Listing.Count - rows));
        var focused = Focus == PickerFocus.Pane;
        for (var i = 0; i < rows && _paneTop + i < Listing.Count; i++)
        {
            var entry = Listing[_paneTop + i];
            var selected = focused && _paneTop + i == PaneSelected;
            var style = entry.IsMarker ? Dim : entry.IsDir ? FolderName : Plain;
            if (selected)
                style = style with { Reverse = true };
            c.Fill(x, y + i, width, 1, selected ? new Style(Reverse: true) : Plain);
            // FolderListing marks folders with "/", the Python version's way; Windows uses "\".
            var name = entry.IsDir && entry.Name.EndsWith('/') ? entry.Name[..^1] + "\\" : entry.Name;
            c.Put(x + 1, y + i, name, style, x + width - 1);
        }
    }

    private void DrawBottomLine(Canvas c, int y, bool naming)
    {
        if (Message is not null)
        {
            c.Put(1, y, Message, MessageIsError ? Problem : Note, c.Width - 1);
            return;
        }
        (string Key, string What)[] hints = naming
            ? [("Enter", "save"), ("Esc", "cancel")]
            : Focus == PickerFocus.Pane
                ? [("Enter", "open"), ("→", "browse into"), ("← Tab", "back"), ("Esc", "quit")]
                : [("Enter", "go"), ("→", "into"), ("←", "up"), ("Tab", "files"), ("Ctrl+B", "bookmark"),
                    ("Ctrl+D", "remove"), ("Esc", "quit")];
        var x = 1;
        foreach (var (key, what) in hints)
        {
            if (x + TextWidth.Of(key) + TextWidth.Of(what) + 1 >= c.Width)
                break;
            x = c.Put(x, y, key, KeyName, c.Width - 1);
            x = c.Put(x + 1, y, what, Dim, c.Width - 1) + 2;
        }
    }
}
