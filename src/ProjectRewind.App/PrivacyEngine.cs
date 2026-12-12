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

    private static readonly Regex PrivateKeyPemRegex = new(
        @"-----BEGIN\s+(?:[A-Z0-9]+\s+)?PRIVATE\s+KEY-----",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex PrefixedTokenRegex = new(
        @"\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|sk-(?:proj-|live-|test-)?[A-Za-z0-9_-]{20,}|[pr]k_(?:live|test)_[A-Za-z0-9]{16,}|AIza[0-9A-Za-z_-]{20,}|A(?:KIA|SIA)[0-9A-Z]{16}|xox[baprs]-[0-9A-Za-z-]{10,}|eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,})\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex AuthHeaderSecretRegex = new(
        @"\b(?:Bearer\s+[A-Za-z0-9\-._~+/]{10,}=*|(?:Basic|Token)\s+(?=[A-Za-z0-9\-._~+/]*[0-9=_+/.-])[A-Za-z0-9\-._~+/]{12,}=*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex AuthHeaderPrefixRegex = new(
        @"^(Bearer|Basic|Token)\s+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex AssignedSecretRegex = new(
        @"(?i)\b(password|passwd|pwd|secret|client_secret|api[_-]?key|access[_-]?token|auth[_-]?token|refresh[_-]?token|private[_-]?key)\b(\s*[:=]\s*)([""']?)([^\s;""']{4,})\3",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex UrlCredentialRegex = new(
        @"(https?://)([^\s:/@""']+):([^\s@""']+)@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex CardCandidateRegex = new(
        @"(?<!\d)(?:\d[ -]?){13,19}(?!\d)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex HttpUrlRegex = new(
        @"https?://[^\s""'<>]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex ErrorPatternRegex = new(
        @"\b(exception|traceback|stack trace|sqlite error|error\s+\d+|fatal:|panic:|unhandled|nullreferenceexception|sqlstate|errno|failed with exit code|segfault)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex CommandPatternRegex = new(
        @"^(?:PS\s+[^>]+>\s*|\$\s+|>\s+|(?:git|dotnet|npm|npx|pnpm|yarn|docker|kubectl|curl|wget|python|pip|pwsh|powershell|cmd|cd|mkdir|rm|ls|dir|rg|Select-String|gh)\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    internal ClipboardFilterResult FilterClipboardText(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new ClipboardFilterResult(false, string.Empty, "Snippet", 0, "Empty");
        }

        string text = rawText.Replace("\r\n", "\n").Trim();
        if (text.Length < 3)
        {
            return new ClipboardFilterResult(false, string.Empty, "Snippet", 0, "Too Short");
        }

        if (text.Length > 4000)
        {
            text = text[..4000];
        }

        try
        {
            if (PrivateKeyPemRegex.IsMatch(text))
            {
                return new ClipboardFilterResult(false, string.Empty, "Snippet", 1, "Private Key");
            }

            // Drop blocked URLs matching PrivacyRules (banking, /login, etc.)
            MatchCollection urls = HttpUrlRegex.Matches(text);
            foreach (Match urlMatch in urls)
            {
                (string normUrl, string domain) = UrlNormalizer.Normalize(urlMatch.Value);
                if (IsTabBlocked(urlMatch.Value, domain, string.Empty, out _) ||
                    IsTabBlocked(normUrl, domain, string.Empty, out _))
                {
                    return new ClipboardFilterResult(false, string.Empty, "Url", 0, "Blocked Domain");
                }
            }

            int redactedCount = 0;

            string scrubbed = CardCandidateRegex.Replace(text, m =>
            {
                string digits = new(m.Value.Where(char.IsDigit).ToArray());
                if (IsValidLuhnCard(digits))
                {
                    redactedCount++;
                    return "[REDACTED_CARD]";
                }

                return m.Value;
            });

            scrubbed = UrlCredentialRegex.Replace(scrubbed, m =>
            {
                redactedCount++;
                return $"{m.Groups[1].Value}{m.Groups[2].Value}:[REDACTED]@";
            });

            scrubbed = AuthHeaderSecretRegex.Replace(scrubbed, m =>
            {
                redactedCount++;
                Match prefix = AuthHeaderPrefixRegex.Match(m.Value);
                return prefix.Success ? $"{prefix.Groups[1].Value} [REDACTED]" : "[REDACTED]";
            });

            scrubbed = PrefixedTokenRegex.Replace(scrubbed, _ =>
            {
                redactedCount++;
                return "[REDACTED_TOKEN]";
            });

            scrubbed = AssignedSecretRegex.Replace(scrubbed, m =>
            {
                redactedCount++;
                return $"{m.Groups[1].Value}{m.Groups[2].Value}[REDACTED]";
            });

            // Normalize standalone URLs cleanly so tracking params aren't saved
            if (Uri.TryCreate(scrubbed, UriKind.Absolute, out Uri? singleUri) &&
                (singleUri.Scheme == Uri.UriSchemeHttp || singleUri.Scheme == Uri.UriSchemeHttps))
            {
                (string normalizedSingle, _) = UrlNormalizer.Normalize(scrubbed);
                scrubbed = normalizedSingle;
            }

            string remainderWithoutMarkers = Regex.Replace(
                scrubbed,
                @"\[REDACTED(?:_TOKEN|_CARD)?\]",
                string.Empty,
                RegexOptions.CultureInvariant,
                RegexTimeout).Trim();

            if (remainderWithoutMarkers.Length < 4)
            {
                return new ClipboardFilterResult(false, string.Empty, "Snippet", Math.Max(1, redactedCount), "Standalone Secret");
            }

            string kind = ClassifyClipboardKind(scrubbed);
            return new ClipboardFilterResult(true, scrubbed, kind, redactedCount);
        }
        catch (RegexMatchTimeoutException)
        {
            return new ClipboardFilterResult(false, string.Empty, "Snippet", 0, "Regex Timeout");
        }
    }

    internal static string ClassifyClipboardKind(string content)
    {
        if (Uri.TryCreate(content.Trim(), UriKind.Absolute, out Uri? uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return "Url";
        }

        if (ErrorPatternRegex.IsMatch(content))
        {
            return "Error";
        }

        if (CommandPatternRegex.IsMatch(content.TrimStart()))
        {
            return "Command";
        }

        return "Snippet";
    }

    internal static bool IsValidLuhnCard(string digits)
    {
        if (string.IsNullOrEmpty(digits) || digits.Length < 13 || digits.Length > 19)
        {
            return false;
        }

        if (digits.Distinct().Count() <= 1)
        {
            return false;
        }

        int sum = 0;
        bool alternate = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (d < 0 || d > 9)
            {
                return false;
            }

            if (alternate)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            alternate = !alternate;
        }

        return sum % 10 == 0;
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
