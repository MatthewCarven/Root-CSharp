using System.Globalization;

namespace Root;

/// <summary>Everything a command touches from outside, so tests can supply their own.</summary>
internal sealed class CliContext
{
    public required RootPaths Paths { get; init; }

    /// <summary>The folder root was started in.</summary>
    public required string Cwd { get; init; }

    public required TextWriter Out { get; init; }
    public required TextWriter Err { get; init; }

    /// <summary>Where install-shell writes; the real profiles and registry when null.</summary>
    public IShellPlaces? ShellPlaces { get; init; }

    /// <summary>The root.exe the wrappers run; this program when null.</summary>
    public string? ExePath { get; init; }
}

/// <summary>
/// The command line. With no command, root opens the folder picker and prints the folder
/// chosen, for the shell wrapper to go to. The commands work without it:
/// <code>
/// root add NAME [PATH]   bookmark PATH (default: this folder)
/// root rm NAME           remove a bookmark
/// root ls                list bookmarks
/// root recent            list folders by frecency
/// root forget [PATH]     drop a folder from history (default: this folder)
/// root config            show where root keeps its files
/// root install-shell SHELL     put the wrapper into PowerShell or cmd
/// root uninstall-shell SHELL   take it out again
/// root --version
/// </code>
/// Exit codes: 0 done, 1 failed, 2 the command line was wrong, 130 the picker was quit.
/// </summary>
internal static class Cli
{
    public const string Version = "0.2.0";

    public const string Usage = """
        usage: root [command]

        Jump to the folder you want, fast. With no command, root opens the picker.

        commands:
          add NAME [PATH]          bookmark PATH (default: this folder) as NAME
          rm NAME                  remove a bookmark
          ls                       list bookmarks
          recent                   list folders by frecency
          forget [PATH]            drop PATH (default: this folder) from history
          config                   show where root keeps its files
          install-shell SHELL      set up `root` in powershell, cmd or all, so it
                                   changes the shell's folder
          uninstall-shell SHELL    take that out again
          --version                show the version

        In the picker: type to search; Up/Down to move; Enter to go; Right/Left to
        browse into and out of folders; Tab for the files pane, where Enter opens a
        file; Ctrl+B bookmark; Ctrl+D remove a bookmark or recent folder; Ctrl+L redraw;
        Esc to quit. With the mouse: click to highlight, double-click to go (or open a
        file), and the wheel scrolls.

        Colours: theme = "dark", "light", "mono" or "high contrast" in config.toml, and
        a [colors] table there for single parts (see `root config` for where it is).

        """;

    private sealed class UsageError(string message) : Exception(message);

    public static int Run(string[] args, CliContext ctx)
    {
        try
        {
            return Dispatch(args, ctx);
        }
        catch (UsageError e)
        {
            ctx.Err.WriteLine($"root: {e.Message}");
            ctx.Err.WriteLine("Run `root --help` for the list of commands.");
            return 2;
        }
        catch (RootException e)
        {
            ctx.Err.WriteLine($"root: {e.Message}");
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ctx.Err.WriteLine($"root: {e.Message}");
            return 1;
        }
    }

    private static int Dispatch(string[] args, CliContext ctx)
    {
        if (args.Length == 0)
            return Pick(ctx);

        var command = args[0];
        var rest = args[1..];
        switch (command)
        {
            case "-h" or "--help" or "help":
                Arguments(command, rest, 0, 0);
                ctx.Out.Write(Usage);
                return 0;
            case "--version" or "-V":
                Arguments(command, rest, 0, 0);
                ctx.Out.WriteLine($"root {Version}");
                return 0;
            case "add":
                Arguments(command, rest, 1, 2, "NAME [PATH]");
                return Add(ctx, rest[0], rest.Length > 1 ? rest[1] : null);
            case "rm":
                Arguments(command, rest, 1, 1, "NAME");
                return Remove(ctx, rest[0]);
            case "ls":
                Arguments(command, rest, 0, 0);
                return List(ctx);
            case "recent":
                Arguments(command, rest, 0, 0);
                return Recent(ctx);
            case "forget":
                Arguments(command, rest, 0, 1, "[PATH]");
                return Forget(ctx, rest.Length > 0 ? rest[0] : null);
            case "config":
                Arguments(command, rest, 0, 0);
                return ShowConfig(ctx);
            case "install-shell" or "uninstall-shell":
            {
                Arguments(command, rest, 1, 1, "powershell|cmd|all");
                var shell = rest[0].ToLowerInvariant();
                if (shell is not ("powershell" or "pwsh" or "cmd" or "all" or "auto"))
                    throw new UsageError($"unknown shell '{rest[0]}': try {ShellInstall.Shells}");
                var places = ctx.ShellPlaces ?? new RealShellPlaces();
                return command == "install-shell"
                    ? ShellInstall.Install(shell, ctx, places, ctx.ExePath ?? Environment.ProcessPath!)
                    : ShellInstall.Uninstall(shell, ctx, places);
            }
            default:
                throw new UsageError(command.StartsWith('-')
                    ? $"unknown option '{command}'"
                    : $"unknown command '{command}'");
        }
    }

    private static void Arguments(string command, string[] rest, int min, int max, string shape = "")
    {
        if (rest.Length < min || rest.Length > max)
            throw new UsageError(max == 0
                ? $"{command} takes no arguments"
                : $"usage: root {command} {shape}");
    }

    private static int Add(CliContext ctx, string name, string? path)
    {
        var bookmarks = Bookmarks.Load(ctx.Paths.BookmarksFile);
        var target = PathUtil.Resolve(path ?? ctx.Cwd, ctx.Cwd);
        if (!Directory.Exists(target))
        {
            ctx.Err.WriteLine($"root: not a folder: {target}");
            return 1;
        }
        bookmarks.Add(name, target);
        bookmarks.Save();
        ctx.Out.WriteLine($"bookmarked: {name} -> {target}");
        return 0;
    }

    private static int Remove(CliContext ctx, string name)
    {
        var bookmarks = Bookmarks.Load(ctx.Paths.BookmarksFile);
        if (!bookmarks.Remove(name))
        {
            ctx.Err.WriteLine($"root: no such bookmark: {name}");
            return 1;
        }
        bookmarks.Save();
        ctx.Out.WriteLine($"removed bookmark: {name}");
        return 0;
    }

    private static int List(CliContext ctx)
    {
        var items = Bookmarks.Load(ctx.Paths.BookmarksFile).Items();
        if (items.Count == 0)
        {
            ctx.Out.WriteLine("(no bookmarks yet: `root add NAME` bookmarks the folder you're in)");
            return 0;
        }
        var width = items.Max(i => i.Name.Length);
        foreach (var (name, path) in items)
            ctx.Out.WriteLine($"{name.PadRight(width)}  {path}");
        return 0;
    }

    private static int Recent(CliContext ctx)
    {
        var ranked = History.Load(ctx.Paths.HistoryFile).Ranked(50);
        if (ranked.Count == 0)
        {
            ctx.Out.WriteLine("(no recent folders yet: folders you go to with root show up here)");
            return 0;
        }
        foreach (var (path, score) in ranked)
            ctx.Out.WriteLine($"{score.ToString("F2", CultureInfo.InvariantCulture),6}  {path}");
        return 0;
    }

    private static int Forget(CliContext ctx, string? path)
    {
        var history = History.Load(ctx.Paths.HistoryFile);
        var target = PathUtil.Resolve(path ?? ctx.Cwd, ctx.Cwd);
        if (!history.Forget(target))
        {
            ctx.Err.WriteLine($"root: not in history: {target}");
            return 1;
        }
        history.Save();
        ctx.Out.WriteLine($"forgot: {target}");
        return 0;
    }

    /// <summary>
    /// The picker. The chosen folder goes to stdout, where the shell wrapper reads it (as
    /// UTF-8 when redirected); the picker itself draws on the console directly.
    /// </summary>
    private static int Pick(CliContext ctx)
    {
        var config = Config.Load(ctx.Paths);
        var bookmarks = Bookmarks.Load(ctx.Paths.BookmarksFile);
        var history = History.Load(ctx.Paths.HistoryFile);
        var start = Directory.Exists(ctx.Cwd) ? PathUtil.Resolve(ctx.Cwd) : PathUtil.Home;
        var theme = Theme.For(config, Environment.GetEnvironmentVariable("NO_COLOR"));
        var picker = new Picker(config, bookmarks, history, start, Launcher.Open, theme);
        using (var term = Terminal.Open())
        {
            while (!picker.Done)
            {
                var (w, h) = term.Size();
                var canvas = new Canvas(w, h);
                picker.Render(canvas);
                term.Present(canvas, picker.Cursor);
                var inputs = term.ReadInput(out var redraw);
                if (redraw)
                    term.Invalidate();
                foreach (var input in inputs)
                {
                    if (input.Mouse is { } mouse)
                    {
                        picker.Handle(mouse);
                    }
                    else if (input.Key.IsCtrl('l'))
                    {
                        term.Invalidate();
                        continue;
                    }
                    else
                    {
                        picker.Handle(input.Key);
                    }
                    if (picker.Done)
                        break;
                }
            }
        }
        if (picker.Warning is not null)
            ctx.Err.WriteLine($"root: {picker.Warning}");
        if (picker.Chosen is null)
            return 130;
        ctx.Out.WriteLine(picker.Chosen);
        return 0;
    }

    private static int ShowConfig(CliContext ctx)
    {
        Config.Load(ctx.Paths); // writes the default file if there isn't one, so there's one to open
        ctx.Out.WriteLine($"config:    {ctx.Paths.ConfigFile}");
        ctx.Out.WriteLine($"bookmarks: {ctx.Paths.BookmarksFile}");
        ctx.Out.WriteLine($"history:   {ctx.Paths.HistoryFile}");
        return 0;
    }
}
