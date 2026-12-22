using System.Text;

namespace Root.Tests;

/// <summary>
/// A small VT terminal: enough of what ConPTY sends to rebuild the screen it is showing,
/// as a grid of cells with colours. Ported from CEdit Tui's <c>tests\ptydrive.cpp</c>.
/// </summary>
/// <remarks>
/// It keeps its own idea of character widths, separate from the picker's, as a real
/// terminal would.
/// </remarks>
internal sealed class VtScreen
{
    public const int DefaultFg = 0xAAAAAA;
    public const int DefaultBg = 0x000000;

    /// <summary>One cell. <see cref="Text"/> is "" for the right half of a wide character.</summary>
    public readonly record struct Cell(string Text, int Fg, int Bg);

    private enum State { Ground, Esc, EscSkip, Csi, Osc, OscEsc }

    private Cell[] _cells;
    private Cell[]? _savedMain; // the main screen while the alternate one is showing
    private int _savedX, _savedY;
    private bool _wrapPending;
    private int _fg = DefaultFg, _bg = DefaultBg;
    private bool _reverse;
    private State _state = State.Ground;
    private readonly StringBuilder _params = new();
    private char _highSurrogate;

    public VtScreen(int width, int height)
    {
        Width = width;
        Height = height;
        _cells = Blank(width * height);
    }

    public int Width { get; }
    public int Height { get; }
    public int CursorX { get; private set; }
    public int CursorY { get; private set; }
    public bool CursorVisible { get; private set; } = true;
    public bool AlternateScreen => _savedMain is not null;

    public Cell At(int x, int y) => _cells[y * Width + x];

    private static Cell[] Blank(int n) => Enumerable.Repeat(new Cell(" ", DefaultFg, DefaultBg), n).ToArray();

    private Cell Space => _reverse ? new Cell(" ", _bg, _fg) : new Cell(" ", _fg, _bg);

    private void Set(int x, int y, Cell c) => _cells[y * Width + x] = c;

    private void ScrollUp()
    {
        Array.Copy(_cells, Width, _cells, 0, _cells.Length - Width);
        for (var x = 0; x < Width; x++)
            Set(x, Height - 1, Space);
    }

    private void LineFeed()
    {
        if (CursorY + 1 >= Height)
            ScrollUp();
        else
            CursorY++;
    }

    /// <summary>Columns a character takes in a terminal: 2 for East Asian wide and most emoji.</summary>
    public static int CharWidth(int cp)
    {
        if (cp < 0x1100)
            return 1;
        return cp is (>= 0x1100 and <= 0x115F) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xAC00 and <= 0xD7A3)
            or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F) or (>= 0xFF00 and <= 0xFF60)
            or (>= 0xFFE0 and <= 0xFFE6) or (>= 0x1F300 and <= 0x1F64F) or (>= 0x1F900 and <= 0x1F9FF)
            or (>= 0x20000 and <= 0x3FFFD)
            ? 2
            : 1;
    }

    private void Put(int cp)
    {
        if (_wrapPending)
        {
            CursorX = 0;
            LineFeed();
            _wrapPending = false;
        }
        var w = CharWidth(cp);
        if (w == 2 && CursorX + 1 >= Width)
        {
            Set(CursorX, CursorY, Space);
            CursorX = 0;
            LineFeed();
        }
        var (fg, bg) = _reverse ? (_bg, _fg) : (_fg, _bg);
        Set(CursorX, CursorY, new Cell(char.ConvertFromUtf32(cp), fg, bg));
        if (w == 2)
            Set(CursorX + 1, CursorY, new Cell("", fg, bg));
        if (CursorX + w >= Width)
        {
            CursorX = Width - 1;
            _wrapPending = true;
        }
        else
        {
            CursorX += w;
        }
    }

    private List<int> Numbers(int missing)
    {
        var p = _params.ToString().TrimStart('?', '<', '=', '>');
        var result = new List<int>();
        foreach (var part in p.Split(';', ':'))
            result.Add(part.Length == 0 || !int.TryParse(part, out var v) ? missing : v);
        return result;
    }

    private static int Basic(int i) => (i & 15) switch
    {
        0 => 0x0C0C0C, 1 => 0xC50F1F, 2 => 0x13A10E, 3 => 0xC19C00,
        4 => 0x0037DA, 5 => 0x881798, 6 => 0x3A96DD, 7 => 0xCCCCCC,
        8 => 0x767676, 9 => 0xE74856, 10 => 0x16C60C, 11 => 0xF9F1A5,
        12 => 0x3B78FF, 13 => 0xB4009E, 14 => 0x61D6D6, _ => 0xF2F2F2,
    };

    private void Sgr()
    {
        var n = Numbers(0);
        for (var i = 0; i < n.Count; i++)
        {
            var v = n[i];
            if (v == 0)
            {
                _fg = DefaultFg;
                _bg = DefaultBg;
                _reverse = false;
            }
            else if (v is 38 or 48 && i + 4 < n.Count && n[i + 1] == 2)
            {
                var rgb = (n[i + 2] << 16) | (n[i + 3] << 8) | n[i + 4];
                if (v == 38) _fg = rgb; else _bg = rgb;
                i += 4;
            }
            else if (v is 38 or 48 && i + 2 < n.Count && n[i + 1] == 5)
            {
                if (v == 38) _fg = Basic(n[i + 2]); else _bg = Basic(n[i + 2]);
                i += 2;
            }
            else if (v == 7) _reverse = true;
            else if (v == 27) _reverse = false;
            else if (v == 39) _fg = DefaultFg;
            else if (v == 49) _bg = DefaultBg;
            else if (v is >= 30 and <= 37) _fg = Basic(v - 30);
            else if (v is >= 90 and <= 97) _fg = Basic(v - 90 + 8);
            else if (v is >= 40 and <= 47) _bg = Basic(v - 40);
            else if (v is >= 100 and <= 107) _bg = Basic(v - 100 + 8);
        }
    }

    /// <summary>Blanks from (x0, y0) up to (x1, y1), row-major, x1 exclusive.</summary>
    private void Erase(int x0, int y0, int x1, int y1)
    {
        for (var y = y0; y <= y1 && y < Height; y++)
        {
            var a = y == y0 ? x0 : 0;
            var b = y == y1 ? x1 : Width;
            for (var x = Math.Max(0, a); x < Math.Min(Width, b); x++)
                Set(x, y, Space);
        }
    }

    private void Csi(char final)
    {
        var priv = _params.Length > 0 && _params[0] == '?';
        var n = Numbers(-1);
        int Arg(int i, int def) => i < n.Count && n[i] >= 0 ? n[i] : def;
        // Only cursor movement cancels a pending wrap: a colour change at the end of a row
        // must not pull the next row's first character back onto it.
        if ("HfABCDGdsu".Contains(final))
            _wrapPending = false;
        switch (final)
        {
            case 'H' or 'f':
                CursorY = Math.Clamp(Arg(0, 1) - 1, 0, Height - 1);
                CursorX = Math.Clamp(Arg(1, 1) - 1, 0, Width - 1);
                break;
            case 'A': CursorY = Math.Max(0, CursorY - Arg(0, 1)); break;
            case 'B': CursorY = Math.Min(Height - 1, CursorY + Arg(0, 1)); break;
            case 'C': CursorX = Math.Min(Width - 1, CursorX + Arg(0, 1)); break;
            case 'D': CursorX = Math.Max(0, CursorX - Arg(0, 1)); break;
            case 'G': CursorX = Math.Clamp(Arg(0, 1) - 1, 0, Width - 1); break;
            case 'd': CursorY = Math.Clamp(Arg(0, 1) - 1, 0, Height - 1); break;
            case 'K':
                switch (Arg(0, 0))
                {
                    case 0: Erase(CursorX, CursorY, Width, CursorY); break;
                    case 1: Erase(0, CursorY, CursorX + 1, CursorY); break;
                    default: Erase(0, CursorY, Width, CursorY); break;
                }
                break;
            case 'J':
                switch (Arg(0, 0))
                {
                    case 0: Erase(CursorX, CursorY, Width, Height - 1); break;
                    case 1: Erase(0, 0, CursorX + 1, CursorY); break;
                    default: Erase(0, 0, Width, Height - 1); break;
                }
                break;
            case 'X': Erase(CursorX, CursorY, CursorX + Arg(0, 1), CursorY); break;
            case 'P':
            {
                var k = Arg(0, 1);
                for (var x = CursorX; x < Width; x++)
                    Set(x, CursorY, x + k < Width ? At(x + k, CursorY) : Space);
                break;
            }
            case '@':
            {
                var k = Arg(0, 1);
                for (var x = Width - 1; x >= CursorX; x--)
                    Set(x, CursorY, x - k >= CursorX ? At(x - k, CursorY) : Space);
                break;
            }
            case 'S':
                for (var i = 0; i < Arg(0, 1); i++)
                    ScrollUp();
                break;
            case 'm': Sgr(); break;
            case 'h' or 'l':
                if (priv && Arg(0, 0) == 25)
                    CursorVisible = final == 'h';
                if (priv && Arg(0, 0) is 1049 or 1047 or 47)
                    SwitchScreen(final == 'h');
                break;
            case 's':
                _savedX = CursorX;
                _savedY = CursorY;
                break;
            case 'u':
                CursorX = _savedX;
                CursorY = _savedY;
                break;
        }
    }

    private void SwitchScreen(bool alternate)
    {
        if (alternate && _savedMain is null)
        {
            _savedMain = _cells;
            _cells = Blank(Width * Height);
        }
        else if (!alternate && _savedMain is not null)
        {
            _cells = _savedMain;
            _savedMain = null;
        }
    }

    public void Feed(ReadOnlySpan<char> text)
    {
        foreach (var ch in text)
        {
            if (char.IsHighSurrogate(ch))
            {
                _highSurrogate = ch;
                continue;
            }
            int cp = ch;
            if (char.IsLowSurrogate(ch) && _highSurrogate != 0)
                cp = char.ConvertToUtf32(_highSurrogate, ch);
            _highSurrogate = '\0';
            Step(cp);
        }
    }

    private void Step(int c)
    {
        switch (_state)
        {
            case State.Ground:
                if (c == 0x1B) _state = State.Esc;
                else if (c == '\r') { CursorX = 0; _wrapPending = false; }
                else if (c == '\n') { LineFeed(); _wrapPending = false; }
                else if (c == '\b') { CursorX = Math.Max(0, CursorX - 1); _wrapPending = false; }
                else if (c == '\t') CursorX = Math.Min(Width - 1, (CursorX / 8 + 1) * 8);
                else if (c >= 0x20 && c != 0x7F) Put(c);
                break;
            case State.Esc:
                if (c == '[') { _state = State.Csi; _params.Clear(); }
                else if (c == ']') _state = State.Osc;
                else if (c is '(' or ')' or '#') _state = State.EscSkip;
                else if (c == '7') { _savedX = CursorX; _savedY = CursorY; _state = State.Ground; }
                else if (c == '8') { CursorX = _savedX; CursorY = _savedY; _state = State.Ground; }
                else _state = State.Ground;
                break;
            case State.EscSkip:
                _state = State.Ground;
                break;
            case State.Csi:
                if (c is >= 0x40 and <= 0x7E)
                {
                    Csi((char)c);
                    _state = State.Ground;
                }
                else
                {
                    _params.Append((char)c);
                }
                break;
            case State.Osc:
                if (c == 0x07) _state = State.Ground;
                else if (c == 0x1B) _state = State.OscEsc;
                break;
            case State.OscEsc:
                _state = c == '\\' ? State.Ground : State.Osc;
                break;
        }
    }

    /// <summary>Row <paramref name="y"/> as text, without trailing spaces.</summary>
    public string Row(int y)
    {
        var sb = new StringBuilder();
        for (var x = 0; x < Width; x++)
            sb.Append(At(x, y).Text);
        return sb.ToString().TrimEnd(' ');
    }

    public string Text() => string.Join("\n", Enumerable.Range(0, Height).Select(Row));

    /// <summary>The first row containing <paramref name="needle"/>, or -1.</summary>
    public int FindRow(string needle)
    {
        for (var y = 0; y < Height; y++)
        {
            if (Row(y).Contains(needle, StringComparison.Ordinal))
                return y;
        }
        return -1;
    }

    /// <summary>The column at which <paramref name="needle"/> starts on row <paramref name="y"/>, or -1.</summary>
    public int FindColumn(int y, string needle)
    {
        var row = new StringBuilder();
        var columnOf = new List<int>();
        for (var x = 0; x < Width; x++)
        {
            foreach (var _ in At(x, y).Text)
                columnOf.Add(x);
            row.Append(At(x, y).Text);
        }
        var i = row.ToString().IndexOf(needle, StringComparison.Ordinal);
        return i < 0 ? -1 : columnOf[i];
    }

    public bool Contains(string needle) => FindRow(needle) >= 0;

    /// <summary>The screen as HTML in Windows Terminal's default colours, for looking at.</summary>
    public string Html()
    {
        static int Shown(int c) => c switch
        {
            DefaultFg => 0xCCCCCC,
            DefaultBg => 0x0C0C0C,
            _ => c,
        };
        var sb = new StringBuilder("<pre style=\"font:15px/1.2 'Cascadia Mono',Consolas,monospace;background:#0C0C0C;display:inline-block;padding:8px;margin:0\">");
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var c = At(x, y);
                if (c.Text.Length == 0)
                    continue;
                var text = System.Net.WebUtility.HtmlEncode(c.Text);
                sb.Append($"<span style=\"color:#{Shown(c.Fg):X6};background:#{Shown(c.Bg):X6}\">{text}</span>");
            }
            sb.Append('\n');
        }
        return sb.Append("</pre>").ToString();
    }
}
