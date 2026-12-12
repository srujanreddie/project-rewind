using System.Drawing;
using System.Drawing.Drawing2D;

namespace ProjectRewind.App;

internal enum TimelineZoomLevel
{
    Day24h,
    Hour60m,
    Minute15m
}

internal sealed class TimelineScrubberControl : Control
{
    private const int ToolbarHeight = 34;
    private const int PreviewDebounceMs = 25; // <= 30 ms spec

    private readonly DateTimePicker _datePicker;
    private readonly Button _prevDayBtn;
    private readonly Button _nextDayBtn;
    private readonly Button _zoomDayBtn;
    private readonly Button _zoomHourBtn;
    private readonly Button _zoomMinBtn;
    private readonly Label _readoutLabel;
    private readonly System.Windows.Forms.Timer _previewDebounceTimer;

    private TimelineDayBucket? _bucket;
    private HashSet<DateOnly> _recordedDates = new();
    private TimelineZoomLevel _zoom = TimelineZoomLevel.Day24h;
    private long _viewStartMs;
    private long _viewEndMs;
    private long _playheadUtcMs;
    private long? _selectedSnapshotId;
    private bool _isDragging;
    private bool _suppressDateChange;

    public TimelineScrubberControl()
    {
        SetStyle(
            ControlStyles.Selectable |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        Height = 108;
        MinimumSize = new Size(400, 104);
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.TextPrimary;
        Font = new Font("Segoe UI", 9f);

        _previewDebounceTimer = new System.Windows.Forms.Timer { Interval = PreviewDebounceMs };
        _previewDebounceTimer.Tick += (_, _) =>
        {
            _previewDebounceTimer.Stop();
            if (_selectedSnapshotId is long sid)
            {
                SnapshotSelected?.Invoke(this, sid);
            }
        };

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = ToolbarHeight,
            BackColor = UiTheme.Surface,
            Padding = new Padding(12, 4, 12, 3),
            WrapContents = false
        };

        _prevDayBtn = MakeMiniBtn("<", 26);
        _prevDayBtn.Click += (_, _) => ShiftDay(-1);

        _datePicker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Width = 108,
            Margin = new Padding(4, 2, 4, 0),
            CalendarForeColor = UiTheme.TextPrimary,
            CalendarMonthBackground = UiTheme.Elevated
        };
        _datePicker.ValueChanged += (_, _) =>
        {
            if (!_suppressDateChange)
            {
                DateChanged?.Invoke(this, DateOnly.FromDateTime(_datePicker.Value.Date));
            }
        };

        _nextDayBtn = MakeMiniBtn(">", 26);
        _nextDayBtn.Click += (_, _) => ShiftDay(1);

        _zoomDayBtn = MakeMiniBtn("24h", 40);
        _zoomHourBtn = MakeMiniBtn("1h", 36);
        _zoomMinBtn = MakeMiniBtn("15m", 42);
        _zoomDayBtn.Margin = new Padding(14, 1, 3, 0);

        _zoomDayBtn.Click += (_, _) => SetZoom(TimelineZoomLevel.Day24h);
        _zoomHourBtn.Click += (_, _) => SetZoom(TimelineZoomLevel.Hour60m);
        _zoomMinBtn.Click += (_, _) => SetZoom(TimelineZoomLevel.Minute15m);

        _readoutLabel = new Label
        {
            AutoSize = true,
            ForeColor = Color.FromArgb(161, 161, 170),
            Margin = new Padding(14, 5, 0, 0),
            Text = "Timeline ready · Arrows: 1 snapshot · Shift+Arrows: 15m · Wheel: Zoom"
        };

        toolbar.Controls.AddRange(new Control[]
        {
            _prevDayBtn, _datePicker, _nextDayBtn,
            _zoomDayBtn, _zoomHourBtn, _zoomMinBtn,
            _readoutLabel
        });

        Controls.Add(toolbar);
        UpdateZoomButtonHighlight();
    }

    public event EventHandler<long>? SnapshotSelected;
    public event EventHandler<DateOnly>? DateChanged;

    internal DateOnly SelectedDate => DateOnly.FromDateTime(_datePicker.Value.Date);

    internal long? SelectedSnapshotId => _selectedSnapshotId;

    internal void SetRecordedDates(IEnumerable<DateOnly> dates)
    {
        _recordedDates = dates.ToHashSet();
        Invalidate();
    }

    internal void LoadBucket(TimelineDayBucket bucket, long? selectSnapshotId = null)
    {
        _bucket = bucket;

        _suppressDateChange = true;
        try
        {
            DateTime dt = bucket.LocalDate.ToDateTime(TimeOnly.MinValue);
            if (_datePicker.Value.Date != dt.Date)
            {
                _datePicker.Value = dt;
            }
        }
        finally
        {
            _suppressDateChange = false;
        }

        if (selectSnapshotId.HasValue)
        {
            TimelineBucketItem? found = bucket.Snapshots.FirstOrDefault(s => s.SnapshotId == selectSnapshotId.Value);
            if (found is not null)
            {
                _selectedSnapshotId = found.SnapshotId;
                _playheadUtcMs = found.TimestampUtcMs;
            }
        }
        else if (bucket.Snapshots.Count > 0)
        {
            TimelineBucketItem last = bucket.Snapshots[^1];
            _selectedSnapshotId = last.SnapshotId;
            _playheadUtcMs = last.TimestampUtcMs;
        }
        else
        {
            _selectedSnapshotId = null;
            _playheadUtcMs = bucket.EndUtcMs;
        }

        RecomputeViewport();
        UpdateReadout();
        Invalidate();
    }

    internal void SetZoom(TimelineZoomLevel zoom)
    {
        _zoom = zoom;
        RecomputeViewport();
        UpdateZoomButtonHighlight();
        Invalidate();
    }

    internal void JumpToSnapshot(long snapshotId, long timestampUtcMs)
    {
        _selectedSnapshotId = snapshotId;
        _playheadUtcMs = timestampUtcMs;
        RecomputeViewport();
        UpdateReadout();
        Invalidate();
        SnapshotSelected?.Invoke(this, snapshotId);
    }

    private void ShiftDay(int deltaDays)
    {
        DateOnly next = SelectedDate.AddDays(deltaDays);
        DateChanged?.Invoke(this, next);
    }

    private void RecomputeViewport()
    {
        if (_bucket is null)
        {
            return;
        }

        long fullSpan = Math.Max(1, _bucket.EndUtcMs - _bucket.StartUtcMs);
        long desiredSpan = _zoom switch
        {
            TimelineZoomLevel.Hour60m => 3_600_000L,
            TimelineZoomLevel.Minute15m => 900_000L,
            _ => fullSpan
        };

        if (desiredSpan >= fullSpan)
        {
            _viewStartMs = _bucket.StartUtcMs;
            _viewEndMs = _bucket.EndUtcMs;
            return;
        }

        long center = Math.Clamp(_playheadUtcMs, _bucket.StartUtcMs, _bucket.EndUtcMs);
        long start = center - desiredSpan / 2;
        if (start < _bucket.StartUtcMs)
        {
            start = _bucket.StartUtcMs;
        }

        long end = start + desiredSpan;
        if (end > _bucket.EndUtcMs)
        {
            end = _bucket.EndUtcMs;
            start = Math.Max(_bucket.StartUtcMs, end - desiredSpan);
        }

        _viewStartMs = start;
        _viewEndMs = end;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        Keys code = keyData & Keys.KeyCode;
        return code is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_bucket is null || _bucket.Snapshots.Count == 0)
        {
            return;
        }

        if (e.KeyCode == Keys.Home)
        {
            SelectSnapshotItem(_bucket.Snapshots[0]);
            e.Handled = true;
            return;
        }

        if (e.KeyCode == Keys.End)
        {
            SelectSnapshotItem(_bucket.Snapshots[^1]);
            e.Handled = true;
            return;
        }

        if (e.KeyCode is Keys.Left or Keys.Right)
        {
            int dir = e.KeyCode == Keys.Right ? 1 : -1;
            if (e.Shift)
            {
                long targetMs = _playheadUtcMs + dir * 900_000L; // Shift+Arrow steps 15 minutes
                TimelineBucketItem nearest = FindNearestSnapshot(_bucket.Snapshots, targetMs);
                SelectSnapshotItem(nearest);
            }
            else
            {
                int currentIdx = FindSnapshotIndex(_bucket.Snapshots, _selectedSnapshotId);
                int nextIdx = currentIdx < 0
                    ? _bucket.Snapshots.Count - 1
                    : Math.Clamp(currentIdx + dir, 0, _bucket.Snapshots.Count - 1);
                SelectSnapshotItem(_bucket.Snapshots[nextIdx]);
            }

            e.Handled = true;
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button == MouseButtons.Left && e.Y >= ToolbarHeight)
        {
            _isDragging = true;
            ScrubToPixelX(e.X);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDragging)
        {
            ScrubToPixelX(e.X);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            _isDragging = false;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta > 0)
        {
            SetZoom(_zoom switch
            {
                TimelineZoomLevel.Day24h => TimelineZoomLevel.Hour60m,
                _ => TimelineZoomLevel.Minute15m
            });
        }
        else if (e.Delta < 0)
        {
            SetZoom(_zoom switch
            {
                TimelineZoomLevel.Minute15m => TimelineZoomLevel.Hour60m,
                _ => TimelineZoomLevel.Day24h
            });
        }
    }

    private void ScrubToPixelX(int x)
    {
        if (_bucket is null || _bucket.Snapshots.Count == 0 || Width <= 24)
        {
            return;
        }

        Rectangle track = GetTrackBounds();
        double ratio = Math.Clamp((double)(x - track.Left) / Math.Max(1, track.Width), 0.0, 1.0);
        long targetMs = _viewStartMs + (long)((_viewEndMs - _viewStartMs) * ratio);

        TimelineBucketItem nearest = FindNearestSnapshot(_bucket.Snapshots, targetMs);
        SelectSnapshotItem(nearest);
    }

    private void SelectSnapshotItem(TimelineBucketItem item)
    {
        _selectedSnapshotId = item.SnapshotId;
        _playheadUtcMs = item.TimestampUtcMs;
        if (_playheadUtcMs < _viewStartMs || _playheadUtcMs > _viewEndMs)
        {
            RecomputeViewport();
        }

        UpdateReadout(item);
        Invalidate();

        _previewDebounceTimer.Stop();
        _previewDebounceTimer.Start();
    }

    private Rectangle GetTrackBounds()
        => new(16, ToolbarHeight + 14, Math.Max(40, Width - 32), Math.Max(26, Height - ToolbarHeight - 36));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Rectangle track = GetTrackBounds();
        using var trackBg = new SolidBrush(UiTheme.Surface);
        using var borderPen = new Pen(UiTheme.Border, 1f);
        g.FillRectangle(trackBg, track);
        g.DrawRectangle(borderPen, track);

        long span = Math.Max(1, _viewEndMs - _viewStartMs);
        DrawTimeTicks(g, track, span);

        if (_bucket is not null && _bucket.Snapshots.Count > 0)
        {
            for (int i = 0; i < _bucket.Snapshots.Count; i++)
            {
                TimelineBucketItem item = _bucket.Snapshots[i];
                long segEnd = item.TimestampUtcMs + Math.Max(item.DwellMs, 15_000L);
                if (segEnd < _viewStartMs || item.TimestampUtcMs > _viewEndMs)
                {
                    continue;
                }

                float x1 = track.Left + (float)Math.Clamp((double)(item.TimestampUtcMs - _viewStartMs) / span, 0.0, 1.0) * track.Width;
                float x2 = track.Left + (float)Math.Clamp((double)(segEnd - _viewStartMs) / span, 0.0, 1.0) * track.Width;
                float segW = Math.Max(3f, x2 - x1);

                Color segColor = GetCategoryColor(item.ActiveAppName);
                using var segBrush = new SolidBrush(Color.FromArgb(215, segColor));
                g.FillRectangle(segBrush, x1, track.Top + 6, segW, Math.Max(6, track.Height - 12));

                if (item.ClipboardCount > 0)
                {
                    using var clipBrush = new SolidBrush(UiTheme.TextPrimary);
                    g.FillRectangle(clipBrush, x1, track.Bottom - 5, Math.Max(4f, Math.Min(segW, 8f)), 3);
                }
            }

            // Crisp monochrome pinned moment diamond markers
            foreach (PinnedMomentRecord pin in _bucket.PinnedMoments)
            {
                if (pin.SnapshotTimestampUtcMs < _viewStartMs || pin.SnapshotTimestampUtcMs > _viewEndMs)
                {
                    continue;
                }

                float px = track.Left + (float)((double)(pin.SnapshotTimestampUtcMs - _viewStartMs) / span) * track.Width;
                float py = track.Top + track.Height / 2f;
                using var glowBrush = new SolidBrush(Color.FromArgb(65, 255, 255, 255));
                using var coreBrush = new SolidBrush(UiTheme.TextPrimary);
                g.FillEllipse(glowBrush, px - 7, py - 7, 14, 14);
                PointF[] diamond =
                {
                    new(px, py - 5),
                    new(px + 5, py),
                    new(px, py + 5),
                    new(px - 5, py)
                };
                g.FillPolygon(coreBrush, diamond);
            }

            // Playhead needle
            if (_playheadUtcMs >= _viewStartMs && _playheadUtcMs <= _viewEndMs)
            {
                float hx = track.Left + (float)((double)(_playheadUtcMs - _viewStartMs) / span) * track.Width;
                using var headPen = new Pen(UiTheme.TextPrimary, 1.8f);
                g.DrawLine(headPen, hx, track.Top - 5, hx, track.Bottom + 3);
                using var capBrush = new SolidBrush(UiTheme.TextPrimary);
                PointF[] tri = { new(hx - 5, track.Top - 7), new(hx + 5, track.Top - 7), new(hx, track.Top - 1) };
                g.FillPolygon(capBrush, tri);
            }
        }
        else
        {
            using var mutedBrush = new SolidBrush(Color.FromArgb(113, 113, 122));
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("No captured activity for selected date", Font, mutedBrush, track, sf);
        }
    }

    private void DrawTimeTicks(Graphics g, Rectangle track, long span)
    {
        int divisions = _zoom == TimelineZoomLevel.Day24h ? 8 : 6;
        using var tickPen = new Pen(Color.FromArgb(38, 38, 48), 1f);
        using var labelBrush = new SolidBrush(Color.FromArgb(130, 130, 145));
        using var tickFont = new Font("Segoe UI", 7.5f);

        for (int i = 0; i <= divisions; i++)
        {
            float tx = track.Left + (float)i / divisions * track.Width;
            g.DrawLine(tickPen, tx, track.Top, tx, track.Bottom);
            long tickMs = _viewStartMs + (long)(span * ((double)i / divisions));
            string label = DateTimeOffset.FromUnixTimeMilliseconds(tickMs).ToLocalTime().ToString("HH:mm");
            float drawX = i == divisions ? tx - 30 : (i == 0 ? tx : tx - 14);
            g.DrawString(label, tickFont, labelBrush, drawX, track.Bottom + 3);
        }
    }

    private void UpdateReadout(TimelineBucketItem? activeItem = null)
    {
        if (_bucket is null)
        {
            return;
        }

        if (activeItem is null && _selectedSnapshotId is long sid)
        {
            activeItem = _bucket.Snapshots.FirstOrDefault(s => s.SnapshotId == sid);
        }

        if (activeItem is null)
        {
            bool hasHistory = _recordedDates.Contains(_bucket.LocalDate);
            _readoutLabel.Text = hasHistory
                ? $"{_bucket.LocalDate:MMM dd} · {_bucket.Snapshots.Count} snapshot(s)"
                : $"{_bucket.LocalDate:MMM dd} · No recorded history";
            return;
        }

        string timeStr = DateTimeOffset.FromUnixTimeMilliseconds(activeItem.TimestampUtcMs).ToLocalTime().ToString("HH:mm:ss");
        string pinFlag = activeItem.HasPin ? " ★ PINNED" : string.Empty;
        _readoutLabel.Text = $"{timeStr} · {activeItem.ActiveAppName} — {activeItem.ActiveWindowTitle}{pinFlag}";
    }

    private void UpdateZoomButtonHighlight()
    {
        ApplyZoomStyle(_zoomDayBtn, _zoom == TimelineZoomLevel.Day24h);
        ApplyZoomStyle(_zoomHourBtn, _zoom == TimelineZoomLevel.Hour60m);
        ApplyZoomStyle(_zoomMinBtn, _zoom == TimelineZoomLevel.Minute15m);
    }

    private static void ApplyZoomStyle(Button btn, bool active)
    {
        btn.BackColor = active ? UiTheme.PrimaryButtonBack : UiTheme.Elevated;
        btn.ForeColor = active ? UiTheme.PrimaryButtonFore : UiTheme.TextPrimary;
    }

    private static Button MakeMiniBtn(string text, int width)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = 24,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(2, 1, 2, 0),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private static Color GetCategoryColor(string appName)
    {
        if (ContextClusterEngine.IsBrowserApp(appName))
        {
            return Color.FromArgb(165, 165, 174);
        }

        string lower = appName.ToLowerInvariant();
        if (lower.Contains("code") || lower.Contains("devenv") || lower.Contains("rider") || lower.Contains("cursor"))
        {
            return Color.FromArgb(228, 228, 234);
        }

        if (lower.Contains("acrobat") || lower.Contains("pdf") || lower.Contains("obsidian") || lower.Contains("winword") || lower.Contains("notepad"))
        {
            return Color.FromArgb(128, 128, 138);
        }

        if (lower.Contains("terminal") || lower.Contains("powershell") || lower.Contains("cmd") || lower.Contains("explorer"))
        {
            return Color.FromArgb(96, 96, 106);
        }

        return Color.FromArgb(72, 72, 82);
    }

    internal static TimelineBucketItem FindNearestSnapshot(IReadOnlyList<TimelineBucketItem> items, long targetUtcMs)
    {
        int lo = 0;
        int hi = items.Count - 1;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (items[mid].TimestampUtcMs < targetUtcMs)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        if (lo > 0 && Math.Abs(items[lo - 1].TimestampUtcMs - targetUtcMs) < Math.Abs(items[lo].TimestampUtcMs - targetUtcMs))
        {
            return items[lo - 1];
        }

        return items[lo];
    }

    private static int FindSnapshotIndex(IReadOnlyList<TimelineBucketItem> items, long? snapshotId)
    {
        if (!snapshotId.HasValue)
        {
            return -1;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].SnapshotId == snapshotId.Value)
            {
                return i;
            }
        }

        return -1;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _previewDebounceTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
