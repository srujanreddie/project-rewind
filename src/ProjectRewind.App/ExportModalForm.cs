using System.Drawing;

namespace ProjectRewind.App;

internal sealed class ExportModalForm : Form
{
    private readonly SqliteRecallStore _store;
    private readonly long? _activeClusterId;
    private readonly IReadOnlyList<long>? _activeSearchSnapshotIds;

    private readonly ComboBox _scopeBox;
    private readonly ComboBox _formatBox;
    private readonly DateTimePicker _fromDate;
    private readonly DateTimePicker _toDate;
    private readonly CheckBox _includeUrlsCheck;
    private readonly CheckBox _includeDwellCheck;
    private readonly CheckBox _includeAppsCheck;
    private readonly TextBox _previewBox;

    public ExportModalForm(
        SqliteRecallStore store,
        DateOnly initialDate,
        long? activeClusterId = null,
        IReadOnlyList<long>? activeSearchSnapshotIds = null,
        ExportScopeKind defaultScope = ExportScopeKind.DateRange)
    {
        _store = store;
        _activeClusterId = activeClusterId;
        _activeSearchSnapshotIds = activeSearchSnapshotIds;

        Text = "Project Rewind — Scoped Export (Markdown & JSON)";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 620);
        MinimumSize = new Size(680, 500);
        BackColor = Color.FromArgb(16, 16, 20);
        ForeColor = Color.FromArgb(244, 244, 245);
        Font = new Font("Segoe UI", 9.5f);

        var topControls = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            Padding = new Padding(12, 10, 12, 8),
            BackColor = Color.FromArgb(24, 24, 30)
        };

        _scopeBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 175, BackColor = Color.FromArgb(36, 36, 44), ForeColor = Color.White };
        _scopeBox.Items.AddRange(new object[]
        {
            ExportScopeKind.DateRange,
            ExportScopeKind.ContextCluster,
            ExportScopeKind.SearchResults,
            ExportScopeKind.PinnedMoments
        });
        _scopeBox.SelectedItem = defaultScope;
        _scopeBox.SelectedIndexChanged += (_, _) => UpdatePreview();

        _formatBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, BackColor = Color.FromArgb(36, 36, 44), ForeColor = Color.White };
        _formatBox.Items.AddRange(new object[] { ExportFormatKind.Markdown, ExportFormatKind.Json });
        _formatBox.SelectedIndex = 0;
        _formatBox.SelectedIndexChanged += (_, _) => UpdatePreview();

        _fromDate = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 115, Value = initialDate.ToDateTime(TimeOnly.MinValue) };
        _toDate = new DateTimePicker { Format = DateTimePickerFormat.Short, Width = 115, Value = initialDate.ToDateTime(TimeOnly.MinValue) };
        _fromDate.ValueChanged += (_, _) => UpdatePreview();
        _toDate.ValueChanged += (_, _) => UpdatePreview();

        topControls.Controls.Add(new Label { Text = "Scope:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) }, 0, 0);
        topControls.Controls.Add(_scopeBox, 1, 0);
        topControls.Controls.Add(new Label { Text = "Format:", AutoSize = true, Margin = new Padding(14, 6, 6, 0) }, 2, 0);
        topControls.Controls.Add(_formatBox, 3, 0);

        topControls.Controls.Add(new Label { Text = "From:", AutoSize = true, Margin = new Padding(0, 8, 6, 0) }, 0, 1);
        topControls.Controls.Add(_fromDate, 1, 1);
        topControls.Controls.Add(new Label { Text = "To:", AutoSize = true, Margin = new Padding(14, 8, 6, 0) }, 2, 1);
        topControls.Controls.Add(_toDate, 3, 1);

        var togglesRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(12, 4, 12, 4),
            BackColor = Color.FromArgb(20, 20, 26)
        };

        _includeUrlsCheck = new CheckBox { Text = "Include Raw URLs", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 16, 0) };
        _includeDwellCheck = new CheckBox { Text = "Include Dwell Times", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 16, 0) };
        _includeAppsCheck = new CheckBox { Text = "Include Desktop Apps", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 16, 0) };
        _includeUrlsCheck.CheckedChanged += (_, _) => UpdatePreview();
        _includeDwellCheck.CheckedChanged += (_, _) => UpdatePreview();
        _includeAppsCheck.CheckedChanged += (_, _) => UpdatePreview();
        togglesRow.Controls.AddRange(new Control[] { _includeUrlsCheck, _includeDwellCheck, _includeAppsCheck });

        _previewBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.FromArgb(26, 26, 33),
            ForeColor = Color.FromArgb(228, 228, 231),
            BorderStyle = BorderStyle.FixedSingle
        };

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 8, 12, 8),
            BackColor = Color.FromArgb(24, 24, 30)
        };

        var saveBtn = MakeBtn("Save to File...", UiTheme.PrimaryButtonBack, UiTheme.PrimaryButtonFore);
        saveBtn.Click += (_, _) => SaveToFile();

        var copyBtn = MakeBtn("Copy to Clipboard", UiTheme.Elevated, UiTheme.TextPrimary);
        copyBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_previewBox.Text))
            {
                Clipboard.SetText(_previewBox.Text);
                MessageBox.Show(this, "Export content copied to clipboard.", "Project Rewind", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };

        footer.Controls.Add(saveBtn);
        footer.Controls.Add(copyBtn);

        Controls.Add(_previewBox);
        Controls.Add(togglesRow);
        Controls.Add(topControls);
        Controls.Add(footer);

        UpdatePreview();
    }

    private ExportOptions BuildOptions()
    {
        ExportScopeKind scope = _scopeBox.SelectedItem is ExportScopeKind s ? s : ExportScopeKind.DateRange;
        ExportFormatKind format = _formatBox.SelectedItem is ExportFormatKind f ? f : ExportFormatKind.Markdown;

        long? clusterId = _activeClusterId;
        if (scope == ExportScopeKind.ContextCluster && !clusterId.HasValue)
        {
            clusterId = _store.ListContextClusters(1).FirstOrDefault()?.Id;
        }

        return new ExportOptions(
            scope,
            format,
            DateOnly.FromDateTime(_fromDate.Value.Date),
            DateOnly.FromDateTime(_toDate.Value.Date),
            clusterId,
            _activeSearchSnapshotIds,
            SelectedPinIds: null,
            _includeUrlsCheck.Checked,
            _includeDwellCheck.Checked,
            _includeAppsCheck.Checked);
    }

    private void UpdatePreview()
    {
        _previewBox.Text = ExportService.GenerateExportContent(_store, BuildOptions());
    }

    private void SaveToFile()
    {
        ExportOptions opts = BuildOptions();
        bool isJson = opts.Format == ExportFormatKind.Json;
        using var sfd = new SaveFileDialog
        {
            Filter = isJson ? "JSON Files (*.json)|*.json" : "Markdown Files (*.md)|*.md",
            FileName = $"ProjectRewind_{DateTime.Now:yyyyMMdd_HHmm}.{(isJson ? "json" : "md")}"
        };

        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            File.WriteAllText(sfd.FileName, _previewBox.Text);
            MessageBox.Show(this, $"Exported successfully to:\n{sfd.FileName}", "Project Rewind Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private static Button MakeBtn(string text, Color back, Color fore)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 30,
            Padding = new Padding(12, 2, 12, 2),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }
}
