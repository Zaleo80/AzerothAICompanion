namespace AzerothAICompanion.Bridge;

internal static class EmbeddedDialogs
{
    internal static IEnumerable<Form> Dialogs(this Form shell) =>
        shell.Controls.OfType<DialogCard>().Select(card => card.Content);

    internal static bool HasModalPage(this Form shell) =>
        shell.Controls.OfType<DialogCard>().Any(card => card.IsModal);

    internal static Task<DialogResult> ShowInsideAsync(this Form dialog, Control? owner, bool modal = true)
    {
        if (owner?.TopLevelControl is not Form shell || shell.IsDisposed || shell.Disposing)
            return Task.FromResult(DialogResult.Cancel);
        if (dialog.Parent?.Parent is DialogCard existing)
        {
            existing.BringToFront();
            dialog.Focus();
            return existing.Result;
        }
        if (!modal && shell.Controls.OfType<DialogCard>().FirstOrDefault(c => c.IsModal) is { } current)
            return QueueAfterAsync(current, dialog, shell);
        var card = new DialogCard(shell, dialog, modal);
        card.Open();
        return card.Result;
    }

    private static async Task<DialogResult> QueueAfterAsync(DialogCard current, Form dialog, Form shell)
    {
        await current.Result;
        return dialog.IsDisposed ? DialogResult.Cancel : await dialog.ShowInsideAsync(shell, modal: false);
    }

    // WinForms only completes DialogResult automatically in a native modal loop.
    internal static void AcceptInside(this Form dialog)
    {
        dialog.DialogResult = DialogResult.OK;
        if (!dialog.TopLevel) dialog.Hide();
    }

    internal static async Task<DialogResult> NotifyAsync(Control? owner, string message,
        string title = "AzerothAICompanion", MessageBoxButtons buttons = MessageBoxButtons.OK)
    {
        using var dialog = new Form { Text = title, ClientSize = new(510, 212), Padding = new(18) };
        var body = new RichTextBox { Text = message, ReadOnly = true, Dock = DockStyle.Fill,
            DetectUrls = false, Font = new("Segoe UI", 11), TabStop = false };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, FlowDirection = FlowDirection.RightToLeft };
        var confirm = buttons == MessageBoxButtons.YesNo;
        var ok = new QuestSetupButton { Text = confirm ? "Yes" : "OK", AutoSize = true,
            DialogResult = confirm ? DialogResult.Yes : DialogResult.OK };
        actions.Controls.Add(ok);
        if (confirm)
        {
            var no = new QuestSetupButton { Text = "No", AutoSize = true, DialogResult = DialogResult.No };
            actions.Controls.Add(no);
            dialog.CancelButton = no;

        }
        else dialog.AcceptButton = ok;
        dialog.Controls.Add(body);
        dialog.Controls.Add(actions);
        WowTheme.Apply(dialog);
        if (confirm) dialog.ActiveControl = (Control)dialog.CancelButton!;
        if (!confirm) ok.BackColor = WowTheme.Gold;
        return await dialog.ShowInsideAsync(owner);
    }
}

internal sealed class DialogCard : Panel
{
    private readonly TaskCompletionSource<DialogResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Form shell;
    private readonly Panel viewport = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly List<Control> blocked = [];
    private Control? blockedWorkspace;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool EnableWindow(nint window, bool enabled);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern bool IsWindowEnabled(nint window);

    private static void BlockWorkspace(object? sender, EventArgs e)
    {
        if (sender is Control { IsHandleCreated: true } workspace) EnableWindow(workspace.Handle, false);
    }
    private readonly Control? previous;
    private Size preferred;
    private readonly Label title;
    private Point? drag;
    private bool moved;
    internal Form Content { get; }
    internal bool IsModal { get; }
    internal Task<DialogResult> Result => completion.Task;

    internal DialogCard(Form shell, Form dialog, bool modal)
    {
        this.shell = shell;
        Content = dialog;
        IsModal = modal;
        previous = shell.ActiveControl;
        var size = dialog.ClientSize;
        dialog.ShowInTaskbar = false;
        dialog.TopLevel = false;
        dialog.FormBorderStyle = FormBorderStyle.None;
        // A form can retain its desktop offset when reparented into the scrollable viewport.
        dialog.Location = Point.Empty;
        dialog.ClientSize = size;
        dialog.DialogResult = DialogResult.None;
        Name = "DialogCard";
        BackColor = WowTheme.Gold;
        Padding = new(2);
        var bar = new Panel { Dock = DockStyle.Top, Height = shell.LogicalToDeviceUnits(34), Padding = new(4) };
        bar.Paint += (_, e) => WowWindowFrame.FillMetal(e.Graphics, bar.ClientRectangle);
        title = new Label { Dock = DockStyle.Fill, BackColor = Color.Transparent, ForeColor = WowTheme.Gold,
            TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true, UseMnemonic = false,
            Font = QuestTypography.Body(12, FontStyle.Bold), Padding = new(bar.Height, 0, 0, 0) };
        var close = new WowCloseButton { Dock = DockStyle.Right, Name = "DismissDialog", Width = bar.Height - 8,
            AccessibleName = "Close dialog", AccessibleDescription = "Return to the previous view." };
        close.Click += (_, _) => dialog.Close();
        title.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) drag = e.Location; };
        title.MouseMove += (_, e) =>
        {
            if (drag is not { } origin || e.Button != MouseButtons.Left) return;
            moved = true;
            Location = Clamp(new(Left + e.X - origin.X, Top + e.Y - origin.Y));
        };
        title.MouseUp += (_, _) => drag = null;
        bar.Controls.Add(title);
        bar.Controls.Add(close);
        viewport.BackColor = WowTheme.Surface;
        viewport.Controls.Add(dialog);
        Controls.Add(viewport);
        Controls.Add(bar);
        preferred = new(dialog.Width + Padding.Horizontal, dialog.Height + bar.Height + Padding.Vertical);
        if (dialog is SettingsDialog settings)
            settings.PreferredHeightChanged += (_, _) =>
            {
                preferred.Height = settings.PreferredHeight + bar.Height + Padding.Vertical;
                Arrange(null, EventArgs.Empty);
            };
        UpdateTitle(null, EventArgs.Empty);
    }

    internal void Open()
    {
        if (IsModal)
        {
            // Disabling a WinForms container propagates WM_ENABLE to every RichEdit, replacing
            // parchment and chat backgrounds with system colors. Block input at the workspace
            // HWND only. The outermost modal owns the block across nested dialogs.
            if (!shell.HasModalPage())
            {
                blockedWorkspace = shell.Controls.Cast<Control>().FirstOrDefault(c =>
                    c is AdviceView or SplitContainer && c.Enabled && c.IsHandleCreated && IsWindowEnabled(c.Handle));
                if (blockedWorkspace is not null)
                {
                    blockedWorkspace.HandleCreated += BlockWorkspace;
                    BlockWorkspace(blockedWorkspace, EventArgs.Empty);
                }
            }
            blocked.AddRange(shell.Controls.Cast<Control>().Where(c =>
                c.Enabled && c is not (DialogShade or AdviceView or SplitContainer)));
            foreach (var control in blocked) control.Enabled = false;
        }
        shell.Controls.Add(this);
        BringToFront();
        DialogShade.RefreshFor(shell);
        shell.ClientSizeChanged += Arrange;
        Arrange(null, EventArgs.Empty);
        Content.TextChanged += UpdateTitle;
        Content.VisibleChanged += VisibilityChanged;
        Content.FormClosed += Closed;
        Content.Disposed += Closed;
        WatchButtons(Content, true);
        Content.Show();
        Content.ActiveControl?.Focus();
        if (!Content.ContainsFocus) Content.SelectNextControl(null, true, true, true, true);
    }

    private void UpdateTitle(object? sender, EventArgs e) =>
        title.Text = Content.Text.Replace("AzerothAICompanion — ", "");

    private Point Clamp(Point point) => new(Math.Clamp(point.X, 0, Math.Max(0, shell.ClientSize.Width - Width)),
        Math.Clamp(point.Y, 0, Math.Max(0, shell.ClientSize.Height - Height)));

    private void Arrange(object? sender, EventArgs e)
    {
        if (shell.WindowState == FormWindowState.Minimized) return;
        var area = shell.ClientSize;
        Size = new(Math.Min(preferred.Width, area.Width), Math.Min(preferred.Height, area.Height));
        Location = Clamp(moved ? Location : new((area.Width - Width) / 2, (area.Height - Height) / 2));
        Content.Size = new(Math.Max(Content.MinimumSize.Width, viewport.ClientSize.Width),
            Math.Max(Content.MinimumSize.Height, viewport.ClientSize.Height));
    }

    private void WatchButtons(Control parent, bool attach)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is Button button && button.DialogResult != DialogResult.None)
            {
                if (attach) button.Click += ResultClicked;
                else button.Click -= ResultClicked;
            }
            if (child.HasChildren) WatchButtons(child, attach);
        }
    }

    private void ResultClicked(object? sender, EventArgs e)
    {
        if (Content.DialogResult != DialogResult.None && !Content.IsDisposed) Content.Hide();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        Content.Close();
        return true;
    }

    private void VisibilityChanged(object? sender, EventArgs e)
    {
        if (!Content.Visible && shell.Visible) Closed(sender, e);
    }

    private void Closed(object? sender, EventArgs e)
    {
        if (completion.Task.IsCompleted) return;
        var result = Content.DialogResult;
        Content.VisibleChanged -= VisibilityChanged;
        Content.FormClosed -= Closed;
        Content.Disposed -= Closed;
        Content.TextChanged -= UpdateTitle;
        shell.ClientSizeChanged -= Arrange;
        if (!Content.IsDisposed) WatchButtons(Content, false);
        if (!shell.Disposing && !shell.IsDisposed && !Disposing)
        {
            viewport.Controls.Remove(Content);
            shell.Controls.Remove(this);
            DialogShade.RefreshFor(shell);
            Dispose();
            if (blockedWorkspace is not null)
            {
                blockedWorkspace.HandleCreated -= BlockWorkspace;
                if (blockedWorkspace.IsHandleCreated && blockedWorkspace.Enabled)
                    EnableWindow(blockedWorkspace.Handle, true);
            }
            foreach (var control in blocked.Where(c => !c.IsDisposed)) control.Enabled = true;
            if (previous?.CanFocus == true) previous.Focus();
        }
        completion.TrySetResult(result == DialogResult.None ? DialogResult.Cancel : result);
    }
}
