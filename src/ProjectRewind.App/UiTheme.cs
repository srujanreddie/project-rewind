using System.Drawing;

namespace ProjectRewind.App;

internal static class UiTheme
{
    internal static readonly Color Canvas = Color.FromArgb(11, 11, 13);
    internal static readonly Color Surface = Color.FromArgb(20, 20, 24);
    internal static readonly Color Elevated = Color.FromArgb(28, 28, 34);
    internal static readonly Color Border = Color.FromArgb(46, 46, 54);

    internal static readonly Color TextPrimary = Color.FromArgb(245, 245, 247);
    internal static readonly Color TextSecondary = Color.FromArgb(196, 196, 204);
    internal static readonly Color TextMuted = Color.FromArgb(136, 136, 146);

    internal static readonly Color PrimaryButtonBack = Color.FromArgb(245, 245, 247);
    internal static readonly Color PrimaryButtonFore = Color.FromArgb(11, 11, 13);

    internal static readonly Color SecondaryButtonBack = Color.FromArgb(28, 28, 34);
    internal static readonly Color SecondaryButtonFore = Color.FromArgb(236, 236, 240);

    internal static Button CreateButton(string text, bool primary = false, int minHeight = 30)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, minHeight),
            Padding = new Padding(11, 4, 11, 4),
            Margin = new Padding(0, 0, 6, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? PrimaryButtonBack : SecondaryButtonBack,
            ForeColor = primary ? PrimaryButtonFore : SecondaryButtonFore,
            Font = new Font("Segoe UI Semibold", 9f),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = primary ? PrimaryButtonBack : Border;
        btn.FlatAppearance.MouseOverBackColor = primary
            ? Color.FromArgb(222, 222, 228)
            : Color.FromArgb(40, 40, 48);
        return btn;
    }
}
