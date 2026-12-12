using System.Drawing;

namespace ProjectRewind.App;

internal sealed class MainForm : Form
{
    private readonly TrayAppContext _controller;
    private readonly System.Windows.Forms.Timer _statusTimer;

    private readonly Button _saveNowButton;
    private readonly Button _restoreSelectedButton;
    private readonly Button _pauseResumeButton;
    private readonly Button _pinMomentButton;
    private readonly Button _dailyRecapButton;
    private readonly Button _exportButton;
    private readonly Button _toolsButton;
    private readonly ContextMenuStrip _toolsMenu;
    private readonly ToolStripMenuItem _refreshLiveMenuItem;
    private readonly ToolStripMenuItem _extensionMenuItem;

    private readonly TextBox _searchBox;
    private readonly Button _searchButton;
    private readonly Button _pinnedFilterButton;
    private readonly Button _clipboardFilterButton;
    private readonly Button _clearSearchButton;

    private readonly CheckBox _autoSaveCheckBox;
    private readonly ComboBox _intervalComboBox;
    private readonly ComboBox _layoutPresetComboBox;
    private readonly NumericUpDown _dwellSecondsUpDown;
    private readonly CheckBox _startWithWindowsCheckBox;
    private readonly CheckBox _minimizeToTrayCheckBox;
    private readonly CheckBox _contextViewOnlyCheckBox;

    private readonly ListBox _workspaceListBox;
    private readonly TextBox _workspaceNameBox;
    private readonly Button _saveWorkspaceButton;
    private readonly Button _restoreWorkspaceButton;
    private readonly Button _renameWorkspaceButton;
    private readonly Button _deleteWorkspaceButton;

    private readonly Label _previewHeaderLabel;
    private readonly Button _selectAllButton;
    private readonly Button _selectNoneButton;
    private readonly Button _jumpToTimelineButton;
    private readonly ListView _previewListView;
    private readonly ListView _searchResultsListView;
    private readonly TimelineScrubberControl _timelineScrubber;

    private readonly ToolStripStatusLabel _recordingStatusLabel;
    private readonly ToolStripStatusLabel _bridgeStatusLabel;
    private readonly ToolStripStatusLabel _lastSavedLabel;
    private readonly ToolStripStatusLabel _nextAutoSaveLabel;
    private readonly ToolStripStatusLabel _actionStatusLabel;

    private readonly List<WorkspaceListEntry> _workspaceEntries = new();
    private SessionSnapshot? _displayedSnapshot;
    private ContextClusterDetail? _displayedClusterDetail;
    private WorkspaceRestorePlan? _displayedClusterPlan;
    private RecallSnapshotRecord? _displayedRecallSnapshot;
    private bool _isSearchMode;
    private bool _isPinnedFilterActive;
    private bool _isClipboardFilterActive;
    private bool _isShowingLivePreview;
    private bool _suppressUiEvents;
    private bool _previewReady;
    private bool _shownMinimizeHint;

    private sealed record IntervalOption(string Label, int Seconds)
    {
        public override string ToString() => Label;
    }

    private sealed record LayoutOption(string Label, RestoreLayoutPreset Preset)
    {
        public override string ToString() => Label;
    }

    private sealed record WorkspaceListEntry(
        string DisplayText,
        bool IsLatestAutoSave,
        NamedWorkspace? Workspace,
        AutoSaveHistoryEntry? AutoSaveHistory = null,
        ContextClusterSummary? ContextCluster = null)
    {
        public override string ToString() => DisplayText;
    }

    private sealed record PreviewRowTag(
        PreviewRowKind Kind,
        int Index,
        int BrowserIndex = -1,
        int WindowIndex = -1,
        int TabIndex = -1);

    private enum PreviewRowKind
    {
        Window,
        Explorer,
        BrowserTab,
        ClusterApp,
        ClusterTab,
        TimelineApp,
        TimelineTab,
        ClipboardSnippet
    }

    public MainForm(TrayAppContext controller)
    {
        _controller = controller;

        Text = "Project Rewind";
        Icon = _controller.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(980, 680);
        Size = new Size(1180, 780);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.TextPrimary;

        // Top control panel (Minimal Monochrome)
        var topPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12, 10, 12, 8),
            BackColor = UiTheme.Surface
        };

        var topStack = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2
        };

        var actionRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 0, 0, 6)
        };

        _saveNowButton = CreateButton("Save Snapshot", primary: true);
        _saveNowButton.Click += async (_, _) => await RunBusyActionAsync(SaveSnapshotNowAsync);

        _restoreSelectedButton = CreateButton("Restore Selected");
        _restoreSelectedButton.Click += async (_, _) => await RunBusyActionAsync(RestoreSelectedItemsAsync);

        _pinMomentButton = CreateButton("Pin (Ctrl+Shift+M)");
        _pinMomentButton.Click += async (_, _) => await _controller.TriggerQuickPinOverlayAsync();

        _pauseResumeButton = CreateButton("Pause (Ctrl+Shift+P)");
        _pauseResumeButton.Click += (_, _) => _controller.ToggleManualRecordingPause();

        _dailyRecapButton = CreateButton("Recap");
        _dailyRecapButton.Click += (_, _) => _controller.ShowDailyRecapDialog(
            _timelineScrubber?.SelectedDate ?? DateOnly.FromDateTime(DateTime.Now),
            JumpToClusterById);

        _exportButton = CreateButton("Export...");
        _exportButton.Click += (_, _) => OpenExportModal();

        _toolsMenu = new ContextMenuStrip
        {
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary,
            ShowImageMargin = false
        };
        _refreshLiveMenuItem = new ToolStripMenuItem("Refresh Live Preview");
        _refreshLiveMenuItem.Click += async (_, _) => await RunBusyActionAsync(RefreshLivePreviewAsync);
        _extensionMenuItem = new ToolStripMenuItem("Browser Extension...");
        _extensionMenuItem.Click += (_, _) => _controller.ShowBrowserExtensionSetup();
        var privacyMenuItem = new ToolStripMenuItem("Privacy Rules...");
        privacyMenuItem.Click += (_, _) => _controller.ShowPrivacyRulesDialog();
        var storageMenuItem = new ToolStripMenuItem("Storage & Retention...");
        storageMenuItem.Click += (_, _) => _controller.ShowStorageSettingsDialog();
        var folderMenuItem = new ToolStripMenuItem("Open Data Folder");
        folderMenuItem.Click += (_, _) => _controller.OpenDataFolder();

        _toolsMenu.Items.AddRange(new ToolStripItem[]
        {
            _refreshLiveMenuItem,
            _extensionMenuItem,
            new ToolStripSeparator(),
            privacyMenuItem,
            storageMenuItem,
            folderMenuItem
        });

        _toolsButton = CreateButton("Tools ▾");
        _toolsButton.Click += (_, _) => _toolsMenu.Show(_toolsButton, new Point(0, _toolsButton.Height));

        actionRow.Controls.AddRange(new Control[]
        {
            _saveNowButton, _restoreSelectedButton, _pinMomentButton, _pauseResumeButton,
            _dailyRecapButton, _exportButton, _toolsButton
        });

        var settingsRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0)
        };

        _autoSaveCheckBox = new CheckBox
        {
            Text = "Auto-Save",
            AutoSize = true,
            Margin = new Padding(2, 6, 12, 2)
        };
        _autoSaveCheckBox.CheckedChanged += (_, _) => PersistSettingsFromControls();

        var intervalLabel = new Label
        {
            Text = "Interval:",
            AutoSize = true,
            Margin = new Padding(0, 7, 6, 2)
        };

        _intervalComboBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 155,
            Margin = new Padding(0, 3, 18, 2)
        };
        _intervalComboBox.Items.AddRange(new object[]
        {
            new IntervalOption("Every 10 seconds", 10),
            new IntervalOption("Every 20 seconds", 20),
            new IntervalOption("Every 30 seconds", 30),
            new IntervalOption("Every 1 minute", 60),
            new IntervalOption("Every 5 minutes", 300)
        });
        _intervalComboBox.SelectedIndexChanged += (_, _) => PersistSettingsFromControls();

        _startWithWindowsCheckBox = new CheckBox
        {
            Text = "Start with Windows",
            AutoSize = true,
            Margin = new Padding(0, 6, 16, 2)
        };
        _startWithWindowsCheckBox.CheckedChanged += (_, _) =>
        {
            if (_suppressUiEvents)
            {
                return;
            }

            _controller.SetStartWithWindows(_startWithWindowsCheckBox.Checked);
            SetActionStatus(_startWithWindowsCheckBox.Checked
                ? "Enabled Start with Windows."
                : "Disabled Start with Windows.");
        };

        _minimizeToTrayCheckBox = new CheckBox
        {
            Text = "Minimize to Tray on Close",
            AutoSize = true,
            Margin = new Padding(0, 6, 16, 2)
        };
        _minimizeToTrayCheckBox.CheckedChanged += (_, _) => PersistSettingsFromControls();

        var dwellLabel = new Label
        {
            Text = "Dwell (s):",
            AutoSize = true,
            Margin = new Padding(0, 7, 4, 2)
        };

        _dwellSecondsUpDown = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 10,
            Value = 3,
            Width = 52,
            Margin = new Padding(0, 3, 14, 2)
        };
        _dwellSecondsUpDown.ValueChanged += (_, _) => PersistSettingsFromControls();

        _contextViewOnlyCheckBox = new CheckBox
        {
            Text = "Context View Only",
            AutoSize = true,
            Margin = new Padding(0, 6, 14, 2)
        };
        _contextViewOnlyCheckBox.CheckedChanged += (_, _) => RefreshWorkspacesAndSelection(selectLatestAutoSave: false);

        var layoutLabel = new Label
        {
            Text = "Restore Layout:",
            AutoSize = true,
            Margin = new Padding(0, 7, 6, 2)
        };

        _layoutPresetComboBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 175,
            Margin = new Padding(0, 3, 4, 2)
        };
        _layoutPresetComboBox.Items.AddRange(new object[]
        {
            new LayoutOption("Saved Pixels", RestoreLayoutPreset.SavedPositions),
            new LayoutOption("60/40 Editor + Browser", RestoreLayoutPreset.EditorBrowser60_40),
            new LayoutOption("50/50 Split", RestoreLayoutPreset.Split50_50),
            new LayoutOption("3-Pane Focus Grid", RestoreLayoutPreset.FocusGrid3Pane),
            new LayoutOption("Proportional Screen Fit", RestoreLayoutPreset.ProportionalDpiScale)
        });
        _layoutPresetComboBox.SelectedIndexChanged += (_, _) => PersistSettingsFromControls();

        settingsRow.Controls.AddRange(new Control[]
        {
            _autoSaveCheckBox, intervalLabel, _intervalComboBox,
            _startWithWindowsCheckBox, _minimizeToTrayCheckBox, dwellLabel, _dwellSecondsUpDown,
            _contextViewOnlyCheckBox, layoutLabel, _layoutPresetComboBox
        });

        topStack.Controls.Add(actionRow, 0, 0);
        topStack.Controls.Add(settingsRow, 0, 1);
        topPanel.Controls.Add(topStack);

        var searchBarPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            ColumnCount = 5,
            Padding = new Padding(12, 6, 12, 6),
            BackColor = UiTheme.Canvas
        };
        searchBarPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        searchBarPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchBarPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchBarPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchBarPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search recall (e.g. 'clip:sqlite error', 'Tuesday afternoon PDF', 'is:pinned')...",
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 2, 8, 2)
        };
        _searchBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await RunSearchAsync();
            }
        };

        _searchButton = CreateButton("Search", primary: true);
        _searchButton.MinimumSize = new Size(0, 28);
        _searchButton.Margin = new Padding(0, 0, 6, 0);
        _searchButton.Click += async (_, _) => await RunSearchAsync();

        _pinnedFilterButton = CreateButton("Pinned");
        _pinnedFilterButton.MinimumSize = new Size(0, 28);
        _pinnedFilterButton.Margin = new Padding(0, 0, 6, 0);
        _pinnedFilterButton.Click += async (_, _) =>
        {
            _isPinnedFilterActive = !_isPinnedFilterActive;
            _pinnedFilterButton.BackColor = _isPinnedFilterActive
                ? UiTheme.PrimaryButtonBack
                : UiTheme.SecondaryButtonBack;
            _pinnedFilterButton.ForeColor = _isPinnedFilterActive
                ? UiTheme.PrimaryButtonFore
                : UiTheme.SecondaryButtonFore;
            if (_isPinnedFilterActive || _isSearchMode)
            {
                await RunSearchAsync();
            }
        };

        _clipboardFilterButton = CreateButton("Clips");
        _clipboardFilterButton.MinimumSize = new Size(0, 28);
        _clipboardFilterButton.Margin = new Padding(0, 0, 6, 0);
        _clipboardFilterButton.Click += async (_, _) =>
        {
            _isClipboardFilterActive = !_isClipboardFilterActive;
            _clipboardFilterButton.BackColor = _isClipboardFilterActive
                ? UiTheme.PrimaryButtonBack
                : UiTheme.SecondaryButtonBack;
            _clipboardFilterButton.ForeColor = _isClipboardFilterActive
                ? UiTheme.PrimaryButtonFore
                : UiTheme.SecondaryButtonFore;
            if (_isClipboardFilterActive || _isSearchMode)
            {
                await RunSearchAsync();
            }
        };

        _clearSearchButton = CreateButton("Clear");
        _clearSearchButton.MinimumSize = new Size(0, 28);
        _clearSearchButton.Margin = new Padding(0);
        _clearSearchButton.Visible = false;
        _clearSearchButton.Click += (_, _) => ExitSearchMode();

        searchBarPanel.Controls.Add(_searchBox, 0, 0);
        searchBarPanel.Controls.Add(_searchButton, 1, 0);
        searchBarPanel.Controls.Add(_pinnedFilterButton, 2, 0);
        searchBarPanel.Controls.Add(_clipboardFilterButton, 3, 0);
        searchBarPanel.Controls.Add(_clearSearchButton, 4, 0);

        var divider = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = UiTheme.Border
        };

        // Main split layout
        var splitContainer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Border,
            SplitterWidth = 2
        };
        Load += (_, _) =>
        {
            if (splitContainer.Width < 200)
            {
                return;
            }

            try
            {
                int availableWidth = splitContainer.Width;
                int p1Min = Math.Min(260, availableWidth / 3);
                int p2Min = Math.Min(460, Math.Max(120, availableWidth - p1Min - 40));
                splitContainer.Panel1MinSize = Math.Min(p1Min, Math.Max(25, availableWidth / 2));
                splitContainer.Panel2MinSize = Math.Min(p2Min, Math.Max(25, availableWidth - splitContainer.Panel1MinSize - splitContainer.SplitterWidth - 10));
                int maxSplitter = Math.Max(splitContainer.Panel1MinSize, availableWidth - splitContainer.Panel2MinSize - splitContainer.SplitterWidth);
                splitContainer.SplitterDistance = Math.Clamp(320, splitContainer.Panel1MinSize, maxSplitter);
            }
            catch
            {
                // Keep default layout if DPI/container resize races occur during startup.
            }
        };

        // Left: Named Workspaces & Auto-Save History
        var leftPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            BackColor = UiTheme.Canvas
        };

        var leftHeader = new Label
        {
            Text = "Workspaces, Clusters & Snapshots",
            Dock = DockStyle.Top,
            Height = 26,
            Font = new Font("Segoe UI Semibold", 10.5f),
            ForeColor = UiTheme.TextPrimary
        };

        _workspaceListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false,
            ItemHeight = 24,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary
        };
        _workspaceListBox.SelectedIndexChanged += (_, _) => OnWorkspaceSelectionChanged();

        var workspaceControls = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(0, 8, 0, 0)
        };

        var saveWorkspaceRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, 6)
        };
        saveWorkspaceRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        saveWorkspaceRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _workspaceNameBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Workspace name (e.g. Work)",
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 2, 6, 2)
        };

        _saveWorkspaceButton = CreateButton("Save Workspace", primary: true);
        _saveWorkspaceButton.Margin = new Padding(0);
        _saveWorkspaceButton.Click += async (_, _) => await RunBusyActionAsync(SaveNamedWorkspaceAsync);

        saveWorkspaceRow.Controls.Add(_workspaceNameBox, 0, 0);
        saveWorkspaceRow.Controls.Add(_saveWorkspaceButton, 1, 0);

        var workspaceActionRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0)
        };

        _restoreWorkspaceButton = CreateButton("Restore");
        _restoreWorkspaceButton.Click += async (_, _) => await RunBusyActionAsync(RestoreSelectedWorkspaceAsync);

        _renameWorkspaceButton = CreateButton("Rename");
        _renameWorkspaceButton.Click += (_, _) => RenameSelectedWorkspace();

        _deleteWorkspaceButton = CreateButton("Delete");
        _deleteWorkspaceButton.ForeColor = UiTheme.TextSecondary;
        _deleteWorkspaceButton.Click += (_, _) => DeleteSelectedWorkspace();

        workspaceActionRow.Controls.AddRange(new Control[]
        {
            _restoreWorkspaceButton, _renameWorkspaceButton, _deleteWorkspaceButton
        });

        workspaceControls.Controls.Add(saveWorkspaceRow, 0, 0);
        workspaceControls.Controls.Add(workspaceActionRow, 0, 1);

        leftPanel.Controls.Add(_workspaceListBox);
        leftPanel.Controls.Add(leftHeader);
        leftPanel.Controls.Add(workspaceControls);
        splitContainer.Panel1.Controls.Add(leftPanel);

        // Right: Session Item Preview & Search Results
        var rightPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            BackColor = UiTheme.Surface
        };

        var rightHeaderRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            Padding = new Padding(0, 0, 0, 6)
        };
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _previewHeaderLabel = new Label
        {
            Text = "Session Preview (check items to restore)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 10.5f),
            ForeColor = UiTheme.TextPrimary
        };

        _jumpToTimelineButton = CreateButton("Jump to Timeline", primary: true);
        _jumpToTimelineButton.Margin = new Padding(4, 0, 4, 0);
        _jumpToTimelineButton.Visible = false;
        _jumpToTimelineButton.Click += (_, _) => JumpToSelectedSearchHit();

        _selectAllButton = CreateButton("Select All");
        _selectAllButton.Margin = new Padding(4, 0, 4, 0);
        _selectAllButton.Click += (_, _) => SetAllPreviewChecked(true);

        _selectNoneButton = CreateButton("Select None");
        _selectNoneButton.Margin = new Padding(0);
        _selectNoneButton.Click += (_, _) => SetAllPreviewChecked(false);

        rightHeaderRow.Controls.Add(_previewHeaderLabel, 0, 0);
        rightHeaderRow.Controls.Add(_jumpToTimelineButton, 1, 0);
        rightHeaderRow.Controls.Add(_selectAllButton, 2, 0);
        rightHeaderRow.Controls.Add(_selectNoneButton, 3, 0);

        _previewListView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = false,
            ShowGroups = true,
            BackColor = UiTheme.Canvas,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _previewListView.Columns.Add("Item", 250);
        _previewListView.Columns.Add("Target / File / URL", 360);
        _previewListView.Columns.Add("Position / Details", 190);
        _previewListView.ItemChecked += (_, _) =>
        {
            if (_previewReady && !_suppressUiEvents && !IsDisposed && _previewHeaderLabel is not null)
            {
                UpdatePreviewCounts();
            }
        };
        _previewListView.DoubleClick += (_, _) => CopySelectedClipboardSnippet();

        _searchResultsListView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            GridLines = false,
            Visible = false,
            BackColor = UiTheme.Canvas,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _searchResultsListView.Columns.Add("When", 130);
        _searchResultsListView.Columns.Add("App / Pin", 140);
        _searchResultsListView.Columns.Add("Match Snippet", 340);
        _searchResultsListView.Columns.Add("URL / Path", 240);
        _searchResultsListView.DoubleClick += (_, _) => JumpToSelectedSearchHit();

        rightPanel.Controls.Add(_searchResultsListView);
        rightPanel.Controls.Add(_previewListView);
        rightPanel.Controls.Add(rightHeaderRow);
        splitContainer.Panel2.Controls.Add(rightPanel);

        // Virtualized Timeline Scrubber docked at bottom
        _timelineScrubber = new TimelineScrubberControl { Dock = DockStyle.Bottom };
        _timelineScrubber.DateChanged += (_, localDate) => LoadTimelineDate(localDate);
        _timelineScrubber.SnapshotSelected += (_, snapshotId) => LoadTimelineSnapshotPreview(snapshotId);

        // StatusStrip
        var statusStrip = new StatusStrip
        {
            SizingGrip = false,
            BackColor = UiTheme.Canvas,
            ForeColor = UiTheme.TextSecondary
        };

        _recordingStatusLabel = new ToolStripStatusLabel("Recording: ACTIVE")
        {
            BorderSides = ToolStripStatusLabelBorderSides.Right,
            Padding = new Padding(4, 0, 8, 0),
            Font = new Font("Segoe UI Semibold", 9f),
            ForeColor = UiTheme.TextPrimary
        };
        _bridgeStatusLabel = new ToolStripStatusLabel("Browser Bridge: Disconnected")
        {
            BorderSides = ToolStripStatusLabelBorderSides.Right,
            Padding = new Padding(4, 0, 8, 0)
        };
        _lastSavedLabel = new ToolStripStatusLabel("Last Saved: Never")
        {
            BorderSides = ToolStripStatusLabelBorderSides.Right,
            Padding = new Padding(4, 0, 8, 0)
        };
        _nextAutoSaveLabel = new ToolStripStatusLabel("Next Auto-Save: 10s")
        {
            BorderSides = ToolStripStatusLabelBorderSides.Right,
            Padding = new Padding(4, 0, 8, 0)
        };
        _actionStatusLabel = new ToolStripStatusLabel("Ready")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(6, 0, 4, 0)
        };

        statusStrip.Items.AddRange(new ToolStripItem[]
        {
            _recordingStatusLabel, _bridgeStatusLabel, _lastSavedLabel, _nextAutoSaveLabel, _actionStatusLabel
        });

        Controls.Add(splitContainer);
        Controls.Add(divider);
        Controls.Add(searchBarPanel);
        Controls.Add(topPanel);
        Controls.Add(_timelineScrubber);
        Controls.Add(statusStrip);

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _statusTimer.Tick += (_, _) => RefreshLiveStatusLabels();
        _statusTimer.Start();

        FormClosing += OnFormClosing;
        FormClosed += OnFormClosed;
        Shown += (_, _) => _previewReady = true;

        LoadSettingsIntoControls();
        RefreshWorkspacesAndSelection(selectLatestAutoSave: true);
        LoadTimelineDate(DateOnly.FromDateTime(DateTime.Now));
        RefreshLiveStatusLabels();
    }

    internal void SyncSettingsFromController()
    {
        if (IsDisposed)
        {
            return;
        }

        LoadSettingsIntoControls();
        RefreshLiveStatusLabels();
    }

    internal void NotifyAutoSaveCompleted()
    {
        if (IsDisposed)
        {
            return;
        }

        RefreshWorkspaceListPreservingSelection();
        if (_timelineScrubber.SelectedDate == DateOnly.FromDateTime(DateTime.Now))
        {
            LoadTimelineDate(_timelineScrubber.SelectedDate, preserveSelection: true);
        }

        RefreshLiveStatusLabels();
    }

    private void LoadTimelineDate(DateOnly localDate, bool preserveSelection = false)
    {
        if (IsDisposed)
        {
            return;
        }

        long? keepId = preserveSelection ? _timelineScrubber.SelectedSnapshotId : null;
        TimelineDayBucket bucket = _controller.GetTimelineDayBucket(localDate);
        _timelineScrubber.SetRecordedDates(_controller.GetRecordedDates());
        _timelineScrubber.LoadBucket(bucket, keepId);

        if (!preserveSelection && _timelineScrubber.SelectedSnapshotId is long sid)
        {
            LoadTimelineSnapshotPreview(sid);
        }
    }

    private void LoadTimelineSnapshotPreview(long snapshotId)
    {
        RecallSnapshotRecord? snap = _controller.GetRecallSnapshotDetail(snapshotId);
        if (snap is null)
        {
            return;
        }

        PinnedMomentRecord? pin = _controller.GetPinnedMomentForSnapshot(snapshotId);
        ExitSearchMode();
        PopulateRecallSnapshotPreview(snap, pin);
    }

    private async Task RunSearchAsync()
    {
        string rawQuery = _searchBox.Text.Trim();
        _isSearchMode = true;
        _clearSearchButton.Visible = true;
        _jumpToTimelineButton.Visible = true;
        _selectAllButton.Visible = false;
        _selectNoneButton.Visible = false;
        _previewListView.Visible = false;
        _searchResultsListView.Visible = true;
        _previewHeaderLabel.Text = "Searching...";

        IReadOnlyList<RecallSearchHit> hits = await _controller.SearchRecallAsync(
            rawQuery,
            _isPinnedFilterActive,
            100,
            _isClipboardFilterActive);
        if (IsDisposed)
        {
            return;
        }

        _searchResultsListView.BeginUpdate();
        try
        {
            _searchResultsListView.Items.Clear();
            foreach (RecallSearchHit hit in hits)
            {
                DateTimeOffset localTs = DateTimeOffset.FromUnixTimeMilliseconds(hit.TimestampUtcMs).ToLocalTime();
                string appBadge = hit.IsPinned ? $"★ {hit.ActiveAppName}" : hit.ActiveAppName;
                var lvi = new ListViewItem(new[]
                {
                    localTs.ToString("MMM dd HH:mm:ss"),
                    appBadge,
                    hit.Snippet,
                    hit.MatchedUrl ?? hit.ActiveWindowTitle
                })
                {
                    Tag = hit,
                    ForeColor = hit.IsPinned ? UiTheme.TextPrimary : UiTheme.TextSecondary
                };
                _searchResultsListView.Items.Add(lvi);
            }
        }
        finally
        {
            _searchResultsListView.EndUpdate();
        }

        string modeLabel = (_isPinnedFilterActive, _isClipboardFilterActive) switch
        {
            (true, true) => "Pinned Clipboard",
            (true, false) => "Pinned Moments",
            (false, true) => "Clipboard Snippets",
            _ => "Search Results"
        };
        _previewHeaderLabel.Text = $"{modeLabel} ({hits.Count} match(es)) — Double-click to Jump to Timeline";
        SetActionStatus($"Found {hits.Count} match(es).");
    }

    private void ExitSearchMode()
    {
        if (!_isSearchMode)
        {
            return;
        }

        _isSearchMode = false;
        _clearSearchButton.Visible = false;
        _jumpToTimelineButton.Visible = false;
        _selectAllButton.Visible = true;
        _selectNoneButton.Visible = true;
        _searchResultsListView.Visible = false;
        _previewListView.Visible = true;
    }

    private void JumpToSelectedSearchHit()
    {
        if (_searchResultsListView.SelectedItems.Count == 0 ||
            _searchResultsListView.SelectedItems[0].Tag is not RecallSearchHit hit)
        {
            SetActionStatus("Select a search result first.");
            return;
        }

        DateOnly hitDate = DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(hit.TimestampUtcMs).ToLocalTime().Date);
        ExitSearchMode();
        TimelineDayBucket bucket = _controller.GetTimelineDayBucket(hitDate);
        _timelineScrubber.SetRecordedDates(_controller.GetRecordedDates());
        _timelineScrubber.LoadBucket(bucket, hit.SnapshotId);
        _timelineScrubber.JumpToSnapshot(hit.SnapshotId, hit.TimestampUtcMs);
    }

    private void CopySelectedClipboardSnippet()
    {
        if (_displayedRecallSnapshot?.ClipboardSnippets is not { Count: > 0 } clips ||
            _previewListView.SelectedItems.Count == 0 ||
            _previewListView.SelectedItems[0].Tag is not PreviewRowTag tag ||
            tag.Kind != PreviewRowKind.ClipboardSnippet ||
            tag.Index < 0 ||
            tag.Index >= clips.Count)
        {
            return;
        }

        ClipboardSnippetRecord clip = clips[tag.Index];
        _controller.SuppressNextClipboardText(clip.Content);
        Clipboard.SetText(clip.Content);
        SetActionStatus($"Copied {clip.Kind.ToLowerInvariant()} snippet from {clip.AppName} back to clipboard.");
    }

    private void JumpToClusterById(long clusterId)
    {
        ExitSearchMode();
        RefreshWorkspaceListPreservingSelection();
        int idx = _workspaceEntries.FindIndex(e => e.ContextCluster?.Id == clusterId);
        if (idx >= 0)
        {
            _workspaceListBox.SelectedIndex = idx;
            return;
        }

        ContextClusterDetail? detail = _controller.GetContextClusterDetail(clusterId);
        if (detail is not null)
        {
            PopulateContextClusterPreview(detail);
        }
    }

    private void OpenExportModal()
    {
        long? activeClusterId = GetSelectedWorkspaceEntry()?.ContextCluster?.Id;
        List<long>? searchIds = null;
        ExportScopeKind defaultScope = ExportScopeKind.DateRange;

        if (_isSearchMode && _searchResultsListView.Items.Count > 0)
        {
            searchIds = new List<long>();
            foreach (ListViewItem item in _searchResultsListView.Items)
            {
                if (item.Tag is RecallSearchHit hit)
                {
                    searchIds.Add(hit.SnapshotId);
                }
            }

            defaultScope = _isPinnedFilterActive ? ExportScopeKind.PinnedMoments : ExportScopeKind.SearchResults;
        }
        else if (activeClusterId.HasValue)
        {
            defaultScope = ExportScopeKind.ContextCluster;
        }

        _controller.ShowExportModalDialog(
            _timelineScrubber.SelectedDate,
            activeClusterId,
            searchIds,
            defaultScope);
    }

    internal void SetActionStatus(string message)
    {
        if (!IsDisposed)
        {
            _actionStatusLabel.Text = message;
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing &&
            !_controller.IsExiting &&
            _controller.CurrentSettings.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            if (!_shownMinimizeHint)
            {
                _shownMinimizeHint = true;
                _controller.ShowTrayInfo("Project Rewind is still auto-saving in the tray. Double-click the tray icon to reopen.");
            }
        }
    }

    private void OnFormClosed(object? sender, FormClosedEventArgs e)
    {
        _statusTimer.Stop();
        if (!_controller.IsExiting && e.CloseReason == CloseReason.UserClosing)
        {
            _controller.ExitApplicationFromUi();
        }
    }

    private void LoadSettingsIntoControls()
    {
        _suppressUiEvents = true;
        try
        {
            AppSettings settings = _controller.CurrentSettings;
            _autoSaveCheckBox.Checked = settings.AutoSaveEnabled;
            _minimizeToTrayCheckBox.Checked = settings.MinimizeToTrayOnClose;
            _startWithWindowsCheckBox.Checked = _controller.IsStartWithWindowsEnabled();

            int matchIdx = 0;
            for (int i = 0; i < _intervalComboBox.Items.Count; i++)
            {
                if (_intervalComboBox.Items[i] is IntervalOption opt && opt.Seconds == settings.AutoSaveIntervalSeconds)
                {
                    matchIdx = i;
                    break;
                }
            }

            _intervalComboBox.SelectedIndex = matchIdx;
            _dwellSecondsUpDown.Value = Math.Clamp(settings.DwellDebounceSeconds, 1, 10);

            int layoutIdx = 0;
            for (int i = 0; i < _layoutPresetComboBox.Items.Count; i++)
            {
                if (_layoutPresetComboBox.Items[i] is LayoutOption lo && lo.Preset == settings.LayoutPreset)
                {
                    layoutIdx = i;
                    break;
                }
            }

            _layoutPresetComboBox.SelectedIndex = layoutIdx;
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void PersistSettingsFromControls()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        int intervalSeconds = _intervalComboBox.SelectedItem is IntervalOption opt ? opt.Seconds : 10;
        RestoreLayoutPreset layoutPreset = _layoutPresetComboBox.SelectedItem is LayoutOption lo
            ? lo.Preset
            : RestoreLayoutPreset.SavedPositions;
        AppSettings updated = _controller.CurrentSettings with
        {
            AutoSaveEnabled = _autoSaveCheckBox.Checked,
            AutoSaveIntervalSeconds = intervalSeconds,
            MinimizeToTrayOnClose = _minimizeToTrayCheckBox.Checked,
            DwellDebounceSeconds = (int)_dwellSecondsUpDown.Value,
            LayoutPreset = layoutPreset
        };

        _controller.UpdateSettings(updated);
        RefreshLiveStatusLabels();
    }

    private async Task SaveSnapshotNowAsync()
    {
        SessionSnapshot saved = await _controller.SaveSnapshotNowAsync();
        _isShowingLivePreview = false;
        RefreshWorkspacesAndSelection(selectLatestAutoSave: true);
        int browserWins = saved.Browsers?.Sum(b => b.Windows.Count) ?? 0;
        SetActionStatus($"Saved snapshot: {saved.Windows.Count} app(s), {saved.ExplorerWindows.Count} folder(s), {browserWins} browser window(s).");
    }

    private async Task RefreshLivePreviewAsync()
    {
        SessionSnapshot live = await _controller.CaptureLivePreviewAsync();
        _isShowingLivePreview = true;
        PopulatePreviewList(live, "Live Desktop Preview (unsaved)");
        SetActionStatus($"Refreshed live windows: {live.Windows.Count} app(s), {live.ExplorerWindows.Count} folder(s), {live.Browsers?.Sum(b => b.Windows.Count) ?? 0} browser window(s).");
    }

    private async Task RestoreSelectedItemsAsync()
    {
        if (_isSearchMode)
        {
            if (_searchResultsListView.SelectedItems.Count == 0 ||
                _searchResultsListView.SelectedItems[0].Tag is not RecallSearchHit hit)
            {
                SetActionStatus("Select a search result to restore.");
                return;
            }

            RecallSnapshotRecord? hitSnap = _controller.GetRecallSnapshotDetail(hit.SnapshotId);
            if (hitSnap is null)
            {
                SetActionStatus("Snapshot is no longer available.");
                return;
            }

            RestoreSummary hitSummary = await _controller.RestoreRecallSnapshotAsync(hitSnap);
            SetActionStatus(FormatRestoreSummary(hitSummary));
            return;
        }

        if (_displayedRecallSnapshot is not null)
        {
            RestoreSummary recallSummary = await _controller.RestoreRecallSnapshotAsync(_displayedRecallSnapshot);
            SetActionStatus(FormatRestoreSummary(recallSummary));
            return;
        }

        if (_displayedClusterDetail is not null && _displayedClusterPlan is not null)
        {
            WorkspaceRestorePlan filteredPlan = BuildFilteredClusterPlanFromPreview(_displayedClusterPlan) with
            {
                LayoutPreset = _controller.CurrentSettings.LayoutPreset
            };
            if (filteredPlan.DesktopApps.Count == 0 && filteredPlan.BrowserTabs.Count == 0)
            {
                SetActionStatus("Select at least one app or tab in the cluster preview to restore.");
                return;
            }

            if (SessionRestorer.ShouldPromptPreRestore(filteredPlan))
            {
                using var modal = new WorkspaceRestoreDialog(filteredPlan);
                if (modal.ShowDialog(this) != DialogResult.OK)
                {
                    SetActionStatus("Workspace restore cancelled.");
                    return;
                }

                filteredPlan = modal.GetSelectedPlan();
            }

            RestoreSummary clusterSummary = await _controller.RestoreContextClusterAsync(filteredPlan);
            SetActionStatus(FormatRestoreSummary(clusterSummary));
            return;
        }

        if (_displayedSnapshot is null)
        {
            SetActionStatus("Nothing in preview to restore.");
            return;
        }

        SessionSnapshot filtered = BuildFilteredSnapshotFromPreview(_displayedSnapshot);
        if (SnapshotStore.IsSnapshotEmpty(filtered))
        {
            SetActionStatus("Select at least one item in the preview list to restore.");
            return;
        }

        bool clearPending = !_isShowingLivePreview &&
                            _workspaceListBox.SelectedIndex == 0 &&
                            _controller.HasPendingPreRestartSession();
        RestoreSummary summary = await _controller.RestoreSnapshotAsync(filtered, clearPending);
        RefreshWorkspacesAndSelection(selectLatestAutoSave: _workspaceListBox.SelectedIndex == 0 && !_isShowingLivePreview);
        SetActionStatus(FormatRestoreSummary(summary));
    }

    private async Task RestoreSelectedWorkspaceAsync()
    {
        if (_workspaceListBox.SelectedIndex < 0 || _workspaceListBox.SelectedIndex >= _workspaceEntries.Count)
        {
            SetActionStatus("Select a workspace, context cluster, or Latest Auto-Save first.");
            return;
        }

        WorkspaceListEntry entry = _workspaceEntries[_workspaceListBox.SelectedIndex];
        if (entry.ContextCluster is ContextClusterSummary cluster)
        {
            ContextClusterDetail? detail = _controller.GetContextClusterDetail(cluster.Id);
            if (detail is null)
            {
                SetActionStatus("Context cluster has no recoverable items.");
                return;
            }

            WorkspaceRestorePlan plan = SessionRestorer.BuildWorkspaceRestorePlan(detail) with
            {
                LayoutPreset = _controller.CurrentSettings.LayoutPreset
            };
            if (plan.DesktopApps.Count == 0 && plan.BrowserTabs.Count == 0)
            {
                SetActionStatus("Context cluster has no launchable apps or browser tabs.");
                return;
            }

            if (SessionRestorer.ShouldPromptPreRestore(plan))
            {
                using var modal = new WorkspaceRestoreDialog(plan);
                if (modal.ShowDialog(this) != DialogResult.OK)
                {
                    SetActionStatus("Workspace restore cancelled.");
                    return;
                }

                plan = modal.GetSelectedPlan();
            }

            RestoreSummary clusterSummary = await _controller.RestoreContextClusterAsync(plan);
            SetActionStatus(FormatRestoreSummary(clusterSummary));
            return;
        }

        SessionSnapshot? targetSnapshot = entry.IsLatestAutoSave
            ? _controller.LoadLatestAutoSaveSnapshot(out _)
            : entry.Workspace?.Snapshot ?? entry.AutoSaveHistory?.Snapshot;

        if (targetSnapshot is null || SnapshotStore.IsSnapshotEmpty(targetSnapshot))
        {
            SetActionStatus("Selected snapshot is empty.");
            return;
        }

        bool clearPending = entry.IsLatestAutoSave && _controller.HasPendingPreRestartSession();
        RestoreSummary summary = await _controller.RestoreSnapshotAsync(targetSnapshot, clearPending);
        RefreshWorkspacesAndSelection(selectLatestAutoSave: entry.IsLatestAutoSave);
        SetActionStatus(FormatRestoreSummary(summary));
    }

    private async Task SaveNamedWorkspaceAsync()
    {
        string name = _workspaceNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "Enter a workspace name first (e.g., Work, Study, Coding).", "Project Rewind", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _workspaceNameBox.Focus();
            return;
        }

        SessionSnapshot snapshotToSave = _isShowingLivePreview && _displayedSnapshot is not null
            ? BuildFilteredSnapshotFromPreview(_displayedSnapshot)
            : await _controller.CaptureLivePreviewAsync();

        if (SnapshotStore.IsSnapshotEmpty(snapshotToSave))
        {
            MessageBox.Show(this, "No open apps, folders, or browser windows were found to save into this workspace.", "Project Rewind", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        NamedWorkspace saved = _controller.SaveWorkspace(name, snapshotToSave);
        _workspaceNameBox.Clear();
        _isShowingLivePreview = false;
        RefreshWorkspacesAndSelection(selectWorkspaceId: saved.Id);
        SetActionStatus($"Saved workspace \"{saved.Name}\".");
    }

    private void RenameSelectedWorkspace()
    {
        WorkspaceListEntry? entry = GetSelectedWorkspaceEntry();
        if (entry?.Workspace is null)
        {
            return;
        }

        string? newName = PromptText(this, "Rename Workspace", "New workspace name:", entry.Workspace.Name);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        NamedWorkspace? renamed = _controller.RenameWorkspace(entry.Workspace.Id, newName);
        if (renamed is not null)
        {
            _isShowingLivePreview = false;
            RefreshWorkspacesAndSelection(selectWorkspaceId: renamed.Id);
            SetActionStatus($"Renamed workspace to \"{renamed.Name}\".");
        }
    }

    private void DeleteSelectedWorkspace()
    {
        WorkspaceListEntry? entry = GetSelectedWorkspaceEntry();
        if (entry?.Workspace is null)
        {
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            $"Delete workspace \"{entry.Workspace.Name}\"?",
            "Delete Workspace",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes)
        {
            return;
        }

        if (_controller.DeleteWorkspace(entry.Workspace.Id))
        {
            _isShowingLivePreview = false;
            RefreshWorkspacesAndSelection(selectLatestAutoSave: true);
            SetActionStatus($"Deleted workspace \"{entry.Workspace.Name}\".");
        }
    }

    private WorkspaceListEntry? GetSelectedWorkspaceEntry()
    {
        int idx = _workspaceListBox.SelectedIndex;
        return idx >= 0 && idx < _workspaceEntries.Count ? _workspaceEntries[idx] : null;
    }

    private void RefreshWorkspacesAndSelection(bool selectLatestAutoSave = false, string? selectWorkspaceId = null)
    {
        int prevIndex = _workspaceListBox.SelectedIndex;
        WorkspaceListEntry? prevEntry = GetSelectedWorkspaceEntry();
        string? prevWorkspaceId = !selectLatestAutoSave && selectWorkspaceId is null
            ? prevEntry?.Workspace?.Id
            : selectWorkspaceId;
        string? prevHistoryId = !selectLatestAutoSave && selectWorkspaceId is null
            ? prevEntry?.AutoSaveHistory?.Id
            : null;

        RefreshWorkspaceListPreservingSelection(selectLatestAutoSave, prevWorkspaceId, prevIndex, prevHistoryId);
        OnWorkspaceSelectionChanged();
    }

    private static int CountSnapshotItems(SessionSnapshot snapshot)
        => snapshot.Windows.Count +
           snapshot.ExplorerWindows.Count +
           (snapshot.Browsers?.Sum(b => b.Windows.Sum(w => w.Tabs.Count)) ?? 0);

    private void RefreshWorkspaceListPreservingSelection(
        bool forceAutoSave = false,
        string? targetWorkspaceId = null,
        int fallbackIndex = 0,
        string? targetHistoryId = null)
    {
        _suppressUiEvents = true;
        try
        {
            SessionSnapshot? autoSnap = _controller.LoadLatestAutoSaveSnapshot(out bool isPreRestart);
            string autoLabel = isPreRestart
                ? "[Auto] Latest Auto-Save (Pre-Restart)"
                : "[Auto] Latest Auto-Save";
            if (autoSnap is not null)
            {
                autoLabel += $" — {autoSnap.CapturedAtUtc.ToLocalTime():HH:mm:ss}";
            }

            _workspaceEntries.Clear();
            bool contextOnly = _contextViewOnlyCheckBox.Checked;

            if (!contextOnly)
            {
                _workspaceEntries.Add(new WorkspaceListEntry(autoLabel, IsLatestAutoSave: true, Workspace: null));

                foreach (NamedWorkspace ws in _controller.ListWorkspaces())
                {
                    int totalItems = CountSnapshotItems(ws.Snapshot);
                    _workspaceEntries.Add(new WorkspaceListEntry(
                        $"{ws.Name} ({totalItems} items · {ws.Snapshot.CapturedAtUtc.ToLocalTime():MMM d HH:mm})",
                        IsLatestAutoSave: false,
                        Workspace: ws));
                }
            }

            foreach (ContextClusterSummary cluster in _controller.ListContextClusters(60))
            {
                int mins = Math.Max(1, (int)Math.Round(Math.Max(cluster.TotalDwellMs, cluster.EndedUtcMs - cluster.StartedUtcMs) / 60_000.0));
                _workspaceEntries.Add(new WorkspaceListEntry(
                    $"[Cluster] {cluster.Label} — {mins}m · {cluster.LinkedTabCount} tab(s)",
                    IsLatestAutoSave: false,
                    Workspace: null,
                    ContextCluster: cluster));
            }

            if (!contextOnly)
            {
                foreach (AutoSaveHistoryEntry hist in _controller.ListAutoSaveHistory())
                {
                    int totalItems = CountSnapshotItems(hist.Snapshot);
                    _workspaceEntries.Add(new WorkspaceListEntry(
                        $"[History] {hist.Snapshot.CapturedAtUtc.ToLocalTime():MMM d HH:mm:ss} ({totalItems} items)",
                        IsLatestAutoSave: false,
                        Workspace: null,
                        AutoSaveHistory: hist));
                }
            }

            _workspaceListBox.BeginUpdate();
            try
            {
                _workspaceListBox.Items.Clear();
                foreach (WorkspaceListEntry item in _workspaceEntries)
                {
                    _workspaceListBox.Items.Add(item);
                }

                int nextIndex = 0;
                if (!forceAutoSave && !string.IsNullOrWhiteSpace(targetWorkspaceId))
                {
                    int found = _workspaceEntries.FindIndex(e =>
                        string.Equals(e.Workspace?.Id, targetWorkspaceId, StringComparison.Ordinal));
                    if (found >= 0)
                    {
                        nextIndex = found;
                    }
                }
                else if (!forceAutoSave && !string.IsNullOrWhiteSpace(targetHistoryId))
                {
                    int found = _workspaceEntries.FindIndex(e =>
                        string.Equals(e.AutoSaveHistory?.Id, targetHistoryId, StringComparison.Ordinal));
                    if (found >= 0)
                    {
                        nextIndex = found;
                    }
                }
                else if (!forceAutoSave && fallbackIndex > 0 && fallbackIndex < _workspaceEntries.Count)
                {
                    nextIndex = fallbackIndex;
                }

                if (_workspaceListBox.Items.Count > 0)
                {
                    _workspaceListBox.SelectedIndex = nextIndex;
                }
            }
            finally
            {
                _workspaceListBox.EndUpdate();
            }
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void OnWorkspaceSelectionChanged()
    {
        if (_suppressUiEvents)
        {
            return;
        }

        WorkspaceListEntry? entry = GetSelectedWorkspaceEntry();
        bool isNamed = entry?.Workspace is not null;
        _renameWorkspaceButton.Enabled = isNamed;
        _deleteWorkspaceButton.Enabled = isNamed;

        _isShowingLivePreview = false;

        if (entry is null)
        {
            PopulatePreviewList(null, "Session Preview");
            return;
        }

        if (entry.IsLatestAutoSave)
        {
            SessionSnapshot? snap = _controller.LoadLatestAutoSaveSnapshot(out bool isPreRestart);
            string title = isPreRestart ? "Latest Auto-Save (Pre-Restart)" : "Latest Auto-Save";
            PopulatePreviewList(snap, title);
        }
        else if (entry.Workspace is not null)
        {
            PopulatePreviewList(entry.Workspace.Snapshot, $"Workspace: {entry.Workspace.Name}");
        }
        else if (entry.AutoSaveHistory is not null)
        {
            PopulatePreviewList(
                entry.AutoSaveHistory.Snapshot,
                $"Auto-Save History ({entry.AutoSaveHistory.Snapshot.CapturedAtUtc.ToLocalTime():HH:mm:ss})");
        }
        else if (entry.ContextCluster is not null)
        {
            ContextClusterDetail? detail = _controller.GetContextClusterDetail(entry.ContextCluster.Id);
            PopulateContextClusterPreview(detail);
        }
    }

    private void PopulateRecallSnapshotPreview(RecallSnapshotRecord snapshot, PinnedMomentRecord? pin)
    {
        _displayedSnapshot = null;
        _displayedClusterDetail = null;
        _displayedClusterPlan = null;
        _displayedRecallSnapshot = snapshot;

        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        _previewListView.BeginUpdate();
        try
        {
            _previewListView.Items.Clear();
            _previewListView.Groups.Clear();

            var appGroup = new ListViewGroup("Active Desktop Window");
            _previewListView.Groups.Add(appGroup);
            _previewListView.Items.Add(new ListViewItem(new[]
            {
                snapshot.ActiveAppName,
                snapshot.ActiveDocPath ?? snapshot.ActiveExePath ?? snapshot.ActiveWindowTitle,
                snapshot.ActiveWindowTitle
            }, appGroup)
            {
                Checked = true,
                Tag = new PreviewRowTag(PreviewRowKind.TimelineApp, 0)
            });

            if (pin is not null)
            {
                var pinGroup = new ListViewGroup("★ Pinned Moment Note");
                _previewListView.Groups.Add(pinGroup);
                _previewListView.Items.Add(new ListViewItem(new[]
                {
                    "Note",
                    pin.Note,
                    pin.Tags ?? string.Empty
                }, pinGroup)
                {
                    Checked = true,
                    ForeColor = UiTheme.TextPrimary
                });
            }

            if (snapshot.BrowserTabs.Count > 0)
            {
                var tabsGroup = new ListViewGroup($"Open Browser Tabs ({snapshot.BrowserTabs.Count})");
                _previewListView.Groups.Add(tabsGroup);
                for (int i = 0; i < snapshot.BrowserTabs.Count; i++)
                {
                    RecallTabEntry tab = snapshot.BrowserTabs[i];
                    _previewListView.Items.Add(new ListViewItem(new[]
                    {
                        tab.IsActive ? $"[ACTIVE] {tab.Title}" : tab.Title,
                        tab.NormalizedUrl,
                        $"{Math.Max(0, tab.DwellMs / 1000)}s dwell"
                    }, tabsGroup)
                    {
                        Checked = true,
                        ForeColor = tab.IsActive ? UiTheme.TextPrimary : UiTheme.TextSecondary,
                        Tag = new PreviewRowTag(PreviewRowKind.TimelineTab, i)
                    });
                }
            }

            if (snapshot.ClipboardSnippets is { Count: > 0 } clips)
            {
                var clipGroup = new ListViewGroup($"Clipboard Time Capsule ({clips.Count}) — Double-click to Copy");
                _previewListView.Groups.Add(clipGroup);
                for (int i = 0; i < clips.Count; i++)
                {
                    ClipboardSnippetRecord clip = clips[i];
                    string singleLine = clip.Content.Replace("\r", " ").Replace("\n", " ").Trim();
                    if (singleLine.Length > 140)
                    {
                        singleLine = singleLine[..140] + "...";
                    }

                    string clipTs = DateTimeOffset.FromUnixTimeMilliseconds(clip.CapturedUtcMs).ToLocalTime().ToString("HH:mm:ss");
                    string details = clip.RedactedCount > 0
                        ? $"{clipTs} · {clip.RedactedCount} secret(s) redacted"
                        : clipTs;

                    _previewListView.Items.Add(new ListViewItem(new[]
                    {
                        $"[{clip.Kind}]",
                        singleLine,
                        details
                    }, clipGroup)
                    {
                        Checked = false,
                        ForeColor = UiTheme.TextPrimary,
                        Tag = new PreviewRowTag(PreviewRowKind.ClipboardSnippet, i)
                    });
                }
            }
        }
        finally
        {
            _previewListView.EndUpdate();
            _suppressUiEvents = prevSuppress;
        }

        string ts = DateTimeOffset.FromUnixTimeMilliseconds(snapshot.TimestampUtcMs).ToLocalTime().ToString("MMM dd HH:mm:ss");
        _previewHeaderLabel.Text = pin is not null
            ? $"Timeline @ {ts} · ★ {pin.Note}"
            : $"Timeline @ {ts} · {snapshot.ActiveAppName}";
    }

    private void PopulateContextClusterPreview(ContextClusterDetail? detail)
    {
        _displayedSnapshot = null;
        _displayedRecallSnapshot = null;
        _displayedClusterDetail = detail;
        _displayedClusterPlan = detail is not null ? SessionRestorer.BuildWorkspaceRestorePlan(detail) : null;

        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        _previewListView.BeginUpdate();
        try
        {
            _previewListView.Items.Clear();
            _previewListView.Groups.Clear();

            if (detail is null || _displayedClusterPlan is null)
            {
                _previewHeaderLabel.Text = "Context Cluster — No items";
                return;
            }

            if (_displayedClusterPlan.DesktopApps.Count > 0)
            {
                var appsGroup = new ListViewGroup("Desktop Applications");
                _previewListView.Groups.Add(appsGroup);
                for (int i = 0; i < _displayedClusterPlan.DesktopApps.Count; i++)
                {
                    WorkspaceDesktopTarget app = _displayedClusterPlan.DesktopApps[i];
                    var lvi = new ListViewItem(new[]
                    {
                        app.AppName,
                        !string.IsNullOrWhiteSpace(app.DocPath) ? app.DocPath : app.ExePath,
                        app.WindowTitle
                    }, appsGroup)
                    {
                        Checked = true,
                        Tag = new PreviewRowTag(PreviewRowKind.ClusterApp, i)
                    };
                    _previewListView.Items.Add(lvi);
                }
            }

            if (_displayedClusterPlan.BrowserTabs.Count > 0)
            {
                var tabsGroup = new ListViewGroup($"Linked Browser Tabs (Tab Group: Rewind - {_displayedClusterPlan.TimestampLabel})");
                _previewListView.Groups.Add(tabsGroup);
                for (int i = 0; i < _displayedClusterPlan.BrowserTabs.Count; i++)
                {
                    RecallTabEntry tab = _displayedClusterPlan.BrowserTabs[i];
                    var lvi = new ListViewItem(new[]
                    {
                        string.IsNullOrWhiteSpace(tab.Title) ? tab.Domain : tab.Title,
                        tab.NormalizedUrl,
                        $"{Math.Max(0, tab.DwellMs / 1000)}s dwell"
                    }, tabsGroup)
                    {
                        Checked = true,
                        Tag = new PreviewRowTag(PreviewRowKind.ClusterTab, i)
                    };
                    _previewListView.Items.Add(lvi);
                }
            }
        }
        finally
        {
            _previewListView.EndUpdate();
            _suppressUiEvents = prevSuppress;
        }

        UpdatePreviewCounts(detail is not null ? $"Cluster: {detail.Summary.Label}" : null);
    }

    private void PopulatePreviewList(SessionSnapshot? snapshot, string contextTitle)
    {
        _displayedClusterDetail = null;
        _displayedClusterPlan = null;
        _displayedRecallSnapshot = null;
        _displayedSnapshot = snapshot;
        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        _previewListView.BeginUpdate();
        try
        {
            _previewListView.Items.Clear();
            _previewListView.Groups.Clear();

            if (snapshot is null)
            {
                _previewHeaderLabel.Text = $"{contextTitle} — No snapshot saved yet";
                return;
            }

            if (snapshot.Windows.Count > 0)
            {
                var appsGroup = new ListViewGroup("Desktop & Store Apps");
                _previewListView.Groups.Add(appsGroup);

                for (int i = 0; i < snapshot.Windows.Count; i++)
                {
                    CapturedWindow win = snapshot.Windows[i];
                    string exeName = Path.GetFileNameWithoutExtension(win.ExecutablePath);
                    string itemLabel = !string.IsNullOrWhiteSpace(win.WindowTitle)
                        ? $"{exeName} — {win.WindowTitle}"
                        : exeName;
                    string targetLabel = !string.IsNullOrWhiteSpace(win.Arguments)
                        ? win.Arguments
                        : (win.CommandLineUnavailable ? "(Elevated process — command line unavailable)" : win.ExecutablePath);
                    string posLabel = FormatBoundsAndState(win.NormalBounds, win.ShowCmd);

                    var lvi = new ListViewItem(new[] { itemLabel, targetLabel, posLabel }, appsGroup)
                    {
                        Checked = true,
                        Tag = new PreviewRowTag(PreviewRowKind.Window, i)
                    };
                    _previewListView.Items.Add(lvi);
                }
            }

            if (snapshot.ExplorerWindows.Count > 0)
            {
                var expGroup = new ListViewGroup("File Explorer Folders");
                _previewListView.Groups.Add(expGroup);

                for (int i = 0; i < snapshot.ExplorerWindows.Count; i++)
                {
                    CapturedExplorerWindow exp = snapshot.ExplorerWindows[i];
                    string folderName = Path.GetFileName(exp.FolderPath.TrimEnd('\\', '/'));
                    if (string.IsNullOrWhiteSpace(folderName))
                    {
                        folderName = exp.FolderPath;
                    }

                    var lvi = new ListViewItem(new[]
                    {
                        folderName,
                        exp.FolderPath,
                        FormatBoundsAndState(exp.NormalBounds, exp.ShowCmd)
                    }, expGroup)
                    {
                        Checked = true,
                        Tag = new PreviewRowTag(PreviewRowKind.Explorer, i)
                    };
                    _previewListView.Items.Add(lvi);
                }
            }

            if (snapshot.Browsers is { Count: > 0 })
            {
                for (int bIdx = 0; bIdx < snapshot.Browsers.Count; bIdx++)
                {
                    CapturedBrowserSession session = snapshot.Browsers[bIdx];
                    if (session is null || string.IsNullOrWhiteSpace(session.Browser) || session.Windows is null)
                    {
                        continue;
                    }

                    string browserTitle = char.ToUpperInvariant(session.Browser[0]) + session.Browser[1..];

                    for (int wIdx = 0; wIdx < session.Windows.Count; wIdx++)
                    {
                        CapturedBrowserWindow win = session.Windows[wIdx];
                        if (win is null || win.Tabs is null)
                        {
                            continue;
                        }

                        var winGroup = new ListViewGroup($"{browserTitle} Window #{wIdx + 1} ({win.State} · {win.Width}×{win.Height})");
                        _previewListView.Groups.Add(winGroup);

                        for (int tIdx = 0; tIdx < win.Tabs.Count; tIdx++)
                        {
                            CapturedBrowserTab tab = win.Tabs[tIdx];
                            if (tab is null)
                            {
                                continue;
                            }

                            string flags = string.Join(", ", new[]
                            {
                                tab.Pinned ? "Pinned" : null,
                                tab.Active ? "Active" : null,
                                (tab.ScrollX > 0 || tab.ScrollY > 0) ? $"Scroll ({tab.ScrollX}, {tab.ScrollY})" : null
                            }.Where(s => s is not null));

                            string itemTitle = $"Tab {tIdx + 1}" + (tab.Pinned ? " [Pinned]" : string.Empty);
                            var lvi = new ListViewItem(new[]
                            {
                                itemTitle,
                                tab.Url ?? string.Empty,
                                string.IsNullOrWhiteSpace(flags) ? "Top of page" : flags
                            }, winGroup)
                            {
                                Checked = true,
                                Tag = new PreviewRowTag(PreviewRowKind.BrowserTab, -1, bIdx, wIdx, tIdx)
                            };
                            _previewListView.Items.Add(lvi);
                        }
                    }
                }
            }
        }
        finally
        {
            _previewListView.EndUpdate();
            _suppressUiEvents = prevSuppress;
        }

        UpdatePreviewCounts(contextTitle);
    }

    private void UpdatePreviewCounts(string? contextTitle = null)
    {
        if (IsDisposed || _previewListView is null || _previewHeaderLabel is null)
        {
            return;
        }

        if (_displayedSnapshot is null && _displayedClusterDetail is null && _displayedRecallSnapshot is null)
        {
            return;
        }

        int total = _previewListView.Items.Count;
        int checkedCount = 0;
        foreach (ListViewItem? item in _previewListView.Items)
        {
            if (item is not null && item.Checked)
            {
                checkedCount++;
            }
        }

        WorkspaceListEntry? selected = GetSelectedWorkspaceEntry();
        string prefix = contextTitle ?? (_displayedRecallSnapshot is not null
            ? $"Timeline @ {DateTimeOffset.FromUnixTimeMilliseconds(_displayedRecallSnapshot.TimestampUtcMs).ToLocalTime():MMM dd HH:mm:ss} · {_displayedRecallSnapshot.ActiveAppName}"
            : _isShowingLivePreview
                ? "Live Desktop Preview (unsaved)"
                : selected?.ContextCluster is not null
                    ? $"Cluster: {selected.ContextCluster.Label}"
                    : selected?.IsLatestAutoSave == true
                        ? "Latest Auto-Save"
                        : selected?.AutoSaveHistory is not null
                            ? $"Auto-Save History ({selected.AutoSaveHistory.Snapshot.CapturedAtUtc.ToLocalTime():HH:mm:ss})"
                            : $"Workspace: {selected?.Workspace?.Name ?? "Selected"}");

        _previewHeaderLabel.Text = $"{prefix} — {checkedCount}/{total} checked";
    }

    private WorkspaceRestorePlan BuildFilteredClusterPlanFromPreview(WorkspaceRestorePlan source)
    {
        var apps = new List<WorkspaceDesktopTarget>();
        var tabs = new List<RecallTabEntry>();

        foreach (ListViewItem item in _previewListView.Items)
        {
            if (!item.Checked || item.Tag is not PreviewRowTag tag)
            {
                continue;
            }

            if (tag.Kind == PreviewRowKind.ClusterApp && tag.Index >= 0 && tag.Index < source.DesktopApps.Count)
            {
                apps.Add(source.DesktopApps[tag.Index]);
            }
            else if (tag.Kind == PreviewRowKind.ClusterTab && tag.Index >= 0 && tag.Index < source.BrowserTabs.Count)
            {
                tabs.Add(source.BrowserTabs[tag.Index]);
            }
        }

        return source with { DesktopApps = apps, BrowserTabs = tabs };
    }

    private void SetAllPreviewChecked(bool isChecked)
    {
        _previewListView.BeginUpdate();
        try
        {
            foreach (ListViewItem item in _previewListView.Items)
            {
                item.Checked = isChecked;
            }
        }
        finally
        {
            _previewListView.EndUpdate();
        }

        UpdatePreviewCounts();
    }

    private SessionSnapshot BuildFilteredSnapshotFromPreview(SessionSnapshot source)
    {
        var windowIndices = new HashSet<int>();
        var explorerIndices = new HashSet<int>();
        var browserTabs = new HashSet<(int BrowserIndex, int WindowIndex, int TabIndex)>();

        foreach (ListViewItem item in _previewListView.Items)
        {
            if (!item.Checked || item.Tag is not PreviewRowTag tag)
            {
                continue;
            }

            switch (tag.Kind)
            {
                case PreviewRowKind.Window:
                    windowIndices.Add(tag.Index);
                    break;
                case PreviewRowKind.Explorer:
                    explorerIndices.Add(tag.Index);
                    break;
                case PreviewRowKind.BrowserTab:
                    browserTabs.Add((tag.BrowserIndex, tag.WindowIndex, tag.TabIndex));
                    break;
            }
        }

        return SessionRestorer.BuildFilteredSnapshot(source, windowIndices, explorerIndices, browserTabs);
    }

    private void RefreshLiveStatusLabels()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        IReadOnlyList<string> connected = _controller.GetConnectedBrowsers() ?? Array.Empty<string>();
        RecordingStatusInfo recStatus = _controller.GetRecordingStatus();

        switch (recStatus.State)
        {
            case RecordingState.AutoPaused:
                _recordingStatusLabel.Text = string.IsNullOrWhiteSpace(recStatus.Reason)
                    ? "Recording: AUTO-PAUSED"
                    : $"Recording: AUTO-PAUSED ({recStatus.Reason})";
                _recordingStatusLabel.ForeColor = Color.FromArgb(180, 180, 190);
                _pauseResumeButton.Text = $"Pause ({_controller.CurrentSettings.PauseHotkey})";
                break;
            case RecordingState.ManuallyPaused:
                _recordingStatusLabel.Text = recStatus.ManualPauseUntilUtc is DateTimeOffset until
                    ? $"Recording: PAUSED until {until.ToLocalTime():HH:mm}"
                    : "Recording: PAUSED";
                _recordingStatusLabel.ForeColor = UiTheme.TextMuted;
                _pauseResumeButton.Text = $"Resume ({_controller.CurrentSettings.PauseHotkey})";
                break;
            default:
                _recordingStatusLabel.Text = "Recording: ACTIVE";
                _recordingStatusLabel.ForeColor = UiTheme.TextPrimary;
                _pauseResumeButton.Text = $"Pause ({_controller.CurrentSettings.PauseHotkey})";
                break;
        }

        _bridgeStatusLabel.Text = connected.Count > 0
            ? $"Browser Bridge: Connected ({string.Join(", ", connected)})"
            : "Browser Bridge: Disconnected";

        _extensionMenuItem.Text = connected.Count > 0
            ? $"Browser Extension: Connected ({string.Join(", ", connected)})"
            : "Browser Extension...";

        DateTimeOffset? lastSaved = _controller.LastSavedAtUtc;
        _lastSavedLabel.Text = lastSaved.HasValue
            ? $"Last Saved: {lastSaved.Value.ToLocalTime():HH:mm:ss}"
            : "Last Saved: Never";

        if (!_controller.CurrentSettings.AutoSaveEnabled)
        {
            _nextAutoSaveLabel.Text = "Next Auto-Save: Paused";
        }
        else if (_controller.NextAutoSaveAtUtc is DateTimeOffset next)
        {
            int remainingSec = Math.Max(0, (int)Math.Ceiling((next - DateTimeOffset.UtcNow).TotalSeconds));
            _nextAutoSaveLabel.Text = $"Next Auto-Save: {remainingSec}s";
        }
        else
        {
            _nextAutoSaveLabel.Text = $"Next Auto-Save: {_controller.CurrentSettings.AutoSaveIntervalSeconds}s";
        }
    }

    private async Task RunBusyActionAsync(Func<Task> action)
    {
        SetActionButtonsEnabled(false);
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            SetActionStatus($"Error: {ex.Message}");
        }
        finally
        {
            SetActionButtonsEnabled(true);
            RefreshLiveStatusLabels();
        }
    }

    private void SetActionButtonsEnabled(bool enabled)
    {
        _saveNowButton.Enabled = enabled;
        _restoreSelectedButton.Enabled = enabled;
        _refreshLiveMenuItem.Enabled = enabled;
        _saveWorkspaceButton.Enabled = enabled;
        _restoreWorkspaceButton.Enabled = enabled;
    }

    private static Button CreateButton(string text, bool primary = false) =>
        UiTheme.CreateButton(text, primary, minHeight: 32);

    private static string FormatBoundsAndState(BoundsRect bounds, int showCmd)
    {
        string state = showCmd switch
        {
            NativeMethods.SwShowMaximized => "Maximized",
            NativeMethods.SwShowMinimized => "Minimized",
            _ => "Normal"
        };

        return $"{state} · ({bounds.Left}, {bounds.Top}) {bounds.Width}×{bounds.Height}";
    }

    private static string FormatRestoreSummary(RestoreSummary summary)
    {
        string msg = $"Restored {summary.AppsRestored} app(s), {summary.ExplorerRestored} folder(s), {summary.BrowserWindowsRestored} browser window(s).";
        int skipped = summary.AlreadyRunningSkipped + summary.MissingOrFailedSkipped + summary.RepositionSkippedOrElevated;
        if (skipped > 0)
        {
            msg += $" Skipped: {summary.AlreadyRunningSkipped} running, {summary.MissingOrFailedSkipped} missing, {summary.RepositionSkippedOrElevated} elevated.";
        }

        return msg;
    }

    private static string? PromptText(IWin32Window owner, string title, string labelText, string initialValue)
    {
        using var dialog = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            Width = 380,
            Height = 155,
            ShowInTaskbar = false,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.TextPrimary
        };

        var label = new Label { Text = labelText, Left = 14, Top = 14, Width = 335, ForeColor = UiTheme.TextPrimary };
        var box = new TextBox { Text = initialValue, Left = 14, Top = 38, Width = 335, BackColor = UiTheme.Elevated, ForeColor = UiTheme.TextPrimary };
        var ok = UiTheme.CreateButton("OK", primary: true, minHeight: 28);
        ok.DialogResult = DialogResult.OK;
        ok.Left = 190;
        ok.Top = 74;
        ok.Width = 75;
        var cancel = UiTheme.CreateButton("Cancel", primary: false, minHeight: 28);
        cancel.DialogResult = DialogResult.Cancel;
        cancel.Left = 274;
        cancel.Top = 74;
        cancel.Width = 75;

        dialog.Controls.AddRange(new Control[] { label, box, ok, cancel });
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        return dialog.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}
