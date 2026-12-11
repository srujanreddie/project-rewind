using System.Text.RegularExpressions;

namespace ProjectRewind.App;

internal sealed class PrivacyEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);

    internal static readonly (string RuleType, string Pattern)[] DefaultSeedRules =
    [
        (PrivacyRuleTypes.AppExe, "Bitwarden.exe"),
        (PrivacyRuleTypes.AppExe, "1Password.exe"),
        (PrivacyRuleTypes.AppExe, "KeePass.exe"),
        (PrivacyRuleTypes.AppExe, "KeePassXC.exe"),
        (PrivacyRuleTypes.DomainRegex, @"(/login|/signin|/checkout|accounts\.google\.com)"),
        (PrivacyRuleTypes.DomainRegex, @"(^|\.)(bitwarden\.com|1password\.com|lastpass\.com|paypal\.com|stripe\.com|chase\.com|bankofamerica\.com|wellsfargo\.com|citibank\.com)$"),
        (PrivacyRuleTypes.WindowTitleRegex, @"\b(bitwarden|1password|keepass|incognito|inprivate)\b")
    ];

    private readonly object _sync = new();
    private List<CompiledRule> _rules = new();

    private bool _isManuallyPaused;
    private DateTimeOffset? _manualPauseUntilUtc;
    private bool _isScreenLocked;
    private bool _isIdle;
    private string? _privacyPauseReason;

    private sealed record CompiledRule(PrivacyRule Rule, Regex? Regex);

    public event EventHandler<RecordingStatusInfo>? StatusChanged;

    internal void LoadRules(IEnumerable<PrivacyRule> rules)
    {
        var compiled = new List<CompiledRule>();
        foreach (PrivacyRule rule in rules)
        {
            if (!rule.IsEnabled || string.IsNullOrWhiteSpace(rule.Pattern))
            {
                continue;
            }

            if (string.Equals(rule.RuleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase))
            {
                compiled.Add(new CompiledRule(rule, null));
                continue;
            }

            try
            {
                var regex = new Regex(
                    rule.Pattern,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
                    RegexTimeout);
                compiled.Add(new CompiledRule(rule, regex));
            }
            catch (ArgumentException)
            {
                // Skip invalid user regex without breaking capture.
            }
        }

        lock (_sync)
        {
            _rules = compiled;
        }
    }

    internal static bool TryValidateRule(string ruleType, string pattern, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(pattern))
        {
            error = "Pattern cannot be empty.";
            return false;
        }

        if (!string.Equals(ruleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ruleType, PrivacyRuleTypes.DomainRegex, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ruleType, PrivacyRuleTypes.WindowTitleRegex, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Unsupported rule type '{ruleType}'.";
            return false;
        }

        if (!string.Equals(ruleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            }
            catch (ArgumentException ex)
            {
                error = $"Invalid regular expression: {ex.Message}";
                return false;
            }
        }

        return true;
    }

    internal RecordingStatusInfo GetStatus(DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            EvaluateManualExpiryLocked(now);
            return BuildStatusLocked();
        }
    }

    internal RecordingStatusInfo SetManualPause(bool paused, TimeSpan? duration = null, DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        RecordingStatusInfo next;
        bool changed;

        lock (_sync)
        {
            RecordingStatusInfo prev = BuildStatusLocked();
            _isManuallyPaused = paused;
            _manualPauseUntilUtc = paused && duration.HasValue && duration.Value > TimeSpan.Zero
                ? now.Add(duration.Value)
                : null;

            next = BuildStatusLocked();
            changed = !Equals(prev, next);
        }

        if (changed)
        {
            StatusChanged?.Invoke(this, next);
        }

        return next;
    }

    internal RecordingStatusInfo ToggleManualPause(DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        lock (_sync)
        {
            EvaluateManualExpiryLocked(now);
            bool nextPaused = !_isManuallyPaused;
            RecordingStatusInfo prev = BuildStatusLocked();
            _isManuallyPaused = nextPaused;
            _manualPauseUntilUtc = null;
            RecordingStatusInfo next = BuildStatusLocked();
            if (!Equals(prev, next))
            {
                Monitor.Exit(_sync);
                try
                {
                    StatusChanged?.Invoke(this, next);
                }
                finally
                {
                    Monitor.Enter(_sync);
                }
            }

            return next;
        }
    }

    internal RecordingStatusInfo UpdateEnvironmentSignals(
        bool? isScreenLocked = null,
        bool? isIdle = null,
        string? privacyPauseReason = null,
        bool updatePrivacyReason = false,
        DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        RecordingStatusInfo next;
        bool changed;

        lock (_sync)
        {
            EvaluateManualExpiryLocked(now);
            RecordingStatusInfo prev = BuildStatusLocked();

            if (isScreenLocked.HasValue)
            {
                _isScreenLocked = isScreenLocked.Value;
            }

            if (isIdle.HasValue)
            {
                _isIdle = isIdle.Value;
            }

            if (updatePrivacyReason)
            {
                _privacyPauseReason = string.IsNullOrWhiteSpace(privacyPauseReason) ? null : privacyPauseReason;
            }

            next = BuildStatusLocked();
            changed = !Equals(prev, next);
        }

        if (changed)
        {
            StatusChanged?.Invoke(this, next);
        }

        return next;
    }

    internal bool RefreshManualExpiry(DateTimeOffset? nowUtc = null)
    {
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        RecordingStatusInfo next;
        bool changed;

        lock (_sync)
        {
            RecordingStatusInfo prev = BuildStatusLocked();
            EvaluateManualExpiryLocked(now);
            next = BuildStatusLocked();
            changed = !Equals(prev, next);
        }

        if (changed)
        {
            StatusChanged?.Invoke(this, next);
        }

        return changed;
    }

    internal bool IsWindowBlocked(string? appName, string? exePath, string? windowTitle, out string? matchedPattern)
    {
        CompiledRule[] snapshot;
        lock (_sync)
        {
            snapshot = _rules.ToArray();
        }

        string exeFile = !string.IsNullOrWhiteSpace(exePath)
            ? Path.GetFileName(exePath)
            : (appName ?? string.Empty);
        string exeBase = !string.IsNullOrWhiteSpace(exeFile)
            ? Path.GetFileNameWithoutExtension(exeFile)
            : string.Empty;

        foreach (CompiledRule entry in snapshot)
        {
            if (string.Equals(entry.Rule.RuleType, PrivacyRuleTypes.AppExe, StringComparison.OrdinalIgnoreCase))
            {
                string ruleExe = Path.GetFileName(entry.Rule.Pattern.Trim());
                string ruleBase = Path.GetFileNameWithoutExtension(ruleExe);
                if ((!string.IsNullOrEmpty(exeFile) && string.Equals(exeFile, ruleExe, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(exeBase) && string.Equals(exeBase, ruleBase, StringComparison.OrdinalIgnoreCase)))
                {
                    matchedPattern = entry.Rule.Pattern;
                    return true;
                }
            }
            else if (string.Equals(entry.Rule.RuleType, PrivacyRuleTypes.WindowTitleRegex, StringComparison.OrdinalIgnoreCase) &&
                     entry.Regex is not null &&
                     !string.IsNullOrWhiteSpace(windowTitle) &&
                     SafeIsMatch(entry.Regex, windowTitle))
            {
                matchedPattern = entry.Rule.Pattern;
                return true;
            }
        }

        matchedPattern = null;
        return false;
    }

    internal bool IsTabBlocked(string? url, string? domain, string? title, out string? matchedPattern)
    {
        CompiledRule[] snapshot;
        lock (_sync)
        {
            snapshot = _rules.ToArray();
        }

        foreach (CompiledRule entry in snapshot)
        {
            if (entry.Regex is null)
            {
                continue;
            }

            if (string.Equals(entry.Rule.RuleType, PrivacyRuleTypes.DomainRegex, StringComparison.OrdinalIgnoreCase))
            {
                if ((!string.IsNullOrEmpty(domain) && SafeIsMatch(entry.Regex, domain)) ||
                    (!string.IsNullOrEmpty(url) && SafeIsMatch(entry.Regex, url)))
                {
                    matchedPattern = entry.Rule.Pattern;
                    return true;
                }
            }
            else if (string.Equals(entry.Rule.RuleType, PrivacyRuleTypes.WindowTitleRegex, StringComparison.OrdinalIgnoreCase) &&
                     !string.IsNullOrWhiteSpace(title) &&
                     SafeIsMatch(entry.Regex, title))
            {
                matchedPattern = entry.Rule.Pattern;
                return true;
            }
        }

        matchedPattern = null;
        return false;
    }

    internal (IReadOnlyList<RecallTabEntry> AllowedTabs, bool ActiveTabBlocked, string? BlockedReason) FilterBrowserTabs(
        IEnumerable<CapturedBrowserSession>? sessions)
    {
        if (sessions is null)
        {
            return (Array.Empty<RecallTabEntry>(), false, null);
        }

        var allowed = new List<RecallTabEntry>();
        bool activeTabBlocked = false;
        string? blockedReason = null;
        int windowOrdinal = 0;

        foreach (CapturedBrowserSession session in sessions)
        {
            if (session.Windows is null)
            {
                continue;
            }

            foreach (CapturedBrowserWindow win in session.Windows)
            {
                windowOrdinal++;
                if (win.Tabs is null)
                {
                    continue;
                }

                foreach (CapturedBrowserTab tab in win.Tabs)
                {
                    if (UrlNormalizer.IsNoiseUrl(tab.Url))
                    {
                        continue;
                    }

                    (string normalizedUrl, string domain) = UrlNormalizer.Normalize(tab.Url);
                    string title = string.IsNullOrWhiteSpace(tab.Title) ? domain : tab.Title!;

                    if (IsTabBlocked(tab.Url, domain, title, out string? pattern) ||
                        IsTabBlocked(normalizedUrl, domain, title, out pattern))
                    {
                        if (tab.Active)
                        {
                            activeTabBlocked = true;
                            blockedReason ??= $"Privacy Rule ({pattern})";
                        }

                        continue;
                    }

                    allowed.Add(new RecallTabEntry(
                        windowOrdinal,
                        tab.Index,
                        tab.Url,
                        normalizedUrl,
                        title,
                        domain,
                        tab.Active,
                        DwellMs: 0));
                }
            }
        }

        return (allowed, activeTabBlocked, blockedReason);
    }

    private void EvaluateManualExpiryLocked(DateTimeOffset nowUtc)
    {
        if (_isManuallyPaused && _manualPauseUntilUtc.HasValue && nowUtc >= _manualPauseUntilUtc.Value)
        {
            _isManuallyPaused = false;
            _manualPauseUntilUtc = null;
        }
    }

    private RecordingStatusInfo BuildStatusLocked()
    {
        if (_isManuallyPaused)
        {
            return new RecordingStatusInfo(RecordingState.ManuallyPaused, "Manual Pause", _manualPauseUntilUtc);
        }

        if (_isScreenLocked)
        {
            return new RecordingStatusInfo(RecordingState.AutoPaused, "Screen Locked");
        }

        if (_isIdle)
        {
            return new RecordingStatusInfo(RecordingState.AutoPaused, "Idle (3m+)");
        }

        if (!string.IsNullOrEmpty(_privacyPauseReason))
        {
            return new RecordingStatusInfo(RecordingState.AutoPaused, _privacyPauseReason);
        }

        return new RecordingStatusInfo(RecordingState.Active, null);
    }

    private static bool SafeIsMatch(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
