using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ProjectRewind.App;

internal sealed class SqliteRecallStore
{
    private const int CurrentSchemaVersion = 4;
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly object _writeLock = new();

    private long _lastSnapshotId;
    private string? _lastSignature;
    private long _lastSnapshotTimestampMs;

    public SqliteRecallStore()
        : this(GetDefaultDbPath())
    {
    }

    internal SqliteRecallStore(string dbPath)
    {
        _dbPath = dbPath;
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        };
        _connectionString = builder.ToString();
    }

    internal string DbPath => _dbPath;

    internal static string GetDefaultDbPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectRewind",
            "rewind.db");

    internal void Initialize(bool seedDefaultPrivacyRules = true)
    {
        string? dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            ApplyMigrations(conn);

            if (seedDefaultPrivacyRules)
            {
                SeedDefaultRulesIfEmpty(conn);
            }

            LoadLastSnapshotState(conn);
        }
    }

    internal IReadOnlyList<PrivacyRule> ListPrivacyRules()
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, rule_type, pattern, is_enabled FROM privacy_rules ORDER BY id ASC;";

            var rules = new List<PrivacyRule>();
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                rules.Add(new PrivacyRule(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt32(3) != 0));
            }

            return rules;
        }
    }

    internal PrivacyRule AddOrEnablePrivacyRule(string ruleType, string pattern)
    {
        string normalizedType = ruleType.Trim().ToUpperInvariant();
        string trimmedPattern = pattern.Trim();

        if (!PrivacyEngine.TryValidateRule(normalizedType, trimmedPattern, out string? error))
        {
            throw new ArgumentException(error ?? "Invalid privacy rule.", nameof(pattern));
        }

        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand upsert = conn.CreateCommand();
            upsert.CommandText = """
                INSERT INTO privacy_rules (rule_type, pattern, is_enabled)
                VALUES ($type, $pattern, 1)
                ON CONFLICT(pattern) DO UPDATE SET rule_type = excluded.rule_type, is_enabled = 1
                RETURNING id, rule_type, pattern, is_enabled;
                """;
            upsert.Parameters.AddWithValue("$type", normalizedType);
            upsert.Parameters.AddWithValue("$pattern", trimmedPattern);

            using SqliteDataReader reader = upsert.ExecuteReader();
            if (!reader.Read())
            {
                throw new InvalidOperationException("Failed to persist privacy rule.");
            }

            return new PrivacyRule(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3) != 0);
        }
    }

    internal bool SetPrivacyRuleEnabled(long id, bool enabled)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE privacy_rules SET is_enabled = $enabled WHERE id = $id;";
            cmd.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    internal bool DeletePrivacyRule(long id)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM privacy_rules WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    internal long RecordSnapshotOrIncrementDwell(
        long timestampUtcMs,
        string activeAppName,
        string activeWindowTitle,
        string? activeExePath,
        string? activeDocPath,
        long idleDurationMs,
        IReadOnlyList<RecallTabEntry> tabs,
        long elapsedDwellMs,
        bool breakDeduplicationChain = false)
    {
        string signature = ComputeStateSignature(activeAppName, activeWindowTitle, activeDocPath, tabs);
        long safeDwellMs = Math.Max(0, elapsedDwellMs);

        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteTransaction tx = conn.BeginTransaction();

            if (!breakDeduplicationChain &&
                _lastSnapshotId > 0 &&
                string.Equals(_lastSignature, signature, StringComparison.Ordinal))
            {
                long deltaMs = safeDwellMs > 0
                    ? safeDwellMs
                    : Math.Clamp(timestampUtcMs - _lastSnapshotTimestampMs, 0, 600_000);

                if (deltaMs > 0)
                {
                    using SqliteCommand incSnap = conn.CreateCommand();
                    incSnap.Transaction = tx;
                    incSnap.CommandText = """
                        UPDATE snapshots
                        SET dwell_ms = dwell_ms + $delta,
                            idle_duration_ms = CASE WHEN $idle > idle_duration_ms THEN $idle ELSE idle_duration_ms END
                        WHERE id = $id;
                        """;
                    incSnap.Parameters.AddWithValue("$delta", deltaMs);
                    incSnap.Parameters.AddWithValue("$idle", Math.Max(0, idleDurationMs));
                    incSnap.Parameters.AddWithValue("$id", _lastSnapshotId);
                    incSnap.ExecuteNonQuery();

                    using SqliteCommand incTabs = conn.CreateCommand();
                    incTabs.Transaction = tx;
                    incTabs.CommandText = """
                        UPDATE browser_tabs
                        SET dwell_ms = dwell_ms + $delta
                        WHERE snapshot_id = $id AND is_active = 1;
                        """;
                    incTabs.Parameters.AddWithValue("$delta", deltaMs);
                    incTabs.Parameters.AddWithValue("$id", _lastSnapshotId);
                    incTabs.ExecuteNonQuery();

                    using SqliteCommand extendCluster = conn.CreateCommand();
                    extendCluster.Transaction = tx;
                    extendCluster.CommandText = """
                        UPDATE context_clusters
                        SET ended_utc = CASE WHEN $ts > ended_utc THEN $ts ELSE ended_utc END
                        WHERE id = (SELECT context_cluster_id FROM snapshots WHERE id = $id);
                        """;
                    extendCluster.Parameters.AddWithValue("$ts", timestampUtcMs);
                    extendCluster.Parameters.AddWithValue("$id", _lastSnapshotId);
                    extendCluster.ExecuteNonQuery();
                }

                _lastSnapshotTimestampMs = timestampUtcMs;
                tx.Commit();
                return _lastSnapshotId;
            }

            long clusterId = ResolveOrCreateContextClusterLocked(
                conn,
                tx,
                timestampUtcMs,
                activeAppName,
                activeWindowTitle,
                activeDocPath,
                tabs);

            using SqliteCommand insertSnap = conn.CreateCommand();
            insertSnap.Transaction = tx;
            insertSnap.CommandText = """
                INSERT INTO snapshots (
                    timestamp_utc, active_app_name, active_window_title,
                    active_exe_path, active_doc_path, idle_duration_ms,
                    context_cluster_id, thumbnail_path, dwell_ms, signature
                ) VALUES (
                    $ts, $app, $title, $exe, $doc, $idle, $cid, NULL, $dwell, $sig
                ) RETURNING id;
                """;
            insertSnap.Parameters.AddWithValue("$ts", timestampUtcMs);
            insertSnap.Parameters.AddWithValue("$app", activeAppName);
            insertSnap.Parameters.AddWithValue("$title", activeWindowTitle);
            insertSnap.Parameters.AddWithValue("$exe", (object?)activeExePath ?? DBNull.Value);
            insertSnap.Parameters.AddWithValue("$doc", (object?)activeDocPath ?? DBNull.Value);
            insertSnap.Parameters.AddWithValue("$idle", Math.Max(0, idleDurationMs));
            insertSnap.Parameters.AddWithValue("$cid", clusterId);
            insertSnap.Parameters.AddWithValue("$dwell", safeDwellMs);
            insertSnap.Parameters.AddWithValue("$sig", signature);

            long snapshotId = Convert.ToInt64(insertSnap.ExecuteScalar());

            if (tabs.Count > 0)
            {
                using SqliteCommand insertTab = conn.CreateCommand();
                insertTab.Transaction = tx;
                insertTab.CommandText = """
                    INSERT INTO browser_tabs (
                        snapshot_id, window_id, tab_index, url, normalized_url,
                        title, domain, is_active, dwell_ms
                    ) VALUES (
                        $sid, $wid, $idx, $url, $norm, $title, $domain, $active, $dwell
                    );
                    """;

                SqliteParameter pSid = insertTab.Parameters.Add("$sid", SqliteType.Integer);
                SqliteParameter pWid = insertTab.Parameters.Add("$wid", SqliteType.Integer);
                SqliteParameter pIdx = insertTab.Parameters.Add("$idx", SqliteType.Integer);
                SqliteParameter pUrl = insertTab.Parameters.Add("$url", SqliteType.Text);
                SqliteParameter pNorm = insertTab.Parameters.Add("$norm", SqliteType.Text);
                SqliteParameter pTitle = insertTab.Parameters.Add("$title", SqliteType.Text);
                SqliteParameter pDomain = insertTab.Parameters.Add("$domain", SqliteType.Text);
                SqliteParameter pActive = insertTab.Parameters.Add("$active", SqliteType.Integer);
                SqliteParameter pDwell = insertTab.Parameters.Add("$dwell", SqliteType.Integer);

                foreach (RecallTabEntry tab in tabs)
                {
                    pSid.Value = snapshotId;
                    pWid.Value = tab.WindowId;
                    pIdx.Value = tab.TabIndex;
                    pUrl.Value = tab.Url;
                    pNorm.Value = tab.NormalizedUrl;
                    pTitle.Value = tab.Title;
                    pDomain.Value = tab.Domain;
                    pActive.Value = tab.IsActive ? 1 : 0;
                    pDwell.Value = tab.IsActive ? safeDwellMs : Math.Max(0, tab.DwellMs);
                    insertTab.ExecuteNonQuery();
                }
            }

            tx.Commit();

            _lastSnapshotId = snapshotId;
            _lastSignature = signature;
            _lastSnapshotTimestampMs = timestampUtcMs;
            return snapshotId;
        }
    }

    internal long AddPinnedMoment(long snapshotId, long createdUtcMs, string note, string? tags)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO pinned_moments (snapshot_id, created_utc, note, tags)
                VALUES ($sid, $ts, $note, $tags)
                RETURNING id;
                """;
            cmd.Parameters.AddWithValue("$sid", snapshotId);
            cmd.Parameters.AddWithValue("$ts", createdUtcMs);
            cmd.Parameters.AddWithValue("$note", string.IsNullOrWhiteSpace(note) ? "Pinned Moment" : note.Trim());
            cmd.Parameters.AddWithValue("$tags", string.IsNullOrWhiteSpace(tags) ? DBNull.Value : tags.Trim());
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    internal long RecordClipboardSnippet(
        long timestampUtcMs,
        string kind,
        string appName,
        string windowTitle,
        string? exePath,
        string? docPath,
        string content,
        int redactedCount,
        IReadOnlyList<RecallTabEntry>? tabs = null)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return 0;
        }

        string safeKind = string.IsNullOrWhiteSpace(kind) ? "Snippet" : kind.Trim();
        string safeApp = string.IsNullOrWhiteSpace(appName) ? "Unknown" : appName.Trim();
        string safeTitle = windowTitle ?? string.Empty;
        string contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

        lock (_writeLock)
        {
            using (SqliteConnection checkConn = OpenConnection())
            using (SqliteCommand dupCmd = checkConn.CreateCommand())
            {
                dupCmd.CommandText = """
                    SELECT content_hash
                    FROM clipboard_snippets
                    WHERE captured_utc >= $minTs
                    ORDER BY captured_utc DESC, id DESC
                    LIMIT 1;
                    """;
                dupCmd.Parameters.AddWithValue("$minTs", timestampUtcMs - 300_000);
                if (dupCmd.ExecuteScalar() is string lastHash &&
                    string.Equals(lastHash, contentHash, StringComparison.Ordinal))
                {
                    return 0;
                }
            }

            long snapshotId = RecordSnapshotOrIncrementDwell(
                timestampUtcMs,
                safeApp,
                safeTitle,
                exePath,
                docPath,
                0,
                tabs ?? Array.Empty<RecallTabEntry>(),
                0);

            using SqliteConnection conn = OpenConnection();
            using SqliteCommand insert = conn.CreateCommand();
            insert.CommandText = """
                INSERT INTO clipboard_snippets (
                    snapshot_id, captured_utc, kind, app_name, window_title, content, redacted_count, content_hash
                ) VALUES (
                    $sid, $ts, $kind, $app, $title, $content, $redacted, $hash
                ) RETURNING id;
                """;
            insert.Parameters.AddWithValue("$sid", snapshotId);
            insert.Parameters.AddWithValue("$ts", timestampUtcMs);
            insert.Parameters.AddWithValue("$kind", safeKind);
            insert.Parameters.AddWithValue("$app", safeApp);
            insert.Parameters.AddWithValue("$title", safeTitle);
            insert.Parameters.AddWithValue("$content", content);
            insert.Parameters.AddWithValue("$redacted", Math.Max(0, redactedCount));
            insert.Parameters.AddWithValue("$hash", contentHash);

            return Convert.ToInt64(insert.ExecuteScalar());
        }
    }

    internal long GetLatestSnapshotId()
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COALESCE(MAX(id), 0) FROM snapshots;";
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    internal IReadOnlyList<ContextClusterSummary> ListContextClusters(int limit = 100)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                    c.id,
                    c.label,
                    c.primary_app,
                    COALESCE(c.cluster_key, ''),
                    c.dominant_domain,
                    c.started_utc,
                    c.ended_utc,
                    COALESCE((SELECT SUM(s.dwell_ms) FROM snapshots s WHERE s.context_cluster_id = c.id), 0) AS total_dwell_ms,
                    (SELECT COUNT(*) FROM snapshots s WHERE s.context_cluster_id = c.id) AS snap_count,
                    (SELECT COUNT(DISTINCT bt.normalized_url)
                     FROM browser_tabs bt
                     INNER JOIN snapshots s2 ON s2.id = bt.snapshot_id
                     WHERE s2.context_cluster_id = c.id) AS linked_tab_count
                FROM context_clusters c
                ORDER BY c.ended_utc DESC, c.id DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

            var results = new List<ContextClusterSummary>();
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new ContextClusterSummary(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetInt64(5),
                    reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetInt32(8),
                    reader.GetInt32(9)));
            }

            return results;
        }
    }

    internal ContextClusterDetail? GetContextClusterDetail(long clusterId)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();

            ContextClusterSummary? summary = null;
            using (SqliteCommand sumCmd = conn.CreateCommand())
            {
                sumCmd.CommandText = """
                    SELECT
                        c.id,
                        c.label,
                        c.primary_app,
                        COALESCE(c.cluster_key, ''),
                        c.dominant_domain,
                        c.started_utc,
                        c.ended_utc,
                        COALESCE((SELECT SUM(s.dwell_ms) FROM snapshots s WHERE s.context_cluster_id = c.id), 0),
                        (SELECT COUNT(*) FROM snapshots s WHERE s.context_cluster_id = c.id),
                        (SELECT COUNT(DISTINCT bt.normalized_url)
                         FROM browser_tabs bt
                         INNER JOIN snapshots s2 ON s2.id = bt.snapshot_id
                         WHERE s2.context_cluster_id = c.id)
                    FROM context_clusters c
                    WHERE c.id = $cid;
                    """;
                sumCmd.Parameters.AddWithValue("$cid", clusterId);
                using SqliteDataReader reader = sumCmd.ExecuteReader();
                if (reader.Read())
                {
                    summary = new ContextClusterSummary(
                        reader.GetInt64(0),
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4),
                        reader.GetInt64(5),
                        reader.GetInt64(6),
                        reader.GetInt64(7),
                        reader.GetInt32(8),
                        reader.GetInt32(9));
                }
            }

            if (summary is null)
            {
                return null;
            }

            var snapshots = ReadSnapshotsWhereLocked(conn, "s.context_cluster_id = $cid", ("$cid", clusterId));
            var uniqueTabsByNorm = new Dictionary<string, RecallTabEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (RecallSnapshotRecord snap in snapshots)
            {
                foreach (RecallTabEntry tab in snap.BrowserTabs)
                {
                    if (!uniqueTabsByNorm.TryGetValue(tab.NormalizedUrl, out RecallTabEntry? existing))
                    {
                        uniqueTabsByNorm[tab.NormalizedUrl] = tab;
                    }
                    else
                    {
                        uniqueTabsByNorm[tab.NormalizedUrl] = existing with
                        {
                            IsActive = existing.IsActive || tab.IsActive,
                            DwellMs = Math.Max(existing.DwellMs, tab.DwellMs)
                        };
                    }
                }
            }

            return new ContextClusterDetail(summary, snapshots, uniqueTabsByNorm.Values.ToArray());
        }
    }

    internal RecallSnapshotRecord? GetSnapshotDetail(long snapshotId)
    {
        using SqliteConnection conn = OpenConnection();
        var list = ReadSnapshotsWhereLocked(conn, "s.id = $sid", ("$sid", snapshotId));
        return list.Count > 0 ? list[0] : null;
    }

    internal TimelineDayBucket GetTimelineDayBucket(DateOnly localDate, TimeZoneInfo? timeZone = null)
    {
        TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
        DateTime localStart = localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        DateTime localEnd = localDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        long startUtcMs = new DateTimeOffset(localStart, tz.GetUtcOffset(localStart)).ToUnixTimeMilliseconds();
        long endUtcMs = new DateTimeOffset(localEnd, tz.GetUtcOffset(localEnd)).ToUnixTimeMilliseconds() - 1;

        using SqliteConnection conn = OpenConnection();
        var items = new List<TimelineBucketItem>();
        using (SqliteCommand snapCmd = conn.CreateCommand())
        {
            snapCmd.CommandText = """
                SELECT
                    s.id,
                    s.timestamp_utc,
                    s.dwell_ms,
                    s.idle_duration_ms,
                    s.active_app_name,
                    s.active_window_title,
                    c.label,
                    EXISTS(SELECT 1 FROM pinned_moments pm WHERE pm.snapshot_id = s.id) AS has_pin,
                    (SELECT COUNT(*) FROM clipboard_snippets cs WHERE cs.snapshot_id = s.id) AS clip_count
                FROM snapshots s
                LEFT JOIN context_clusters c ON c.id = s.context_cluster_id
                WHERE s.timestamp_utc BETWEEN $start AND $end
                ORDER BY s.timestamp_utc ASC, s.id ASC;
                """;
            snapCmd.Parameters.AddWithValue("$start", startUtcMs);
            snapCmd.Parameters.AddWithValue("$end", endUtcMs);

            using SqliteDataReader reader = snapCmd.ExecuteReader();
            while (reader.Read())
            {
                items.Add(new TimelineBucketItem(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetInt64(2),
                    reader.GetInt64(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.GetInt32(7) != 0,
                    reader.GetInt32(8)));
            }
        }

        var pins = ReadPinnedMoments(conn, "s.timestamp_utc BETWEEN $start AND $end", limit: 500, ("$start", startUtcMs), ("$end", endUtcMs));
        return new TimelineDayBucket(localDate, startUtcMs, endUtcMs, items, pins);
    }

    internal IReadOnlyList<DateOnly> GetRecordedDates(TimeZoneInfo? timeZone = null)
    {
        TimeZoneInfo tz = timeZone ?? TimeZoneInfo.Local;
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT timestamp_utc FROM snapshots ORDER BY timestamp_utc DESC;";

        var seen = new HashSet<DateOnly>();
        var dates = new List<DateOnly>();
        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long utcMs = reader.GetInt64(0);
            DateTimeOffset localDt = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(utcMs), tz);
            DateOnly day = DateOnly.FromDateTime(localDt.Date);
            if (seen.Add(day))
            {
                dates.Add(day);
            }
        }

        return dates;
    }

    internal IReadOnlyList<PinnedMomentRecord> ListPinnedMoments(int limit = 200)
    {
        using SqliteConnection conn = OpenConnection();
        return ReadPinnedMoments(conn, "1 = 1", limit);
    }

    internal PinnedMomentRecord? GetPinnedMomentForSnapshot(long snapshotId)
    {
        using SqliteConnection conn = OpenConnection();
        IReadOnlyList<PinnedMomentRecord> list = ReadPinnedMoments(conn, "pm.snapshot_id = $sid", 1, ("$sid", snapshotId));
        return list.Count > 0 ? list[0] : null;
    }

    internal IReadOnlyList<RecallSearchHit> QueryFtsSearchHits(
        string ftsMatchExpression,
        long? startUtcMs,
        long? endUtcMs,
        string? preferredDomain,
        string? preferredAppName,
        bool isPdfIntent,
        bool pinnedOnly,
        int limit = 60,
        bool clipboardOnly = false)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            WITH fts_hits AS (
                SELECT rowid, bm25(recall_fts, 2.0, 1.5, 1.8, 1.2, 2.5) AS rank
                FROM recall_fts
                WHERE recall_fts MATCH $q
                ORDER BY rank ASC
                LIMIT 400
            ),
            resolved AS (
                SELECT
                    s.id AS snapshot_id,
                    s.timestamp_utc,
                    s.active_app_name,
                    s.active_window_title,
                    s.active_doc_path AS matched_url,
                    NULL AS matched_domain,
                    (SELECT pm0.note FROM pinned_moments pm0 WHERE pm0.snapshot_id = s.id ORDER BY pm0.id DESC LIMIT 1) AS pinned_note,
                    s.active_window_title AS snippet,
                    -h.rank AS base_score,
                    0 AS is_clipboard
                FROM fts_hits h
                INNER JOIN snapshots s ON s.id = (h.rowid >> 2)
                WHERE (h.rowid & 3) = 1

                UNION ALL

                SELECT
                    s.id AS snapshot_id,
                    s.timestamp_utc,
                    s.active_app_name,
                    s.active_window_title,
                    bt.normalized_url AS matched_url,
                    bt.domain AS matched_domain,
                    (SELECT pm0.note FROM pinned_moments pm0 WHERE pm0.snapshot_id = s.id ORDER BY pm0.id DESC LIMIT 1) AS pinned_note,
                    bt.title || ' (' || bt.domain || ')' AS snippet,
                    -h.rank AS base_score,
                    0 AS is_clipboard
                FROM fts_hits h
                INNER JOIN browser_tabs bt ON bt.id = (h.rowid >> 2)
                INNER JOIN snapshots s ON s.id = bt.snapshot_id
                WHERE (h.rowid & 3) = 2

                UNION ALL

                SELECT
                    s.id AS snapshot_id,
                    s.timestamp_utc,
                    s.active_app_name,
                    s.active_window_title,
                    NULL AS matched_url,
                    NULL AS matched_domain,
                    pm.note AS pinned_note,
                    'Pin: ' || pm.note AS snippet,
                    -h.rank + 1.5 AS base_score,
                    0 AS is_clipboard
                FROM fts_hits h
                INNER JOIN pinned_moments pm ON pm.id = (h.rowid >> 2)
                INNER JOIN snapshots s ON s.id = pm.snapshot_id
                WHERE (h.rowid & 3) = 3

                UNION ALL

                SELECT
                    s.id AS snapshot_id,
                    cs.captured_utc AS timestamp_utc,
                    cs.app_name AS active_app_name,
                    cs.window_title AS active_window_title,
                    NULL AS matched_url,
                    NULL AS matched_domain,
                    (SELECT pm0.note FROM pinned_moments pm0 WHERE pm0.snapshot_id = s.id ORDER BY pm0.id DESC LIMIT 1) AS pinned_note,
                    '[' || cs.kind || '] ' || replace(replace(substr(cs.content, 1, 140), char(13), ' '), char(10), ' ') AS snippet,
                    -h.rank + 1.2 AS base_score,
                    1 AS is_clipboard
                FROM fts_hits h
                INNER JOIN clipboard_snippets cs ON cs.id = (h.rowid >> 2)
                INNER JOIN snapshots s ON s.id = cs.snapshot_id
                WHERE (h.rowid & 3) = 0
            )
            SELECT
                snapshot_id,
                timestamp_utc,
                active_app_name,
                active_window_title,
                matched_url,
                matched_domain,
                pinned_note,
                snippet,
                MAX(
                    base_score
                    + CASE WHEN $prefDom IS NOT NULL AND LOWER(COALESCE(matched_domain, '')) = LOWER($prefDom) THEN 3.0 ELSE 0.0 END
                    + CASE WHEN $prefApp IS NOT NULL AND LOWER(active_app_name) = LOWER($prefApp) THEN 3.0 ELSE 0.0 END
                    + CASE WHEN $pdfIntent = 1 AND (
                        LOWER(COALESCE(matched_url, '')) LIKE '%.pdf%'
                        OR LOWER(active_window_title) LIKE '%pdf%'
                        OR LOWER(active_app_name) IN ('acrobat.exe', 'acrord32.exe', 'sumatrapdf.exe', 'foxitpdfreader.exe')
                      ) THEN 3.5 ELSE 0.0 END
                    + CASE WHEN pinned_note IS NOT NULL THEN 0.8 ELSE 0.0 END
                ) AS final_score
            FROM resolved
            WHERE ($startMs IS NULL OR timestamp_utc >= $startMs)
              AND ($endMs IS NULL OR timestamp_utc <= $endMs)
              AND ($pinnedOnly = 0 OR pinned_note IS NOT NULL)
              AND ($clipboardOnly = 0 OR is_clipboard = 1)
            GROUP BY snapshot_id
            ORDER BY final_score DESC, timestamp_utc DESC
            LIMIT $limit;
            """;

        cmd.Parameters.AddWithValue("$q", ftsMatchExpression);
        cmd.Parameters.AddWithValue("$prefDom", (object?)preferredDomain ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prefApp", (object?)preferredAppName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pdfIntent", isPdfIntent ? 1 : 0);
        cmd.Parameters.AddWithValue("$startMs", (object?)startUtcMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$endMs", (object?)endUtcMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pinnedOnly", pinnedOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$clipboardOnly", clipboardOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));

        var results = new List<RecallSearchHit>();
        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string? pinnedNote = reader.IsDBNull(6) ? null : reader.GetString(6);
            results.Add(new RecallSearchHit(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                pinnedNote,
                reader.IsDBNull(7) ? string.Empty : reader.GetString(7),
                reader.GetDouble(8),
                !string.IsNullOrEmpty(pinnedNote)));
        }

        return results;
    }

    internal IReadOnlyList<RecallSearchHit> QueryFilteredCandidates(
        long? startUtcMs,
        long? endUtcMs,
        string? preferredDomain,
        string? preferredAppName,
        bool isPdfIntent,
        bool pinnedOnly,
        int candidateCap = 2000,
        bool clipboardOnly = false)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                s.id,
                s.timestamp_utc,
                s.active_app_name,
                s.active_window_title,
                COALESCE(
                    (SELECT bt.normalized_url FROM browser_tabs bt WHERE bt.snapshot_id = s.id ORDER BY bt.is_active DESC, bt.id ASC LIMIT 1),
                    s.active_doc_path
                ) AS matched_url,
                (SELECT bt.domain FROM browser_tabs bt WHERE bt.snapshot_id = s.id ORDER BY bt.is_active DESC, bt.id ASC LIMIT 1) AS matched_domain,
                (SELECT pm.note FROM pinned_moments pm WHERE pm.snapshot_id = s.id ORDER BY pm.id DESC LIMIT 1) AS pinned_note,
                (SELECT '[' || cs1.kind || '] ' || replace(replace(substr(cs1.content, 1, 140), char(13), ' '), char(10), ' ')
                 FROM clipboard_snippets cs1 WHERE cs1.snapshot_id = s.id ORDER BY cs1.id DESC LIMIT 1) AS clip_preview
            FROM snapshots s
            WHERE ($startMs IS NULL OR s.timestamp_utc >= $startMs)
              AND ($endMs IS NULL OR s.timestamp_utc <= $endMs)
              AND ($pinnedOnly = 0 OR EXISTS(SELECT 1 FROM pinned_moments pm2 WHERE pm2.snapshot_id = s.id))
              AND ($clipboardOnly = 0 OR EXISTS(SELECT 1 FROM clipboard_snippets cs0 WHERE cs0.snapshot_id = s.id))
              AND ($prefDom IS NULL OR EXISTS(SELECT 1 FROM browser_tabs bt2 WHERE bt2.snapshot_id = s.id AND LOWER(bt2.domain) = LOWER($prefDom)))
              AND ($prefApp IS NULL OR LOWER(s.active_app_name) = LOWER($prefApp))
              AND ($pdfIntent = 0 OR (
                    LOWER(s.active_window_title) LIKE '%pdf%'
                    OR LOWER(COALESCE(s.active_doc_path, '')) LIKE '%.pdf%'
                    OR LOWER(s.active_app_name) IN ('acrobat.exe', 'acrord32.exe', 'sumatrapdf.exe', 'foxitpdfreader.exe')
                    OR EXISTS(SELECT 1 FROM browser_tabs bt3 WHERE bt3.snapshot_id = s.id AND (LOWER(bt3.normalized_url) LIKE '%.pdf%' OR LOWER(bt3.title) LIKE '%pdf%'))
              ))
            ORDER BY s.timestamp_utc DESC, s.id DESC
            LIMIT $cap;
            """;

        cmd.Parameters.AddWithValue("$startMs", (object?)startUtcMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$endMs", (object?)endUtcMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pinnedOnly", pinnedOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$clipboardOnly", clipboardOnly ? 1 : 0);
        cmd.Parameters.AddWithValue("$prefDom", (object?)preferredDomain ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$prefApp", (object?)preferredAppName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pdfIntent", isPdfIntent ? 1 : 0);
        cmd.Parameters.AddWithValue("$cap", Math.Clamp(candidateCap, 10, 5000));

        var results = new List<RecallSearchHit>();
        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string title = reader.GetString(3);
            string? url = reader.IsDBNull(4) ? null : reader.GetString(4);
            string? domain = reader.IsDBNull(5) ? null : reader.GetString(5);
            string? pinnedNote = reader.IsDBNull(6) ? null : reader.GetString(6);
            string? clipPreview = reader.IsDBNull(7) ? null : reader.GetString(7);
            string snippet = !string.IsNullOrEmpty(clipPreview) && (clipboardOnly || string.IsNullOrEmpty(pinnedNote))
                ? clipPreview
                : !string.IsNullOrEmpty(pinnedNote)
                    ? $"Pin: {pinnedNote}"
                    : (!string.IsNullOrEmpty(domain) ? $"{title} ({domain})" : title);

            results.Add(new RecallSearchHit(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetString(2),
                title,
                url,
                domain,
                pinnedNote,
                snippet,
                pinnedNote is not null ? 2.0 : 1.0,
                !string.IsNullOrEmpty(pinnedNote)));
        }

        return results;
    }

    internal IReadOnlyList<RecallSnapshotRecord> QuerySnapshotsInRange(long startUtcMs, long endUtcMs)
    {
        using SqliteConnection conn = OpenConnection();
        return ReadSnapshotsWhereLocked(conn, "s.timestamp_utc BETWEEN $start AND $end", ("$start", startUtcMs), ("$end", endUtcMs));
    }

    internal IReadOnlyList<RecallSnapshotRecord> QuerySnapshotsByIds(IReadOnlyList<long> snapshotIds)
    {
        if (snapshotIds.Count == 0)
        {
            return Array.Empty<RecallSnapshotRecord>();
        }

        string idList = string.Join(",", snapshotIds.Distinct());
        using SqliteConnection conn = OpenConnection();
        return ReadSnapshotsWhereLocked(conn, $"s.id IN ({idList})");
    }

    internal IReadOnlyList<PinnedMomentRecord> ListPinnedMomentsInRange(long startUtcMs, long endUtcMs)
    {
        using SqliteConnection conn = OpenConnection();
        return ReadPinnedMoments(conn, "pm.created_utc BETWEEN $start AND $end", 1000, ("$start", startUtcMs), ("$end", endUtcMs));
    }

    internal void SaveArchivedZstdPayload(long snapshotId, int originalBytes, byte[] compressedBlob)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO archived_payloads (snapshot_id, codec, original_bytes, compressed_bytes, payload_blob)
                VALUES ($sid, 'zstd', $orig, $comp, $blob);
                """;
            cmd.Parameters.AddWithValue("$sid", snapshotId);
            cmd.Parameters.AddWithValue("$orig", originalBytes);
            cmd.Parameters.AddWithValue("$comp", compressedBlob.Length);
            cmd.Parameters.AddWithValue("$blob", compressedBlob);
            cmd.ExecuteNonQuery();
        }
    }

    internal byte[]? TryReadArchivedZstdPayload(long snapshotId)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_blob FROM archived_payloads WHERE snapshot_id = $sid ORDER BY id DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$sid", snapshotId);
        return cmd.ExecuteScalar() as byte[];
    }

    internal void SaveDailyRecapCache(DateOnly date, long totalActiveMs, string metricsJson)
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO daily_recaps (date_key, updated_utc, total_active_ms, metrics_json)
                VALUES ($dk, $ts, $active, $json)
                ON CONFLICT(date_key) DO UPDATE SET
                    updated_utc = excluded.updated_utc,
                    total_active_ms = excluded.total_active_ms,
                    metrics_json = excluded.metrics_json;
                """;
            cmd.Parameters.AddWithValue("$dk", date.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$active", totalActiveMs);
            cmd.Parameters.AddWithValue("$json", metricsJson);
            cmd.ExecuteNonQuery();
        }
    }

    internal (long UpdatedUtcMs, long TotalActiveMs, string MetricsJson)? TryLoadDailyRecapCache(DateOnly date)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT updated_utc, total_active_ms, metrics_json FROM daily_recaps WHERE date_key = $dk;";
        cmd.Parameters.AddWithValue("$dk", date.ToString("yyyy-MM-dd"));
        using SqliteDataReader reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2));
    }

    internal IReadOnlyList<ContextClusterSummary> ListContextClustersInRange(long startUtcMs, long endUtcMs)
    {
        using SqliteConnection conn = OpenConnection();
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                c.id, c.label, c.primary_app, COALESCE(c.cluster_key, ''),
                c.dominant_domain, c.started_utc, c.ended_utc,
                COALESCE((SELECT SUM(s.dwell_ms) FROM snapshots s WHERE s.context_cluster_id = c.id), 0) AS total_dwell_ms,
                (SELECT COUNT(*) FROM snapshots s WHERE s.context_cluster_id = c.id) AS snap_count,
                (SELECT COUNT(DISTINCT bt.normalized_url)
                 FROM browser_tabs bt
                 INNER JOIN snapshots s2 ON s2.id = bt.snapshot_id
                 WHERE s2.context_cluster_id = c.id) AS linked_tab_count
            FROM context_clusters c
            WHERE c.ended_utc >= $start AND c.started_utc <= $end
            ORDER BY total_dwell_ms DESC, c.started_utc ASC;
            """;
        cmd.Parameters.AddWithValue("$start", startUtcMs);
        cmd.Parameters.AddWithValue("$end", endUtcMs);

        var list = new List<ContextClusterSummary>();
        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ContextClusterSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetInt64(5),
                reader.GetInt64(6),
                reader.GetInt64(7),
                reader.GetInt32(8),
                reader.GetInt32(9)));
        }

        return list;
    }

    internal StorageMaintenanceReport PruneExpiredAndOverCap(
        int retentionDays,
        long maxStorageCapBytes,
        bool prunePinned,
        string dataFolderPath,
        DateTimeOffset? nowUtcOverride = null,
        Func<string, long>? computeFolderBytesOverride = null)
    {
        Func<string, long> measureSize = computeFolderBytesOverride ?? StorageMaintenanceService.ComputeDirectorySizeBytes;
        long bytesBefore = measureSize(dataFolderPath);
        DateTimeOffset now = nowUtcOverride ?? DateTimeOffset.UtcNow;

        int expiredDeleted = 0;
        int capDeleted = 0;
        int orphanClusters = 0;
        int thumbsDeleted = 0;

        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();

            // 1) Retention window pruning
            if (retentionDays > 0)
            {
                long cutoffMs = now.AddDays(-retentionDays).ToUnixTimeMilliseconds();
                thumbsDeleted += DeleteThumbnailsForWhere(conn, "s.timestamp_utc < $cutoff" + (prunePinned ? "" : " AND NOT EXISTS(SELECT 1 FROM pinned_moments pm WHERE pm.snapshot_id = s.id)"), ("$cutoff", cutoffMs));

                using (SqliteCommand delExpiredClips = conn.CreateCommand())
                {
                    delExpiredClips.CommandText = prunePinned
                        ? "DELETE FROM clipboard_snippets WHERE snapshot_id IN (SELECT id FROM snapshots WHERE timestamp_utc < $cutoff);"
                        : "DELETE FROM clipboard_snippets WHERE snapshot_id IN (SELECT id FROM snapshots WHERE timestamp_utc < $cutoff AND NOT EXISTS(SELECT 1 FROM pinned_moments pm WHERE pm.snapshot_id = snapshots.id));";
                    delExpiredClips.Parameters.AddWithValue("$cutoff", cutoffMs);
                    delExpiredClips.ExecuteNonQuery();
                }

                using SqliteCommand delExpired = conn.CreateCommand();
                delExpired.CommandText = prunePinned
                    ? "DELETE FROM snapshots WHERE timestamp_utc < $cutoff;"
                    : "DELETE FROM snapshots WHERE timestamp_utc < $cutoff AND NOT EXISTS(SELECT 1 FROM pinned_moments pm WHERE pm.snapshot_id = snapshots.id);";
                delExpired.Parameters.AddWithValue("$cutoff", cutoffMs);
                expiredDeleted = delExpired.ExecuteNonQuery();
            }

            // Checkpoint & reclaim if expired rows were removed
            if (expiredDeleted > 0)
            {
                RunIncrementalVacuumAndCheckpointLocked(conn);
            }

            // 2) FIFO disk-cap pruning until < 90% of cap
            long targetBytes = (long)(Math.Max(1, maxStorageCapBytes) * 0.90);
            int guardIterations = 0;
            while (measureSize(dataFolderPath) >= targetBytes && guardIterations < 200)
            {
                guardIterations++;
                var batchIds = new List<long>();
                using (SqliteCommand findOldest = conn.CreateCommand())
                {
                    findOldest.CommandText = prunePinned
                        ? "SELECT id FROM snapshots ORDER BY timestamp_utc ASC, id ASC LIMIT 250;"
                        : "SELECT id FROM snapshots WHERE NOT EXISTS(SELECT 1 FROM pinned_moments pm WHERE pm.snapshot_id = snapshots.id) ORDER BY timestamp_utc ASC, id ASC LIMIT 250;";
                    using SqliteDataReader r = findOldest.ExecuteReader();
                    while (r.Read())
                    {
                        batchIds.Add(r.GetInt64(0));
                    }
                }

                if (batchIds.Count == 0)
                {
                    break;
                }

                string batchCsv = string.Join(",", batchIds);
                thumbsDeleted += DeleteThumbnailsForWhere(conn, $"s.id IN ({batchCsv})");

                using (SqliteCommand delClipBatch = conn.CreateCommand())
                {
                    delClipBatch.CommandText = $"DELETE FROM clipboard_snippets WHERE snapshot_id IN ({batchCsv});";
                    delClipBatch.ExecuteNonQuery();
                }

                using (SqliteCommand delBatch = conn.CreateCommand())
                {
                    delBatch.CommandText = $"DELETE FROM snapshots WHERE id IN ({batchCsv});";
                    capDeleted += delBatch.ExecuteNonQuery();
                }

                RunIncrementalVacuumAndCheckpointLocked(conn);
            }

            // 3) Clean up orphaned clusters and refresh last snapshot tracking
            using (SqliteCommand cleanClusters = conn.CreateCommand())
            {
                cleanClusters.CommandText = "DELETE FROM context_clusters WHERE NOT EXISTS(SELECT 1 FROM snapshots s WHERE s.context_cluster_id = context_clusters.id);";
                orphanClusters = cleanClusters.ExecuteNonQuery();
            }

            if (expiredDeleted > 0 || capDeleted > 0 || orphanClusters > 0)
            {
                RunIncrementalVacuumAndCheckpointLocked(conn);
                LoadLastSnapshotState(conn);
            }
        }

        long bytesAfter = measureSize(dataFolderPath);
        return new StorageMaintenanceReport(
            expiredDeleted,
            capDeleted,
            orphanClusters,
            thumbsDeleted,
            bytesBefore,
            bytesAfter);
    }

    private static int DeleteThumbnailsForWhere(
        SqliteConnection conn,
        string whereClause,
        params (string Name, object Value)[] parameters)
    {
        int deleted = 0;
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT s.thumbnail_path FROM snapshots s WHERE s.thumbnail_path IS NOT NULL AND ({whereClause});";
        foreach ((string name, object val) in parameters)
        {
            cmd.Parameters.AddWithValue(name, val);
        }

        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string path = reader.GetString(0);
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                    deleted++;
                }
                catch
                {
                    // Best-effort asset cleanup.
                }
            }
        }

        return deleted;
    }

    private static void RunIncrementalVacuumAndCheckpointLocked(SqliteConnection conn)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA incremental_vacuum(256);
            PRAGMA wal_checkpoint(TRUNCATE);
            """;
        cmd.ExecuteNonQuery();
    }

    private static List<PinnedMomentRecord> ReadPinnedMoments(
        SqliteConnection conn,
        string whereClause,
        int limit,
        params (string Name, object Value)[] parameters)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT
                pm.id,
                pm.snapshot_id,
                pm.created_utc,
                pm.note,
                pm.tags,
                s.timestamp_utc,
                s.active_app_name,
                s.active_window_title
            FROM pinned_moments pm
            INNER JOIN snapshots s ON s.id = pm.snapshot_id
            WHERE {whereClause}
            ORDER BY pm.created_utc DESC, pm.id DESC
            LIMIT $limit;
            """;
        foreach ((string name, object val) in parameters)
        {
            cmd.Parameters.AddWithValue(name, val);
        }

        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));

        var list = new List<PinnedMomentRecord>();
        using SqliteDataReader reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new PinnedMomentRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetInt64(5),
                reader.GetString(6),
                reader.GetString(7)));
        }

        return list;
    }

    private static List<RecallSnapshotRecord> ReadSnapshotsWhereLocked(
        SqliteConnection conn,
        string whereClause,
        params (string Name, object Value)[] parameters)
    {
        var snapshots = new List<RecallSnapshotRecord>();
        var tabsBySnapshot = new Dictionary<long, List<RecallTabEntry>>();
        var clipsBySnapshot = new Dictionary<long, List<ClipboardSnippetRecord>>();

        using (SqliteCommand snapCmd = conn.CreateCommand())
        {
            snapCmd.CommandText = $"""
                SELECT id, timestamp_utc, active_app_name, active_window_title,
                       active_exe_path, active_doc_path, idle_duration_ms,
                       context_cluster_id, thumbnail_path, dwell_ms
                FROM snapshots s
                WHERE {whereClause}
                ORDER BY s.timestamp_utc ASC, s.id ASC;
                """;
            foreach ((string name, object val) in parameters)
            {
                snapCmd.Parameters.AddWithValue(name, val);
            }

            using SqliteDataReader reader = snapCmd.ExecuteReader();
            while (reader.Read())
            {
                long id = reader.GetInt64(0);
                var tabs = new List<RecallTabEntry>();
                var clips = new List<ClipboardSnippetRecord>();
                tabsBySnapshot[id] = tabs;
                clipsBySnapshot[id] = clips;
                snapshots.Add(new RecallSnapshotRecord(
                    id,
                    reader.GetInt64(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.GetInt64(6),
                    reader.IsDBNull(7) ? null : reader.GetInt64(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.GetInt64(9),
                    tabs,
                    clips));
            }
        }

        if (snapshots.Count == 0)
        {
            return snapshots;
        }

        using (SqliteCommand tabCmd = conn.CreateCommand())
        {
            tabCmd.CommandText = $"""
                SELECT bt.snapshot_id, bt.window_id, bt.tab_index, bt.url, bt.normalized_url,
                       bt.title, bt.domain, bt.is_active, bt.dwell_ms
                FROM browser_tabs bt
                INNER JOIN snapshots s ON s.id = bt.snapshot_id
                WHERE {whereClause}
                ORDER BY bt.snapshot_id ASC, bt.window_id ASC, bt.tab_index ASC;
                """;
            foreach ((string name, object val) in parameters)
            {
                tabCmd.Parameters.AddWithValue(name, val);
            }

            using SqliteDataReader reader = tabCmd.ExecuteReader();
            while (reader.Read())
            {
                long sid = reader.GetInt64(0);
                if (tabsBySnapshot.TryGetValue(sid, out List<RecallTabEntry>? list))
                {
                    list.Add(new RecallTabEntry(
                        reader.GetInt32(1),
                        reader.GetInt32(2),
                        reader.GetString(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetString(6),
                        reader.GetInt32(7) != 0,
                        reader.GetInt64(8)));
                }
            }
        }

        using (SqliteCommand clipCmd = conn.CreateCommand())
        {
            clipCmd.CommandText = $"""
                SELECT cs.id, cs.snapshot_id, cs.captured_utc, cs.kind, cs.app_name, cs.window_title, cs.content, cs.redacted_count
                FROM clipboard_snippets cs
                INNER JOIN snapshots s ON s.id = cs.snapshot_id
                WHERE {whereClause}
                ORDER BY cs.captured_utc ASC, cs.id ASC;
                """;
            foreach ((string name, object val) in parameters)
            {
                clipCmd.Parameters.AddWithValue(name, val);
            }

            using SqliteDataReader reader = clipCmd.ExecuteReader();
            while (reader.Read())
            {
                long sid = reader.GetInt64(1);
                if (clipsBySnapshot.TryGetValue(sid, out List<ClipboardSnippetRecord>? list))
                {
                    list.Add(new ClipboardSnippetRecord(
                        reader.GetInt64(0),
                        sid,
                        reader.GetInt64(2),
                        reader.GetString(3),
                        reader.GetString(4),
                        reader.GetString(5),
                        reader.GetString(6),
                        reader.GetInt32(7)));
                }
            }
        }

        return snapshots;
    }

    private static long ResolveOrCreateContextClusterLocked(
        SqliteConnection conn,
        SqliteTransaction tx,
        long timestampUtcMs,
        string activeAppName,
        string activeWindowTitle,
        string? activeDocPath,
        IReadOnlyList<RecallTabEntry> tabs)
    {
        (string clusterKey, string label, string primaryApp, string? dominantDomain, bool isBrowserOnly) =
            ContextClusterEngine.ClassifySnapshot(activeAppName, activeWindowTitle, activeDocPath, tabs);

        // 1. Return-merge within 10 minutes for exact same work unit (app+project or domain)
        using (SqliteCommand findSame = conn.CreateCommand())
        {
            findSame.Transaction = tx;
            findSame.CommandText = """
                SELECT id
                FROM context_clusters
                WHERE cluster_key = $key
                  AND ended_utc >= $minEnded
                ORDER BY ended_utc DESC
                LIMIT 1;
                """;
            findSame.Parameters.AddWithValue("$key", clusterKey);
            findSame.Parameters.AddWithValue("$minEnded", timestampUtcMs - ContextClusterEngine.ReturnMergeWindowMs);
            object? sameObj = findSame.ExecuteScalar();
            if (sameObj is not null and not DBNull)
            {
                long existingId = Convert.ToInt64(sameObj);
                UpdateClusterBoundsLocked(conn, tx, existingId, timestampUtcMs, dominantDomain);
                return existingId;
            }
        }

        // 2. If browser snapshot arrives within ±90s of an active non-browser work cluster, link them together!
        if (isBrowserOnly)
        {
            using SqliteCommand findWork = conn.CreateCommand();
            findWork.Transaction = tx;
            findWork.CommandText = """
                SELECT id
                FROM context_clusters
                WHERE cluster_key LIKE 'app:%'
                  AND ended_utc >= $minEnded
                ORDER BY ended_utc DESC
                LIMIT 1;
                """;
            findWork.Parameters.AddWithValue("$minEnded", timestampUtcMs - ContextClusterEngine.CoOccurrenceWindowMs);
            object? workObj = findWork.ExecuteScalar();
            if (workObj is not null and not DBNull)
            {
                long workClusterId = Convert.ToInt64(workObj);
                UpdateClusterBoundsLocked(conn, tx, workClusterId, timestampUtcMs, dominantDomain);
                return workClusterId;
            }
        }

        // 3. Create new cluster
        long newClusterId;
        using (SqliteCommand insert = conn.CreateCommand())
        {
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO context_clusters (label, primary_app, started_utc, ended_utc, cluster_key, dominant_domain, snapshot_count)
                VALUES ($label, $app, $ts, $ts, $key, $dom, 1)
                RETURNING id;
                """;
            insert.Parameters.AddWithValue("$label", label);
            insert.Parameters.AddWithValue("$app", primaryApp);
            insert.Parameters.AddWithValue("$ts", timestampUtcMs);
            insert.Parameters.AddWithValue("$key", clusterKey);
            insert.Parameters.AddWithValue("$dom", (object?)dominantDomain ?? DBNull.Value);
            newClusterId = Convert.ToInt64(insert.ExecuteScalar());
        }

        // 4. Reverse ±90s bridge: if desktop work cluster starts shortly after transient web research, pull those browser snapshots in
        if (!isBrowserOnly)
        {
            using SqliteCommand absorb = conn.CreateCommand();
            absorb.Transaction = tx;
            absorb.CommandText = """
                UPDATE snapshots
                SET context_cluster_id = $newCid
                WHERE timestamp_utc >= $minTs
                  AND context_cluster_id IN (
                      SELECT id FROM context_clusters
                      WHERE cluster_key LIKE 'web:%'
                        AND started_utc >= $minTs
                        AND id != $newCid
                  );

                DELETE FROM context_clusters
                WHERE id != $newCid
                  AND NOT EXISTS (SELECT 1 FROM snapshots WHERE context_cluster_id = context_clusters.id);
                """;
            absorb.Parameters.AddWithValue("$newCid", newClusterId);
            absorb.Parameters.AddWithValue("$minTs", timestampUtcMs - ContextClusterEngine.CoOccurrenceWindowMs);
            absorb.ExecuteNonQuery();
        }

        return newClusterId;
    }

    private static void UpdateClusterBoundsLocked(
        SqliteConnection conn,
        SqliteTransaction tx,
        long clusterId,
        long timestampUtcMs,
        string? dominantDomain)
    {
        using SqliteCommand upd = conn.CreateCommand();
        upd.Transaction = tx;
        upd.CommandText = """
            UPDATE context_clusters
            SET ended_utc = CASE WHEN $ts > ended_utc THEN $ts ELSE ended_utc END,
                started_utc = CASE WHEN $ts < started_utc THEN $ts ELSE started_utc END,
                dominant_domain = COALESCE(dominant_domain, $dom),
                snapshot_count = COALESCE(snapshot_count, 0) + 1
            WHERE id = $cid;
            """;
        upd.Parameters.AddWithValue("$ts", timestampUtcMs);
        upd.Parameters.AddWithValue("$dom", (object?)dominantDomain ?? DBNull.Value);
        upd.Parameters.AddWithValue("$cid", clusterId);
        upd.ExecuteNonQuery();
    }

    internal void MarkDeduplicationBreak()
    {
        lock (_writeLock)
        {
            _lastSignature = null;
        }
    }

    internal long GetSnapshotCount()
    {
        lock (_writeLock)
        {
            using SqliteConnection conn = OpenConnection();
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM snapshots;";
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    internal void MigrateLegacySnapshotsIfEmpty(SnapshotStore legacyStore)
    {
        if (GetSnapshotCount() > 0)
        {
            return;
        }

        IReadOnlyList<AutoSaveHistoryEntry> history = legacyStore.ListAutoSaveHistory();
        if (history.Count == 0 &&
            legacyStore.TryLoad(out SessionSnapshot? latest, out _) &&
            latest is not null &&
            !SnapshotStore.IsSnapshotEmpty(latest))
        {
            ImportLegacySnapshot(latest);
            return;
        }

        foreach (AutoSaveHistoryEntry entry in history.OrderBy(e => e.Snapshot.CapturedAtUtc))
        {
            if (!SnapshotStore.IsSnapshotEmpty(entry.Snapshot))
            {
                ImportLegacySnapshot(entry.Snapshot);
            }
        }
    }

    private void ImportLegacySnapshot(SessionSnapshot snap)
    {
        CapturedWindow? primary = snap.Windows.FirstOrDefault();
        string appName = primary is not null
            ? Path.GetFileName(primary.ExecutablePath)
            : (snap.ExplorerWindows.Count > 0 ? "explorer.exe" : "browser");
        string title = primary?.WindowTitle ??
            (snap.ExplorerWindows.FirstOrDefault()?.FolderPath ?? "Migrated Session");
        string? exePath = primary?.ExecutablePath;
        string? docPath = primary?.Arguments;

        var tabs = new List<RecallTabEntry>();
        if (snap.Browsers is not null)
        {
            int wid = 0;
            foreach (CapturedBrowserSession browser in snap.Browsers)
            {
                foreach (CapturedBrowserWindow win in browser.Windows)
                {
                    wid++;
                    foreach (CapturedBrowserTab tab in win.Tabs)
                    {
                        if (UrlNormalizer.IsNoiseUrl(tab.Url))
                        {
                            continue;
                        }

                        (string norm, string domain) = UrlNormalizer.Normalize(tab.Url);
                        tabs.Add(new RecallTabEntry(
                            wid,
                            tab.Index,
                            tab.Url,
                            norm,
                            string.IsNullOrWhiteSpace(tab.Title) ? domain : tab.Title!,
                            domain,
                            tab.Active,
                            0));
                    }
                }
            }
        }

        RecordSnapshotOrIncrementDwell(
            snap.CapturedAtUtc.ToUnixTimeMilliseconds(),
            appName,
            title,
            exePath,
            docPath,
            idleDurationMs: 0,
            tabs,
            elapsedDwellMs: 0);
    }

    internal static string ComputeStateSignature(
        string activeAppName,
        string activeWindowTitle,
        string? activeDocPath,
        IReadOnlyList<RecallTabEntry> tabs)
    {
        var sb = new StringBuilder();
        sb.Append(activeAppName).Append('|')
          .Append(activeWindowTitle).Append('|')
          .Append(activeDocPath ?? string.Empty);

        foreach (RecallTabEntry tab in tabs.OrderBy(t => t.WindowId).ThenBy(t => t.TabIndex))
        {
            sb.Append('\n')
              .Append(tab.NormalizedUrl)
              .Append('|')
              .Append(tab.IsActive ? '1' : '0');
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash);
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using SqliteCommand pragma = conn.CreateCommand();
        pragma.CommandText = """
            PRAGMA journal_mode=WAL;
            PRAGMA foreign_keys=ON;
            PRAGMA busy_timeout=5000;
            """;
        pragma.ExecuteNonQuery();
        return conn;
    }

    private static void ApplyMigrations(SqliteConnection conn)
    {
        using (SqliteCommand cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                PRAGMA auto_vacuum=INCREMENTAL;
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    applied_utc INTEGER NOT NULL,
                    description TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }

        int currentVersion = 0;
        using (SqliteCommand verCmd = conn.CreateCommand())
        {
            verCmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations;";
            currentVersion = Convert.ToInt32(verCmd.ExecuteScalar());
        }

        if (currentVersion < 1)
        {
            using SqliteTransaction tx = conn.BeginTransaction();
            using SqliteCommand migrate = conn.CreateCommand();
            migrate.Transaction = tx;
            migrate.CommandText = """
                CREATE TABLE IF NOT EXISTS context_clusters (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    label TEXT NOT NULL,
                    primary_app TEXT NOT NULL,
                    started_utc INTEGER NOT NULL,
                    ended_utc INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS snapshots (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    timestamp_utc INTEGER NOT NULL,
                    active_app_name TEXT NOT NULL,
                    active_window_title TEXT NOT NULL,
                    active_exe_path TEXT,
                    active_doc_path TEXT,
                    idle_duration_ms INTEGER DEFAULT 0,
                    context_cluster_id INTEGER REFERENCES context_clusters(id) ON DELETE SET NULL,
                    thumbnail_path TEXT,
                    dwell_ms INTEGER DEFAULT 0,
                    signature TEXT
                );

                CREATE INDEX IF NOT EXISTS idx_snapshots_timestamp ON snapshots(timestamp_utc DESC);
                CREATE INDEX IF NOT EXISTS idx_snapshots_cluster ON snapshots(context_cluster_id);

                CREATE TABLE IF NOT EXISTS browser_tabs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    window_id INTEGER NOT NULL,
                    tab_index INTEGER NOT NULL,
                    url TEXT NOT NULL,
                    normalized_url TEXT NOT NULL,
                    title TEXT NOT NULL,
                    domain TEXT NOT NULL,
                    is_active INTEGER DEFAULT 0,
                    dwell_ms INTEGER DEFAULT 0
                );

                CREATE INDEX IF NOT EXISTS idx_browser_tabs_snapshot ON browser_tabs(snapshot_id);
                CREATE INDEX IF NOT EXISTS idx_browser_tabs_domain ON browser_tabs(domain);
                CREATE INDEX IF NOT EXISTS idx_browser_tabs_normalized ON browser_tabs(normalized_url);

                CREATE TABLE IF NOT EXISTS pinned_moments (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    created_utc INTEGER NOT NULL,
                    note TEXT NOT NULL,
                    tags TEXT
                );

                CREATE INDEX IF NOT EXISTS idx_pinned_moments_snapshot ON pinned_moments(snapshot_id);

                CREATE TABLE IF NOT EXISTS privacy_rules (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    rule_type TEXT NOT NULL,
                    pattern TEXT NOT NULL UNIQUE,
                    is_enabled INTEGER DEFAULT 1
                );

                CREATE VIRTUAL TABLE IF NOT EXISTS recall_fts USING fts5(
                    title,
                    url,
                    domain,
                    app_name,
                    note,
                    content='',
                    contentless_delete=1,
                    tokenize='porter unicode61'
                );

                -- Keep recall_fts synchronized via disjoint rowid encoding:
                -- snapshot = id * 4 + 1, browser_tab = id * 4 + 2, pinned_moment = id * 4 + 3
                CREATE TRIGGER IF NOT EXISTS trg_snapshots_ai AFTER INSERT ON snapshots BEGIN
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4 + 1, new.active_window_title, COALESCE(new.active_doc_path, ''), '', new.active_app_name, '');
                END;

                CREATE TRIGGER IF NOT EXISTS trg_snapshots_au AFTER UPDATE OF active_window_title, active_app_name, active_doc_path ON snapshots BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4 + 1;
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4 + 1, new.active_window_title, COALESCE(new.active_doc_path, ''), '', new.active_app_name, '');
                END;

                CREATE TRIGGER IF NOT EXISTS trg_snapshots_ad AFTER DELETE ON snapshots BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4 + 1;
                END;

                CREATE TRIGGER IF NOT EXISTS trg_tabs_ai AFTER INSERT ON browser_tabs BEGIN
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4 + 2, new.title, new.normalized_url, new.domain, '', '');
                END;

                CREATE TRIGGER IF NOT EXISTS trg_tabs_au AFTER UPDATE OF title, normalized_url, domain ON browser_tabs BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4 + 2;
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4 + 2, new.title, new.normalized_url, new.domain, '', '');
                END;

                CREATE TRIGGER IF NOT EXISTS trg_tabs_ad AFTER DELETE ON browser_tabs BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4 + 2;
                END;

                CREATE TRIGGER IF NOT EXISTS trg_pins_ai AFTER INSERT ON pinned_moments BEGIN
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4 + 3, '', '', '', '', trim(new.note || ' ' || COALESCE(new.tags, '')));
                END;

                CREATE TRIGGER IF NOT EXISTS trg_pins_au AFTER UPDATE OF note, tags ON pinned_moments BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4 + 3;
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4 + 3, '', '', '', '', trim(new.note || ' ' || COALESCE(new.tags, '')));
                END;

                CREATE TRIGGER IF NOT EXISTS trg_pins_ad AFTER DELETE ON pinned_moments BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4 + 3;
                END;
                """;
            migrate.ExecuteNonQuery();

            using SqliteCommand recordMigration = conn.CreateCommand();
            recordMigration.Transaction = tx;
            recordMigration.CommandText = """
                INSERT INTO schema_migrations (version, applied_utc, description)
                VALUES ($ver, $ts, $desc);
                """;
            recordMigration.Parameters.AddWithValue("$ver", 1);
            recordMigration.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            recordMigration.Parameters.AddWithValue("$desc", "Initial Phase 1 SQLite WAL, FTS5, and privacy_rules schema");
            recordMigration.ExecuteNonQuery();

            tx.Commit();
            currentVersion = 1;
        }

        if (currentVersion < 2)
        {
            using SqliteTransaction tx = conn.BeginTransaction();
            using SqliteCommand migrate2 = conn.CreateCommand();
            migrate2.Transaction = tx;
            migrate2.CommandText = """
                ALTER TABLE context_clusters ADD COLUMN cluster_key TEXT;
                ALTER TABLE context_clusters ADD COLUMN dominant_domain TEXT;
                ALTER TABLE context_clusters ADD COLUMN snapshot_count INTEGER DEFAULT 1;
                CREATE INDEX IF NOT EXISTS idx_clusters_key_end ON context_clusters(cluster_key, ended_utc DESC);
                CREATE INDEX IF NOT EXISTS idx_clusters_ended ON context_clusters(ended_utc DESC);
                """;
            migrate2.ExecuteNonQuery();

            using SqliteCommand rec2 = conn.CreateCommand();
            rec2.Transaction = tx;
            rec2.CommandText = """
                INSERT INTO schema_migrations (version, applied_utc, description)
                VALUES ($ver, $ts, $desc);
                """;
            rec2.Parameters.AddWithValue("$ver", 2);
            rec2.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            rec2.Parameters.AddWithValue("$desc", "Phase 2 context_clusters linking metadata & indexes");
            rec2.ExecuteNonQuery();

            tx.Commit();
            currentVersion = 2;
        }

        if (currentVersion < 3)
        {
            using SqliteTransaction tx = conn.BeginTransaction();
            using SqliteCommand migrate3 = conn.CreateCommand();
            migrate3.Transaction = tx;
            migrate3.CommandText = """
                CREATE TABLE IF NOT EXISTS daily_recaps (
                    date_key TEXT PRIMARY KEY,
                    updated_utc INTEGER NOT NULL,
                    total_active_ms INTEGER NOT NULL,
                    metrics_json TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS archived_payloads (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    codec TEXT NOT NULL,
                    original_bytes INTEGER NOT NULL,
                    compressed_bytes INTEGER NOT NULL,
                    payload_blob BLOB NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_archived_payloads_snapshot ON archived_payloads(snapshot_id);
                """;
            migrate3.ExecuteNonQuery();

            using SqliteCommand rec3 = conn.CreateCommand();
            rec3.Transaction = tx;
            rec3.CommandText = """
                INSERT INTO schema_migrations (version, applied_utc, description)
                VALUES ($ver, $ts, $desc);
                """;
            rec3.Parameters.AddWithValue("$ver", 3);
            rec3.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            rec3.Parameters.AddWithValue("$desc", "Phase 4 daily_recaps cache & zstd archived_payloads");
            rec3.ExecuteNonQuery();

            tx.Commit();
            currentVersion = 3;
        }

        if (currentVersion < 4)
        {
            using SqliteTransaction tx = conn.BeginTransaction();
            using SqliteCommand migrate4 = conn.CreateCommand();
            migrate4.Transaction = tx;
            migrate4.CommandText = """
                CREATE TABLE IF NOT EXISTS clipboard_snippets (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    snapshot_id INTEGER NOT NULL REFERENCES snapshots(id) ON DELETE CASCADE,
                    captured_utc INTEGER NOT NULL,
                    kind TEXT NOT NULL,
                    app_name TEXT NOT NULL,
                    window_title TEXT NOT NULL,
                    content TEXT NOT NULL,
                    redacted_count INTEGER NOT NULL DEFAULT 0,
                    content_hash TEXT NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_clipboard_snapshot ON clipboard_snippets(snapshot_id, captured_utc ASC);
                CREATE INDEX IF NOT EXISTS idx_clipboard_captured ON clipboard_snippets(captured_utc DESC);

                CREATE TRIGGER IF NOT EXISTS trg_clip_ai AFTER INSERT ON clipboard_snippets BEGIN
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4, new.window_title, '', new.kind, new.app_name, new.content);
                END;

                CREATE TRIGGER IF NOT EXISTS trg_clip_au AFTER UPDATE OF window_title, kind, app_name, content ON clipboard_snippets BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4;
                    INSERT INTO recall_fts(rowid, title, url, domain, app_name, note)
                    VALUES (new.id * 4, new.window_title, '', new.kind, new.app_name, new.content);
                END;

                CREATE TRIGGER IF NOT EXISTS trg_clip_ad AFTER DELETE ON clipboard_snippets BEGIN
                    DELETE FROM recall_fts WHERE rowid = old.id * 4;
                END;
                """;
            migrate4.ExecuteNonQuery();

            using SqliteCommand rec4 = conn.CreateCommand();
            rec4.Transaction = tx;
            rec4.CommandText = """
                INSERT INTO schema_migrations (version, applied_utc, description)
                VALUES ($ver, $ts, $desc);
                """;
            rec4.Parameters.AddWithValue("$ver", 4);
            rec4.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            rec4.Parameters.AddWithValue("$desc", "Phase 5 secret-safe clipboard_snippets time capsule & FTS5 sync");
            rec4.ExecuteNonQuery();

            tx.Commit();
        }
    }

    private static void SeedDefaultRulesIfEmpty(SqliteConnection conn)
    {
        using SqliteCommand countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM privacy_rules;";
        long count = Convert.ToInt64(countCmd.ExecuteScalar());
        if (count > 0)
        {
            return;
        }

        using SqliteTransaction tx = conn.BeginTransaction();
        using SqliteCommand insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT OR IGNORE INTO privacy_rules (rule_type, pattern, is_enabled)
            VALUES ($type, $pattern, 1);
            """;
        SqliteParameter pType = insert.Parameters.Add("$type", SqliteType.Text);
        SqliteParameter pPat = insert.Parameters.Add("$pattern", SqliteType.Text);

        foreach ((string ruleType, string pattern) in PrivacyEngine.DefaultSeedRules)
        {
            pType.Value = ruleType;
            pPat.Value = pattern;
            insert.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private void LoadLastSnapshotState(SqliteConnection conn)
    {
        using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, signature, timestamp_utc FROM snapshots ORDER BY id DESC LIMIT 1;";
        using SqliteDataReader reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            _lastSnapshotId = reader.GetInt64(0);
            _lastSignature = reader.IsDBNull(1) ? null : reader.GetString(1);
            _lastSnapshotTimestampMs = reader.GetInt64(2);
        }
    }
}
