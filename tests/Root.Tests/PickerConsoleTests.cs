using System.Text;
using Root;

namespace Root.Tests;

/// <summary>A test that needs PowerShell 7, skipped where it isn't installed.</summary>
public sealed class PwshFactAttribute : FactAttribute
{
    public PwshFactAttribute()
    {
        if (PickerConsoleTests.Pwsh is null)
            Skip = "PowerShell 7 (pwsh.exe) isn't on PATH";
    }
}

/// <summary>
/// The real root.exe in a pseudo console (ConPTY), headless: keys arrive as key events
/// and the screen is rebuilt from what it draws. The wrapper tests run the whole chain:
/// a shell, the wrapper install-shell writes, root.exe, and the shell's folder afterwards.
/// </summary>
public class PickerConsoleTests
{
    private static readonly string[] RootFiles = ["root.exe", "root.dll", "root.runtimeconfig.json", "root.deps.json"];

    public static string? Pwsh { get; } =
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(d => Path.Join(d.Trim(), "pwsh.exe"))
        .FirstOrDefault(File.Exists);

    /// <summary>The root.exe built with the tests, or the one $ROOT_TEST_EXE names (to test a
    /// published native exe).</summary>
    private static string RootExe =>
        Environment.GetEnvironmentVariable("ROOT_TEST_EXE") is { Length: > 0 } exe
            ? exe
            : Path.Join(AppContext.BaseDirectory, "root.exe");

    /// <summary>A copy of root.exe (and any files it runs on) in its own folder.</summary>
    private static string CopyRoot(string dir)
    {
        var from = Path.GetDirectoryName(RootExe)!;
        foreach (var f in RootFiles.Where(f => File.Exists(Path.Join(from, f))))
            File.Copy(Path.Join(from, f), Path.Join(dir, f));
        return Path.Join(dir, "root.exe");
    }

    // NO_COLOR is taken out so the picker draws in its usual colours whatever the runner has set.
    private static Dictionary<string, string?> Env(TempDir tmp) =>
        new() { ["ROOT_CONFIG_DIR"] = tmp.Paths.ConfigDir, ["NO_COLOR"] = null };

    private static ConPty StartRoot(TempDir tmp, int width = 90, int height = 20,
        Dictionary<string, string?>? env = null)
    {
        var pty = ConPty.Start($"\"{RootExe}\"", tmp.Root, width, height, env ?? Env(tmp));
        pty.Expect("type to search");
        return pty;
    }

    private static void Done(ConPty pty, int expectedCode)
    {
        var code = pty.WaitForExit(10_000);
        Assert.True(code is not null, $"root.exe didn't exit. The screen:\n{pty.Text()}");
        Assert.Equal(expectedCode, code);
    }

    [Fact]
    public void The_picker_draws_and_esc_quits_with_130_and_leaves_the_screen_as_it_was()
    {
        using var tmp = new TempDir();
        tmp.Dir("alpha");
        using var pty = StartRoot(tmp);
        pty.Expect(@"> alpha\");
        Assert.True(pty.Look(s => s.Contains("this folder") && s.Contains("Esc quit")));
        pty.Send(ConPty.Escape);
        Done(pty, 130);
        Assert.False(pty.Look(s => s.Contains("type to search")), pty.Text());
        Assert.False(File.Exists(tmp.Paths.HistoryFile));
    }

    [Fact]
    public void The_theme_and_colours_in_config_toml_reach_the_screen_and_NO_COLOR_means_mono()
    {
        using var tmp = new TempDir();
        tmp.Dir("alpha");
        tmp.Paths.EnsureDir();
        File.WriteAllText(tmp.Paths.ConfigFile, "theme = \"high contrast\"\n[colors]\ntitle = \"#ff8000\"\n");
        using (var pty = StartRoot(tmp))
        {
            Assert.True(pty.Look(s => s.Row(0).StartsWith("┏━ root ━", StringComparison.Ordinal)), pty.Text());
            Assert.Equal(0xFF8000, pty.Look(s => s.At(s.Row(0).IndexOf("root", StringComparison.Ordinal), 0).Fg));
            pty.Send(ConPty.Escape);
            Done(pty, 130);
        }

        File.WriteAllText(tmp.Paths.ConfigFile, "show_hidden = false\n");
        var env = Env(tmp);
        env["NO_COLOR"] = "1";
        using (var pty = StartRoot(tmp, env: env))
        {
            Assert.True(pty.Look(s => s.Row(0).StartsWith("┏━ root ━", StringComparison.Ordinal)), pty.Text());
            Assert.Equal(VtScreen.DefaultFg, pty.Look(s => s.At(0, 0).Fg));
            pty.Send(ConPty.Escape);
            Done(pty, 130);
        }

        // Without either, the usual cyan line round the search box.
        using (var pty = StartRoot(tmp))
        {
            Assert.True(pty.Look(s => s.Row(0).StartsWith("┌─ root ─", StringComparison.Ordinal)), pty.Text());
            Assert.Equal(VtScreen.Basic(Style.Cyan), pty.Look(s => s.At(0, 0).Fg));
            pty.Send(ConPty.Escape);
            Done(pty, 130);
        }
    }

    [Fact]
    public void A_theme_root_doesnt_know_is_named_and_the_picker_doesnt_open()
    {
        using var tmp = new TempDir();
        tmp.Paths.EnsureDir();
        File.WriteAllText(tmp.Paths.ConfigFile, "theme = \"neon\"\n");
        using var pty = ConPty.Start($"\"{RootExe}\"", tmp.Root, 300, 20, Env(tmp)); // wide enough not to wrap
        Done(pty, 1);
        Assert.Contains("config.toml: theme should be \"dark\", \"light\", \"mono\" or \"high contrast\", not \"neon\"",
            pty.Text());
        Assert.False(pty.Look(s => s.AlternateScreen));
    }

    [Fact]
    public void Typing_and_enter_choose_a_folder_and_print_it()
    {
        using var tmp = new TempDir();
        tmp.Dir("alpha");
        var cafe = tmp.Dir("café ✓");
        using var pty = StartRoot(tmp);
        pty.Send("cé✓");
        pty.Expect("1 found");
        pty.Expect(@"> café ✓\");
        pty.Send(ConPty.Enter);
        Done(pty, 0);
        // Run bare, root prints the folder on the console.
        Assert.True(pty.Look(s => s.Contains(cafe)), pty.Text());
        Assert.True(History.Load(tmp.Paths.HistoryFile).Entries.ContainsKey(cafe));
    }

    [Fact]
    public void Arrow_keys_browse_and_the_pane_follows_the_highlight()
    {
        using var tmp = new TempDir();
        var alpha = tmp.Dir("alpha");
        tmp.Dir("alpha", "inner");
        File.WriteAllText(Path.Join(alpha, "notes.txt"), "x");
        tmp.Dir("beta");
        using var pty = StartRoot(tmp);
        pty.Expect("notes.txt"); // alpha is highlighted, so the pane lists it
        pty.Send(ConPty.Right);
        pty.Expect(@"> inner\");
        pty.Send(ConPty.Left);
        pty.Expect(@"> beta\");
        pty.Send(ConPty.Down + ConPty.Down);
        pty.Expect("<empty>"); // beta's turn in the pane
        pty.Send(ConPty.Up + ConPty.Tab);
        pty.Expect("browse into"); // the pane's key hints
        pty.Send(ConPty.Enter); // on inner\: go there
        Done(pty, 0);
        Assert.True(pty.Look(s => s.Contains(Path.Join(alpha, "inner"))), pty.Text());
    }

    [Fact]
    public void Ctrl_keys_reach_the_picker_as_keys()
    {
        using var tmp = new TempDir();
        var alpha = tmp.Dir("alpha");
        using var pty = StartRoot(tmp);
        pty.Expect(@"> alpha\");
        pty.Send(ConPty.Ctrl('b'));
        pty.Expect("name: alpha");
        pty.Send(ConPty.Backspace + ConPty.Backspace + "h");
        pty.Expect("name: alph ");
        pty.Send(ConPty.Enter);
        // Only the message's start: the path comes first, and a long temp folder (GitHub's
        // runneradmin) pushes the rest past the edge, where the status line cuts it off.
        pty.Expect(" Bookmarked ");
        Assert.Equal(alpha, Bookmarks.Load(tmp.Paths.BookmarksFile).Get("alph"));
        pty.Expect("* alph");
        pty.Send(ConPty.Ctrl('d'));
        pty.Expect("Removed the bookmark alph");
        Assert.Null(Bookmarks.Load(tmp.Paths.BookmarksFile).Get("alph"));
        pty.Send(ConPty.Ctrl('c')); // a key now, not a signal
        Done(pty, 130);
    }

    [Fact]
    public void The_picker_redraws_when_the_window_changes_size()
    {
        using var tmp = new TempDir();
        tmp.Dir("alpha");
        using var pty = StartRoot(tmp, 90, 20);
        pty.Resize(70, 12);
        Assert.True(pty.WaitFor(s => s.Row(11).Contains("Enter go") && s.Row(0).EndsWith('┐') && s.Row(0).Length == 70),
            pty.Text());
        pty.Send(ConPty.Escape);
        Done(pty, 130);
    }

    /// <summary>
    /// A program the picker opens a file with can write to the console it shares: VS Code
    /// attaches to its parent's console. A line written there while the hidden cursor sat on
    /// the bottom row once scrolled the whole picker up a line. Here a cmd in the background of
    /// the same console writes the line, which is what an attached program's output does.
    /// The second time, PowerShell then puts a focus event in the console's input, as coming
    /// back to the window does in Windows Terminal or a console window. (This Windows' own
    /// ConPTY doesn't pass on the terminal's focus reports, so they can't be sent as text.)
    /// </summary>
    [Fact]
    public void Another_program_writing_to_the_console_doesnt_scroll_the_picker_and_ctrl_l_or_focus_redraws()
    {
        const string focus = """
            Add-Type -Namespace W -Name C -MemberDefinition '[DllImport("kernel32.dll")] public static extern System.IntPtr GetStdHandle(int n); [DllImport("kernel32.dll")] public static extern bool WriteConsoleInputW(System.IntPtr h, byte[] records, int count, out int written);'
            $rec = [byte[]]::new(20); $rec[0] = 0x10; $rec[4] = 1; $n = 0
            [void][W.C]::WriteConsoleInputW([W.C]::GetStdHandle(-10), $rec, 1, [ref]$n)
            """;
        var focusCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(focus));
        using var tmp = new TempDir();
        var alpha = tmp.Dir("alpha");
        File.WriteAllText(Path.Join(alpha, "notes.txt"), "x");
        var go = Path.Join(tmp.Paths.ConfigDir, "go");
        var done = Path.Join(tmp.Paths.ConfigDir, "done");
        var writer = Path.Join(tmp.Paths.ConfigDir, "writer.cmd");
        File.WriteAllText(writer, $"""
            @echo off
            for %%n in (1 2) do call :round %%n
            exit /b
            :round
            if exist "{go}%1" goto write
            ping -n 1 127.0.0.1 >nul
            goto round
            :write
            echo junk
            if "%1"=="2" powershell.exe -NoProfile -NonInteractive -EncodedCommand {focusCommand}
            > "{done}%1" echo done

            """.ReplaceLineEndings("\r\n"), Encoding.ASCII);
        using var pty = ConPty.Start($"cmd.exe /d /s /c \"start /b \"\" cmd.exe /d /c \"{writer}\" & \"{RootExe}\"\"",
            tmp.Root, 90, 20, Env(tmp));
        void WriteJunk(int round)
        {
            File.WriteAllText(go + round, "");
            Assert.True(SpinWait.SpinUntil(() => File.Exists(done + round), 30_000), "the writer never wrote");
            pty.Settle();
            Assert.True(pty.Look(s => s.Row(19).Contains("browse into") && s.Row(1).Contains('›')),
                $"the picker scrolled:\n{pty.Text()}");
        }
        bool Repaired() => pty.WaitFor(s => s.Row(0).StartsWith("┌─ root", StringComparison.Ordinal));

        pty.Expect("type to search");
        pty.Expect("notes.txt");
        pty.Send(ConPty.Tab);
        pty.Expect("browse into"); // in the pane, where the text cursor is hidden
        pty.Settle();

        WriteJunk(1);
        // The line went where the hidden cursor waits, top left, for a redraw to cover.
        Assert.True(pty.Look(s => s.Row(0).StartsWith("junk", StringComparison.Ordinal)), pty.Text());
        pty.Send(ConPty.Ctrl('l'));
        Assert.True(Repaired(), pty.Text());

        WriteJunk(2); // and then the focus event
        Assert.True(Repaired(), pty.Text());
        // Esc, not Ctrl+C: the background cmd has put the console's input mode back to its own,
        // which makes Ctrl+C a signal again. A shell waiting for root doesn't do that.
        pty.Send(ConPty.Escape);
        Done(pty, 130);
    }

    /// <summary>
    /// The mouse through the pseudo console, as Windows Terminal sends it: SGR mouse reports,
    /// which ConPTY turns into mouse events. ConPTY asks the terminal for those reports only
    /// when the program has mouse input on and quick edit off.
    /// </summary>
    [Fact]
    public void The_wheel_scrolls_a_click_highlights_and_a_double_click_goes()
    {
        using var tmp = new TempDir();
        for (var i = 0; i < 30; i++)
            tmp.Dir($"d{i:00}");
        var d10 = Path.Join(tmp.Root, "d10");
        using var pty = StartRoot(tmp, 90, 20); // 14 rows of the list show
        pty.Expect(@"> d11\");
        Assert.Contains(@"\e[?1003;1006h", pty.Raw);

        var (x, y) = pty.Look(s => (s.FindColumn(s.FindRow(@"> d00\"), "d00"), s.FindRow(@"> d00\")));
        pty.Send(ConPty.Wheel(x, y, down: true) + ConPty.Wheel(x, y, down: true) + ConPty.Wheel(x, y, down: true));
        pty.Send(ConPty.Wheel(x, y, down: false)); // three down, one up: six rows down
        Assert.True(pty.WaitFor(s => s.Contains(@"> d17\") && !s.Contains(@"> d03\") && s.Contains(@"> d04\")), pty.Text());

        var row = pty.Look(s => s.FindRow(@"> d10\"));
        pty.Send(ConPty.Click(x, row));
        Assert.True(pty.WaitFor(s => s.Row(3).Contains(" d10 ")), pty.Text()); // the pane shows d10
        pty.Settle();
        Assert.False(pty.HasExited);

        pty.Send(ConPty.Click(x, row) + ConPty.Click(x, row));
        Done(pty, 0);
        Assert.True(pty.Look(s => s.Contains(d10)), pty.Text());
        Assert.True(History.Load(tmp.Paths.HistoryFile).Entries.ContainsKey(d10));
    }

    // ---- the whole chain, through each shell's wrapper ----

    private sealed class Chain : IDisposable
    {
        public TempDir Tmp { get; } = new();
        public string Exe { get; }
        public string Cafe { get; }
        public string Result { get; }

        public Chain()
        {
            Exe = CopyRoot(Tmp.Dir("bin"));
            Cafe = Tmp.Dir("café ✓");
            Result = Path.Join(Tmp.Paths.ConfigDir, "result.txt");
        }

        public string Script(string name, string text)
        {
            var path = Path.Join(Tmp.Paths.ConfigDir, name);
            File.WriteAllText(path, text, Encoding.ASCII);
            return path;
        }

        /// <summary>Runs the shell, picks with <paramref name="keys"/>, and returns where it
        /// ended up, as "folder|exit code|code page before|code page after".</summary>
        public string[] Run(string commandLine, params string[] keys)
        {
            using var pty = ConPty.Start(commandLine, Tmp.Root, 100, 24, Env(Tmp));
            pty.Expect("type to search", 30_000);
            foreach (var k in keys)
            {
                if (k.StartsWith("expect:", StringComparison.Ordinal))
                    pty.Expect(k[7..]);
                else
                    pty.Send(k);
            }
            var code = pty.WaitForExit(30_000);
            Assert.True(code is not null, $"the shell didn't finish. The screen:\n{pty.Text()}");
            Assert.True(File.Exists(Result), $"no result. The screen:\n{pty.Text()}");
            return File.ReadAllText(Result, Encoding.UTF8).Trim().Split('|');
        }

        public void Dispose() => Tmp.Dispose();
    }

    // "é" so that only café ✓ matches: the search also matches whole paths.
    private static readonly string[] PickCafe = ["café", "expect:1 found", "expect:café ✓", ConPty.Enter];

    /// <summary>A PowerShell function that reads the console's input mode.</summary>
    private const string GetInputMode = """
        Add-Type -Namespace W -Name M -MemberDefinition '[DllImport("kernel32.dll")] public static extern System.IntPtr GetStdHandle(int n); [DllImport("kernel32.dll")] public static extern bool GetConsoleMode(System.IntPtr h, out uint m);'
        function Get-InputMode { $m = [uint32]0; [void][W.M]::GetConsoleMode([W.M]::GetStdHandle(-10), [ref]$m); $m }
        """;

    /// <summary>The script's result is "folder|exit code|code page before|after|input mode
    /// before|after".</summary>
    private static string PowerShellScript(Chain chain)
    {
        var wrapper = chain.Script("wrapper.ps1", ShellInstall.PowerShellWrapper(chain.Exe));
        return chain.Script("run.ps1", $"""
            {GetInputMode}
            $before = [Console]::OutputEncoding.CodePage
            $modeBefore = Get-InputMode
            . '{wrapper}'
            root
            $code = $LASTEXITCODE
            $after = [Console]::OutputEncoding.CodePage
            $modeAfter = Get-InputMode
            [IO.File]::WriteAllText('{chain.Result}', "$((Get-Location).Path)|$code|$before|$after|$modeBefore|$modeAfter", [Text.UTF8Encoding]::new($false))
            """);
    }

    /// <summary>The picker turns quick edit off for the mouse: the console's input mode, quick
    /// edit and all, must be as it was afterwards, or selecting text in a console window stops
    /// working.</summary>
    private static void AssertInputModePutBack(string[] r)
    {
        Assert.True((uint.Parse(r[4]) & 0x40) != 0, $"quick edit wasn't on to begin with (mode {r[4]}), so this proves nothing");
        Assert.Equal(r[4], r[5]);
    }

    [Fact]
    public void Windows_PowerShell_goes_to_a_folder_with_any_name()
    {
        using var chain = new Chain();
        var script = PowerShellScript(chain);
        var r = chain.Run($"powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\"", PickCafe);
        Assert.Equal(chain.Cafe, r[0]);
        Assert.Equal("0", r[1]);
        Assert.Equal(r[2], r[3]); // the console's code page is put back
        AssertInputModePutBack(r);
    }

    [PwshFact]
    public void PowerShell_7_goes_to_a_folder_with_any_name()
    {
        using var chain = new Chain();
        var script = PowerShellScript(chain);
        var r = chain.Run($"\"{Pwsh}\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\"", PickCafe);
        Assert.Equal(chain.Cafe, r[0]);
        Assert.Equal("0", r[1]);
        Assert.Equal(r[2], r[3]);
        AssertInputModePutBack(r);
    }

    [Fact]
    public void PowerShell_stays_put_when_the_picker_is_quit()
    {
        using var chain = new Chain();
        var script = PowerShellScript(chain);
        var r = chain.Run($"powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\"", ConPty.Escape);
        Assert.Equal(chain.Tmp.Root, r[0]);
        Assert.Equal("130", r[1]);
        AssertInputModePutBack(r);
    }

    [Fact]
    public void Cmd_goes_to_a_folder_with_any_name()
    {
        using var chain = new Chain();
        var cmdFile = Path.Join(Path.GetDirectoryName(chain.Exe)!, "root.cmd");
        File.WriteAllText(cmdFile, ShellInstall.CmdWrapper("root.exe"), Encoding.ASCII);
        // cmd writes text files in its code page, so the folder goes out through `cmd /u` (UTF-16).
        var run = chain.Script("run.cmd", $"""
            @echo off
            for /f "tokens=2 delims=:." %%c in ('chcp') do set "before=%%c"
            call "{cmdFile}"
            for /f "tokens=2 delims=:." %%c in ('chcp') do set "after=%%c"
            cmd /d /u /c "cd > "{chain.Result}.utf16""
            > "{chain.Result}.cp" echo 0^|%before: =%^|%after: =%

            """.ReplaceLineEndings("\r\n"));
        using (var pty = ConPty.Start($"cmd.exe /d /c \"\"{run}\"\"", chain.Tmp.Root, 100, 24, Env(chain.Tmp)))
        {
            pty.Expect("type to search", 30_000);
            foreach (var k in PickCafe)
            {
                if (k.StartsWith("expect:", StringComparison.Ordinal))
                    pty.Expect(k[7..]);
                else
                    pty.Send(k);
            }
            Assert.NotNull(pty.WaitForExit(30_000));
        }
        var folder = File.ReadAllText(chain.Result + ".utf16", Encoding.Unicode).Trim();
        var pages = File.ReadAllText(chain.Result + ".cp").Trim().Split('|');
        Assert.Equal(chain.Cafe, folder);
        Assert.Equal(pages[1], pages[2]); // chcp put back
    }
}
