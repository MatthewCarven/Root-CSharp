using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Root.Tests;

/// <summary>
/// Runs a console program inside a Windows pseudo console (ConPTY, what Windows Terminal
/// itself uses): nothing appears on screen. Keys go in as win32-input-mode sequences, which
/// ConPTY turns back into exact key events; what the program draws comes back as VT and
/// is rebuilt in <see cref="Screen"/>. Ported from CEdit Tui's <c>tests\ptydrive.cpp</c>.
/// </summary>
internal sealed class ConPty : IDisposable
{
    private readonly nint _console;
    private readonly FileStream _input;
    private readonly FileStream _output;
    private readonly nint _attributes;
    private readonly nint _process;
    private readonly Thread _reader;
    private readonly object _gate = new();
    private readonly StringBuilder _raw = new();
    private bool _closed;

    private ConPty(nint console, FileStream input, FileStream output, nint attributes, nint process, int pid, int width, int height)
    {
        _console = console;
        _input = input;
        _output = output;
        _attributes = attributes;
        _process = process;
        ProcessId = pid;
        Screen = new VtScreen(width, height);
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "ConPty reader" };
        _reader.Start();
    }

    /// <summary>The rebuilt screen. Read it inside <see cref="Look{T}"/> or after the program exits.</summary>
    public VtScreen Screen { get; private set; }

    /// <summary>Resizes the pseudo console, as dragging the window's edge would. ConPTY then
    /// repaints, so the screen starts again blank at the new size.</summary>
    public void Resize(int width, int height)
    {
        lock (_gate)
        {
            Screen = new VtScreen(width, height);
            ResizePseudoConsole(_console, (uint)(width & 0xFFFF) | ((uint)height << 16));
        }
    }

    public int ProcessId { get; }

    /// <summary>Everything ConPTY sent so far, for debugging a failed test.</summary>
    public string Raw
    {
        get
        {
            lock (_gate)
                return _raw.ToString().Replace("\x1b", "\\e");
        }
    }

    /// <summary>
    /// Starts <paramref name="commandLine"/> in a new pseudo console of the given size.
    /// <paramref name="environment"/> entries are added to (or, when null, removed from)
    /// this process's environment for the child only.
    /// </summary>
    public static ConPty Start(string commandLine, string workingDir, int width = 100, int height = 30,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        if (!CreatePipe(out var inRead, out var inWrite, 0, 0) || !CreatePipe(out var outRead, out var outWrite, 0, 0))
            throw new Win32Exception();
        var hr = CreatePseudoConsole((uint)(width & 0xFFFF) | ((uint)height << 16), inRead, outWrite, 0, out var console);
        // The pseudo console has its own copies of these now.
        inRead.Dispose();
        outWrite.Dispose();
        if (hr != 0)
            throw new Win32Exception(hr);

        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        var attributes = Marshal.AllocHGlobal(size);
        if (!InitializeProcThreadAttributeList(attributes, 1, 0, ref size)
            || !UpdateProcThreadAttribute(attributes, 0, ProcThreadAttributePseudoConsole, console, IntPtr.Size, 0, 0))
            throw new Win32Exception();

        var si = new StartupInfoEx
        {
            Cb = Marshal.SizeOf<StartupInfoEx>(),
            // With no handles given, the child takes the pseudo console's, not the test host's pipes.
            Flags = StartfUseStdHandles,
            AttributeList = attributes,
        };
        var env = Marshal.StringToHGlobalUni(EnvironmentBlock(environment));
        try
        {
            var cmd = new StringBuilder(commandLine);
            if (!CreateProcess(null, cmd, 0, 0, false, ExtendedStartupInfoPresent | CreateUnicodeEnvironment,
                    env, workingDir, ref si, out var pi))
                throw new Win32Exception();
            CloseHandle(pi.Thread);
            return new ConPty(console, new FileStream(inWrite, FileAccess.Write, 1),
                new FileStream(outRead, FileAccess.Read, 1), attributes, pi.Process, pi.ProcessId, width, height);
        }
        finally
        {
            Marshal.FreeHGlobal(env);
        }
    }

    private static string EnvironmentBlock(IReadOnlyDictionary<string, string?>? changes)
    {
        var vars = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            vars[(string)e.Key] = (string?)e.Value ?? "";
        foreach (var (k, v) in changes ?? new Dictionary<string, string?>())
        {
            if (v is null)
                vars.Remove(k);
            else
                vars[k] = v;
        }
        var sb = new StringBuilder();
        foreach (var (k, v) in vars)
            sb.Append(k).Append('=').Append(v).Append('\0');
        return sb.Append('\0').ToString();
    }

    private void ReadLoop()
    {
        var bytes = new byte[8192];
        var chars = new char[8192 + 8];
        var decoder = Encoding.UTF8.GetDecoder();
        try
        {
            int n;
            while ((n = _output.Read(bytes, 0, bytes.Length)) > 0)
            {
                var c = decoder.GetChars(bytes, 0, n, chars, 0, flush: false);
                lock (_gate)
                {
                    _raw.Append(chars, 0, c);
                    Screen.Feed(chars.AsSpan(0, c));
                }
            }
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Reads the screen safely while the program may still be drawing.</summary>
    public T Look<T>(Func<VtScreen, T> look)
    {
        lock (_gate)
            return look(Screen);
    }

    public string Text() => Look(s => s.Text());

    public void Send(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        _input.Write(bytes, 0, bytes.Length);
        _input.Flush();
    }

    /// <summary>Waits until <paramref name="condition"/> holds on the screen; false on timeout.</summary>
    public bool WaitFor(Func<VtScreen, bool> condition, int timeoutMs = 10_000)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            if (Look(condition))
                return true;
            if (HasExited)
                return Look(condition);
            Thread.Sleep(15);
        }
        return false;
    }

    /// <summary>Waits for <paramref name="text"/> to appear, and fails the test with the screen if it doesn't.</summary>
    public void Expect(string text, int timeoutMs = 10_000)
    {
        if (!WaitFor(s => s.Contains(text), timeoutMs))
            Assert.Fail($"never showed \"{text}\". The screen:\n{Text()}");
    }

    /// <summary>Waits until the screen stops changing for <paramref name="quietMs"/>.</summary>
    public void Settle(int quietMs = 150, int timeoutMs = 5000)
    {
        var clock = Stopwatch.StartNew();
        var last = Look(s => _raw.Length);
        var quietSince = clock.ElapsedMilliseconds;
        while (clock.ElapsedMilliseconds < timeoutMs)
        {
            Thread.Sleep(15);
            var now = Look(s => _raw.Length);
            if (now != last)
            {
                last = now;
                quietSince = clock.ElapsedMilliseconds;
            }
            else if (clock.ElapsedMilliseconds - quietSince >= quietMs)
            {
                return;
            }
        }
    }

    public bool HasExited => WaitForSingleObject(_process, 0) == 0;

    /// <summary>The exit code, or null if the program is still running after <paramref name="timeoutMs"/>.</summary>
    public int? WaitForExit(int timeoutMs = 10_000)
    {
        if (WaitForSingleObject(_process, (uint)timeoutMs) != 0)
            return null;
        GetExitCodeProcess(_process, out var code);
        // Let the reader catch up with the last of the output.
        Settle(50, 1000);
        return (int)code;
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        if (!HasExited)
            TerminateProcess(_process, 99);
        // ClosePseudoConsole can wait until its output is drained, which the reader does.
        ClosePseudoConsole(_console);
        _input.Dispose();
        _reader.Join(5000);
        _output.Dispose();
        DeleteProcThreadAttributeList(_attributes);
        Marshal.FreeHGlobal(_attributes);
        CloseHandle(_process);
    }

    // ---- keys, as win32-input-mode sequences: CSI Vk;Sc;Uc;Kd;Cs;Rc _ ----

    public const int VkBack = 0x08, VkTab = 0x09, VkReturn = 0x0D, VkEscape = 0x1B, VkSpace = 0x20;
    public const int VkPrior = 0x21, VkNext = 0x22, VkEnd = 0x23, VkHome = 0x24;
    public const int VkLeft = 0x25, VkUp = 0x26, VkRight = 0x27, VkDown = 0x28, VkDelete = 0x2E;
    public const int LeftCtrl = 0x0008, Shift = 0x0010, LeftAlt = 0x0002;

    private static string KeyEvent(int vk, char ch, int state, bool down) =>
        $"\x1b[{vk};{MapVirtualKey((uint)vk, 0)};{(int)ch};{(down ? 1 : 0)};{state};1_";

    public static string Press(int vk, char ch = '\0', int state = 0) =>
        KeyEvent(vk, ch, state, true) + KeyEvent(vk, ch, state, false);

    public static string Key(int vk, int state = 0) => Press(vk, vk switch
    {
        VkReturn => '\r',
        VkEscape => '\x1b',
        VkTab => '\t',
        VkBack => '\b',
        _ => '\0',
    }, state);

    public static string Ctrl(char letter) => Press(char.ToUpperInvariant(letter), (char)(char.ToUpperInvariant(letter) - '@'), LeftCtrl);

    public static string Up => Key(VkUp);
    public static string Down => Key(VkDown);
    public static string Left => Key(VkLeft);
    public static string Right => Key(VkRight);
    public static string Enter => Key(VkReturn);
    public static string Escape => Key(VkEscape);
    public static string Tab => Key(VkTab);
    public static string Backspace => Key(VkBack);

    // ---- the mouse, as SGR mouse reports: CSI < button;column;row M (press) or m (release) ----
    // ConPTY turns these into MOUSE_EVENT records, 0-based, and marks a second press soon
    // after the first as a double-click itself. x and y here are 0-based cells.

    /// <summary>A left click at (<paramref name="x"/>, <paramref name="y"/>): press and release.</summary>
    public static string Click(int x, int y) => $"\x1b[<0;{x + 1};{y + 1}M\x1b[<0;{x + 1};{y + 1}m";

    /// <summary>One notch of the wheel at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static string Wheel(int x, int y, bool down) => $"\x1b[<{(down ? 65 : 64)};{x + 1};{y + 1}M";

    // ---- Win32 ----

    private const int ProcThreadAttributePseudoConsole = 0x00020016;
    private const int StartfUseStdHandles = 0x00000100;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateUnicodeEnvironment = 0x00000400;

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Cb;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public nint Reserved3, StdInput, StdOutput, StdError;
        public nint AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, nint attributes, int size);

    [DllImport("kernel32.dll")]
    private static extern int CreatePseudoConsole(uint size, SafeFileHandle input, SafeFileHandle output, uint flags, out nint console);

    [DllImport("kernel32.dll")]
    private static extern void ClosePseudoConsole(nint console);

    [DllImport("kernel32.dll")]
    private static extern int ResizePseudoConsole(nint console, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string? application, StringBuilder commandLine, nint processAttributes,
        nint threadAttributes, bool inheritHandles, uint flags, nint environment, string? currentDirectory,
        ref StartupInfoEx startupInfo, out ProcessInformation processInformation);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint ms);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(nint process, out uint code);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(nint process, uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
