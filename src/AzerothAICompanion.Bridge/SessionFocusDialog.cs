using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class SessionFocusDialog : Form
{
    private readonly TextBox input = new() { Dock = DockStyle.Top, MaxLength = SessionActivity.MaximumLength };
    internal string FocusText => input.Text.Trim();

    internal SessionFocusDialog(string? current, string question = "")
    {
        Text = "Session focus";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        ClientSize = new(450, 190);
        Padding = new(16);
        var prompt = new Label { Text = question.Length > 0 ? question : "What would you like to focus on this session?",
            UseMnemonic = false, Dock = DockStyle.Top, Height = 58 };
        input.AccessibleName = prompt.Text;
        input.Text = question.Length > 0 ? "" : current ?? "";
        var apply = new Button { Text = "Update plan", AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        input.TextChanged += (_, _) => apply.Enabled = FocusText.Length > 0 && (question.Length > 0 || FocusText != current) && !FocusText.Any(char.IsControl);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 36 };
        buttons.Controls.AddRange([apply, cancel]);
        Controls.Add(new Label { Text = "Your saved goals and priorities stay the same.", Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft });
        Controls.Add(input);
        Controls.Add(prompt);
        Controls.Add(buttons);
        AcceptButton = apply;
        CancelButton = cancel;
        WowTheme.Apply(this);
        ActiveControl = input;
    }
}
