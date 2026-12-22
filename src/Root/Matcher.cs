namespace Root;

/// <summary>
/// Fuzzy subsequence matcher, ported unchanged from the Python version (an fzf-like score,
/// much simpler). The query's letters must appear in order; the score then rewards
/// consecutive letters, letters at word starts (after / \ space _ - .) and letters in the
/// last part of a path, and charges a little for gaps and for extra length.
/// </summary>
/// <remarks>Smart case: a query with a capital letter matches case exactly.</remarks>
internal static class Matcher
{
    public static double Score(string query, string target)
    {
        if (query.Length == 0)
            return 0.0;
        if (target.Length == 0)
            return double.NegativeInfinity;

        var caseSensitive = query.Any(char.IsUpper);
        var q = caseSensitive ? query : query.ToLowerInvariant();
        var t = caseSensitive ? target : target.ToLowerInvariant();
        var lastSeparator = Math.Max(target.LastIndexOf('/'), target.LastIndexOf('\\'));

        var score = 0.0;
        var streak = 0;
        var prev = -1;
        var from = 0;
        foreach (var qc in q)
        {
            var found = t.IndexOf(qc, from);
            if (found < 0)
                return double.NegativeInfinity;

            if (found == prev + 1)
            {
                streak++;
                score += 1.5 + 0.5 * streak;
            }
            else
            {
                streak = 0;
                score += 1.0;
                if (prev >= 0)
                    score -= 0.5 * (found - prev - 1);
            }

            if (found == 0 || IsBoundary(target[found - 1]))
                score += 2.0;
            if (found > lastSeparator)
                score += 1.0;

            prev = found;
            from = found + 1;
        }

        return score - 0.01 * (target.Length - q.Length);
    }

    /// <summary>The best score of any field; -infinity when none match.</summary>
    public static double BestScore(string query, IEnumerable<string> fields)
    {
        if (query.Length == 0)
            return 0.0;
        var best = double.NegativeInfinity;
        foreach (var f in fields)
            best = Math.Max(best, Score(query, f));
        return best;
    }

    private static bool IsBoundary(char c) => c is '/' or '\\' or ' ' or '_' or '-' or '.';
}
