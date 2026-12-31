namespace AzerothAICompanion.Bridge;

internal sealed class WowSettingsDialog : Form
{
    internal BridgeSettings Settings { get; private set; }
    internal bool StartGuide { get; private set; }

    internal WowSettingsDialog(BridgeSettings settings, IEnumerable<string>? discovered = null)
    {
        Settings = settings;
        Text = "WoW settings";
        ClientSize = new(720, 410);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new(14), AutoScroll = true };
        layout.ColumnStyles.Add(new(SizeType.Absolute, 115));
        layout.ColumnStyles.Add(new(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new(SizeType.AutoSize));
        Controls.Add(layout);
        var folders = BundledAssets.GameChoices(settings, discovered ?? BundledAssets.FindGames()).ToArray();
        var rows = new List<(string Product, RadioButton Active, TextBox Folder, TextBox Export)>();
        var current = BundledAssets.Product(settings.GameDirectory);
        Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };
        var intro = Caption("Choose the default game. The companion follows the visible game when its addon is installed.");
        layout.Controls.Add(intro);
        layout.SetColumnSpan(intro, 3);
        foreach (var product in new[] { "Forever", "Retail" })
        {
            var path = folders.FirstOrDefault(p => BundledAssets.Product(p) == product) ?? "";
            var saved = current == product ? settings.SavedVariablesPath :
                string.Equals(path, Path.TrimEndingDirectorySeparator(settings.GameFolders.GetValueOrDefault(product) ?? ""), StringComparison.OrdinalIgnoreCase)
                    ? settings.AccountFiles.GetValueOrDefault(product) ?? "" : "";
            var active = new RadioButton { Name = product + "Active", Text = product, AutoSize = true,
                Checked = current == product, Anchor = AnchorStyles.Left };
            var status = Caption("");
            var install = new Button { Name = product + "Install", Text = "Install / update addon", AutoSize = true };
            var folder = new TextBox { Name = product + "Folder", Text = path, Dock = DockStyle.Fill,
                PlaceholderText = "Choose the _" + product.ToLowerInvariant() + "_ folder" };
            var browse = new Button { Text = "Choose folder…", AutoSize = true };
            var export = new TextBox { Name = product + "Export", Text = saved, Dock = DockStyle.Fill,
                PlaceholderText = "Detect automatically" };
            var account = new Button { Text = "Choose context file…", AutoSize = true };
            rows.Add((product, active, folder, export));
            layout.Controls.AddRange([active, status, install, Caption("Game folder"), folder, browse,
                Caption("Saved context"), export, account]);

            bool Valid() => BundledAssets.Product(folder.Text.Trim()) == product;
            void RefreshFolder()
            {
                active.Enabled = install.Enabled = account.Enabled = export.Enabled = Valid();
                status.Text = !install.Enabled ? (folder.TextLength == 0 ? "Not detected" : "Choose a valid " + product + " folder.")
                    : BundledAssets.HasAddon(folder.Text.Trim()) ? "Addon installed" : "Addon missing";
            }
            RefreshFolder();
            folder.TextChanged += (_, _) =>
            {
                export.Text = folder.Text.Trim().Equals(path, StringComparison.OrdinalIgnoreCase) ? saved : "";
                RefreshFolder();
                if (active.Enabled && !rows.Any(r => r.Active.Checked)) active.Checked = true;
            };
            browse.Click += async (_, _) =>
            {
                using var picker = new GamePathDialog(folder.Text);
                if (await picker.ShowInsideAsync(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
            };
            account.Click += async (_, _) =>
            {
                using var picker = new GamePathDialog(File.Exists(export.Text) ? export.Text : folder.Text, export: true);
                if (await picker.ShowInsideAsync(this) == DialogResult.OK) export.Text = picker.SelectedPath;
            };
            install.Click += async (_, _) =>
            {
                var target = folder.Text.Trim();
                if (await EmbeddedDialogs.NotifyAsync(this, $"Install or update the {product} Collector in {target}?\n\nNew characters use local export and a visible strip at 2 FPS. Existing files will be backed up.",
                    "Install addon", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                try
                {
                    if (BundledAssets.Product(target) != product) throw new InvalidOperationException("Check the selected game folder.");
                    BundledAssets.InstallAddon(target, settings.StateDirectory);
                    status.Text = "Addon installed. Start or restart WoW.";
                }
                catch (Exception error) { await EmbeddedDialogs.NotifyAsync(this, error.Message, Text); }
            };
        }
        if (current is null && rows.FirstOrDefault(r => r.Active.Enabled).Active is { } first) first.Checked = true;
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var save = new Button { Text = "Save settings", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var guide = new Button { Text = "Guided setup", AutoSize = true };
        actions.Controls.AddRange([save, cancel, guide]);
        layout.Controls.Add(actions);
        layout.SetColumnSpan(actions, 3);
        AcceptButton = save;
        CancelButton = cancel;
        void Save(bool startGuide)
        {
            try
            {
                var result = settings;
                foreach (var row in rows.OrderBy(r => r.Active.Checked))
                {
                    var path = row.Folder.Text.Trim();
                    if (path.Length == 0 && !row.Folder.Modified) continue;
                    if (BundledAssets.Product(path) != row.Product)
                        throw new InvalidOperationException("Choose a valid " + row.Product + " folder.");
                    var file = row.Export.Text.Trim();
                    var accounts = Path.GetFullPath(Path.Combine(path, "WTF", "Account")) + Path.DirectorySeparatorChar;
                    if (file.Length > 0 && (!Path.IsPathFullyQualified(file) ||
                        !Path.GetFullPath(file).StartsWith(accounts, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("Choose a context file for " + row.Product + ".");
                    result = result.WithGame(path, file);
                    result.Validate();
                }
                Settings = result;
                StartGuide = startGuide;
                this.AcceptInside();
            }
            catch (Exception error) { _ = EmbeddedDialogs.NotifyAsync(this, error.Message, Text); }
        }
        save.Click += (_, _) => Save(false);
        guide.Click += (_, _) => Save(true);
        WowTheme.Apply(this);
    }
}
