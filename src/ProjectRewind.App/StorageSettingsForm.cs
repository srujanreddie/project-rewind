using System.Drawing;

namespace ProjectRewind.App;

internal sealed class StorageSettingsForm : Form
{
    private readonly AppSettings _initial;
    private readonly Func<Task<StorageMaintenanceReport>> _runCleanupNow;
    private readonly string _dataFolder;

    private readonly Label _usageLabel;
    private readonly Label _capValueLabel;
    private readonly TrackBar _capSlider;
    private readonly ComboBox _retentionCombo;
    private readonly CheckBox _prunePinnedCheck;
    private readonly Label _cleanupResultLabel;

    private sealed record RetentionOption(string Label, int Days)
    {
        public override string ToString() => Label;
    }

    public StorageSettingsForm(
        AppSettings current,
        string dataFolder,
        Func<Task<StorageMaintenanceReport>> runCleanupNow)
    {
        _initial = current;
        _dataFolder = dataFolder;
        _runCleanupNow = runCleanupNow;

        Text = "Project Rewind — Storage Cap & Retention";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        Size = new Size(520, 340);
        BackColor = Color.FromArgb(20, 20, 26);
        ForeColor = Color.FromArgb(244, 244, 245);
        Font = new Font("Segoe UI", 9.5f);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 7
        };

        long currentMb = Math.Max(0, StorageMaintenanceService.ComputeDirectorySizeBytes(_dataFolder) / (1024L * 1024L));
        _usageLabel = new Label
        {
            Text = $"Current local data usage: {currentMb} MB ({_dataFolder})",
            AutoSize = true,
            ForeColor = Color.FromArgb(161, 161, 170),
            Margin = new Padding(0, 0, 0, 12)
        };

        _capValueLabel = new Label
        {
            Text = $"Max Storage Cap: {FormatCapLabel(current.MaxStorageCapMb)}",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.5f)
        };

        _capSlider = new TrackBar
        {
            Minimum = 500,
            Maximum = 51_200,
            TickFrequency = 5120,
            SmallChange = 256,
            LargeChange = 1024,
            Value = Math.Clamp(current.MaxStorageCapMb, 500, 51_200),
            Dock = DockStyle.Fill
        };
        _capSlider.ValueChanged += (_, _) => _capValueLabel.Text = $"Max Storage Cap: {FormatCapLabel(_capSlider.Value)}";

        var retRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 6, 0, 6) };
        retRow.Controls.Add(new Label { Text = "Max Retention Window:", AutoSize = true, Margin = new Padding(0, 6, 10, 0) });

        _retentionCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 170,
            BackColor = Color.FromArgb(36, 36, 44),
            ForeColor = Color.White
        };
        _retentionCombo.Items.AddRange(new object[]
        {
            new RetentionOption("7 days", 7),
            new RetentionOption("14 days", 14),
            new RetentionOption("30 days (Default)", 30),
            new RetentionOption("90 days", 90),
            new RetentionOption("Unlimited", 0)
        });
        int retIdx = 2;
        for (int i = 0; i < _retentionCombo.Items.Count; i++)
        {
            if (_retentionCombo.Items[i] is RetentionOption ro && ro.Days == current.RetentionDays)
            {
                retIdx = i;
                break;
            }
        }
        _retentionCombo.SelectedIndex = retIdx;
        retRow.Controls.Add(_retentionCombo);

        _prunePinnedCheck = new CheckBox
        {
            Text = "Prune Pinned Moments when over retention/cap (unchecked by default)",
            Checked = current.PrunePinnedMoments,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 10)
        };

        _cleanupResultLabel = new Label
        {
            Text = string.Empty,
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 4, 0, 8)
        };

        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true
        };

        var saveBtn = new Button
        {
            Text = "Save Settings",
            DialogResult = DialogResult.OK,
            Width = 115,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.PrimaryButtonBack,
            ForeColor = UiTheme.PrimaryButtonFore,
            Font = new Font("Segoe UI Semibold", 9f)
        };
        saveBtn.FlatAppearance.BorderSize = 0;

        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Width = 85,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary
        };
        cancelBtn.FlatAppearance.BorderSize = 1;
        cancelBtn.FlatAppearance.BorderColor = UiTheme.Border;

        var pruneNowBtn = new Button
        {
            Text = "Run Cleanup Now",
            Width = 135,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary
        };
        pruneNowBtn.FlatAppearance.BorderSize = 1;
        pruneNowBtn.FlatAppearance.BorderColor = UiTheme.Border;
        pruneNowBtn.Click += async (_, _) =>
        {
            pruneNowBtn.Enabled = false;
            try
            {
                StorageMaintenanceReport r = await _runCleanupNow();
                long mbAfter = Math.Max(0, r.FolderBytesAfter / (1024L * 1024L));
                _usageLabel.Text = $"Current local data usage: {mbAfter} MB ({_dataFolder})";
                _cleanupResultLabel.Text = $"Pruned {r.ExpiredSnapshotsDeleted} expired + {r.CapTrimmedSnapshotsDeleted} cap-trimmed snapshot(s).";
            }
            finally
            {
                pruneNowBtn.Enabled = true;
            }
        };

        actions.Controls.Add(saveBtn);
        actions.Controls.Add(cancelBtn);
        actions.Controls.Add(pruneNowBtn);

        root.Controls.Add(_usageLabel, 0, 0);
        root.Controls.Add(_capValueLabel, 0, 1);
        root.Controls.Add(_capSlider, 0, 2);
        root.Controls.Add(retRow, 0, 3);
        root.Controls.Add(_prunePinnedCheck, 0, 4);
        root.Controls.Add(_cleanupResultLabel, 0, 5);
        root.Controls.Add(actions, 0, 6);

        Controls.Add(root);
        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
    }

    internal AppSettings BuildUpdatedSettings()
    {
        int retentionDays = _retentionCombo.SelectedItem is RetentionOption ro ? ro.Days : 30;
        return _initial with
        {
            MaxStorageCapMb = _capSlider.Value,
            RetentionDays = retentionDays,
            PrunePinnedMoments = _prunePinnedCheck.Checked
        };
    }

    private static string FormatCapLabel(int mb)
        => mb >= 1024 ? $"{mb / 1024.0:0.#} GB ({mb} MB)" : $"{mb} MB";
}
