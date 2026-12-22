using Root;

namespace Root.Tests;

public class CliTests
{
    private sealed class Run(TempDir tmp, string? cwd = null)
    {
        public StringWriter Out { get; } = new();
        public StringWriter Err { get; } = new();

        public int Exec(params string[] args) => Cli.Run(args, new CliContext
        {
            Paths = tmp.Paths,
            Cwd = cwd ?? tmp.Root,
            Out = Out,
            Err = Err,
        });
    }

    [Fact]
    public void Add_bookmarks_the_current_folder_by_default()
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        Assert.Equal(0, run.Exec("add", "here"));
        Assert.Equal($"bookmarked: here -> {tmp.Root}\r\n", run.Out.ToString());
        Assert.Equal(tmp.Root, Bookmarks.Load(tmp.Paths.BookmarksFile).Get("here"));
    }

    [Fact]
    public void Add_takes_a_path_relative_to_the_current_folder()
    {
        using var tmp = new TempDir();
        var sub = tmp.Dir("Sub");
        Assert.Equal(0, new Run(tmp).Exec("add", "s", "sub"));
        Assert.Equal(sub, Bookmarks.Load(tmp.Paths.BookmarksFile).Get("s"));
    }

    [Fact]
    public void Add_refuses_something_that_is_not_a_folder()
    {
        using var tmp = new TempDir();
        tmp.File("file.txt");
        var run = new Run(tmp);
        Assert.Equal(1, run.Exec("add", "f", "file.txt"));
        Assert.StartsWith("root: not a folder:", run.Err.ToString());
        Assert.False(File.Exists(tmp.Paths.BookmarksFile));
    }

    [Fact]
    public void Rm_removes_and_reports_a_missing_bookmark()
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        run.Exec("add", "here");
        Assert.Equal(0, run.Exec("rm", "here"));
        Assert.Contains("removed bookmark: here", run.Out.ToString());
        Assert.Equal(1, run.Exec("rm", "here"));
        Assert.Contains("root: no such bookmark: here", run.Err.ToString());
    }

    [Fact]
    public void Ls_lines_up_names_and_says_when_there_are_none()
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        Assert.Equal(0, run.Exec("ls"));
        Assert.StartsWith("(no bookmarks yet", run.Out.ToString());

        var b = tmp.Dir("b");
        run = new Run(tmp);
        run.Exec("add", "a", tmp.Root);
        run.Exec("add", "longer", b);
        var listed = new Run(tmp);
        listed.Exec("ls");
        Assert.Equal($"a       {tmp.Root}\r\nlonger  {b}\r\n", listed.Out.ToString());
    }

    [Fact]
    public void Recent_lists_by_frecency_with_scores()
    {
        using var tmp = new TempDir();
        var a = tmp.Dir("a");
        var b = tmp.Dir("b");
        var h = new History(tmp.Paths.HistoryFile);
        h.Visit(a);
        h.Visit(b);
        h.Visit(b);
        h.Save();

        var run = new Run(tmp);
        Assert.Equal(0, run.Exec("recent"));
        var lines = run.Out.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal($"  4.39  {b}", lines[0]); // 4 * ln(3), visited within the hour
        Assert.Equal($"  2.77  {a}", lines[1]); // 4 * ln(2)
    }

    [Fact]
    public void Recent_says_when_there_is_nothing_yet()
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        Assert.Equal(0, run.Exec("recent"));
        Assert.StartsWith("(no recent folders yet", run.Out.ToString());
    }

    [Fact]
    public void Forget_drops_the_current_folder_by_default()
    {
        using var tmp = new TempDir();
        var h = new History(tmp.Paths.HistoryFile);
        h.Visit(tmp.Root);
        h.Save();

        var run = new Run(tmp, cwd: tmp.Root.ToLowerInvariant());
        Assert.Equal(0, run.Exec("forget"));
        Assert.Equal($"forgot: {tmp.Root}\r\n", run.Out.ToString());
        Assert.Empty(History.Load(tmp.Paths.HistoryFile).Entries);
        Assert.Equal(1, run.Exec("forget"));
        Assert.Contains("root: not in history:", run.Err.ToString());
    }

    [Fact]
    public void Config_writes_the_default_file_and_shows_where_things_are()
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        Assert.Equal(0, run.Exec("config"));
        Assert.True(File.Exists(tmp.Paths.ConfigFile));
        Assert.Equal(
            $"config:    {tmp.Paths.ConfigFile}\r\nbookmarks: {tmp.Paths.BookmarksFile}\r\nhistory:   {tmp.Paths.HistoryFile}\r\n",
            run.Out.ToString());
    }

    [Fact]
    public void A_broken_config_is_one_line_and_exit_1()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.ConfigFile, "max_results = lots\n");
        var run = new Run(tmp);
        Assert.Equal(1, run.Exec("config"));
        Assert.StartsWith($"root: {tmp.Paths.ConfigFile}, line 1:", run.Err.ToString());
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("--frobnicate")]
    [InlineData("add")]
    [InlineData("add", "a", "b", "c")]
    [InlineData("rm")]
    [InlineData("ls", "extra")]
    [InlineData("forget", "a", "b")]
    public void A_wrong_command_line_is_exit_2(params string[] args)
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        Assert.Equal(2, run.Exec(args));
        Assert.StartsWith("root: ", run.Err.ToString());
        Assert.Contains("root --help", run.Err.ToString());
        Assert.False(Directory.EnumerateFileSystemEntries(tmp.Paths.ConfigDir).Any());
    }

    [Fact]
    public void Help_and_version()
    {
        using var tmp = new TempDir();
        var run = new Run(tmp);
        Assert.Equal(0, run.Exec("--help"));
        Assert.Contains("add NAME [PATH]", run.Out.ToString());
        run = new Run(tmp);
        Assert.Equal(0, run.Exec("--version"));
        Assert.Equal($"root {Cli.Version}\r\n", run.Out.ToString());
    }
}
