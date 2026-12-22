using Root;

namespace Root.Tests;

public class MiniTomlTests
{
    [Fact]
    public void Reads_the_python_versions_config_file()
    {
        // The shape config.toml has on Matthew's machine, line endings and all.
        var text = string.Join("\r\n",
            "# root config file",
            "",
            "# Directories that get glob-expanded one level deep.",
            "search_roots = [\"~/Desktop/-=Projects=-/*\"]",
            "max_results = 50",
            "recent_limit = 10",
            "show_hidden = false",
            "preview_delay_ms = 333",
            "gitignored = \"dim\"",
            "");
        var t = MiniToml.Parse(text);
        Assert.Equal(new List<object> { "~/Desktop/-=Projects=-/*" }, t["search_roots"]);
        Assert.Equal(50L, t["max_results"]);
        Assert.Equal(false, t["show_hidden"]);
        Assert.Equal("dim", t["gitignored"]);
    }

    [Fact]
    public void Reads_the_python_versions_bookmarks_file()
    {
        // tomli_w's output: a quoted key, backslashes escaped, LF line ends.
        var t = MiniToml.Parse("[bookmarks]\n\"-=Projects=-\" = \"C:\\\\Users\\\\me\\\\Desktop\\\\-=Projects=-\"\n");
        var table = Assert.IsType<Dictionary<string, object>>(t["bookmarks"]);
        Assert.Equal(@"C:\Users\me\Desktop\-=Projects=-", table["-=Projects=-"]);
    }

    [Fact]
    public void Strings_escapes_and_literal_strings()
    {
        var t = MiniToml.Parse("""
            a = "tab\there \"quoted\" \u00e9 \U0001F600"
            b = 'C:\no\escapes\here'
            'literal key' = "x"
            "" = "empty key"
            """);
        Assert.Equal("tab\there \"quoted\" é 😀", t["a"]);
        Assert.Equal(@"C:\no\escapes\here", t["b"]);
        Assert.Equal("x", t["literal key"]);
        Assert.Equal("empty key", t[""]);
    }

    [Fact]
    public void Numbers_booleans_and_arrays()
    {
        var t = MiniToml.Parse("""
            n = 1_000
            neg = -5
            hex = 0xFF
            real = 2.5
            exp = 1e3
            yes = true
            list = [
              "a",   # a comment inside
              'b',
            ]
            nested = [[1, 2], []]
            """);
        Assert.Equal(1000L, t["n"]);
        Assert.Equal(-5L, t["neg"]);
        Assert.Equal(255L, t["hex"]);
        Assert.Equal(2.5, t["real"]);
        Assert.Equal(1000.0, t["exp"]);
        Assert.Equal(true, t["yes"]);
        Assert.Equal(new List<object> { "a", "b" }, t["list"]);
        var nested = Assert.IsType<List<object>>(t["nested"]);
        Assert.Equal(new List<object> { 1L, 2L }, nested[0]);
        Assert.Empty(Assert.IsType<List<object>>(nested[1]));
    }

    [Fact]
    public void Tables_hold_their_own_keys()
    {
        var t = MiniToml.Parse("top = 1\n[one]\na = 1\n[ \"two words\" ]  # comment\na = 2\n");
        Assert.Equal(1L, t["top"]);
        Assert.Equal(1L, ((Dictionary<string, object>)t["one"])["a"]);
        Assert.Equal(2L, ((Dictionary<string, object>)t["two words"])["a"]);
    }

    [Theory]
    [InlineData("a = \"C:\\Users\\x\"", 1, "bad '\\U' escape (a Windows path")] // the classic mistake
    [InlineData("a = \"C:\\code\"", 1, "unknown escape '\\c' (a Windows path")]
    [InlineData("\na = \"unclosed", 2, "unclosed string")]
    [InlineData("a.b = 1", 1, "dotted keys")]
    [InlineData("a = {b = 1}", 1, "inline tables")]
    [InlineData("a = 1\na = 2", 2, "set twice")]
    [InlineData("a = 1979-05-27", 1, "dates")]
    [InlineData("a = \"\"\"x\"\"\"", 1, "multi-line")]
    [InlineData("[[x]]", 1, "arrays of tables")]
    [InlineData("a = bare", 1, "strings need quotes")]
    [InlineData("a = 1 2", 1, "after the value")]
    [InlineData("a = [1, 2", 1, "unclosed array")]
    [InlineData("a =", 1, "expected a value")]
    [InlineData("= 1", 1, "expected a key")]
    [InlineData("[t]\n[t]", 2, "defined twice")]
    public void Refuses_what_it_does_not_understand_with_a_line_number(string text, int line, string fragment)
    {
        var e = Assert.Throws<MiniToml.Error>(() => MiniToml.Parse(text));
        Assert.Equal(line, e.Line);
        Assert.Contains(fragment, e.Message);
    }

    [Theory]
    [InlineData("work", "work")]
    [InlineData("my_proj-2", "my_proj-2")]
    [InlineData("-=Projects=-", "\"-=Projects=-\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("", "\"\"")]
    public void Keys_are_bare_only_when_they_can_be(string key, string expected) =>
        Assert.Equal(expected, MiniToml.Key(key));

    [Theory]
    [InlineData(@"C:\Users\me\-=Projects=-")]
    [InlineData("quote \" and backslash \\ and tab \t and bell \a and é")]
    [InlineData("")]
    public void Quoted_strings_read_back_unchanged(string value)
    {
        var t = MiniToml.Parse($"{MiniToml.Key("k e y")} = {MiniToml.Quote(value)}\n");
        Assert.Equal(value, t["k e y"]);
    }
}
