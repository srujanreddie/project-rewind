using System.Drawing;
using System.Drawing.Drawing2D;

namespace ProjectRewind.App;

internal sealed class DailyRecapForm : Form
{
    private readonly SqliteRecallStore _store;
    private readonly Action<long> _onJumpToCluster;
    private readonly Action<DateOnly> _onExportDay;
    private readonly DateTimePicker _datePicker;
    private readonly Label _activeTimeValue;
    private readonly Label _clustersCountValue;
    private readonly Label _domainsCountValue;
    private readonly Label _pinsCountValue;
    private readonly HorizontalBarChartPanel _appsChart;
    private readonly HorizontalBarChartPanel _domainsChart;
    private readonly ListView _keyPagesList;
    private readonly ListView _clustersList;

    private DailyRecapReport? _current;

    public DailyRecapForm(
        SqliteRecallStore store,
        DateOnly initialDate,
        Action<long> onJumpToCluster,
        Action<DateOnly> onExportDay)
    {
        _store = store;
        _onJumpToCluster = onJumpToCluster;
        _onExportDay = onExportDay;

        Text = "Project Rewind — Daily Recap Dashboard";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(980, 680);
        MinimumSize = new Size(820, 560);
        BackColor = Color.FromArgb(16, 16, 20);
        ForeColor = Color.FromArgb(244, 244, 245);
        Font = new Font("Segoe UI", 9.5f);

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(24, 24, 30),
            Padding = new Padding(12, 8, 12, 6)
        };

        var titleLbl = new Label
        {
            Text = "Recap Date:",
            AutoSize = true,
            Margin = new Padding(0, 5, 8, 0),
            Font = new Font("Segoe UI Semibold", 10f)
        };

        _datePicker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Short,
            Width = 120,
            Value = initialDate.ToDateTime(TimeOnly.MinValue),
            Margin = new Padding(0, 2, 12, 0)
        };
        _datePicker.ValueChanged += (_, _) => LoadDate(DateOnly.FromDateTime(_datePicker.Value.Date));

        var refreshBtn = MakeButton("Recompute", Color.FromArgb(39, 39, 48), Color.White);
        refreshBtn.Click += (_, _) => LoadDate(DateOnly.FromDateTime(_datePicker.Value.Date));

        var exportDayBtn = MakeButton("Export This Day...", Color.FromArgb(37, 99, 235), Color.White);
        exportDayBtn.Click += (_, _) => _onExportDay(DateOnly.FromDateTime(_datePicker.Value.Date));

        var jumpClusterBtn = MakeButton("Jump to Selected Cluster", Color.FromArgb(234, 88, 12), Color.White);
        jumpClusterBtn.Click += (_, _) => JumpToSelectedCluster();

        topBar.Controls.AddRange(new Control[] { titleLbl, _datePicker, refreshBtn, exportDayBtn, jumpClusterBtn });

        var kpiPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = 4,
            Padding = new Padding(12, 8, 12, 4),
            BackColor = Color.FromArgb(16, 16, 20)
        };
        for (int i = 0; i < 4; i++)
        {
            kpiPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        _activeTimeValue = AddKpiCard(kpiPanel, 0, "Total Active Time", Color.FromArgb(59, 130, 246));
        _clustersCountValue = AddKpiCard(kpiPanel, 1, "Context Clusters", Color.FromArgb(16, 185, 129));
        _domainsCountValue = AddKpiCard(kpiPanel, 2, "Top Domains Tracked", Color.FromArgb(168, 85, 247));
        _pinsCountValue = AddKpiCard(kpiPanel, 3, "Pinned Moments", Color.FromArgb(249, 115, 22));

        var bodyGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(12, 4, 12, 12)
        };
        bodyGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        bodyGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        bodyGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 52f));
        bodyGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 48f));

        _appsChart = new HorizontalBarChartPanel("Top Desktop Applications", Color.FromArgb(59, 130, 246));
        _domainsChart = new HorizontalBarChartPanel("Top 10 Domains", Color.FromArgb(16, 185, 129));

        _keyPagesList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = Color.FromArgb(26, 26, 33),
            ForeColor = Color.FromArgb(244, 244, 245),
            BorderStyle = BorderStyle.FixedSingle,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _keyPagesList.Columns.Add("Key Page / Highlight", 230);
        _keyPagesList.Columns.Add("Dwell", 75);
        _keyPagesList.Columns.Add("Visits", 55);

        _clustersList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            BackColor = Color.FromArgb(26, 26, 33),
            ForeColor = Color.FromArgb(244, 244, 245),
            BorderStyle = BorderStyle.FixedSingle,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _clustersList.Columns.Add("Context Cluster", 240);
        _clustersList.Columns.Add("Duration", 75);
        _clustersList.Columns.Add("Tabs", 55);
        _clustersList.DoubleClick += (_, _) => JumpToSelectedCluster();

        bodyGrid.Controls.Add(_appsChart, 0, 0);
        bodyGrid.Controls.Add(_domainsChart, 1, 0);
        bodyGrid.Controls.Add(WrapWithHeader("Key Pages Visited", _keyPagesList), 0, 1);
        bodyGrid.Controls.Add(WrapWithHeader("Context Clusters (Double-click to Jump)", _clustersList), 1, 1);

        Controls.Add(bodyGrid);
        Controls.Add(kpiPanel);
        Controls.Add(topBar);

        LoadDate(initialDate);
    }

    private void LoadDate(DateOnly date)
    {
        _current = DailyRecapService.BuildAndCacheRecap(_store, date);
        _activeTimeValue.Text = DailyRecapService.FormatDuration(_current.TotalActiveMs);
        _clustersCountValue.Text = _current.Clusters.Count.ToString();
        _domainsCountValue.Text = _current.TopDomains.Count.ToString();
        _pinsCountValue.Text = _current.PinnedMoments.Count.ToString();

        _appsChart.SetItems(_current.TopApps);
        _domainsChart.SetItems(_current.TopDomains);

        _keyPagesList.BeginUpdate();
        try
        {
            _keyPagesList.Items.Clear();
            foreach (DailyMetricItem page in _current.KeyPagesVisited)
            {
                _keyPagesList.Items.Add(new ListViewItem(new[]
                {
                    page.Name,
                    DailyRecapService.FormatDuration(page.DwellMs),
                    page.VisitCount.ToString()
                }));
            }
        }
        finally
        {
            _keyPagesList.EndUpdate();
        }

        _clustersList.BeginUpdate();
        try
        {
            _clustersList.Items.Clear();
            foreach (ContextClusterSummary cluster in _current.Clusters)
            {
                long dur = Math.Max(cluster.TotalDwellMs, cluster.EndedUtcMs - cluster.StartedUtcMs);
                _clustersList.Items.Add(new ListViewItem(new[]
                {
                    cluster.Label,
                    DailyRecapService.FormatDuration(dur),
                    cluster.LinkedTabCount.ToString()
                })
                {
                    Tag = cluster.Id
                });
            }
        }
        finally
        {
            _clustersList.EndUpdate();
        }
    }

    private void JumpToSelectedCluster()
    {
        if (_clustersList.SelectedItems.Count == 0 || _clustersList.SelectedItems[0].Tag is not long cid)
        {
            return;
        }

        _onJumpToCluster(cid);
        Close();
    }

    private static Label AddKpiCard(TableLayoutPanel grid, int col, string title, Color accent)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(4),
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Color.FromArgb(24, 24, 30)
        };
        var bar = new Panel { Dock = DockStyle.Left, Width = 4, BackColor = accent };
        var lblTitle = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            Height = 18,
            ForeColor = Color.FromArgb(161, 161, 170),
            Font = new Font("Segoe UI", 8.5f),
            Padding = new Padding(8, 0, 0, 0)
        };
        var lblVal = new Label
        {
            Text = "0",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(244, 244, 245),
            Font = new Font("Segoe UI Semibold", 15f),
            Padding = new Padding(8, 0, 0, 0)
        };

        card.Controls.Add(lblVal);
        card.Controls.Add(lblTitle);
        card.Controls.Add(bar);
        grid.Controls.Add(card, col, 0);
        return lblVal;
    }

    private static Panel WrapWithHeader(string title, Control child)
    {
        var p = new Panel { Dock = DockStyle.Fill, Margin = new Padding(4), BackColor = Color.FromArgb(22, 22, 28) };
        var hdr = new Label
        {
            Text = title,
            Dock = DockStyle.Top,
            Height = 26,
            Padding = new Padding(8, 4, 0, 0),
            Font = new Font("Segoe UI Semibold", 9.5f),
            ForeColor = Color.FromArgb(244, 244, 245)
        };
        p.Controls.Add(child);
        p.Controls.Add(hdr);
        return p;
    }

    private static Button MakeButton(string text, Color back, Color fore)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 28,
            Padding = new Padding(10, 2, 10, 2),
            Margin = new Padding(0, 1, 8, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private sealed class HorizontalBarChartPanel : Panel
    {
        private readonly string _title;
        private readonly Color _barColor;
        private IReadOnlyList<DailyMetricItem> _items = Array.Empty<DailyMetricItem>();

        public HorizontalBarChartPanel(string title, Color barColor)
        {
            _title = title;
            _barColor = barColor;
            Dock = DockStyle.Fill;
            Margin = new Padding(4);
            BackColor = Color.FromArgb(22, 22, 28);
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        public void SetItems(IReadOnlyList<DailyMetricItem> items)
        {
            _items = items;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using var titleBrush = new SolidBrush(Color.FromArgb(244, 244, 245));
            using var titleFont = new Font("Segoe UI Semibold", 9.5f);
            g.DrawString(_title, titleFont, titleBrush, 10, 8);

            if (_items.Count == 0)
            {
                using var muted = new SolidBrush(Color.FromArgb(113, 113, 122));
                g.DrawString("No activity recorded for this date.", Font, muted, 10, 40);
                return;
            }

            long maxDwell = Math.Max(1, _items.Max(i => i.DwellMs));
            int topOffset = 34;
            int maxRows = Math.Min(_items.Count, 8);
            int rowH = Math.Max(22, (Height - topOffset - 10) / Math.Max(1, maxRows));
            int labelWidth = 140;
            int durWidth = 65;
            int trackWidth = Math.Max(40, Width - labelWidth - durWidth - 28);

            using var labelBrush = new SolidBrush(Color.FromArgb(212, 212, 216));
            using var durBrush = new SolidBrush(Color.FromArgb(161, 161, 170));
            using var trackBrush = new SolidBrush(Color.FromArgb(34, 34, 42));
            using var fillBrush = new SolidBrush(_barColor);

            for (int i = 0; i < maxRows; i++)
            {
                DailyMetricItem item = _items[i];
                int y = topOffset + i * rowH;
                string name = item.Name.Length > 20 ? item.Name[..19] + "…" : item.Name;
                g.DrawString(name, Font, labelBrush, 10, y + 2);

                int barX = labelWidth + 12;
                int barY = y + 4;
                int barH = Math.Max(10, rowH - 10);
                g.FillRectangle(trackBrush, barX, barY, trackWidth, barH);

                int fillW = Math.Max(3, (int)Math.Round(trackWidth * ((double)item.DwellMs / maxDwell)));
                g.FillRectangle(fillBrush, barX, barY, fillW, barH);

                string dur = DailyRecapService.FormatDuration(item.DwellMs);
                g.DrawString(dur, Font, durBrush, barX + trackWidth + 6, y + 2);
            }
        }
    }
}
