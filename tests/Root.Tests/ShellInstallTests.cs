using System.Text;
using Root;

namespace Root.Tests;

/// <summary>A Documents folder and an AutoRun value of the test's own.</summary>
internal sealed class FakeShellPlaces(string documents, params string[] editions) : IShellPlaces
{
    public string Documents => documents;
    public IReadOnlyList<string> PowerShellEditions => editions;
    public string? AutoRun { get; set; }
    public string? ReadAutoRun() => AutoRun;
    public void WriteAutoRun(string? value) => AutoRun = value;
}

public class ShellInstallTests
{
    // What the Python version installs, as it sits in a profile.
    private const string PythonBlock = """
        # >>> root shell wrapper >>>
        function global:root {
            [CmdletBinding()]
            param([Parameter(ValueFromRemainingArguments = $true)]$Args)
            & root.exe @Args
        }
        # <<< root shell wrapper <<<

        """;

    private const string PythonAutoRun = "(doskey root=\"C:\\Users\\me\\.root\\bin\\root.cmd\" $*) ::root-doskey::";

    private static bool IsAscii(string s) => s.All(c => c < 0x80);

    [Fact]
    public void The_powershell_wrapper_is_ascii_and_runs_the_exe_by_full_path()
    {
        var text = ShellInstall.PowerShellWrapper(@"C:\Users\Zoë\O'Neil\root.exe");
        Assert.True(IsAscii(text));
        Assert.Contains("$exe = ('C:\\Users\\Zo' + [char]0x00EB + '\\O''Neil\\root.exe')", text);
        Assert.Contains("[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)", text);
        Assert.Contains("Set-Location -LiteralPath $target", text);
        Assert.DoesNotContain("\r", text);
    }

    [Theory]
    [InlineData(@"C:\tools\root.exe", @"'C:\tools\root.exe'")]
    [InlineData("it's", "'it''s'")]
    [InlineData("é", "[char]0x00E9")]
    [InlineData("😀", "([char]0xD83D + [char]0xDE00)")]
    [InlineData("", "''")]
    public void PsLiteral_spells_any_text_in_ascii(string text, string expected) =>
        Assert.Equal(expected, ShellInstall.PsLiteral(text));

    [Fact]
    public void The_cmd_wrapper_is_ascii_with_crlf_and_finds_root_beside_itself()
    {
        var text = ShellInstall.CmdWrapper("root.exe");
        Assert.True(IsAscii(text));
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.Contains("\"%~dp0root.exe\" %*", text);
        Assert.Contains("chcp 65001 >nul", text);
        Assert.Contains("chcp %_root_cp% >nul", text);
        Assert.Contains("%%", ShellInstall.CmdWrapper("100%.exe"));
    }

    [Fact]
    public void InsertBlock_appends_after_a_blank_line_and_is_idempotent()
    {
        var once = ShellInstall.InsertBlock("Set-Alias ll ls", "body");
        Assert.Equal($"Set-Alias ll ls\n\n{ShellInstall.Begin}\nbody\n{ShellInstall.End}\n", once);
        Assert.Equal(once, ShellInstall.InsertBlock(once, "body"));
        Assert.Equal($"{ShellInstall.Begin}\nbody\n{ShellInstall.End}\n", ShellInstall.InsertBlock("", "body"));
    }

    [Fact]
    public void InsertBlock_replaces_the_python_versions_block_in_place()
    {
        var profile = "# before\n\n" + PythonBlock.ReplaceLineEndings("\n") + "# after\n";
        var text = ShellInstall.InsertBlock(profile, "new body");
        Assert.Equal($"# before\n\n{ShellInstall.Begin}\nnew body\n{ShellInstall.End}\n# after\n", text);
    }

    [Fact]
    public void RemoveBlock_undoes_InsertBlock()
    {
        const string original = "# mine\nSet-Alias ll ls\n";
        var installed = ShellInstall.InsertBlock(original, ShellInstall.PowerShellWrapper(@"C:\r\root.exe"));
        var (text, found) = ShellInstall.RemoveBlock(installed);
        Assert.True(found);
        Assert.Equal(original, text);
        Assert.Equal(("", true), ShellInstall.RemoveBlock(ShellInstall.InsertBlock("", "x")));
        Assert.Equal((original, false), ShellInstall.RemoveBlock(original));
    }

    [Theory]
    [InlineData("utf8")]
    [InlineData("utf8bom")]
    [InlineData("utf16")]
    [InlineData("utf16be")]
    public void Profiles_are_written_back_in_their_own_encoding(string kind)
    {
        using var tmp = new TempDir();
        var path = Path.Join(tmp.Root, "p.ps1");
        Encoding enc = kind switch
        {
            "utf8" => new UTF8Encoding(false),
            "utf8bom" => new UTF8Encoding(true),
            "utf16" => new UnicodeEncoding(false, true),
            _ => new UnicodeEncoding(true, true),
        };
        File.WriteAllBytes(path, [.. enc.GetPreamble(), .. enc.GetBytes("# café\r\n")]);
        var text = ShellInstall.ReadProfile(path);
        Assert.Equal("# café\n", text.Text);
        ShellInstall.WriteProfile(path, text, text.Text + "# more\n");
        var bytes = File.ReadAllBytes(path);
        Assert.Equal([.. enc.GetPreamble(), .. enc.GetBytes("# café\r\n# more\r\n")], bytes);
    }

    [Fact]
    public void A_profile_with_lf_line_ends_keeps_them()
    {
        using var tmp = new TempDir();
        var path = tmp.File("p.ps1", "a\nb\n");
        var text = ShellInstall.ReadProfile(path);
        ShellInstall.WriteProfile(path, text, text.Text + "c\n");
        Assert.Equal("a\nb\nc\n", File.ReadAllText(path));
    }

    [Fact]
    public void A_profile_in_some_other_encoding_is_refused_not_spoiled()
    {
        using var tmp = new TempDir();
        var path = Path.Join(tmp.Root, "p.ps1");
        File.WriteAllBytes(path, [(byte)'#', (byte)' ', 0xE9, (byte)'\n']); // é in cp1252
        Assert.Throws<InvalidDataException>(() => ShellInstall.ReadProfile(path));
    }

    [Theory]
    [InlineData(null, "NEW")]
    [InlineData("", "NEW")]
    [InlineData("echo hi", "echo hi & NEW")]
    [InlineData("echo hi & ", "echo hi & NEW")]
    [InlineData(PythonAutoRun, "NEW")]
    [InlineData("echo hi & " + PythonAutoRun + " & echo bye", "echo hi & echo bye & NEW")]
    [InlineData("doskey root=\"C:\\old\\root.cmd\" $* & echo bye", "echo bye & NEW")]
    public void MergeAutoRun_replaces_any_earlier_root_macro_and_keeps_the_rest(string? existing, string expected)
    {
        const string command = "doskey root=\"C:\\new\\root.cmd\" $*";
        Assert.Equal(expected.Replace("NEW", command), ShellInstall.MergeAutoRun(existing, command));
    }

    [Fact]
    public void MergeAutoRun_is_idempotent()
    {
        var command = ShellInstall.DoskeyCommand(@"C:\r\root.cmd");
        var once = ShellInstall.MergeAutoRun("echo hi", command);
        Assert.Equal(once, ShellInstall.MergeAutoRun(once, command));
    }

    [Theory]
    [InlineData("doskey root=\"C:\\r\\root.cmd\" $*", "", @"C:\r\root.cmd")]
    [InlineData("a & doskey root=\"C:\\r\\root.cmd\" $* & b", "a & b", @"C:\r\root.cmd")]
    [InlineData("a && doskey root=\"C:\\r\\root.cmd\" $*", "a", @"C:\r\root.cmd")]
    [InlineData(PythonAutoRun + " & b", "b", @"C:\Users\me\.root\bin\root.cmd")]
    [InlineData("doskey root=\"C:\\a$$b\\root.cmd\" $*", "", @"C:\a$b\root.cmd")]
    public void UnmergeAutoRun_takes_out_the_macro_and_says_where_it_pointed(string existing, string rest, string file)
    {
        Assert.Equal((rest, true, file), ShellInstall.UnmergeAutoRun(existing));
    }

    [Fact]
    public void UnmergeAutoRun_leaves_other_autoruns_alone()
    {
        Assert.Equal(("echo hi", false, null), ShellInstall.UnmergeAutoRun("echo hi"));
        Assert.Equal(("", false, null), ShellInstall.UnmergeAutoRun(null));
    }

    private sealed class InstallRun : IDisposable
    {
        public TempDir Tmp { get; } = new();
        public FakeShellPlaces Places { get; }
        public string Exe { get; }
        public StringWriter Out { get; } = new();
        public StringWriter Err { get; } = new();

        public InstallRun(params string[] editions)
        {
            Places = new FakeShellPlaces(Tmp.Dir("Documents"), editions.Length == 0 ? ["PowerShell", "WindowsPowerShell"] : editions);
            Exe = Path.Join(Tmp.Dir("bin"), "root.exe");
        }

        public string Profile(string edition) => Path.Join(Places.Documents, edition, "Microsoft.PowerShell_profile.ps1");
        public string CmdFile => Path.Join(Tmp.Root, "bin", "root.cmd");

        public int Exec(params string[] args) => Cli.Run(args, new CliContext
        {
            Paths = Tmp.Paths,
            Cwd = Tmp.Root,
            Out = Out,
            Err = Err,
            ShellPlaces = Places,
            ExePath = Exe,
        });

        public void Dispose() => Tmp.Dispose();
    }

    [Fact]
    public void Install_powershell_writes_the_console_profile_of_each_edition()
    {
        using var run = new InstallRun();
        Directory.CreateDirectory(Path.GetDirectoryName(run.Profile("WindowsPowerShell"))!);
        File.WriteAllText(run.Profile("WindowsPowerShell"), "# mine\r\n");

        Assert.Equal(0, run.Exec("install-shell", "powershell"));
        foreach (var edition in new[] { "PowerShell", "WindowsPowerShell" })
        {
            var text = File.ReadAllText(run.Profile(edition));
            Assert.Contains(ShellInstall.Begin, text);
            Assert.Contains($"$exe = '{run.Exe}'", text);
            Assert.Contains(run.Profile(edition), run.Out.ToString());
        }
        Assert.StartsWith("# mine\r\n\r\n# >>> root", File.ReadAllText(run.Profile("WindowsPowerShell")));
        Assert.Null(run.Places.AutoRun); // cmd untouched
    }

    [Fact]
    public void Install_powershell_only_writes_editions_that_are_installed()
    {
        using var run = new InstallRun("WindowsPowerShell");
        Assert.Equal(0, run.Exec("install-shell", "powershell"));
        Assert.True(File.Exists(run.Profile("WindowsPowerShell")));
        Assert.False(Directory.Exists(Path.Join(run.Places.Documents, "PowerShell")));
    }

    [Fact]
    public void Installing_twice_changes_nothing()
    {
        using var run = new InstallRun();
        run.Exec("install-shell", "all");
        var profile = File.ReadAllText(run.Profile("PowerShell"));
        var autorun = run.Places.AutoRun;
        run.Exec("install-shell", "all");
        Assert.Equal(profile, File.ReadAllText(run.Profile("PowerShell")));
        Assert.Equal(autorun, run.Places.AutoRun);
    }

    [Fact]
    public void Install_replaces_the_python_versions_wrappers()
    {
        using var run = new InstallRun();
        Directory.CreateDirectory(Path.GetDirectoryName(run.Profile("PowerShell"))!);
        File.WriteAllText(run.Profile("PowerShell"), "# top\r\n\r\n" + PythonBlock + "# bottom\r\n");
        run.Places.AutoRun = "echo hi & " + PythonAutoRun;

        Assert.Equal(0, run.Exec("install-shell", "all"));
        var text = File.ReadAllText(run.Profile("PowerShell"));
        Assert.DoesNotContain("CmdletBinding", text);
        Assert.Single(text.Split(ShellInstall.Begin)[1..]);
        Assert.StartsWith("# top\r\n\r\n# >>> root", text);
        Assert.EndsWith("# <<< root shell wrapper <<<\r\n# bottom\r\n", text);
        Assert.Equal($"echo hi & doskey root=\"{run.CmdFile}\" $*", run.Places.AutoRun);
    }

    [Fact]
    public void Install_cmd_writes_root_cmd_beside_the_exe_and_the_macro()
    {
        using var run = new InstallRun();
        Assert.Equal(0, run.Exec("install-shell", "cmd"));
        Assert.Equal(ShellInstall.CmdWrapper("root.exe"), File.ReadAllText(run.CmdFile));
        Assert.Equal($"doskey root=\"{run.CmdFile}\" $*", run.Places.AutoRun);
        Assert.False(Directory.Exists(Path.Join(run.Places.Documents, "PowerShell")));
    }

    [Fact]
    public void Install_cmd_leaves_someone_elses_root_cmd_alone()
    {
        using var run = new InstallRun();
        File.WriteAllText(run.CmdFile, "@echo mine");
        Assert.Equal(1, run.Exec("install-shell", "cmd"));
        Assert.Equal("@echo mine", File.ReadAllText(run.CmdFile));
        Assert.Null(run.Places.AutoRun);
        Assert.Contains("isn't one install-shell wrote", run.Err.ToString());
    }

    [Fact]
    public void Uninstall_all_puts_everything_back()
    {
        using var run = new InstallRun();
        Directory.CreateDirectory(Path.GetDirectoryName(run.Profile("PowerShell"))!);
        File.WriteAllText(run.Profile("PowerShell"), "# mine\r\n");
        run.Places.AutoRun = "echo hi";
        run.Exec("install-shell", "all");

        Assert.Equal(0, run.Exec("uninstall-shell", "all"));
        Assert.Equal("# mine\r\n", File.ReadAllText(run.Profile("PowerShell")));
        Assert.Equal("", File.ReadAllText(run.Profile("WindowsPowerShell")));
        Assert.Equal("echo hi", run.Places.AutoRun);
        Assert.False(File.Exists(run.CmdFile));
    }

    [Fact]
    public void Uninstall_cmd_deletes_autorun_when_root_was_all_it_ran()
    {
        using var run = new InstallRun();
        run.Exec("install-shell", "cmd");
        Assert.Equal(0, run.Exec("uninstall-shell", "cmd"));
        Assert.Null(run.Places.AutoRun);
    }

    [Fact]
    public void Uninstall_cmd_takes_out_the_python_versions_macro_and_root_cmd()
    {
        using var run = new InstallRun();
        var pyBin = run.Tmp.Dir(".root", "bin");
        var pyCmd = Path.Join(pyBin, "root.cmd");
        File.WriteAllText(pyCmd, "@echo off\r\nREM root wrapper for cmd.exe.\r\n");
        run.Places.AutoRun = $"(doskey root=\"{pyCmd}\" $*) ::root-doskey::";

        Assert.Equal(0, run.Exec("uninstall-shell", "cmd"));
        Assert.Null(run.Places.AutoRun);
        Assert.False(File.Exists(pyCmd));
        Assert.False(Directory.Exists(pyBin));
    }

    [Fact]
    public void Uninstall_powershell_sweeps_every_profile_and_reports_other_root_functions()
    {
        using var run = new InstallRun();
        var allHosts = Path.Join(run.Places.Documents, "WindowsPowerShell", "profile.ps1");
        Directory.CreateDirectory(Path.GetDirectoryName(allHosts)!);
        File.WriteAllText(allHosts, PythonBlock + "function root { 'my own' }\r\n");

        Assert.Equal(0, run.Exec("uninstall-shell", "powershell"));
        Assert.Equal("function root { 'my own' }\r\n", File.ReadAllText(allHosts));
        var output = run.Out.ToString();
        Assert.Contains(allHosts, output);
        Assert.Contains("line 1 still defines a root function", output);
    }

    [Fact]
    public void Uninstall_with_nothing_installed_says_so()
    {
        using var run = new InstallRun();
        Assert.Equal(0, run.Exec("uninstall-shell", "all"));
        Assert.Contains("nothing to do", run.Out.ToString());
    }

    [Fact]
    public void An_unknown_shell_is_a_usage_error()
    {
        using var run = new InstallRun();
        Assert.Equal(2, run.Exec("install-shell", "bash"));
        Assert.Contains("unknown shell 'bash'", run.Err.ToString());
        Assert.Equal(2, run.Exec("install-shell"));
    }
}
