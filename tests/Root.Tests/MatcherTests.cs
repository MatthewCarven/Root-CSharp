using Root;

namespace Root.Tests;

// Ported from the Python version's tests/test_matcher.py.
public class MatcherTests
{
    [Fact]
    public void Empty_query_scores_zero() => Assert.Equal(0.0, Matcher.Score("", "anything"));

    [Fact]
    public void Non_subsequence_scores_negative_infinity() =>
        Assert.Equal(double.NegativeInfinity, Matcher.Score("xyz", "abc"));

    [Fact]
    public void Empty_target_never_matches() =>
        Assert.Equal(double.NegativeInfinity, Matcher.Score("a", ""));

    [Fact]
    public void Simple_subsequence_matches() => Assert.True(Matcher.Score("abc", "axbxcx") > 0);

    [Fact]
    public void Lower_case_query_ignores_case() => Assert.True(Matcher.Score("abc", "ABC") > 0);

    [Fact]
    public void Query_with_a_capital_matches_case_exactly()
    {
        Assert.Equal(double.NegativeInfinity, Matcher.Score("ABC", "abc"));
        Assert.True(Matcher.Score("ABC", "ABC") > 0);
    }

    [Fact]
    public void Consecutive_beats_scattered() =>
        Assert.True(Matcher.Score("foo", "foo") > Matcher.Score("foo", "f_o_o"));

    [Fact]
    public void Word_boundary_bonus() =>
        Assert.True(Matcher.Score("proj", "/Users/me/proj") > Matcher.Score("proj", "/Users/projme/other"));

    [Fact]
    public void Basename_match_preferred() =>
        Assert.True(Matcher.Score("api", "/code/api-server") > Matcher.Score("api", "/api/code/other-server"));

    [Fact]
    public void Backslash_paths_count_their_last_part_too() =>
        Assert.True(Matcher.Score("api", @"C:\code\api-server") > Matcher.Score("api", @"C:\api\code\other-server"));

    [Fact]
    public void Shorter_target_wins_ties() =>
        Assert.True(Matcher.Score("foo", "foo") > Matcher.Score("foo", "foobarbaz"));

    [Fact]
    public void Best_score_picks_the_highest_field()
    {
        var s = Matcher.BestScore("work", ["work", "/Users/me/some/random/place"]);
        Assert.True(s > 0);
        Assert.Equal(Matcher.Score("work", "work"), s, 9);
    }

    [Fact]
    public void Best_score_is_negative_infinity_when_nothing_matches() =>
        Assert.Equal(double.NegativeInfinity, Matcher.BestScore("zzz", ["foo", "bar"]));

    [Theory]
    [InlineData("dot", "/Users/me/.dotfiles", true)]
    [InlineData("dotfi", "/Users/me/.dotfiles", true)]
    [InlineData("xyz", "/Users/me/code", false)]
    [InlineData("Code", "/Users/me/code", false)]
    [InlineData("code", "/Users/me/Code", true)]
    public void Match_examples(string query, string target, bool matches)
    {
        var s = Matcher.Score(query, target);
        if (matches)
            Assert.True(s > 0);
        else
            Assert.Equal(double.NegativeInfinity, s);
    }

    // Scores printed by the Python version's matcher.score for the same pairs (2026-12-22).
    [Theory]
    [InlineData("proj", "/Users/me/proj", 14.4)]
    [InlineData("ab", "a_b", 8.49)]
    [InlineData("root", "C:\\Users\\me\\Desktop\\-=Projects=-\\Root\\root", -5.88)]
    [InlineData("prj", "C:\\Users\\me\\Desktop\\-=Projects=-", 2.21)]
    [InlineData("chess", "C:\\Users\\me\\Desktop\\-=Projects=-\\Chess Board", -0.39)]
    [InlineData("cb", "Chess Board", 6.41)]
    [InlineData("CB", "Chess Board", 6.41)]
    [InlineData("desk", "C:\\Users\\me\\Desktop", 14.35)]
    [InlineData("x", "x", 5.0)]
    [InlineData("aaa", "a.a.a.aaa", 11.94)]
    public void Scores_equal_the_python_versions(string query, string target, double python) =>
        Assert.Equal(python, Matcher.Score(query, target), 9);

    [Fact]
    public void Scores_worked_by_hand()
    {
        // Worked by hand from matcher.py. "proj" in "/Users/me/proj": a boundary start
        // (1 + 2 + 1), then three consecutive letters in the last part
        // (2+1, 2.5+1, 3+1), less 0.01 per extra character (14 - 4).
        Assert.Equal(4 + 3 + 3.5 + 4 - 0.10, Matcher.Score("proj", "/Users/me/proj"), 9);
        // "ab" in "a_b": a match at index 0 counts as continuing a streak in matcher.py
        // (1.5 + 0.5), then boundary and last part (2 + 1); b after one gap (1 - 0.5), at
        // a boundary (+2), in the last part (+1); 1 extra character.
        Assert.Equal(5 + 3.5 - 0.01, Matcher.Score("ab", "a_b"), 9);
    }
}
