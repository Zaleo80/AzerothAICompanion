namespace AzerothAICompanion.Bridge;

internal sealed class AdvancedCharacterSettingsDialog : Form
{
    internal string? SelectedAction { get; private set; }
    internal AdvancedCharacterSettingsDialog(IReadOnlyList<string> actions)
    {
        Text = "Advanced character settings"; Name = "AdvancedCharacterSettings";
        StartPosition = FormStartPosition.CenterParent; ClientSize = new(420, Math.Max(290, 92 + actions.Count * 44)); MinimumSize = new(380, 300);
        MaximizeBox = false; MinimizeBox = false; Font = new("Segoe UI", 10);
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new(24) };
        foreach (var action in actions)
        {
            var button = new Button { Text = action, Width = 340, Height = 38 };
            button.Click += (_, _) => { SelectedAction = action; DialogResult = DialogResult.OK; Close(); };
            layout.Controls.Add(button);
        }
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel };
        layout.Controls.Add(close); Controls.Add(layout); CancelButton = close; WowTheme.Apply(this);
    }
}
