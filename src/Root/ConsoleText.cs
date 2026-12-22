using System.Runtime.InteropServices;
using System.Text;

namespace Root;

/// <summary>
/// Text output that keeps every character of a path. To a console window it writes UTF-16
/// with WriteConsoleW, as Python does, so no code page can turn a name into "?". When
/// the output is redirected to a file or pipe, it writes UTF-8.
/// </summary>
internal static partial class ConsoleText
{
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;

    public static TextWriter StdOut() => Open(StdOutputHandle, Console.OpenStandardOutput);
    public static TextWriter StdErr() => Open(StdErrorHandle, Console.OpenStandardError);

    private static TextWriter Open(int which, Func<Stream> stream)
    {
        var handle = GetStdHandle(which);
        if (handle != 0 && handle != -1 && GetConsoleMode(handle, out _))
            return new ConsoleWriter(handle);
        return new StreamWriter(stream(), PathUtil.Utf8NoBom) { AutoFlush = true, NewLine = "\r\n" };
    }

    /// <summary>Buffers text and hands it to WriteConsoleW at each line end and on Flush.</summary>
    private sealed class ConsoleWriter(nint handle) : TextWriter
    {
        private readonly StringBuilder _pending = new();

        public override Encoding Encoding => Encoding.Unicode;

        public override void Write(char value)
        {
            _pending.Append(value);
            if (value == '\n')
                Flush();
        }

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            _pending.Append(value);
            if (value.Contains('\n'))
                Flush();
        }

        public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

        public override void Flush()
        {
            if (_pending.Length == 0)
                return;
            var text = _pending.ToString();
            _pending.Clear();
            WriteAll(text);
        }

        private unsafe void WriteAll(string text)
        {
            fixed (char* p = text)
            {
                var done = 0;
                while (done < text.Length)
                {
                    // WriteConsoleW has been known to fail on very large writes; go in slices.
                    var slice = Math.Min(text.Length - done, 16 * 1024);
                    if (!WriteConsole(handle, p + done, (uint)slice, out var written, 0) || written == 0)
                        return;
                    done += (int)written;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Flush();
            base.Dispose(disposing);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int which);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll", EntryPoint = "WriteConsoleW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool WriteConsole(nint handle, char* buffer, uint length, out uint written, nint reserved);
}
