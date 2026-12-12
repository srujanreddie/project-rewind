using System.Text;
using System.Text.RegularExpressions;

namespace ProjectRewind.App;

internal sealed record ParsedRecallQuery(
    string RawQuery,
    string CleanedKeywords,
    long? StartUtcMs,
    long? EndUtcMs,
    string? PreferredDomain,
    string? PreferredAppName,
    bool IsPdfIntent,
    bool PinnedOnly,
    bool ClipboardOnly = false);

internal static class SearchQueryEngine
{
    private static readonly Regex RelativeTimeRegex = new(
        @"\b(?:in\s+the\s+)?(?:last|past)\s+(\d+)\s+(hour|hours|hr|hrs|minute|minutes|min|mins|day|days)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex RelativeWeekRegex = new(
        @"\b(last\s+week|past\s+week|this\s+week|earlier\s+today)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex NamedDayPartRegex = new(
        @"\b(?:(last|this)\s+)?(today|yesterday|monday|tuesday|wednesday|thursday|friday|saturday|sunday)(?:\s+(morning|afternoon|evening|night))?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex StandaloneDayPartRegex = new(
        @"\bthis\s+(morning|afternoon|evening|night)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex TokenSplitRegex = new(
        @"[^\p{L}\p{Nd}]+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    internal static ParsedRecallQuery ParseQuery(string? rawQuery, DateTimeOffset? nowLocalOverride = null, bool pinnedOnlyFlag = false)
    {
        string text = rawQuery?.Trim() ?? string.Empty;
        DateTimeOffset nowLocal = nowLocalOverride ?? DateTimeOffset.Now;
        long? startUtcMs = null;
        long? endUtcMs = null;
        bool pinnedOnly = pinnedOnlyFlag;
        bool clipboardOnly = false;

        if (text.Contains("is:pinned", StringComparison.OrdinalIgnoreCase))
        {
            pinnedOnly = true;
            text = Regex.Replace(text, @"\bis:pinned\b", " ", RegexOptions.IgnoreCase).Trim();
        }

        if (Regex.IsMatch(text, @"\b(?:clip:|is:clip\b|has:clip\b)", RegexOptions.IgnoreCase))
        {
            clipboardOnly = true;
            text = Regex.Replace(text, @"\b(?:is:clip|has:clip)\b|\bclip:\s*", " ", RegexOptions.IgnoreCase).Trim();
        }

        Match relMatch = RelativeTimeRegex.Match(text);
        if (relMatch.Success && int.TryParse(relMatch.Groups[1].Value, out int amount) && amount > 0)
        {
            string unit = relMatch.Groups[2].Value.ToLowerInvariant();
            TimeSpan span = unit.StartsWith("h")
                ? TimeSpan.FromHours(amount)
                : unit.StartsWith("d")
                    ? TimeSpan.FromDays(amount)
                    : TimeSpan.FromMinutes(amount);

            startUtcMs = nowLocal.Subtract(span).ToUnixTimeMilliseconds();
            endUtcMs = nowLocal.ToUnixTimeMilliseconds();
            text = text.Remove(relMatch.Index, relMatch.Length);
        }
        else if (RelativeWeekRegex.Match(text) is { Success: true } weekMatch)
        {
            string token = weekMatch.Value.ToLowerInvariant();
            if (token.Contains("earlier today"))
            {
                DateTime todayStart = nowLocal.Date;
                startUtcMs = new DateTimeOffset(todayStart, nowLocal.Offset).ToUnixTimeMilliseconds();
                endUtcMs = nowLocal.ToUnixTimeMilliseconds();
            }
            else if (token.Contains("this week"))
            {
                int diff = ((int)nowLocal.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
                DateTime weekStart = nowLocal.Date.AddDays(-diff);
                startUtcMs = new DateTimeOffset(weekStart, nowLocal.Offset).ToUnixTimeMilliseconds();
                endUtcMs = nowLocal.ToUnixTimeMilliseconds();
            }
            else
            {
                startUtcMs = nowLocal.AddDays(-7).ToUnixTimeMilliseconds();
                endUtcMs = nowLocal.ToUnixTimeMilliseconds();
            }

            text = text.Remove(weekMatch.Index, weekMatch.Length);
        }
        else if (NamedDayPartRegex.Match(text) is { Success: true } dayMatch)
        {
            string dayToken = dayMatch.Groups[2].Value.ToLowerInvariant();
            string partToken = dayMatch.Groups[3].Value.ToLowerInvariant();
            DateTime targetDate = ResolveTargetDate(nowLocal, dayToken, partToken, dayMatch.Groups[1].Value);
            (startUtcMs, endUtcMs) = ResolveDayPartWindow(targetDate, nowLocal.Offset, partToken);
            text = text.Remove(dayMatch.Index, dayMatch.Length);
        }
        else if (StandaloneDayPartRegex.Match(text) is { Success: true } standMatch)
        {
            string partToken = standMatch.Groups[1].Value.ToLowerInvariant();
            (startUtcMs, endUtcMs) = ResolveDayPartWindow(nowLocal.Date, nowLocal.Offset, partToken);
            text = text.Remove(standMatch.Index, standMatch.Length);
        }

        string normalizedText = Regex.Replace(text, @"\s+", " ").Trim();

        // Entity & file-type intent detection
        bool isPdf = Regex.IsMatch(normalizedText, @"\bpdf\b", RegexOptions.IgnoreCase);
        string? prefDomain = null;
        string? prefApp = null;

        if (Regex.IsMatch(normalizedText, @"\bgithub(\s+repo)?\b", RegexOptions.IgnoreCase))
        {
            prefDomain = "github.com";
            normalizedText = Regex.Replace(normalizedText, @"\bgithub\s+repo\b", "github", RegexOptions.IgnoreCase);
        }
        else if (Regex.IsMatch(normalizedText, @"\byoutube\b", RegexOptions.IgnoreCase))
        {
            prefDomain = "youtube.com";
        }

        if (Regex.IsMatch(normalizedText, @"\bvs\s*code\b|\bvscode\b", RegexOptions.IgnoreCase))
        {
            prefApp = "Code.exe";
        }

        // Remove pure intent glue words ("pdf", "repo") when other keywords or temporal bounds exist,
        // or keep when standalone so FTS matches document titles too.
        string cleaned = Regex.Replace(normalizedText, @"\s+", " ").Trim();

        return new ParsedRecallQuery(
            rawQuery ?? string.Empty,
            cleaned,
            startUtcMs,
            endUtcMs,
            prefDomain,
            prefApp,
            isPdf,
            pinnedOnly,
            clipboardOnly);
    }

    internal static Task<IReadOnlyList<RecallSearchHit>> SearchAsync(
        SqliteRecallStore store,
        string? rawQuery,
        bool pinnedOnly = false,
        int limit = 60,
        DateTimeOffset? nowLocalOverride = null,
        bool clipboardOnly = false)
        => Task.Run(() => Search(store, rawQuery, pinnedOnly, limit, nowLocalOverride, clipboardOnly));

    internal static IReadOnlyList<RecallSearchHit> Search(
        SqliteRecallStore store,
        string? rawQuery,
        bool pinnedOnly = false,
        int limit = 60,
        DateTimeOffset? nowLocalOverride = null,
        bool clipboardOnly = false)
    {
        ParsedRecallQuery parsed = ParseQuery(rawQuery, nowLocalOverride, pinnedOnly);
        bool effectiveClipboardOnly = clipboardOnly || parsed.ClipboardOnly;
        string[] tokens = TokenizeKeywords(parsed.CleanedKeywords);

        // If user asked purely for temporal + entity ("Tuesday afternoon PDF", "yesterday morning", Pinned, or clip: list):
        if (tokens.Length == 0 || (tokens.Length == 1 && parsed.IsPdfIntent && tokens[0].Equals("pdf", StringComparison.OrdinalIgnoreCase)))
        {
            return store.QueryFilteredCandidates(
                parsed.StartUtcMs,
                parsed.EndUtcMs,
                parsed.PreferredDomain,
                parsed.PreferredAppName,
                parsed.IsPdfIntent,
                parsed.PinnedOnly,
                limit,
                effectiveClipboardOnly);
        }

        string ftsExpr = BuildFtsMatchExpression(tokens);
        var ftsHits = !string.IsNullOrEmpty(ftsExpr)
            ? store.QueryFtsSearchHits(
                ftsExpr,
                parsed.StartUtcMs,
                parsed.EndUtcMs,
                parsed.PreferredDomain,
                parsed.PreferredAppName,
                parsed.IsPdfIntent,
                parsed.PinnedOnly,
                limit,
                effectiveClipboardOnly).ToList()
            : new List<RecallSearchHit>();

        // Typo-tolerant fallback if FTS returned < 5 hits
        if (ftsHits.Count < 5)
        {
            IReadOnlyList<RecallSearchHit> pool = store.QueryFilteredCandidates(
                parsed.StartUtcMs,
                parsed.EndUtcMs,
                preferredDomain: null,
                preferredAppName: null,
                isPdfIntent: parsed.IsPdfIntent,
                pinnedOnly: parsed.PinnedOnly,
                candidateCap: 1500,
                clipboardOnly: effectiveClipboardOnly);

            var existingIds = ftsHits.Select(h => h.SnapshotId).ToHashSet();
            var fuzzyAdded = new List<RecallSearchHit>();

            foreach (RecallSearchHit candidate in pool)
            {
                if (existingIds.Contains(candidate.SnapshotId))
                {
                    continue;
                }

                double fuzzyScore = ComputeFuzzyMatchScore(tokens, candidate);
                if (fuzzyScore > 0.0)
                {
                    if (parsed.PreferredDomain is not null &&
                        string.Equals(candidate.MatchedDomain, parsed.PreferredDomain, StringComparison.OrdinalIgnoreCase))
                    {
                        fuzzyScore += 2.0;
                    }

                    if (parsed.PreferredAppName is not null &&
                        string.Equals(candidate.ActiveAppName, parsed.PreferredAppName, StringComparison.OrdinalIgnoreCase))
                    {
                        fuzzyScore += 2.0;
                    }

                    fuzzyAdded.Add(candidate with { Score = fuzzyScore });
                }
            }

            ftsHits.AddRange(fuzzyAdded
                .OrderByDescending(h => h.Score)
                .ThenByDescending(h => h.TimestampUtcMs)
                .Take(Math.Max(0, limit - ftsHits.Count)));
        }

        return ftsHits
            .OrderByDescending(h => h.Score)
            .ThenByDescending(h => h.TimestampUtcMs)
            .Take(limit)
            .ToArray();
    }

    internal static double ComputeFuzzyMatchScore(string[] queryTokens, RecallSearchHit candidate)
    {
        string haystack = string.Join(
            ' ',
            candidate.ActiveWindowTitle,
            candidate.ActiveAppName,
            candidate.MatchedDomain ?? string.Empty,
            candidate.MatchedUrl ?? string.Empty,
            candidate.PinnedNote ?? string.Empty,
            candidate.Snippet ?? string.Empty);

        string[] hayWords = TokenizeKeywords(haystack);
        if (hayWords.Length == 0 || queryTokens.Length == 0)
        {
            return 0.0;
        }

        int matched = 0;
        double scoreSum = 0.0;

        foreach (string q in queryTokens)
        {
            if (q.Length <= 1)
            {
                continue;
            }

            double bestTokenSim = 0.0;
            int maxDist = q.Length <= 4 ? 1 : 2;

            foreach (string w in hayWords)
            {
                if (w.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    bestTokenSim = 1.0;
                    break;
                }

                if (Math.Abs(w.Length - q.Length) > maxDist)
                {
                    continue;
                }

                int dist = LevenshteinDistance(q, w);
                if (dist <= maxDist)
                {
                    double sim = 1.0 - (double)dist / Math.Max(q.Length, w.Length);
                    if (sim > bestTokenSim)
                    {
                        bestTokenSim = sim;
                    }
                }
            }

            if (bestTokenSim >= 0.55)
            {
                matched++;
                scoreSum += bestTokenSim;
            }
        }

        if (matched == 0)
        {
            return 0.0;
        }

        // Require majority of non-trivial query tokens to match cleanly
        int minRequired = Math.Max(1, (queryTokens.Length + 1) / 2);
        return matched >= minRequired ? scoreSum : 0.0;
    }

    internal static int LevenshteinDistance(string a, string b)
    {
        if (a.Length == 0)
        {
            return b.Length;
        }

        if (b.Length == 0)
        {
            return a.Length;
        }

        Span<int> prev = a.Length <= 64 ? stackalloc int[b.Length + 1] : new int[b.Length + 1];
        Span<int> curr = a.Length <= 64 ? stackalloc int[b.Length + 1] : new int[b.Length + 1];

        for (int j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            char ca = char.ToLowerInvariant(a[i - 1]);
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = ca == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
            }

            curr.CopyTo(prev);
        }

        return prev[b.Length];
    }

    private static string[] TokenizeKeywords(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return Array.Empty<string>();
        }

        return TokenSplitRegex.Split(input)
            .Where(t => t.Length >= 2)
            .Select(t => t.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static string BuildFtsMatchExpression(string[] tokens)
    {
        if (tokens.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < tokens.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(" AND ");
            }

            sb.Append('"').Append(tokens[i].Replace("\"", string.Empty)).Append("\"*");
        }

        return sb.ToString();
    }

    private static DateTime ResolveTargetDate(DateTimeOffset nowLocal, string dayToken, string partToken, string qualifier)
    {
        if (dayToken == "today")
        {
            return nowLocal.Date;
        }

        if (dayToken == "yesterday")
        {
            return nowLocal.Date.AddDays(-1);
        }

        DayOfWeek targetDow = dayToken switch
        {
            "monday" => DayOfWeek.Monday,
            "tuesday" => DayOfWeek.Tuesday,
            "wednesday" => DayOfWeek.Wednesday,
            "thursday" => DayOfWeek.Thursday,
            "friday" => DayOfWeek.Friday,
            "saturday" => DayOfWeek.Saturday,
            _ => DayOfWeek.Sunday
        };

        int daysBack = ((int)nowLocal.DayOfWeek - (int)targetDow + 7) % 7;
        if (daysBack == 0)
        {
            bool explicitLast = qualifier.Equals("last", StringComparison.OrdinalIgnoreCase);
            bool partInFutureToday =
                (partToken == "afternoon" && nowLocal.Hour < 12) ||
                (partToken == "evening" && nowLocal.Hour < 17) ||
                (partToken == "night" && nowLocal.Hour < 20);
            if (explicitLast || partInFutureToday)
            {
                daysBack = 7;
            }
        }

        return nowLocal.Date.AddDays(-daysBack);
    }

    private static (long StartUtcMs, long EndUtcMs) ResolveDayPartWindow(DateTime localDate, TimeSpan offset, string partToken)
    {
        (int startHour, int endHour, int endMin, int endSec) = partToken switch
        {
            "morning" => (6, 12, 0, 0),
            "afternoon" => (12, 17, 0, 0),
            "evening" => (17, 22, 0, 0),
            "night" => (20, 23, 59, 59),
            _ => (0, 23, 59, 59)
        };

        var startDt = new DateTimeOffset(localDate.AddHours(startHour), offset);
        DateTimeOffset endDt = endHour == 23 && endMin == 59
            ? new DateTimeOffset(localDate.AddHours(23).AddMinutes(59).AddSeconds(59).AddMilliseconds(999), offset)
            : new DateTimeOffset(localDate.AddHours(endHour), offset);

        return (startDt.ToUnixTimeMilliseconds(), endDt.ToUnixTimeMilliseconds());
    }
}
