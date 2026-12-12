using System.Drawing;

namespace ProjectRewind.App;

internal sealed record WorkspaceDesktopTarget(
    string AppName,
    string ExePath,
    string WindowTitle,
    string? DocPath);

internal sealed record WorkspaceRestorePlan(
    string Label,
    string TimestampLabel,
    IReadOnlyList<WorkspaceDesktopTarget> DesktopApps,
    IReadOnlyList<RecallTabEntry> BrowserTabs,
    RestoreLayoutPreset LayoutPreset = RestoreLayoutPreset.SavedPositions);

internal sealed class WorkspaceRestoreDialog : Form
{
    private sealed record PresetItem(string Label, RestoreLayoutPreset Preset)
    {
        public override string ToString() => Label;
    }

    private readonly ListView _listView;
    private readonly ComboBox _layoutComboBox;
    private readonly WorkspaceRestorePlan _plan;

    public WorkspaceRestoreDialog(WorkspaceRestorePlan plan)
    {
        _plan = plan;

        Text = $"Confirm Workspace Restore — {plan.Label}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 480);
        MinimumSize = new Size(520, 380);
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(20, 20, 24);
        ForeColor = Color.FromArgb(244, 244, 245);
        Font = new Font("Segoe UI", 9.5f);

        var header = new Label
        {
            Text = $"Heavy workspace detected ({plan.DesktopApps.Count} app(s), {plan.BrowserTabs.Count} tab(s)). Uncheck anything you don't want to reopen:",
            Dock = DockStyle.Top,
            Height = 42,
            Padding = new Padding(12, 10, 12, 4),
            ForeColor = Color.FromArgb(212, 212, 216)
        };

        _listView = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            ShowGroups = true,
            BackColor = Color.FromArgb(28, 28, 33),
            ForeColor = Color.FromArgb(244, 244, 245),
            BorderStyle = BorderStyle.FixedSingle,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _listView.Columns.Add("Item", 240);
        _listView.Columns.Add("Path / URL", 360);

        if (plan.DesktopApps.Count > 0)
        {
            var appGroup = new ListViewGroup("Desktop Applications");
            _listView.Groups.Add(appGroup);
            for (int i = 0; i < plan.DesktopApps.Count; i++)
            {
                WorkspaceDesktopTarget app = plan.DesktopApps[i];
                var lvi = new ListViewItem(new[]
                {
                    app.AppName,
                    !string.IsNullOrWhiteSpace(app.DocPath) ? app.DocPath : app.ExePath
                }, appGroup)
                {
                    Checked = true,
                    Tag = ("app", i)
                };
                _listView.Items.Add(lvi);
            }
        }

        if (plan.BrowserTabs.Count > 0)
        {
            var tabGroup = new ListViewGroup($"Browser Tabs (Tab Group: Rewind - {plan.TimestampLabel})");
            _listView.Groups.Add(tabGroup);
            for (int i = 0; i < plan.BrowserTabs.Count; i++)
            {
                RecallTabEntry tab = plan.BrowserTabs[i];
                var lvi = new ListViewItem(new[]
                {
                    string.IsNullOrWhiteSpace(tab.Title) ? tab.Domain : tab.Title,
                    tab.NormalizedUrl
                }, tabGroup)
                {
                    Checked = true,
                    Tag = ("tab", i)
                };
                _listView.Items.Add(lvi);
            }
        }

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(10, 8, 12, 8),
            BackColor = Color.FromArgb(26, 26, 31)
        };

        var restoreBtn = new Button
        {
            Text = "Restore Selected",
            DialogResult = DialogResult.OK,
            Width = 136,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.PrimaryButtonBack,
            ForeColor = UiTheme.PrimaryButtonFore,
            Font = new Font("Segoe UI Semibold", 9f)
        };
        restoreBtn.FlatAppearance.BorderSize = 0;

        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Width = 90,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(45, 45, 53),
            ForeColor = Color.White
        };
        cancelBtn.FlatAppearance.BorderSize = 0;

        _layoutComboBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 190,
            Margin = new Padding(0, 3, 12, 0),
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary
        };
        _layoutComboBox.Items.AddRange(new object[]
        {
            new PresetItem("Layout: Saved Pixels", RestoreLayoutPreset.SavedPositions),
            new PresetItem("Layout: 60% Editor / 40% Browser", RestoreLayoutPreset.EditorBrowser60_40),
            new PresetItem("Layout: 50% / 50% Split", RestoreLayoutPreset.Split50_50),
            new PresetItem("Layout: 3-Pane Focus Grid", RestoreLayoutPreset.FocusGrid3Pane),
            new PresetItem("Layout: Proportional Fit", RestoreLayoutPreset.ProportionalDpiScale)
        });
        int presetIdx = 0;
        for (int i = 0; i < _layoutComboBox.Items.Count; i++)
        {
            if (_layoutComboBox.Items[i] is PresetItem p && p.Preset == plan.LayoutPreset)
            {
                presetIdx = i;
                break;
            }
        }
        _layoutComboBox.SelectedIndex = presetIdx;

        footer.Controls.Add(restoreBtn);
        footer.Controls.Add(cancelBtn);
        footer.Controls.Add(_layoutComboBox);

        Controls.Add(_listView);
        Controls.Add(header);
        Controls.Add(footer);

        AcceptButton = restoreBtn;
        CancelButton = cancelBtn;
    }

    internal WorkspaceRestorePlan GetSelectedPlan()
    {
        var apps = new List<WorkspaceDesktopTarget>();
        var tabs = new List<RecallTabEntry>();

        foreach (ListViewItem item in _listView.Items)
        {
            if (!item.Checked || item.Tag is not ValueTuple<string, int> tag)
            {
                continue;
            }

            if (tag.Item1 == "app")
            {
                apps.Add(_plan.DesktopApps[tag.Item2]);
            }
            else if (tag.Item1 == "tab")
            {
                tabs.Add(_plan.BrowserTabs[tag.Item2]);
            }
        }

        RestoreLayoutPreset selectedPreset = _layoutComboBox.SelectedItem is PresetItem presetItem
            ? presetItem.Preset
            : _plan.LayoutPreset;

        return _plan with { DesktopApps = apps, BrowserTabs = tabs, LayoutPreset = selectedPreset };
    }
}
