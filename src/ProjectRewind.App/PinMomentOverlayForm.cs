using System.Drawing;
using System.Text.RegularExpressions;

namespace ProjectRewind.App;

internal sealed class PinMomentOverlayForm : Form
{
    private static readonly Regex TagRegex = new(@"#([\p{L}\p{Nd}_-]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly TextBox _noteBox;
    private readonly Action<string, string?> _onConfirm;

    public PinMomentOverlayForm(string contextSummary, Action<string, string?> onConfirm)
    {
        _onConfirm = onConfirm;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Width = 540;
        Height = 138;
        BackColor = UiTheme.Surface;
        ForeColor = UiTheme.TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        Padding = new Padding(2);

        Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(
            area.Left + (area.Width - Width) / 2,
            area.Top + Math.Max(48, area.Height / 6));

        var inner = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Surface,
            Padding = new Padding(14, 10, 14, 10)
        };

        var titleRow = new Label
        {
            Text = $"PIN MOMENT  ·  {contextSummary}",
            Dock = DockStyle.Top,
            Height = 22,
            Font = new Font("Segoe UI Semibold", 9f),
            ForeColor = UiTheme.TextPrimary
        };

        _noteBox = new TextBox
        {
            Dock = DockStyle.Top,
            Height = 30,
            Font = new Font("Segoe UI", 10.5f),
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "Add a quick note + #tags (Enter to save, Esc to cancel)..."
        };

        var hintRow = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 32,
            Padding = new Padding(0, 6, 0, 0)
        };

        var hintLabel = new Label
        {
            Text = "Enter = Pin Moment   ·   Esc = Cancel",
            Dock = DockStyle.Left,
            AutoSize = true,
            ForeColor = UiTheme.TextMuted,
            Padding = new Padding(0, 4, 0, 0)
        };

        var saveBtn = new Button
        {
            Text = "Save Pin",
            Dock = DockStyle.Right,
            Width = 92,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.PrimaryButtonBack,
            ForeColor = UiTheme.PrimaryButtonFore,
            Font = new Font("Segoe UI Semibold", 9f)
        };
        saveBtn.FlatAppearance.BorderSize = 0;
        saveBtn.Click += (_, _) => ConfirmAndClose();

        var cancelBtn = new Button
        {
            Text = "Cancel",
            Dock = DockStyle.Right,
            Width = 76,
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.Elevated,
            ForeColor = UiTheme.TextPrimary,
            Margin = new Padding(0, 0, 6, 0)
        };
        cancelBtn.FlatAppearance.BorderSize = 1;
        cancelBtn.FlatAppearance.BorderColor = UiTheme.Border;
        cancelBtn.Click += (_, _) => Close();

        hintRow.Controls.Add(hintLabel);
        hintRow.Controls.Add(cancelBtn);
        hintRow.Controls.Add(saveBtn);

        inner.Controls.Add(hintRow);
        inner.Controls.Add(_noteBox);
        inner.Controls.Add(titleRow);
        Controls.Add(inner);

        Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.TextPrimary, 1.5f);
            e.Graphics.DrawRectangle(pen, 1, 1, Width - 2, Height - 2);
        };

        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                Close();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                ConfirmAndClose();
            }
        };

        Shown += (_, _) =>
        {
            Activate();
            _noteBox.Focus();
        };
    }

    internal static (string Note, string? Tags) ExtractNoteAndTags(string rawInput)
    {
        string trimmed = rawInput.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return ("Pinned Moment", null);
        }

        var tags = new List<string>();
        foreach (Match m in TagRegex.Matches(trimmed))
        {
            string tag = "#" + m.Groups[1].Value;
            if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(tag);
            }
        }

        string tagCsv = tags.Count > 0 ? string.Join(",", tags) : string.Empty;
        return (trimmed, string.IsNullOrEmpty(tagCsv) ? null : tagCsv);
    }

    private void ConfirmAndClose()
    {
        (string note, string? tags) = ExtractNoteAndTags(_noteBox.Text);
        Close();
        _onConfirm(note, tags);
    }
}
