using Root;

namespace Root.Tests;

public class PathUtilTests
{
    [Fact]
    public void Resolve_gives_each_name_its_on_disk_case()
    {
        using var tmp = new TempDir();
        var dir = tmp.Dir("CamelCase", "Inner");
        Assert.Equal(dir, PathUtil.Resolve(dir.ToLowerInvariant()));
        Assert.Equal(dir, PathUtil.Resolve(dir.ToUpperInvariant() + @"\"));
    }

    [Fact]
    public void Resolve_keeps_a_part_that_does_not_exist_as_given()
    {
        using var tmp = new TempDir();
        tmp.Dir("Real");
        Assert.Equal(Path.Join(tmp.Root, "Real", "ghost", "Deeper"),
            PathUtil.Resolve(Path.Join(tmp.Root.ToLowerInvariant(), "real", "ghost", "Deeper")));
    }

    [Fact]
    public void Resolve_takes_relative_paths_from_the_base_folder()
    {
        using var tmp = new TempDir();
        var sub = tmp.Dir("sub");
        Assert.Equal(sub, PathUtil.Resolve("sub", tmp.Root));
        Assert.Equal(tmp.Root, PathUtil.Resolve(@"sub\..", tmp.Root));
        Assert.Equal(sub, PathUtil.Resolve(".", sub));
    }

    [Fact]
    public void Resolve_follows_a_junction()
    {
        using var tmp = new TempDir();
        var target = tmp.Dir("target");
        var link = Path.Join(tmp.Root, "link");
        Directory.CreateSymbolicLink(link, target); // needs elevation, which every process here has
        Assert.Equal(target, PathUtil.Resolve(link));
    }

    [Fact]
    public void Resolve_of_a_drive_root_keeps_its_separator()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory)!; // "C:\"
        Assert.Equal(root, PathUtil.Resolve(root.ToLowerInvariant()));
    }

    [Theory]
    [InlineData(@"C:\a\b", @"C:\a")]
    [InlineData(@"C:\a\b\", @"C:\a")]
    [InlineData(@"C:\a", @"C:\")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"\\server\share\x", @"\\server\share")]
    [InlineData(@"\\server\share", @"\\server\share")]
    public void Parent_stops_at_a_root(string path, string parent) => Assert.Equal(parent, PathUtil.Parent(path));

    [Theory]
    [InlineData(@"C:\a\Name", "Name")]
    [InlineData(@"C:\a\Name\", "Name")]
    [InlineData(@"C:\", "")]
    public void Name_is_empty_at_a_root(string path, string name) => Assert.Equal(name, PathUtil.Name(path));

    [Theory]
    [InlineData(@"C:\a\", @"C:\a")]
    [InlineData(@"C:\a//", @"C:\a")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData(@"C:\\", @"C:\")]
    public void TrimEnd_keeps_only_a_roots_separator(string path, string trimmed) =>
        Assert.Equal(trimmed, PathUtil.TrimEnd(path));

    [Fact]
    public void Same_ignores_case_and_trailing_separators() =>
        Assert.True(PathUtil.Same(@"C:\Users\X\", @"c:\users\x"));

    [Fact]
    public void ExpandUser_handles_both_separators()
    {
        Assert.Equal(PathUtil.Home, PathUtil.ExpandUser("~"));
        Assert.Equal(Path.Join(PathUtil.Home, "code"), PathUtil.ExpandUser("~/code"));
        Assert.Equal(Path.Join(PathUtil.Home, "code"), PathUtil.ExpandUser(@"~\code"));
        Assert.Equal("~x", PathUtil.ExpandUser("~x"));
    }

    [Fact]
    public void Atomic_write_replaces_the_whole_file_and_leaves_no_temp()
    {
        using var tmp = new TempDir();
        var file = tmp.File("data.txt", "old contents, longer than the new");
        PathUtil.WriteAllTextAtomic(file, "new é");
        Assert.Equal("new é", File.ReadAllText(file));
        Assert.False(File.Exists(file + ".tmp"));
        Assert.NotEqual(0xEF, File.ReadAllBytes(file)[0]); // no BOM, like Python writes
    }
}
