using System.Drawing;

namespace ProjectRewind.App;

internal sealed class MainForm : Form
{
    private readonly TrayAppContext _controller;
    private readonly System.Windows.Forms.Timer _statusTimer;

    private readonly Button _saveNowButton;
    private readonly Button _restoreSelectedButton;
    private readonly Button _refreshLiveButton;
    private readonly Button _openFolderButton;
    private readonly Button _setupExtensionButton;

    private readonly CheckBox _autoSaveCheckBox;
    private readonly ComboBox _intervalComboBox;
    private readonly CheckBox _startWithWindowsCheckBox;
    private readonly CheckBox _minimizeToTrayCheckBox;

    private readonly ListBox _workspaceListBox;
    private readonly TextBox _workspaceNameBox;
    private readonly Button _saveWorkspaceButton;
    private readonly Button _restoreWorkspaceButton;
    private readonly Button _renameWorkspaceButton;
    private readonly Button _deleteWorkspaceButton;

    private readonly Label _previewHeaderLabel;
    private readonly Button _selectAllButton;
    private readonly Button _selectNoneButton;
    private readonly ListView _previewListView;

    private readonly ToolStripStatusLabel _bridgeStatusLabel;
    private readonly ToolStripStatusLabel _lastSavedLabel;
    private readonly ToolStripStatusLabel _nextAutoSaveLabel;
    private readonly ToolStripStatusLabel _actionStatusLabel;

    private readonly List<WorkspaceListEntry> _workspaceEntries = new();
    private SessionSnapshot? _displayedSnapshot;
    private bool _isShowingLivePreview;
    private bool _suppressUiEvents;
    private bool _shownMinimizeHint;

    private sealed record IntervalOption(string Label, int Seconds)
    {
        public override string ToString() => Label;
    }

    private sealed record WorkspaceListEntry(
        string DisplayText,
        bool IsLatestAutoSave,
        NamedWorkspace? Workspace,
        AutoSaveHistoryEntry? AutoSaveHistory = null)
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
        BrowserTab
    }

    public MainForm(TrayAppContext controller)
    {
        _controller = controller;

        Text = "Project Rewind";
        Icon = _controller.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(940, 620);
        Size = new Size(1120, 720);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.FromArgb(247, 249, 252);

        // Top control panel
        var topPanel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12, 10, 12, 8),
            BackColor = Color.White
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

        _saveNowButton = CreateButton("Save Snapshot Now", Color.FromArgb(0, 103, 192), Color.White);
        _saveNowButton.Click += async (_, _) => await RunBusyActionAsync(SaveSnapshotNowAsync);

        _restoreSelectedButton = CreateButton("Restore Selected", Color.FromArgb(15, 123, 15), Color.White);
        _restoreSelectedButton.Click += async (_, _) => await RunBusyActionAsync(RestoreSelectedItemsAsync);

        _refreshLiveButton = CreateButton("Refresh Live Windows", Color.FromArgb(238, 242, 248), Color.FromArgb(30, 35, 45));
        _refreshLiveButton.Click += async (_, _) => await RunBusyActionAsync(RefreshLivePreviewAsync);

        _openFolderButton = CreateButton("Open Data Folder", Color.FromArgb(238, 242, 248), Color.FromArgb(30, 35, 45));
        _openFolderButton.Click += (_, _) => _controller.OpenDataFolder();

        _setupExtensionButton = CreateButton("Setup Browser Extension...", Color.FromArgb(238, 242, 248), Color.FromArgb(30, 35, 45));
        _setupExtensionButton.Click += (_, _) => _controller.ShowBrowserExtensionSetup();

        actionRow.Controls.AddRange(new Control[]
        {
            _saveNowButton, _restoreSelectedButton, _refreshLiveButton, _openFolderButton, _setupExtensionButton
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
            Margin = new Padding(0, 6, 4, 2)
        };
        _minimizeToTrayCheckBox.CheckedChanged += (_, _) => PersistSettingsFromControls();

        settingsRow.Controls.AddRange(new Control[]
        {
            _autoSaveCheckBox, intervalLabel, _intervalComboBox, _startWithWindowsCheckBox, _minimizeToTrayCheckBox
        });

        topStack.Controls.Add(actionRow, 0, 0);
        topStack.Controls.Add(settingsRow, 0, 1);
        topPanel.Controls.Add(topStack);

        var divider = new Panel
        {
            Dock = DockStyle.Top,
            Height = 1,
            BackColor = Color.FromArgb(218, 224, 232)
        };

        // Main split layout
        var splitContainer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(218, 224, 232),
            SplitterWidth = 4
        };
        Load += (_, _) =>
        {
            try
            {
                int availableWidth = Math.Max(100, splitContainer.Width);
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
            BackColor = Color.FromArgb(250, 251, 253)
        };

        var leftHeader = new Label
        {
            Text = "Workspaces & Snapshots",
            Dock = DockStyle.Top,
            Height = 26,
            Font = new Font("Segoe UI Semibold", 10.5f),
            ForeColor = Color.FromArgb(28, 34, 46)
        };

        _workspaceListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false,
            ItemHeight = 24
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
            Margin = new Padding(0, 2, 6, 2)
        };

        _saveWorkspaceButton = CreateButton("Save Workspace", Color.FromArgb(0, 103, 192), Color.White);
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

        _restoreWorkspaceButton = CreateButton("Restore", Color.FromArgb(15, 123, 15), Color.White);
        _restoreWorkspaceButton.Click += async (_, _) => await RunBusyActionAsync(RestoreSelectedWorkspaceAsync);

        _renameWorkspaceButton = CreateButton("Rename", Color.FromArgb(238, 242, 248), Color.FromArgb(30, 35, 45));
        _renameWorkspaceButton.Click += (_, _) => RenameSelectedWorkspace();

        _deleteWorkspaceButton = CreateButton("Delete", Color.FromArgb(249, 232, 232), Color.FromArgb(165, 29, 42));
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

        // Right: Session Item Preview List with Checkboxes
        var rightPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            BackColor = Color.White
        };

        var rightHeaderRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            Padding = new Padding(0, 0, 0, 6)
        };
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rightHeaderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _previewHeaderLabel = new Label
        {
            Text = "Session Preview (check items to restore)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI Semibold", 10.5f),
            ForeColor = Color.FromArgb(28, 34, 46)
        };

        _selectAllButton = CreateButton("Select All", Color.FromArgb(238, 242, 248), Color.FromArgb(30, 35, 45));
        _selectAllButton.Margin = new Padding(4, 0, 4, 0);
        _selectAllButton.Click += (_, _) => SetAllPreviewChecked(true);

        _selectNoneButton = CreateButton("Select None", Color.FromArgb(238, 242, 248), Color.FromArgb(30, 35, 45));
        _selectNoneButton.Margin = new Padding(0);
        _selectNoneButton.Click += (_, _) => SetAllPreviewChecked(false);

        rightHeaderRow.Controls.Add(_previewHeaderLabel, 0, 0);
        rightHeaderRow.Controls.Add(_selectAllButton, 1, 0);
        rightHeaderRow.Controls.Add(_selectNoneButton, 2, 0);

        _previewListView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = true,
            ShowGroups = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _previewListView.Columns.Add("Item", 250);
        _previewListView.Columns.Add("Target / File / URL", 360);
        _previewListView.Columns.Add("Position / Details", 190);
        _previewListView.ItemChecked += (_, _) => UpdatePreviewCounts();

        rightPanel.Controls.Add(_previewListView);
        rightPanel.Controls.Add(rightHeaderRow);
        splitContainer.Panel2.Controls.Add(rightPanel);

        // StatusStrip
        var statusStrip = new StatusStrip
        {
            SizingGrip = false,
            BackColor = Color.FromArgb(240, 243, 248)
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
            _bridgeStatusLabel, _lastSavedLabel, _nextAutoSaveLabel, _actionStatusLabel
        });

        Controls.Add(splitContainer);
        Controls.Add(divider);
        Controls.Add(topPanel);
        Controls.Add(statusStrip);

        _statusTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _statusTimer.Tick += (_, _) => RefreshLiveStatusLabels();
        _statusTimer.Start();

        FormClosing += OnFormClosing;
        FormClosed += OnFormClosed;

        LoadSettingsIntoControls();
        RefreshWorkspacesAndSelection(selectLatestAutoSave: true);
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

        if (_workspaceListBox.SelectedIndex == 0 && !_isShowingLivePreview)
        {
            RefreshWorkspacesAndSelection(selectLatestAutoSave: true);
        }
        else
        {
            RefreshWorkspaceListPreservingSelection();
        }

        RefreshLiveStatusLabels();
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
        var updated = new AppSettings(
            AutoSaveEnabled: _autoSaveCheckBox.Checked,
            AutoSaveIntervalSeconds: intervalSeconds,
            MinimizeToTrayOnClose: _minimizeToTrayCheckBox.Checked);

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
            SetActionStatus("Select a workspace or Latest Auto-Save first.");
            return;
        }

        WorkspaceListEntry entry = _workspaceEntries[_workspaceListBox.SelectedIndex];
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
            _workspaceEntries.Add(new WorkspaceListEntry(autoLabel, IsLatestAutoSave: true, Workspace: null));

            foreach (NamedWorkspace ws in _controller.ListWorkspaces())
            {
                int totalItems = CountSnapshotItems(ws.Snapshot);
                _workspaceEntries.Add(new WorkspaceListEntry(
                    $"{ws.Name} ({totalItems} items · {ws.Snapshot.CapturedAtUtc.ToLocalTime():MMM d HH:mm})",
                    IsLatestAutoSave: false,
                    Workspace: ws));
            }

            foreach (AutoSaveHistoryEntry hist in _controller.ListAutoSaveHistory())
            {
                int totalItems = CountSnapshotItems(hist.Snapshot);
                _workspaceEntries.Add(new WorkspaceListEntry(
                    $"[History] {hist.Snapshot.CapturedAtUtc.ToLocalTime():MMM d HH:mm:ss} ({totalItems} items)",
                    IsLatestAutoSave: false,
                    Workspace: null,
                    AutoSaveHistory: hist));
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
    }

    private void PopulatePreviewList(SessionSnapshot? snapshot, string contextTitle)
    {
        _displayedSnapshot = snapshot;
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
        }

        UpdatePreviewCounts(contextTitle);
    }

    private void UpdatePreviewCounts(string? contextTitle = null)
    {
        if (_displayedSnapshot is null)
        {
            return;
        }

        int total = _previewListView.Items.Count;
        int checkedCount = 0;
        foreach (ListViewItem item in _previewListView.Items)
        {
            if (item.Checked)
            {
                checkedCount++;
            }
        }

        WorkspaceListEntry? selected = GetSelectedWorkspaceEntry();
        string prefix = contextTitle ?? (_isShowingLivePreview
            ? "Live Desktop Preview (unsaved)"
            : selected?.IsLatestAutoSave == true
                ? "Latest Auto-Save"
                : selected?.AutoSaveHistory is not null
                    ? $"Auto-Save History ({selected.AutoSaveHistory.Snapshot.CapturedAtUtc.ToLocalTime():HH:mm:ss})"
                    : $"Workspace: {selected?.Workspace?.Name}");

        _previewHeaderLabel.Text = $"{prefix} — {checkedCount}/{total} checked";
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
        _bridgeStatusLabel.Text = connected.Count > 0
            ? $"Browser Bridge: Connected ({string.Join(", ", connected)})"
            : "Browser Bridge: Disconnected";

        _setupExtensionButton.Text = connected.Count > 0
            ? $"Browser Extension: Connected ({string.Join(", ", connected)})"
            : "Setup Browser Extension...";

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
        _refreshLiveButton.Enabled = enabled;
        _saveWorkspaceButton.Enabled = enabled;
        _restoreWorkspaceButton.Enabled = enabled;
    }

    private static Button CreateButton(string text, Color backColor, Color foreColor)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 32),
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(0, 0, 8, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = foreColor,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = Color.FromArgb(204, 212, 224);
        return btn;
    }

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
            ShowInTaskbar = false
        };

        var label = new Label { Text = labelText, Left = 14, Top = 14, Width = 335 };
        var box = new TextBox { Text = initialValue, Left = 14, Top = 38, Width = 335 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 190, Top = 74, Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 274, Top = 74, Width = 75 };

        dialog.Controls.AddRange(new Control[] { label, box, ok, cancel });
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;

        return dialog.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
    }
}
