using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Root;

// The picker's drawing and keyboard helpers: no UI library, just console escape codes for
// output and ReadConsoleInputW for keys. Windows 10 (1607) and later.

/// <summary>A key press as ReadConsoleInputW reports it: the key, the character it typed
/// (if any), and the modifiers held.</summary>
internal readonly record struct KeyPress(int Vk, char Char = '\0', bool Ctrl = false, bool Alt = false, bool Shift = false)
{
    public const int Back = 0x08, Tab = 0x09, Enter = 0x0D, Escape = 0x1B;
    public const int PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24;
    public const int Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E;

    /// <summary>Ctrl plus <paramref name="letter"/>. AltGr, which Windows reports as Ctrl+Alt,
    /// doesn't count, so AltGr characters still type.</summary>
    public bool IsCtrl(char letter) => Ctrl && !Alt && Vk == char.ToUpperInvariant(letter);

    /// <summary>A character to type into a text box (not a Ctrl chord).</summary>
    public bool IsText => Char >= ' ' && Char != '\x7f' && !(Ctrl && !Alt);

    public static KeyPress Text(char c) => new(0, c);

    public static KeyPress CtrlKey(char letter) =>
        new(char.ToUpperInvariant(letter), (char)(char.ToUpperInvariant(letter) - '@'), Ctrl: true);

    public static KeyPress Of(int vk, bool shift = false, bool ctrl = false) => new(vk, vk switch
    {
        Enter => '\r',
        Escape => '\x1b',
        Tab => '\t',
        Back => '\b',
        _ => '\0',
    }, Ctrl: ctrl, Shift: shift);
}

/// <summary>What the mouse did, as far as the picker cares.</summary>
internal enum MouseAction
{
    /// <summary>The left button went down.</summary>
    Click,

    /// <summary>The left button went down the second time of a double-click.</summary>
    DoubleClick,

    WheelUp,
    WheelDown,
}

/// <summary>A mouse event at a cell of the window: column <paramref name="X"/> and row
/// <paramref name="Y"/>, from 0 at the top left.</summary>
internal readonly record struct MouseInput(MouseAction Action, int X, int Y);

/// <summary>One thing the console read: a key press, or a mouse event when
/// <see cref="Mouse"/> is set.</summary>
internal readonly record struct ConsoleInput(KeyPress Key, MouseInput? Mouse = null)
{
    public static implicit operator ConsoleInput(KeyPress key) => new(key);
    public static implicit operator ConsoleInput(MouseInput mouse) => new(default, mouse);
}

/// <summary>
/// Turns the console's mouse records into <see cref="MouseInput"/>: presses of the left
/// button and turns of the wheel. Moves, releases, drags and the other buttons are dropped.
/// </summary>
internal sealed class MouseDecoder
{
    public const uint LeftButton = 0x1;
    public const uint Moved = 0x1, DoubleClicked = 0x2, Wheeled = 0x4, HWheeled = 0x8;

    private uint _buttons;

    /// <param name="x">The column, already made relative to the window.</param>
    /// <param name="y">The row, already made relative to the window.</param>
    /// <param name="buttons">dwButtonState: the buttons held, or for the wheel the turn in
    /// the high word (ConPTY gives ±128 a notch, a console window ±120).</param>
    /// <param name="flags">dwEventFlags.</param>
    public MouseInput? Decode(int x, int y, uint buttons, uint flags)
    {
        if ((flags & Wheeled) != 0)
        {
            var delta = (short)(buttons >> 16);
            return delta == 0 ? null : new MouseInput(delta > 0 ? MouseAction.WheelUp : MouseAction.WheelDown, x, y);
        }
        if ((flags & HWheeled) != 0)
            return null;
        var pressed = buttons & ~_buttons & 0xFFFF;
        _buttons = buttons & 0xFFFF;
        if ((flags & Moved) != 0 || (pressed & LeftButton) == 0)
            return null;
        return new MouseInput((flags & DoubleClicked) != 0 ? MouseAction.DoubleClick : MouseAction.Click, x, y);
    }
}

/// <summary>Colours 0-15 are the terminal's own 16, so they follow its colour scheme; -1 is
/// the terminal's default, and <see cref="Rgb"/> makes an exact colour.
/// <c>default(Style)</c> is plain text.</summary>
internal readonly record struct Style
{
    // The colour plus one, so that the all-zero default(Style) means the terminal's own colours.
    private readonly int _fg;
    private readonly int _bg;

    public Style(int Fg = -1, int Bg = -1, bool Bold = false, bool Reverse = false, bool Underline = false)
    {
        _fg = Fg + 1;
        _bg = Bg + 1;
        this.Bold = Bold;
        this.Reverse = Reverse;
        this.Underline = Underline;
    }

    public int Fg
    {
        get => _fg - 1;
        init => _fg = value + 1;
    }

    public int Bg
    {
        get => _bg - 1;
        init => _bg = value + 1;
    }

    public bool Bold { get; init; }
    public bool Reverse { get; init; }
    public bool Underline { get; init; }

    public const int Black = 0, Red = 1, Green = 2, Yellow = 3, Blue = 4, Magenta = 5, Cyan = 6, White = 7;
    public const int Grey = 8, BrightRed = 9, BrightGreen = 10, BrightYellow = 11, BrightBlue = 12;
    public const int BrightMagenta = 13, BrightCyan = 14, BrightWhite = 15;

    private const int RgbFlag = 0x1000000;

    /// <summary>An exact colour, 0xRRGGBB, which doesn't follow the terminal's scheme.</summary>
    public static int Rgb(int rgb) => RgbFlag | (rgb & 0xFFFFFF);

    public static readonly Style Plain = default;

    public string Sgr()
    {
        var sb = new StringBuilder("\x1b[0");
        if (Bold)
            sb.Append(";1");
        if (Underline)
            sb.Append(";4");
        if (Reverse)
            sb.Append(";7");
        Colour(sb, Fg, 30, 90, 38);
        Colour(sb, Bg, 40, 100, 48);
        return sb.Append('m').ToString();
    }

    private static void Colour(StringBuilder sb, int colour, int basic, int bright, int exact)
    {
        if (colour < 0)
            return;
        if ((colour & RgbFlag) != 0)
            sb.Append(';').Append(exact).Append(";2;").Append((colour >> 16) & 0xFF)
                .Append(';').Append((colour >> 8) & 0xFF).Append(';').Append(colour & 0xFF);
        else
            sb.Append(';').Append(colour < 8 ? basic + colour : bright + colour - 8);
    }
}

/// <summary>How many terminal columns text takes.</summary>
internal static class TextWidth
{
    /// <summary>0 for combining marks, 2 for East Asian wide characters and most emoji, else 1.</summary>
    public static int Of(Rune r)
    {
        var cp = r.Value;
        if (cp < 0x300)
            return 1;
        switch (Rune.GetUnicodeCategory(r))
        {
            case UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format:
                return 0;
        }
        return cp is (>= 0x1100 and <= 0x115F) or (>= 0x231A and <= 0x231B) or (>= 0x2329 and <= 0x232A)
            or (>= 0x23E9 and <= 0x23EC) or 0x23F0 or 0x23F3 or (>= 0x25FD and <= 0x25FE)
            or (>= 0x2614 and <= 0x2615) or (>= 0x2648 and <= 0x2653) or 0x267F or 0x2693 or 0x26A1
            or (>= 0x26AA and <= 0x26AB) or (>= 0x26BD and <= 0x26BE) or (>= 0x26C4 and <= 0x26C5) or 0x26CE
            or 0x26D4 or 0x26EA or (>= 0x26F2 and <= 0x26F3) or 0x26F5 or 0x26FA or 0x26FD or 0x2705
            or (>= 0x270A and <= 0x270B) or 0x2728 or 0x274C or 0x274E or (>= 0x2753 and <= 0x2755) or 0x2757
            or (>= 0x2795 and <= 0x2797) or 0x27B0 or 0x27BF or (>= 0x2B1B and <= 0x2B1C) or 0x2B50 or 0x2B55
            or (>= 0x2E80 and <= 0x303E) or (>= 0x3041 and <= 0x33FF) or (>= 0x3400 and <= 0x4DBF)
            or (>= 0x4E00 and <= 0x9FFF) or (>= 0xA000 and <= 0xA4CF) or (>= 0xA960 and <= 0xA97F)
            or (>= 0xAC00 and <= 0xD7A3) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE10 and <= 0xFE19)
            or (>= 0xFE30 and <= 0xFE6F) or (>= 0xFF00 and <= 0xFF60) or (>= 0xFFE0 and <= 0xFFE6)
            or (>= 0x16FE0 and <= 0x16FE4) or (>= 0x17000 and <= 0x18AFF) or (>= 0x1B000 and <= 0x1B2FF)
            or 0x1F004 or 0x1F0CF or 0x1F18E or (>= 0x1F191 and <= 0x1F19A) or (>= 0x1F200 and <= 0x1F2FF)
            or (>= 0x1F300 and <= 0x1F64F) or (>= 0x1F680 and <= 0x1F6FF) or (>= 0x1F7E0 and <= 0x1F7EB)
            or (>= 0x1F90C and <= 0x1F9FF) or (>= 0x1FA70 and <= 0x1FAFF) or (>= 0x20000 and <= 0x3FFFD)
            ? 2
            : 1;
    }

    public static int Of(string text)
    {
        var w = 0;
        foreach (var r in text.EnumerateRunes())
            w += Of(r);
        return w;
    }
}

/// <summary>Which end of a too-long text gives way to "…".</summary>
internal enum Clip
{
    /// <summary>Keep the start ("long folder na…"): for names.</summary>
    End,

    /// <summary>Keep the end ("…\Desktop\project"): for paths.</summary>
    Start,
}

/// <summary>
/// A screen's worth of cells, drawn into and then shown with <see cref="Terminal.Present"/>.
/// A wide character takes two cells: itself, then an empty one.
/// </summary>
internal sealed class Canvas
{
    private readonly string[] _text;
    private readonly Style[] _style;

    public Canvas(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _text = new string[Width * Height];
        _style = new Style[Width * Height];
        Array.Fill(_text, " ");
    }

    public int Width { get; }
    public int Height { get; }

    public string CellText(int x, int y) => _text[y * Width + x];
    public Style CellStyle(int x, int y) => _style[y * Width + x];

    private void Set(int x, int y, string text, Style style)
    {
        var i = y * Width + x;
        // Overwriting half of a wide character blanks its other half.
        if (_text[i].Length == 0)
        {
            if (x > 0)
                _text[i - 1] = " ";
        }
        else if (x + 1 < Width && _text[i + 1].Length == 0)
        {
            _text[i + 1] = " ";
        }
        _text[i] = text;
        _style[i] = style;
    }

    /// <summary>Fills a rectangle with spaces in <paramref name="style"/>.</summary>
    public void Fill(int x, int y, int w, int h, Style style)
    {
        for (var yy = Math.Max(0, y); yy < Math.Min(Height, y + h); yy++)
        {
            for (var xx = Math.Max(0, x); xx < Math.Min(Width, x + w); xx++)
                Set(xx, yy, " ", style);
        }
    }

    /// <summary>
    /// Draws <paramref name="text"/> from column <paramref name="x"/>, stopping before
    /// column <paramref name="right"/>. Text that doesn't fit is cut with "…" at the end
    /// <paramref name="clip"/> says. Control characters show as "?". Returns the column after
    /// the last cell drawn.
    /// </summary>
    public int Put(int x, int y, string text, Style style, int right = int.MaxValue, Clip clip = Clip.End)
    {
        right = Math.Min(right, Width);
        if (y < 0 || y >= Height || x >= right)
            return x;
        var room = right - x;
        if (TextWidth.Of(text) > room)
            text = Shorten(text, room, clip);
        foreach (var rune in text.EnumerateRunes())
        {
            var r = rune.Value < 0x20 || rune.Value is >= 0x7F and < 0xA0 ? new Rune('?') : rune;
            var w = TextWidth.Of(r);
            if (w == 0)
            {
                // A combining mark joins the character before it.
                if (x > 0 && y * Width + x - 1 >= 0)
                    _text[y * Width + x - 1] += r.ToString();
                continue;
            }
            if (x + w > right)
                break;
            Set(x, y, r.ToString(), style);
            if (w == 2)
                Set(x + 1, y, "", style);
            x += w;
        }
        return x;
    }

    /// <summary><paramref name="text"/> cut to <paramref name="width"/> columns with "…".</summary>
    public static string Shorten(string text, int width, Clip clip)
    {
        if (TextWidth.Of(text) <= width)
            return text;
        if (width <= 0)
            return "";
        var runes = text.EnumerateRunes().ToList();
        var kept = new List<Rune>();
        var used = 1; // the "…"
        IEnumerable<Rune> order = clip == Clip.End ? runes : Enumerable.Reverse(runes);
        foreach (var r in order)
        {
            var w = TextWidth.Of(r);
            if (used + w > width)
                break;
            kept.Add(r);
            used += w;
        }
        if (clip == Clip.Start)
            kept.Reverse();
        var body = string.Concat(kept.Select(r => r.ToString()));
        return clip == Clip.End ? body + "…" : "…" + body;
    }

    /// <summary>A box with single lines (heavy ones if <paramref name="heavy"/>), and an
    /// optional title set into its top edge.</summary>
    public void Box(int x, int y, int w, int h, Style style, string? title = null, Style? titleStyle = null,
        Clip titleClip = Clip.End, bool heavy = false)
    {
        if (w < 2 || h < 2)
            return;
        var right = x + w - 1;
        var bottom = y + h - 1;
        var (across, down) = heavy ? ("━", "┃") : ("─", "│");
        Put(x, y, heavy ? "┏" : "┌", style);
        Put(right, y, heavy ? "┓" : "┐", style);
        Put(x, bottom, heavy ? "┗" : "└", style);
        Put(right, bottom, heavy ? "┛" : "┘", style);
        for (var xx = x + 1; xx < right; xx++)
        {
            Put(xx, y, across, style);
            Put(xx, bottom, across, style);
        }
        for (var yy = y + 1; yy < bottom; yy++)
        {
            Put(x, yy, down, style);
            Put(right, yy, down, style);
        }
        if (!string.IsNullOrEmpty(title) && w > 6)
            Put(x + 2, y, $" {title} ", titleStyle ?? style, right - 1, titleClip);
    }

    /// <summary>Row <paramref name="y"/> as plain text.</summary>
    public string Row(int y)
    {
        var sb = new StringBuilder();
        for (var x = 0; x < Width; x++)
            sb.Append(_text[y * Width + x]);
        return sb.ToString();
    }

    /// <summary>Row <paramref name="y"/> with the escape codes for its colours.</summary>
    public string RowVt(int y)
    {
        var sb = new StringBuilder();
        Style? current = null;
        for (var x = 0; x < Width; x++)
        {
            var i = y * Width + x;
            if (_text[i].Length == 0)
                continue;
            if (current != _style[i])
            {
                current = _style[i];
                sb.Append(_style[i].Sgr());
            }
            sb.Append(_text[i]);
        }
        return sb.ToString();
    }
}

/// <summary>
/// The console, taken over for the picker: the alternate screen, keys as key events, the
/// mouse, and drawing through CONOUT$ and CONIN$ directly, so the program's own stdout stays
/// free for handing the chosen folder to the shell wrapper. Dispose puts everything back.
/// </summary>
internal sealed partial class Terminal : IDisposable
{
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint ShareRead = 1, ShareWrite = 2, OpenExisting = 3;
    private const uint EnableWindowInput = 0x0008, EnableMouseInput = 0x0010, EnableInsertMode = 0x0020;
    private const uint EnableExtendedFlags = 0x0080, EnableAutoPosition = 0x0100;
    private const uint EnableProcessedOutput = 0x0001, EnableVirtualTerminalProcessing = 0x0004;
    private const ushort KeyEvent = 1, MouseEvent = 2, WindowBufferSizeEvent = 4, FocusEvent = 0x10;
    private const uint RightAlt = 0x1, LeftAlt = 0x2, RightCtrl = 0x4, LeftCtrl = 0x8, ShiftPressed = 0x10;

    private readonly nint _in;
    private readonly nint _out;
    private readonly uint _inMode;
    private readonly uint _outMode;
    private readonly MouseDecoder _mouse = new();
    private string[]? _shown;
    private int _shownWidth;
    private char _highSurrogate;
    private bool _disposed;

    private Terminal(nint input, nint output, uint inMode, uint outMode)
    {
        _in = input;
        _out = output;
        _inMode = inMode;
        _outMode = outMode;
    }

    /// <summary>Takes over the console this process is attached to.</summary>
    public static Terminal Open()
    {
        var input = CreateFile("CONIN$", GenericRead | GenericWrite, ShareRead | ShareWrite, 0, OpenExisting, 0, 0);
        var output = CreateFile("CONOUT$", GenericRead | GenericWrite, ShareRead | ShareWrite, 0, OpenExisting, 0, 0);
        if (input == -1 || output == -1 || !GetConsoleMode(input, out var inMode) || !GetConsoleMode(output, out var outMode))
        {
            if (input != -1)
                CloseHandle(input);
            if (output != -1)
                CloseHandle(output);
            throw new RootException("the picker needs a console window to run in.");
        }
        // Keys arrive as key events: no line editing, no echo, and Ctrl+C is a key like any
        // other rather than a signal. Window resizes and the mouse arrive as events too.
        SetConsoleMode(input, PickerInputMode(inMode));
        // No wrap at the end of a line, so writing the last column of the last row never scrolls.
        if (!SetConsoleMode(output, EnableProcessedOutput | EnableVirtualTerminalProcessing))
        {
            SetConsoleMode(input, inMode);
            CloseHandle(input);
            CloseHandle(output);
            throw new RootException("this console doesn't understand escape codes; root needs Windows 10 1607 or later.");
        }
        var t = new Terminal(input, output, inMode, outMode);
        // The alternate screen keeps the shell's own screen as it was; autowrap off.
        // ESC[H ESC[J clears in place: Windows Terminal answers ESC[2J by pushing the page into its history.
        t.Write("\x1b[?1049h\x1b[?7l\x1b[?25l\x1b[0m\x1b[H\x1b[J");
        // Ctrl+Break still ends the program (Ctrl+C is just a key now): put the console back first.
        t._breakHandler = PosixSignalRegistration.Create(PosixSignal.SIGQUIT, _ => t.Dispose());
        return t;
    }

    private PosixSignalRegistration? _breakHandler;

    /// <summary>
    /// The input mode while the picker runs, given the one it found. Quick edit (selecting
    /// text with the mouse) goes off, or a console window keeps the clicks for itself; ConPTY
    /// also only asks the terminal (Windows Terminal) for mouse reports with it off. The
    /// mode found comes back on Dispose, quick edit with it. A mode read without
    /// ENABLE_EXTENDED_FLAGS doesn't say whether quick edit was on, so it couldn't be put
    /// back: then quick edit is left alone, and the mouse may not reach the picker.
    /// </summary>
    internal static uint PickerInputMode(uint found) =>
        (found & EnableExtendedFlags) != 0
            ? EnableWindowInput | EnableMouseInput | EnableExtendedFlags | (found & (EnableInsertMode | EnableAutoPosition))
            : EnableWindowInput | EnableMouseInput;

    /// <summary>The visible window, in cells.</summary>
    public (int Width, int Height) Size()
    {
        if (!GetConsoleScreenBufferInfo(_out, out var info))
            return (80, 25);
        return (info.WindowRight - info.WindowLeft + 1, info.WindowBottom - info.WindowTop + 1);
    }

    /// <summary>
    /// Waits for input, then returns every key press and mouse click or wheel turn waiting,
    /// so a held key or fast typing is handled in one go and drawn once. Input the picker
    /// doesn't use (key releases, the mouse moving) doesn't end the wait.
    /// <paramref name="redraw"/> says whether the whole screen wants drawing again: the
    /// window changed size, or got the focus back (a program opened from the picker may have
    /// written on the console meanwhile).
    /// </summary>
    public unsafe List<ConsoleInput> ReadInput(out bool redraw)
    {
        redraw = false;
        var inputs = new List<ConsoleInput>();
        var buffer = stackalloc InputRecord[64];
        do
        {
            if (!ReadConsoleInput(_in, buffer, 64, out var count) || count == 0)
                throw new RootException("lost the console's input.");
            for (var i = 0; i < count; i++)
            {
                ref var rec = ref buffer[i];
                if (rec.EventType == WindowBufferSizeEvent)
                    redraw = true;
                else if (rec.EventType == FocusEvent && rec.KeyDown != 0) // bSetFocus shares KeyDown's place
                    redraw = true;
                else if (rec.EventType == KeyEvent)
                    AddKey(inputs, ref rec);
                else if (rec.EventType == MouseEvent)
                    AddMouse(inputs, ref rec);
            }
        }
        while ((inputs.Count == 0 && !redraw) || (GetNumberOfConsoleInputEvents(_in, out var pending) && pending > 0));
        return inputs;
    }

    private void AddMouse(List<ConsoleInput> inputs, ref InputRecord rec)
    {
        // The position is in the screen buffer; a console window's buffer can be bigger than
        // what it shows. (The alternate screen's isn't, and ConPTY's never is.)
        int left = 0, top = 0;
        if ((rec.MouseEventFlags & MouseDecoder.Moved) == 0 && GetConsoleScreenBufferInfo(_out, out var info))
        {
            left = info.WindowLeft;
            top = info.WindowTop;
        }
        if (_mouse.Decode(rec.MouseX - left, rec.MouseY - top, rec.ButtonState, rec.MouseEventFlags) is { } mouse)
            inputs.Add(mouse);
    }

    private void AddKey(List<ConsoleInput> keys, ref InputRecord rec)
    {
        var ch = (char)rec.UnicodeChar;
        var vk = rec.VirtualKeyCode;
        // A character typed as Alt + numpad digits arrives when Alt is let go.
        if (rec.KeyDown == 0 && !(vk == 0x12 && ch != '\0'))
            return;
        if (vk is 0x10 or 0x11 or 0x12 or 0x14 or 0x5B or 0x5C or 0x90 or 0x91 && ch == '\0')
            return;
        if (char.IsHighSurrogate(ch))
        {
            _highSurrogate = ch;
            return;
        }
        var state = rec.ControlKeyState;
        var press = new KeyPress(vk, ch,
            Ctrl: (state & (LeftCtrl | RightCtrl)) != 0,
            Alt: (state & (LeftAlt | RightAlt)) != 0,
            Shift: (state & ShiftPressed) != 0);
        if (vk == 0x12)
            press = press with { Vk = 0, Ctrl = false, Alt = false };
        if (char.IsLowSurrogate(ch) && _highSurrogate != '\0')
            keys.Add(press with { Char = _highSurrogate, Vk = 0 });
        _highSurrogate = '\0';
        for (var n = Math.Max((int)rec.RepeatCount, 1); n > 0; n--)
            keys.Add(press);
    }

    /// <summary>Shows <paramref name="canvas"/>, rewriting only the rows that changed, and puts
    /// the text cursor at <paramref name="cursor"/>. When that's null the cursor is hidden and
    /// waits at the top left: other programs can write to this console too (VS Code, opened
    /// from the pane, attaches to it), and a line written with the cursor on the bottom row
    /// would scroll the whole screen up.</summary>
    public void Present(Canvas canvas, (int X, int Y)? cursor)
    {
        var sb = new StringBuilder("\x1b[?25l");
        if (_shown is null || _shown.Length != canvas.Height || _shownWidth != canvas.Width)
        {
            sb.Append("\x1b[0m\x1b[H\x1b[J");
            _shown = new string[canvas.Height];
            _shownWidth = canvas.Width;
        }
        for (var y = 0; y < canvas.Height; y++)
        {
            var row = canvas.RowVt(y);
            if (row == _shown[y])
                continue;
            sb.Append("\x1b[").Append(y + 1).Append(";1H").Append(row);
            _shown[y] = row;
        }
        sb.Append("\x1b[0m");
        if (cursor is var (cx, cy))
            sb.Append("\x1b[").Append(cy + 1).Append(';').Append(cx + 1).Append("H\x1b[?25h");
        else
            sb.Append("\x1b[H");
        Write(sb.ToString());
    }

    /// <summary>Forgets what's on screen, so the next <see cref="Present"/> rewrites every row.
    /// It writes over what's there rather than clearing first, so nothing flickers.</summary>
    public void Invalidate()
    {
        if (_shown is not null)
            Array.Clear(_shown);
    }

    private unsafe void Write(string text)
    {
        fixed (char* p = text)
        {
            var done = 0;
            while (done < text.Length)
            {
                var slice = Math.Min(text.Length - done, 16 * 1024);
                if (!WriteConsole(_out, p + done, (uint)slice, out var written, 0) || written == 0)
                    return;
                done += (int)written;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _breakHandler?.Dispose();
        Write("\x1b[0m\x1b[?25h\x1b[?7h\x1b[?1049l");
        SetConsoleMode(_out, _outMode);
        SetConsoleMode(_in, _inMode);
        CloseHandle(_in);
        CloseHandle(_out);
    }

    [StructLayout(LayoutKind.Explicit, Size = 20)]
    private struct InputRecord
    {
        [FieldOffset(0)] public ushort EventType;

        // KEY_EVENT_RECORD
        [FieldOffset(4)] public int KeyDown;
        [FieldOffset(8)] public ushort RepeatCount;
        [FieldOffset(10)] public ushort VirtualKeyCode;
        [FieldOffset(12)] public ushort VirtualScanCode;
        [FieldOffset(14)] public ushort UnicodeChar;
        [FieldOffset(16)] public uint ControlKeyState;

        // MOUSE_EVENT_RECORD
        [FieldOffset(4)] public short MouseX;
        [FieldOffset(6)] public short MouseY;
        [FieldOffset(8)] public uint ButtonState;
        [FieldOffset(16)] public uint MouseEventFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenBufferInfo
    {
        public short SizeX, SizeY, CursorX, CursorY;
        public ushort Attributes;
        public short WindowLeft, WindowTop, WindowRight, WindowBottom;
        public short MaxX, MaxY;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleScreenBufferInfo(nint handle, out ScreenBufferInfo info);

    [LibraryImport("kernel32.dll", EntryPoint = "ReadConsoleInputW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool ReadConsoleInput(nint handle, InputRecord* buffer, uint length, out uint read);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNumberOfConsoleInputEvents(nint handle, out uint count);

    [LibraryImport("kernel32.dll", EntryPoint = "WriteConsoleW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool WriteConsole(nint handle, char* buffer, uint length, out uint written, nint reserved);
}
