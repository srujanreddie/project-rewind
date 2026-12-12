using System.Drawing;

namespace ProjectRewind.App;

internal sealed class PrivacyRulesForm : Form
{
    private readonly SqliteRecallStore _store;
    private readonly Action _onRulesChanged;
    private readonly ListView _rulesList;
    private readonly ComboBox _ruleTypeBox;
    private readonly TextBox _patternBox;
    private readonly Label _feedbackLabel;

    public PrivacyRulesForm(SqliteRecallStore store, Action onRulesChanged)
    {
        _store = store;
        _onRulesChanged = onRulesChanged;

        Text = "Privacy Auto-Pause Rules";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(680, 440);
        MinimumSize = new Size(560, 360);
        FormBorderStyle = FormBorderStyle.Sizable;
        ShowInTaskbar = false;
        BackColor = Color.FromArgb(24, 24, 27);
        ForeColor = Color.FromArgb(244, 244, 245);
        Font = new Font("Segoe UI", 9.5f);

        var headerLabel = new Label
        {
            Text = "Whenever a matching app, domain regex, or window title is active, recording automatically pauses (AUTO_PAUSED) and logs 0 rows.",
            Dock = DockStyle.Top,
            Height = 38,
            Padding = new Padding(12, 10, 12, 4),
            ForeColor = Color.FromArgb(161, 161, 170)
        };

        _rulesList = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            CheckBoxes = true,
            FullRowSelect = true,
            GridLines = false,
            BackColor = Color.FromArgb(32, 32, 36),
            ForeColor = Color.FromArgb(244, 244, 245),
            BorderStyle = BorderStyle.FixedSingle,
            HeaderStyle = ColumnHeaderStyle.Nonclickable
        };
        _rulesList.Columns.Add("Enabled", 75);
        _rulesList.Columns.Add("Type", 165);
        _rulesList.Columns.Add("Pattern", 390);
        _rulesList.ItemChecked += OnRuleItemChecked;

        var bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 104,
            Padding = new Padding(12, 8, 12, 10),
            BackColor = Color.FromArgb(28, 28, 32)
        };

        var addRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            ColumnCount = 4
        };
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168f));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92f));
        addRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92f));

        _ruleTypeBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(39, 39, 42),
            ForeColor = Color.FromArgb(244, 244, 245)
        };
        _ruleTypeBox.Items.AddRange(new object[]
        {
            PrivacyRuleTypes.DomainRegex,
            PrivacyRuleTypes.AppExe,
            PrivacyRuleTypes.WindowTitleRegex
        });
        _ruleTypeBox.SelectedIndex = 0;

        _patternBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = @"e.g. accounts\.google\.com or KeePass.exe",
            BackColor = Color.FromArgb(39, 39, 42),
            ForeColor = Color.FromArgb(244, 244, 245),
            Margin = new Padding(6, 2, 6, 2)
        };

        var addBtn = new Button
        {
            Text = "Add Rule",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.PrimaryButtonBack,
            ForeColor = UiTheme.PrimaryButtonFore,
            Font = new Font("Segoe UI Semibold", 9f),
            Margin = new Padding(0, 1, 6, 1)
        };
        addBtn.FlatAppearance.BorderSize = 0;
        addBtn.Click += (_, _) => AddRule();

        var removeBtn = new Button
        {
            Text = "Delete",
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 1, 0, 1)
        };
        removeBtn.FlatAppearance.BorderSize = 1;
        removeBtn.FlatAppearance.BorderColor = UiTheme.Border;
        removeBtn.Click += (_, _) => DeleteSelectedRules();

        addRow.Controls.Add(_ruleTypeBox, 0, 0);
        addRow.Controls.Add(_patternBox, 1, 0);
        addRow.Controls.Add(addBtn, 2, 0);
        addRow.Controls.Add(removeBtn, 3, 0);

        _feedbackLabel = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            ForeColor = UiTheme.TextSecondary,
            Text = string.Empty
        };

        bottomPanel.Controls.Add(addRow);
        bottomPanel.Controls.Add(_feedbackLabel);

        Controls.Add(_rulesList);
        Controls.Add(headerLabel);
        Controls.Add(bottomPanel);

        ReloadRules();
    }

    private bool _suppressItemCheck;

    private void ReloadRules()
    {
        _suppressItemCheck = true;
        _rulesList.BeginUpdate();
        try
        {
            _rulesList.Items.Clear();
            foreach (PrivacyRule rule in _store.ListPrivacyRules())
            {
                var item = new ListViewItem(new[] { string.Empty, rule.RuleType, rule.Pattern })
                {
                    Checked = rule.IsEnabled,
                    Tag = rule
                };
                _rulesList.Items.Add(item);
            }
        }
        finally
        {
            _rulesList.EndUpdate();
            _suppressItemCheck = false;
        }
    }

    private void OnRuleItemChecked(object? sender, ItemCheckedEventArgs e)
    {
        if (_suppressItemCheck || e.Item.Tag is not PrivacyRule rule)
        {
            return;
        }

        _store.SetPrivacyRuleEnabled(rule.Id, e.Item.Checked);
        _onRulesChanged();
        _feedbackLabel.Text = $"{(e.Item.Checked ? "Enabled" : "Disabled")}: {rule.Pattern}";
    }

    private void AddRule()
    {
        string ruleType = _ruleTypeBox.SelectedItem?.ToString() ?? PrivacyRuleTypes.DomainRegex;
        string pattern = _patternBox.Text.Trim();

        if (!PrivacyEngine.TryValidateRule(ruleType, pattern, out string? error))
        {
            _feedbackLabel.Text = error ?? "Invalid rule.";
            return;
        }

        try
        {
            PrivacyRule saved = _store.AddOrEnablePrivacyRule(ruleType, pattern);
            _patternBox.Clear();
            ReloadRules();
            _onRulesChanged();
            _feedbackLabel.Text = $"Saved rule: {saved.RuleType} -> {saved.Pattern}";
        }
        catch (Exception ex)
        {
            _feedbackLabel.Text = ex.Message;
        }
    }

    private void DeleteSelectedRules()
    {
        if (_rulesList.SelectedItems.Count == 0)
        {
            _feedbackLabel.Text = "Select a rule first to delete.";
            return;
        }

        int removed = 0;
        foreach (ListViewItem item in _rulesList.SelectedItems)
        {
            if (item.Tag is PrivacyRule rule && _store.DeletePrivacyRule(rule.Id))
            {
                removed++;
            }
        }

        if (removed > 0)
        {
            ReloadRules();
            _onRulesChanged();
            _feedbackLabel.Text = $"Deleted {removed} rule(s).";
        }
    }
}
