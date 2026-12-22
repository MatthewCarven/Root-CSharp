using System.Globalization;
using System.Text;

namespace Root;

/// <summary>
/// Reads and writes the part of TOML that root's two files use: comments, [tables], bare and
/// quoted keys, strings, whole numbers, decimals, true/false and arrays (across lines too).
/// Anything else (dates, inline tables, dotted keys, multi-line strings) is refused with a
/// line number rather than guessed at.
/// </summary>
/// <remarks>Parsed tables are Dictionary&lt;string, object&gt;; values are string, long,
/// double, bool or List&lt;object&gt;.</remarks>
internal static class MiniToml
{
    public sealed class Error(int line, string message) : Exception($"line {line}: {message}")
    {
        public int Line { get; } = line;
    }

    public static Dictionary<string, object> Parse(string text) => new Parser(text).Document();

    // ----- writing -----

    /// <summary>A key as TOML wants it: bare when it can be, quoted otherwise.</summary>
    public static string Key(string key) =>
        key.Length > 0 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '-') ? key : Quote(key);

    /// <summary>A TOML basic string, escaped.</summary>
    public static string Quote(string value)
    {
        var sb = new StringBuilder(value.Length + 2).Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\b': sb.Append(@"\b"); break;
                case '\t': sb.Append(@"\t"); break;
                case '\n': sb.Append(@"\n"); break;
                case '\f': sb.Append(@"\f"); break;
                case '\r': sb.Append(@"\r"); break;
                default:
                    if (c < 0x20 || c == 0x7F)
                        sb.Append(@"\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else
                        sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    // ----- reading -----

    private sealed class Parser(string text)
    {
        private int _pos;
        private int _line = 1;

        private char Peek(int ahead = 0) => _pos + ahead < text.Length ? text[_pos + ahead] : '\0';
        private bool AtEnd => _pos >= text.Length;
        private Error Fail(string message) => new(_line, message);

        public Dictionary<string, object> Document()
        {
            var root = new Dictionary<string, object>(StringComparer.Ordinal);
            var table = root;
            while (true)
            {
                SkipBlankLinesAndComments();
                if (AtEnd)
                    return root;
                if (Peek() == '[')
                {
                    _pos++;
                    if (Peek() == '[')
                        throw Fail("arrays of tables ([[...]]) aren't supported");
                    SkipSpaces();
                    var name = ReadKey();
                    SkipSpaces();
                    if (Peek() == '.')
                        throw Fail("nested table names aren't supported");
                    Expect(']');
                    EndOfLine();
                    if (root.ContainsKey(name))
                        throw Fail($"[{name}] is defined twice");
                    table = new Dictionary<string, object>(StringComparer.Ordinal);
                    root[name] = table;
                    continue;
                }
                var key = ReadKey();
                SkipSpaces();
                if (Peek() == '.')
                    throw Fail("dotted keys aren't supported");
                Expect('=');
                SkipSpaces();
                var value = ReadValue();
                EndOfLine();
                if (!table.TryAdd(key, value))
                    throw Fail($"'{key}' is set twice");
            }
        }

        private void SkipSpaces()
        {
            while (Peek() is ' ' or '\t')
                _pos++;
        }

        private void SkipComment()
        {
            if (Peek() != '#')
                return;
            while (!AtEnd && Peek() != '\n')
                _pos++;
        }

        /// <summary>Consumes one line break; false when there wasn't one.</summary>
        private bool Newline()
        {
            if (Peek() == '\n') { _pos++; _line++; return true; }
            if (Peek() == '\r' && Peek(1) == '\n') { _pos += 2; _line++; return true; }
            return false;
        }

        private void SkipBlankLinesAndComments()
        {
            while (true)
            {
                SkipSpaces();
                SkipComment();
                if (!Newline())
                    return;
            }
        }

        private void EndOfLine()
        {
            SkipSpaces();
            SkipComment();
            if (!AtEnd && !Newline())
                throw Fail($"unexpected '{Peek()}' after the value");
        }

        private void Expect(char c)
        {
            if (Peek() != c)
                throw Fail(AtEnd ? $"expected '{c}', found the end of the file" : $"expected '{c}', found '{Peek()}'");
            _pos++;
        }

        private string ReadKey()
        {
            var c = Peek();
            if (c == '"')
                return ReadBasicString();
            if (c == '\'')
                return ReadLiteralString();
            var start = _pos;
            while (char.IsAsciiLetterOrDigit(Peek()) || Peek() is '_' or '-')
                _pos++;
            if (_pos == start)
                throw Fail(AtEnd ? "expected a key" : $"expected a key, found '{c}'");
            return text[start.._pos];
        }

        private object ReadValue()
        {
            var c = Peek();
            switch (c)
            {
                case '"':
                    if (Peek(1) == '"' && Peek(2) == '"')
                        throw Fail("multi-line strings aren't supported");
                    return ReadBasicString();
                case '\'':
                    if (Peek(1) == '\'' && Peek(2) == '\'')
                        throw Fail("multi-line strings aren't supported");
                    return ReadLiteralString();
                case '[':
                    return ReadArray();
                case '{':
                    throw Fail("inline tables ({...}) aren't supported");
            }
            if (AtEnd || c is '\r' or '\n' or '#')
                throw Fail("expected a value");
            return ReadBareValue();
        }

        private List<object> ReadArray()
        {
            Expect('[');
            var items = new List<object>();
            while (true)
            {
                SkipBlankLinesAndComments();
                if (Peek() == ']')
                {
                    _pos++;
                    return items;
                }
                if (AtEnd)
                    throw Fail("unclosed array");
                items.Add(ReadValue());
                SkipBlankLinesAndComments();
                if (Peek() == ',')
                {
                    _pos++;
                    continue;
                }
                if (Peek() == ']')
                {
                    _pos++;
                    return items;
                }
                throw Fail(AtEnd ? "unclosed array" : $"expected ',' or ']' in the array, found '{Peek()}'");
            }
        }

        private string ReadLiteralString()
        {
            Expect('\'');
            var start = _pos;
            while (Peek() != '\'')
            {
                if (AtEnd || Peek() is '\n' or '\r')
                    throw Fail("unclosed string");
                _pos++;
            }
            var s = text[start.._pos];
            _pos++;
            return s;
        }

        private string ReadBasicString()
        {
            Expect('"');
            var sb = new StringBuilder();
            while (true)
            {
                if (AtEnd || Peek() is '\n' or '\r')
                    throw Fail("unclosed string");
                var c = text[_pos++];
                if (c == '"')
                    return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                var e = Peek();
                _pos++;
                switch (e)
                {
                    case '\\': sb.Append('\\'); break;
                    case '"': sb.Append('"'); break;
                    case 'b': sb.Append('\b'); break;
                    case 't': sb.Append('\t'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'u': sb.Append(ReadCodePoint(4)); break;
                    case 'U': sb.Append(ReadCodePoint(8)); break;
                    default:
                        throw Fail(e == '\0' ? "unclosed string" : $"unknown escape '\\{e}'{PathHint}");
                }
            }
        }

        private const string PathHint = " (a Windows path in \"...\" needs \\\\ for each \\, or use '...')";

        private string ReadCodePoint(int digits)
        {
            if (_pos + digits > text.Length
                || !int.TryParse(text.AsSpan(_pos, digits), NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture, out var code)
                || code < 0 || code > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF)
                throw Fail($"bad '\\{(digits == 4 ? 'u' : 'U')}' escape{PathHint}");
            _pos += digits;
            return char.ConvertFromUtf32(code);
        }

        private object ReadBareValue()
        {
            var start = _pos;
            while (!AtEnd && (char.IsAsciiLetterOrDigit(Peek()) || Peek() is '_' or '+' or '-' or '.' or ':'))
                _pos++;
            var token = text[start.._pos];
            switch (token)
            {
                case "true": return true;
                case "false": return false;
                case "inf" or "+inf": return double.PositiveInfinity;
                case "-inf": return double.NegativeInfinity;
                case "nan" or "+nan" or "-nan": return double.NaN;
            }
            if (token.Contains(':') || (token.Length > 4 && token[4] == '-' && char.IsAsciiDigit(token[0])))
                throw Fail("dates and times aren't supported");
            var digits = token.Replace("_", "");
            var negative = digits.StartsWith('-');
            var unsigned = digits.TrimStart('+', '-');
            int radix = unsigned.StartsWith("0x") ? 16 : unsigned.StartsWith("0o") ? 8 : unsigned.StartsWith("0b") ? 2 : 10;
            if (radix != 10)
            {
                try
                {
                    var n = Convert.ToInt64(unsigned[2..], radix);
                    return negative ? -n : n;
                }
                catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
                {
                    throw Fail($"'{token}' isn't a number");
                }
            }
            if (long.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
                return whole;
            if (digits.Length > 0 && double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
                return real;
            throw Fail(token.Length == 0 ? $"expected a value, found '{Peek()}'" : $"'{token}' isn't a value TOML knows (strings need quotes)");
        }
    }
}
