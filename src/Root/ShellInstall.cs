using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Root;

/// <summary>Where install-shell writes, outside root's own files. Tests supply their own.</summary>
internal interface IShellPlaces
{
    /// <summary>The Documents folder: both PowerShell editions keep their profiles under it.</summary>
    string Documents { get; }

    /// <summary>The installed PowerShell editions, as their profile folder names under
    /// Documents: "PowerShell" (7) and "WindowsPowerShell" (5.1).</summary>
    IReadOnlyList<string> PowerShellEditions { get; }

    /// <summary>cmd's AutoRun (HKCU\Software\Microsoft\Command Processor), or null.</summary>
    string? ReadAutoRun();

    /// <summary>Sets AutoRun, or deletes it when <paramref name="value"/> is null.</summary>
    void WriteAutoRun(string? value);
}

/// <summary>The real places: this user's Documents folder and registry.</summary>
internal sealed class RealShellPlaces : IShellPlaces
{
    private const string CommandProcessor = @"Software\Microsoft\Command Processor";

    // MyDocuments follows a Documents folder moved into OneDrive, as PowerShell's $PROFILE does.
    public string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public IReadOnlyList<string> PowerShellEditions
    {
        get
        {
            var editions = new List<string>();
            if (OnPath("pwsh.exe") || Directory.Exists(Path.Join(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell")))
                editions.Add("PowerShell");
            if (File.Exists(Path.Join(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")))
                editions.Add("WindowsPowerShell");
            return editions;
        }
    }

    private static bool OnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(dir => File.Exists(Path.Join(dir, exe)));

    public string? ReadAutoRun()
    {
        using var key = Registry.CurrentUser.OpenSubKey(CommandProcessor);
        return key?.GetValue("AutoRun", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    public void WriteAutoRun(string? value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(CommandProcessor);
        if (value is null)
        {
            key.DeleteValue("AutoRun", throwOnMissingValue: false);
            return;
        }
        // Keep an expandable value expandable.
        var kind = key.GetValue("AutoRun") is null ? RegistryValueKind.String : key.GetValueKind("AutoRun");
        key.SetValue("AutoRun", value, kind == RegistryValueKind.ExpandString ? kind : RegistryValueKind.String);
    }
}

/// <summary>
/// <c>install-shell</c> and <c>uninstall-shell</c>: the wrappers that let <c>root</c> change
/// the shell's folder. root.exe prints the chosen folder; the wrapper goes there.
/// </summary>
/// <remarks>
/// PowerShell: a function in the console profile of each installed edition (5.1 and 7),
/// between the Python version's markers, so installing replaces its block in place.
/// cmd: a root.cmd beside root.exe, and a doskey macro for it in cmd's AutoRun.
/// The Python version wrote that macro as <c>(doskey root=... $*) ::root-doskey::</c>, which
/// cmd rejects as a syntax error; that form is recognised and replaced.
/// </remarks>
internal static partial class ShellInstall
{
    public const string Begin = "# >>> root shell wrapper >>>";
    public const string End = "# <<< root shell wrapper <<<";

    private static readonly string[] ProfileNames =
    [
        "profile.ps1",
        "Microsoft.PowerShell_profile.ps1",
        "Microsoft.VSCode_profile.ps1",
        "Microsoft.PowerShellISE_profile.ps1",
    ];

    public const string Shells = "powershell, cmd or all";

    // ---- the wrappers ----

    /// <summary>
    /// The PowerShell function. Pure ASCII, because Windows PowerShell 5.1 reads a profile
    /// with no BOM in the ANSI code page.
    /// </summary>
    public static string PowerShellWrapper(string exe) => $$"""
        # `root` opens the folder picker and goes to the folder you choose.
        # Written by `root install-shell`; `root uninstall-shell` takes it out.
        function global:root {
            $exe = {{PsLiteral(exe)}}
            # root.exe prints the folder as UTF-8: read it as that, whatever the code page.
            $encoding = [Console]::OutputEncoding
            try {
                [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
                if ($args.Count -gt 0) { & $exe @args; return }
                $target = & $exe
            } finally {
                [Console]::OutputEncoding = $encoding
            }
            if ($LASTEXITCODE -eq 0 -and $target) { Set-Location -LiteralPath $target }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>A PowerShell expression for <paramref name="s"/> that is pure ASCII.</summary>
    public static string PsLiteral(string s)
    {
        var parts = new List<string>();
        var run = new StringBuilder();
        foreach (var ch in s)
        {
            if (ch is >= ' ' and < '\x7f')
            {
                run.Append(ch == '\'' ? "''" : ch.ToString());
                continue;
            }
            if (run.Length > 0)
                parts.Add($"'{run}'");
            run.Clear();
            parts.Add($"[char]0x{(int)ch:X4}");
        }
        if (run.Length > 0 || parts.Count == 0)
            parts.Add($"'{run}'");
        return parts.Count == 1 ? parts[0] : "(" + string.Join(" + ", parts) + ")";
    }

    private const string CmdMark = "rem Written by `root install-shell cmd`";

    /// <summary>
    /// root.cmd, which sits beside root.exe and finds it with %~dp0, so the batch file
    /// itself is pure ASCII whatever the folder is called.
    /// </summary>
    public static string CmdWrapper(string exeName)
    {
        var exe = exeName.Replace("%", "%%");
        return $$"""
            @echo off
            rem `root` opens the folder picker and goes to the folder you choose.
            {{CmdMark}}; `root uninstall-shell cmd` takes it out.
            if not "%~1"=="" (
                "%~dp0{{exe}}" %*
                exit /b
            )
            rem root.exe prints the folder as UTF-8: read it in code page 65001, then put
            rem the console's own code page back.
            for /f "tokens=2 delims=:." %%c in ('chcp') do set "_root_cp=%%c"
            chcp 65001 >nul
            set "_root_dir="
            for /f "usebackq delims=" %%d in (`"%~dp0{{exe}}"`) do set "_root_dir=%%d"
            chcp %_root_cp% >nul
            set "_root_cp="
            if defined _root_dir cd /d "%_root_dir%"
            set "_root_dir="

            """.ReplaceLineEndings("\r\n");
    }

    /// <summary>The doskey command that makes <c>root</c> run <paramref name="cmdFile"/>.</summary>
    public static string DoskeyCommand(string cmdFile) => $"doskey root=\"{cmdFile.Replace("$", "$$")}\" $*";

    // ---- profile text ----

    /// <summary>A profile's text (with \n line ends) and how to write it back as it was.</summary>
    public sealed record ProfileText(string Text, Encoding Encoding, string NewLine);

    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>
    /// Reads a profile, going by its BOM: 5.1 writes UTF-16 by default and editors may add a
    /// UTF-8 BOM. A missing file is empty. Throws InvalidDataException for text in some
    /// other encoding, rather than guess and spoil it.
    /// </summary>
    public static ProfileText ReadProfile(string path)
    {
        if (!File.Exists(path))
            return new ProfileText("", PathUtil.Utf8NoBom, "\r\n");
        var bytes = File.ReadAllBytes(path);
        Encoding enc;
        int skip;
        if (bytes is [0xFF, 0xFE, ..])
            (enc, skip) = (new UnicodeEncoding(false, true, true), 2);
        else if (bytes is [0xFE, 0xFF, ..])
            (enc, skip) = (new UnicodeEncoding(true, true, true), 2);
        else if (bytes is [0xEF, 0xBB, 0xBF, ..])
            (enc, skip) = (new UTF8Encoding(true, true), 3);
        else
            (enc, skip) = (StrictUtf8, 0);
        string text;
        try
        {
            text = enc.GetString(bytes, skip, bytes.Length - skip);
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("it isn't UTF-8 or UTF-16 text");
        }
        var newLine = text.Contains("\r\n") || !text.Contains('\n') ? "\r\n" : "\n";
        return new ProfileText(text.Replace("\r\n", "\n"), enc, newLine);
    }

    /// <summary>Writes <paramref name="text"/> (with \n line ends) the way <paramref name="like"/> was.</summary>
    public static void WriteProfile(string path, ProfileText like, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var body = like.Encoding.GetBytes(text.Replace("\n", like.NewLine));
        // In place, not via a temporary file, so a profile that's a link stays a link.
        File.WriteAllBytes(path, [.. like.Encoding.GetPreamble(), .. body]);
    }

    [GeneratedRegex(@"# >>> root shell wrapper >>>.*?# <<< root shell wrapper <<<\n?", RegexOptions.Singleline)]
    private static partial Regex MarkedBlock();

    [GeneratedRegex(@"^[ \t]*function[ \t]+(global:)?root\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex RootFunction();

    /// <summary>Puts <paramref name="snippet"/> between the markers: in place of the block
    /// already there, or at the end after a blank line.</summary>
    public static string InsertBlock(string content, string snippet)
    {
        var block = $"{Begin}\n{snippet.TrimEnd()}\n{End}\n";
        var m = MarkedBlock().Match(content);
        if (m.Success)
            return content[..m.Index] + block + content[(m.Index + m.Length)..];
        if (content.Length > 0 && !content.EndsWith('\n'))
            content += "\n";
        if (content.Length > 0)
            content += "\n";
        return content + block;
    }

    /// <summary>Takes out every marked block, and the blank line install put before it.</summary>
    public static (string Text, bool Found) RemoveBlock(string content)
    {
        if (!MarkedBlock().IsMatch(content))
            return (content, false);
        var text = MarkedBlock().Replace(content, "");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        if (text.EndsWith("\n\n", StringComparison.Ordinal))
            text = text.TrimEnd('\n') + "\n";
        return (text.Trim().Length == 0 ? "" : text, true);
    }

    // ---- AutoRun text ----

    [GeneratedRegex(@"\(doskey root=""[^""]*"" \$\*\)\s*::root-doskey::|doskey root=""[^""]*"" \$\*")]
    private static partial Regex DoskeyBlock();

    /// <summary>Puts <paramref name="command"/> into AutoRun after whatever else it runs,
    /// taking out any earlier root macro (this version's or the Python version's).</summary>
    public static string MergeAutoRun(string? existing, string command)
    {
        var (rest, _, _) = UnmergeAutoRun(existing);
        return rest.Length == 0 ? command : $"{rest} & {command}";
    }

    /// <summary>
    /// AutoRun without root's macro: the rest (empty if nothing's left), whether one was
    /// there, and the root.cmd it pointed at.
    /// </summary>
    public static (string Others, bool Found, string? CmdFile) UnmergeAutoRun(string? existing)
    {
        if (string.IsNullOrEmpty(existing))
            return ("", false, null);
        var m = DoskeyBlock().Match(existing);
        if (!m.Success)
            return (TidyAmpersands(existing), false, null);
        var file = Regex.Match(m.Value, @"doskey root=""([^""]*)""").Groups[1].Value.Replace("$$", "$");
        return (TidyAmpersands(DoskeyBlock().Replace(existing, "")), true, file);
    }

    /// <summary>Joins what's left with single " &amp; " and drops any at either end.</summary>
    private static string TidyAmpersands(string commands)
    {
        var text = Regex.Replace(commands, @"\s*&\s*(&\s*)+", " & ").Trim();
        return Regex.Replace(text, @"^&\s*|\s*&$", "").Trim();
    }

    // ---- install and uninstall ----

    public static int Install(string shell, CliContext ctx, IShellPlaces places, string exe)
    {
        var lines = new List<string>();
        var ok = shell switch
        {
            "powershell" or "pwsh" or "auto" => InstallPowerShell(places, exe, lines),
            "cmd" => InstallCmd(places, exe, lines),
            "all" => InstallPowerShell(places, exe, lines) & InstallCmd(places, exe, lines.Also("")),
            _ => throw new ArgumentException(shell),
        };
        foreach (var line in lines)
            (ok ? ctx.Out : ctx.Err).WriteLine(line);
        return ok ? 0 : 1;
    }

    public static int Uninstall(string shell, CliContext ctx, IShellPlaces places)
    {
        var lines = new List<string>();
        var ok = shell switch
        {
            "powershell" or "pwsh" or "auto" => UninstallPowerShell(places, lines),
            "cmd" => UninstallCmd(places, lines),
            "all" => UninstallPowerShell(places, lines) & UninstallCmd(places, lines.Also("")),
            _ => throw new ArgumentException(shell),
        };
        foreach (var line in lines)
            (ok ? ctx.Out : ctx.Err).WriteLine(line);
        return ok ? 0 : 1;
    }

    private static List<string> Also(this List<string> lines, string line)
    {
        lines.Add(line);
        return lines;
    }

    public static bool InstallPowerShell(IShellPlaces places, string exe, List<string> lines)
    {
        var editions = places.PowerShellEditions;
        if (editions.Count == 0)
        {
            lines.Add("PowerShell isn't installed, so there's nowhere to put the wrapper.");
            return false;
        }
        var snippet = PowerShellWrapper(exe);
        var done = new List<string>();
        var problems = new List<string>();
        foreach (var edition in editions)
        {
            var profile = Path.Join(places.Documents, edition, "Microsoft.PowerShell_profile.ps1");
            try
            {
                var text = ReadProfile(profile);
                WriteProfile(profile, text, InsertBlock(text.Text, snippet));
                done.Add(profile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems.Add($"Couldn't update {profile}: {e.Message}. Add the wrapper there by hand.");
            }
        }
        if (done.Count == 0)
        {
            lines.AddRange(problems);
            return false;
        }
        lines.Add("Wrapper installed into:");
        lines.AddRange(done.Select(p => "  " + p));
        lines.AddRange(problems);
        lines.Add($"It runs {exe}.");
        lines.Add("");
        lines.Add("Load it in this window:  . $PROFILE   (or open a new one)");
        lines.Add("If that's refused by the execution policy, run this once in that edition:");
        lines.Add("  Set-ExecutionPolicy -Scope CurrentUser RemoteSigned");
        return true;
    }

    public static bool UninstallPowerShell(IShellPlaces places, List<string> lines)
    {
        var folders = new[] { "PowerShell", "WindowsPowerShell" }
            .Select(e => Path.Join(places.Documents, e))
            .ToList();
        var removed = new List<string>();
        var notes = new List<string>();
        foreach (var path in folders.SelectMany(f => ProfileNames.Select(n => Path.Join(f, n))))
        {
            if (!File.Exists(path))
                continue;
            ProfileText text;
            try
            {
                text = ReadProfile(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                notes.Add($"Couldn't read {path}: {e.Message}. Check it by hand.");
                continue;
            }
            var (rest, found) = RemoveBlock(text.Text);
            if (found)
            {
                try
                {
                    WriteProfile(path, text, rest);
                    removed.Add(path);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    notes.Add($"Couldn't write {path}: {e.Message}. Take the wrapper out by hand.");
                    continue;
                }
            }
            var other = RootFunction().Match(rest);
            if (other.Success)
            {
                var line = rest[..other.Index].Count(c => c == '\n') + 1;
                notes.Add($"{path} line {line} still defines a root function that install-shell didn't write; left alone.");
            }
        }
        if (removed.Count == 0)
        {
            lines.Add("No root wrapper in any PowerShell profile; nothing to do.");
            lines.AddRange(notes);
            return true;
        }
        lines.Add("Removed the root wrapper from:");
        lines.AddRange(removed.Select(p => "  " + p));
        lines.AddRange(notes);
        lines.Add("Open a new PowerShell window (or run `Remove-Item Function:root` in this one) to finish.");
        return true;
    }

    public static bool InstallCmd(IShellPlaces places, string exe, List<string> lines)
    {
        var cmdFile = Path.Join(Path.GetDirectoryName(exe)!, "root.cmd");
        try
        {
            if (File.Exists(cmdFile) && !IsOurCmd(cmdFile))
            {
                lines.Add($"{cmdFile} is already there and isn't one install-shell wrote; left alone.");
                return false;
            }
            File.WriteAllText(cmdFile, CmdWrapper(Path.GetFileName(exe)), Encoding.ASCII);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lines.Add($"Couldn't write {cmdFile}: {e.Message}");
            lines.Add("root.cmd goes beside root.exe: put root.exe in a folder you can write to.");
            return false;
        }
        var command = DoskeyCommand(cmdFile);
        try
        {
            places.WriteAutoRun(MergeAutoRun(places.ReadAutoRun(), command));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            lines.Add($"Wrote {cmdFile}, but couldn't set cmd's AutoRun: {e.Message}");
            return false;
        }
        lines.Add($"Wrote {cmdFile}.");
        lines.Add($"cmd's AutoRun now runs:  {command}");
        lines.Add("");
        lines.Add("Open a new cmd window; `doskey /macros` should list root.");
        return true;
    }

    public static bool UninstallCmd(IShellPlaces places, List<string> lines)
    {
        string? cmdFile;
        try
        {
            var existing = places.ReadAutoRun();
            var (rest, found, file) = UnmergeAutoRun(existing);
            if (!found)
            {
                lines.Add("No root macro in cmd's AutoRun; nothing to do.");
                return true;
            }
            places.WriteAutoRun(rest.Length == 0 ? null : rest);
            lines.Add(rest.Length == 0
                ? "Removed cmd's AutoRun, which only set up root."
                : $"Took root out of cmd's AutoRun, which still runs:  {rest}");
            cmdFile = file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            lines.Add($"Couldn't update cmd's AutoRun: {e.Message}");
            return false;
        }
        if (cmdFile is not null && File.Exists(cmdFile) && IsOurCmd(cmdFile))
        {
            try
            {
                File.Delete(cmdFile);
                lines.Add($"Deleted {cmdFile}.");
                // The Python version kept its root.cmd in a folder of its own.
                var dir = Path.GetDirectoryName(cmdFile)!;
                if (Path.GetFileName(dir).Equals("bin", StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(Path.GetDirectoryName(dir))?.Equals(".root", StringComparison.OrdinalIgnoreCase) == true
                    && !Directory.EnumerateFileSystemEntries(dir).Any())
                    Directory.Delete(dir);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"Couldn't delete {cmdFile}: {e.Message}");
            }
        }
        lines.Add("Open a new cmd window for the change to take effect.");
        return true;
    }

    /// <summary>A root.cmd written by install-shell, this version's or the Python version's.</summary>
    private static bool IsOurCmd(string path)
    {
        var text = File.ReadAllText(path);
        return text.Contains(CmdMark, StringComparison.Ordinal)
            || text.Contains("REM root wrapper for cmd.exe.", StringComparison.Ordinal);
    }
}
