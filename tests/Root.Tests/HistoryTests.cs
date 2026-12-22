using System.Text.Json;
using Root;

namespace Root.Tests;

// Ported from the Python version's tests/test_history.py, plus file-sharing checks.
public class HistoryTests
{
    private static HistoryEntry Only(History h) => Assert.Single(h.Entries.Values);

    [Fact]
    public void Visit_creates_an_entry()
    {
        using var tmp = new TempDir();
        var h = new History();
        h.Visit(tmp.Root);
        Assert.Equal(1.0, Only(h).Freq);
        Assert.Equal(tmp.Root, Only(h).Path);
    }

    [Fact]
    public void Visit_increments_an_existing_entry_whatever_the_case()
    {
        using var tmp = new TempDir();
        var h = new History();
        h.Visit(tmp.Root);
        h.Visit(tmp.Root.ToUpperInvariant());
        h.Visit(tmp.Root + @"\");
        Assert.Equal(3.0, Only(h).Freq);
        Assert.Equal(tmp.Root, Only(h).Path); // stored as it is on disk
    }

    [Fact]
    public void Forget_removes_an_entry()
    {
        using var tmp = new TempDir();
        var h = new History();
        h.Visit(tmp.Root);
        Assert.True(h.Forget(tmp.Root.ToLowerInvariant()));
        Assert.Empty(h.Entries);
        Assert.False(h.Forget(tmp.Root));
    }

    [Fact]
    public void Round_trip_save_and_load()
    {
        using var tmp = new TempDir();
        var a = tmp.Dir("a");
        var b = tmp.Dir("b");
        var h = new History(tmp.Paths.HistoryFile);
        h.Visit(a);
        h.Visit(a);
        h.Visit(b);
        h.Save();

        var h2 = History.Load(tmp.Paths.HistoryFile);
        Assert.Equal(2, h2.Entries.Count);
        Assert.Equal(2.0, h2.Entries[a].Freq);
        Assert.Equal(1.0, h2.Entries[b].Freq);
    }

    [Fact]
    public void Ranked_leaves_out_folders_that_are_gone()
    {
        using var tmp = new TempDir();
        var real = tmp.Dir("real");
        var ghost = Path.Join(tmp.Root, "ghost");
        var h = new History();
        h.Visit(real);
        h.Entries[ghost] = new HistoryEntry(ghost, 99.0, History.UnixNow());
        var paths = h.Ranked().Select(r => r.Path).ToList();
        Assert.Contains(real, paths);
        Assert.DoesNotContain(ghost, paths);
    }

    [Fact]
    public void Frecency_prefers_recent()
    {
        using var tmp = new TempDir();
        var older = tmp.Dir("old");
        var newer = tmp.Dir("new");
        var now = History.UnixNow();
        var h = new History();
        h.Entries[older] = new HistoryEntry(older, 5.0, now - 10 * 86400);
        h.Entries[newer] = new HistoryEntry(newer, 2.0, now - 60);
        Assert.Equal(newer, h.Ranked()[0].Path);
    }

    [Theory]
    [InlineData(0, 4.0)]
    [InlineData(3599, 4.0)]
    [InlineData(3600, 2.0)]
    [InlineData(86400, 0.5)]
    [InlineData(7 * 86400, 0.25)]
    public void Frecency_weights_by_age(double age, double weight)
    {
        var e = new HistoryEntry("x", 3.0, 1000.0);
        Assert.Equal(Math.Log(4.0) * weight, History.Frecency(e, 1000.0 + age), 12);
    }

    [Fact]
    public void Ranked_respects_the_limit()
    {
        using var tmp = new TempDir();
        var h = new History();
        foreach (var name in new[] { "a", "b", "c" })
            h.Visit(tmp.Dir(name));
        Assert.Equal(2, h.Ranked(2).Count);
    }

    [Fact]
    public void Loads_a_file_the_python_version_wrote()
    {
        using var tmp = new TempDir();
        var dir = tmp.Dir("proj");
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.HistoryFile, $$"""
            {
              "entries": [
                {
                  "path": {{JsonSerializer.Serialize(dir)}},
                  "freq": 5.0,
                  "last_seen": 1791809607.940981
                }
              ],
              "launches": [
                {
                  "path": "C:\\tools\\tool.exe",
                  "freq": 2.0,
                  "last_seen": 1791809000.5
                }
              ]
            }
            """.Replace("\n", "\r\n"));
        var h = History.Load(tmp.Paths.HistoryFile);
        Assert.Equal(5.0, Only(h).Freq);
        Assert.Equal(1791809607.940981, Only(h).LastSeen);

        // Saving keeps the Python version's launch history as it was.
        h.Save();
        var h2 = History.Load(tmp.Paths.HistoryFile);
        var launch = Assert.Single(h2.Launches.Values);
        Assert.Equal(@"C:\tools\tool.exe", launch.Path);
        Assert.Equal(2.0, launch.Freq);
        Assert.Equal(1791809000.5, launch.LastSeen);
    }

    [Fact]
    public void Loads_the_old_format_without_launches()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.HistoryFile,
            $$"""{"entries": [{"path": {{JsonSerializer.Serialize(tmp.Root)}}, "freq": 2.0, "last_seen": 0.0}]}""");
        var h = History.Load(tmp.Paths.HistoryFile);
        Assert.Single(h.Entries);
        Assert.Empty(h.Launches);
    }

    [Fact]
    public void Odd_entries_are_skipped_or_defaulted()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.HistoryFile, """
            {"entries": [{"freq": 3}, {"path": "C:\\a"}, {"path": "C:\\b", "freq": "2.5", "last_seen": 7}, 42]}
            """);
        var h = History.Load(tmp.Paths.HistoryFile);
        Assert.Equal(2, h.Entries.Count);
        Assert.Equal(1.0, h.Entries[@"C:\a"].Freq);
        Assert.Equal(2.5, h.Entries[@"C:\b"].Freq);
        Assert.Equal(7.0, h.Entries[@"C:\b"].LastSeen);
    }

    [Fact]
    public void One_folder_spelt_in_two_cases_becomes_one_entry()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.HistoryFile, """
            {"entries": [{"path": "C:\\Work", "freq": 2, "last_seen": 10}, {"path": "c:\\work", "freq": 3, "last_seen": 20}]}
            """);
        var e = Only(History.Load(tmp.Paths.HistoryFile));
        Assert.Equal(5.0, e.Freq);
        Assert.Equal(20.0, e.LastSeen);
    }

    [Fact]
    public void An_unreadable_file_is_kept_as_bak_before_being_replaced()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(tmp.Paths.ConfigDir);
        File.WriteAllText(tmp.Paths.HistoryFile, "{ not json");
        var h = History.Load(tmp.Paths.HistoryFile);
        Assert.Empty(h.Entries);
        h.Visit(tmp.Root);
        h.Save();
        Assert.Equal("{ not json", File.ReadAllText(tmp.Paths.HistoryFile + ".bak"));
        Assert.Single(History.Load(tmp.Paths.HistoryFile).Entries);
    }

    [Fact]
    public void Pruning_keeps_the_most_frecent()
    {
        using var tmp = new TempDir();
        var h = new History(tmp.Paths.HistoryFile) { MaxEntries = 3 };
        var now = History.UnixNow();
        for (var i = 0; i < 5; i++)
        {
            var p = tmp.Dir($"d{i}");
            h.Entries[p] = new HistoryEntry(p, i + 1, now);
        }
        h.Save();

        using var doc = JsonDocument.Parse(File.ReadAllText(tmp.Paths.HistoryFile));
        var survivors = doc.RootElement.GetProperty("entries").EnumerateArray()
            .Select(e => Path.GetFileName(e.GetProperty("path").GetString()!)).ToList();
        Assert.Equal(3, survivors.Count);
        Assert.Contains("d4", survivors);
        Assert.Contains("d3", survivors);
        Assert.DoesNotContain("d0", survivors);
    }
}
