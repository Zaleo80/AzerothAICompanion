namespace AzerothAICompanion.Bridge;

internal sealed class SoftwareUpdateForm : Form
{
    internal SoftwareUpdateForm(SoftwareRelease release, BundledAssets.Installation[] games,
        Func<IProgress<int>, CancellationToken, Task> prepare)
    {
        Text = "AzerothAICompanion update";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        var targets = string.Join(Environment.NewLine, games.Select(g => $"{g.Product} — {g.Root}"));
        var summary = new Label { AutoSize = true, MaximumSize = new(490, 0), UseMnemonic = false,
            Text = $"Update {SoftwareRelease.Current} to {release.Version} from GitHub ({release.Size / 1048576d:N0} MB)?\n\n" +
            (games.Length == 0 ? "The companion will restart automatically." :
                "Also update installed Collectors where files differ, then restart the companion.\n" + targets +
                "\n\nIf WoW is open, reload its UI after the update.") };
        var bar = new ProgressBar { Width = 490, Height = 18 };
        var later = new Button { Text = "Later", Size = new(104, 34) };
        var update = new Button { Text = "Update and restart", Size = new(186, 34) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Width = 490, Height = 44 };
        buttons.Controls.AddRange([update, later]);
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoSize = true, Padding = new(16), AutoSizeMode = AutoSizeMode.GrowAndShrink };
        layout.Controls.AddRange([summary, bar, buttons]);
        Controls.Add(layout);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AcceptButton = update;
        CancelButton = later;
        CancellationTokenSource? active = null;
        FormClosing += (_, e) => { if (active != null) { e.Cancel = true; active.Cancel(); } };
        later.Click += (_, _) => Close();
        update.Click += async (_, _) =>
        {
            if (active != null) return;
            update.Enabled = false;
            later.Text = "Cancel";
            active = new(TimeSpan.FromMinutes(15));
            summary.Text = $"Downloading {release.Version} from GitHub…";
            try
            {
                await prepare(new Progress<int>(p =>
                {
                    if (active == null) return;
                    bar.Value = p;
                    if (p == 100) summary.Text = "Verifying the download and testing startup…";
                }), active.Token);
                DialogResult = DialogResult.OK;
            }
            catch (OperationCanceledException) { DialogResult = DialogResult.Cancel; }
            catch (Exception error)
            {
                MessageBox.Show(this, error.Message + "\nThe current version will open.", "Update failed");
                DialogResult = DialogResult.Cancel;
            }
            finally { active.Dispose(); active = null; }
            Close();
        };
        WowTheme.Apply(this);
    }
}
