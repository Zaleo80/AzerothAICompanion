using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;
internal sealed class SettingsDialog : Form
{
    internal event EventHandler? PreferredHeightChanged;
    internal int PreferredHeight { get; private set; }
    public BridgeSettings Settings { get; private set; }
    private readonly SubscriptionSignIn authentication;
    internal event Action? AccountSignedIn;
    internal bool StartGuide { get; private set; }
    private readonly CancellationTokenSource lifetime = new();
    private bool resourcesDisposed;
    public SettingsDialog(BridgeSettings settings, ICodexRpc? sharedRpc = null, Action<Uri>? openBrowser = null)
    {
        settings = settings.WithCompanionEnabled();
        Settings = settings;
        authentication = new(settings, browse: openBrowser, sharedRpc: sharedRpc);
        Text = "AzerothAICompanion — Connect game and ChatGPT";
        ClientSize = new Size(730, 500);
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(18), AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        var advanced = new TableLayoutPanel { Name = "ConnectionOverrides", ColumnCount = 2,
            Dock = DockStyle.Top, AutoSize = true, Visible = false };
        advanced.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
        advanced.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        TextBox Field(string label, string value)
        {
            advanced.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            var box = new TextBox { Text = value, Dock = DockStyle.Fill, Margin = new Padding(3, 7, 3, 7) };
            advanced.Controls.Add(box); return box;
        }
        var gameStatus = new Label { Name = "GameDetection", AutoSize = true, MaximumSize = new Size(500, 0) };
        layout.Controls.Add(new Label { Text = "World of Warcraft", AutoSize = true }); layout.Controls.Add(gameStatus);
        var game = Field("Active WoW folder", settings.GameDirectory);
        var browse = new Button { Text = "Choose WoW folder…", AutoSize = true };
        var install = new Button { Text = "Install / update addon", AutoSize = true };
        var addonButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        addonButtons.Controls.Add(install);
        layout.Controls.Add(new Label()); layout.Controls.Add(addonButtons);
        advanced.Controls.Add(new Label()); advanced.Controls.Add(browse);
        var export = Field("Saved game context", settings.SavedVariablesPath);
        var chooseExport = new Button { Text = "Choose context file…", AutoSize = true };
        advanced.Controls.Add(new Label()); advanced.Controls.Add(chooseExport);
        export.PlaceholderText = "Automatically find the first saved character";
        var folders = new[] { settings.GameDirectory }.Concat(settings.GameFolders.Values)
            .Concat(BundledAssets.FindGames()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var product in new[] { "Forever", "Retail" })
        {
            var folder = folders.FirstOrDefault(path => BundledAssets.Product(path) == product);
            if (folder is null) continue;
            var select = new Button { Text = product, AutoSize = true, AccessibleDescription = folder };
            select.Click += (_, _) =>
            {
                if (game.Text == folder) return;
                game.Text = folder;
                export.Text = folder == settings.GameDirectory ? settings.SavedVariablesPath
                    : settings.AccountFiles.GetValueOrDefault(product) ?? BundledAssets.FindExports(folder).FirstOrDefault() ?? "";
            };
            addonButtons.Controls.Add(select);
        }
        var account = new Label { Text = "Sign in with your ChatGPT subscription to analyse your goals and get advice.", AutoSize = true, MaximumSize = new Size(460, 0) };
        layout.Controls.Add(new Label { Text = "ChatGPT", AutoSize = true }); layout.Controls.Add(account);
        var signin = new Button { Text = "Sign in with ChatGPT", AutoSize = true };
        var check = new Button { Text = "Check account", AutoSize = true };
        var switchAccount = new Button { Text = "Switch account", AutoSize = true };
        var accountButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        accountButtons.Controls.AddRange([signin, check, switchAccount]);
        layout.Controls.Add(new Label()); layout.Controls.Add(accountButtons);
        ComboBox ModelPicker(string label)
        {
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Enabled = false };
            layout.Controls.Add(box);
            return box;
        }
        var model = ModelPicker("Advice / Chat model");
        var adviceEffort = ModelPicker("Advice / Chat effort");
        var navigationModel = ModelPicker("Navigation model");
        var navigationEffort = ModelPicker("Navigation effort");
        SubscriptionModels? catalog = null;
        void BindEffort(ComboBox picker, ComboBox effort, string saved)
        {
            effort.Name = picker == model ? "AdviceEffort" : "NavigationEffort";
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (picker.SelectedIndex < 0 || catalog is null) return;
                var preference = Choice(effort, saved);
                effort.Items.Clear();
                effort.Items.Add("Auto");
                foreach (var level in catalog.EffortOptions(Choice(picker, SubscriptionModels.Automatic)))
                    effort.Items.Add(level);
                effort.SelectedIndex = Math.Max(0, effort.Items.IndexOf(preference));
                effort.Enabled = effort.Items.Count > 1;
            };
        }
        BindEffort(model, adviceEffort, settings.AdviceEffort);
        BindEffort(navigationModel, navigationEffort, settings.NavigationEffort);
        static string Choice(ComboBox box, string saved) => box.SelectedIndex switch
        {
            -1 => saved, 0 => SubscriptionModels.Automatic, _ => (string)box.SelectedItem!
        };
        static void Populate(ComboBox box, SubscriptionModels models, string preference, bool mixed = false)
        {
            box.Items.Add(mixed && models.Routine != models.Names[0]
                ? "Automatic (balanced by task)" : "Automatic (" + models.Names[0] + ")");
            foreach (var name in models.Names) box.Items.Add(name);
            box.SelectedIndex = Math.Max(0, box.Items.IndexOf(preference));
            box.Enabled = true;
        }
        layout.Controls.Add(new Label { Text = "First character", AutoSize = true });
        layout.Controls.Add(new Label { Text = FirstCharacterTips.Reminder + " For additional characters use Character → Add new character.",
            AutoSize = true, MaximumSize = new Size(450, 0), Margin = new Padding(3, 8, 3, 8) });
        var toggle = new Button { Name = "AdvancedConnection", Text = "Advanced settings", AutoSize = true };
        layout.Controls.Add(new Label()); layout.Controls.Add(toggle);
        layout.Controls.Add(advanced); layout.SetColumnSpan(advanced, 2);
        var expanded = false;
        void Expand(bool value)
        {
            expanded = value;
            advanced.Visible = value;
            toggle.Text = value ? "Hide advanced settings" : "Advanced settings";
            FitContent();
        }
        void FitContent()
        {
            PreferredHeight = layout.GetPreferredSize(new Size(ClientSize.Width, 0)).Height + LogicalToDeviceUnits(12);
            if (TopLevel)
                Height = Math.Min(Screen.FromControl(this).WorkingArea.Height, PreferredHeight + Height - ClientSize.Height);
            PreferredHeightChanged?.Invoke(this, EventArgs.Empty);
        }
        toggle.Click += (_, _) => Expand(!expanded);
        void RefreshGame()
        {
            var directory = game.Text.Trim();
            install.Enabled = BundledAssets.Supported(directory);
            gameStatus.Text = !install.Enabled ? "Choose your _forever_ or _retail_ folder below."
                : BundledAssets.HasAddon(directory)
                ? BundledAssets.Product(directory) + " · Addon installed."
                : BundledAssets.Product(directory) + " found. Install the addon before starting WoW.";
        }
        game.TextChanged += (_, _) => { RefreshGame(); export.Clear(); };
        RefreshGame();
        if (!install.Enabled) Expand(true);
        var save = new Button { Text = "Save settings", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var guide = new Button { Text = "Guided setup", AutoSize = true };
        guide.Click += (_, _) => { StartGuide = true; save.PerformClick(); if (DialogResult != DialogResult.OK) StartGuide = false; };
        actions.Controls.Add(save); actions.Controls.Add(cancel); actions.Controls.Add(guide);
        layout.Controls.Add(actions); layout.SetColumnSpan(actions, 2);
        AcceptButton = save; CancelButton = cancel;
        browse.Click += async (_, _) =>
        {
            using var dialog = new GamePathDialog(game.Text);
            if (await dialog.ShowInsideAsync(this) != DialogResult.OK) return;
            game.Text = dialog.SelectedPath;
            export.Text = BundledAssets.FindExports(game.Text).FirstOrDefault() ?? "";
        };
        chooseExport.Click += async (_, _) =>
        {
            using var dialog = new GamePathDialog(File.Exists(export.Text) ? export.Text : game.Text, export: true);
            if (await dialog.ShowInsideAsync(this) == DialogResult.OK) export.Text = dialog.SelectedPath;
        };
        install.Click += async (_, _) =>
        {
            if (await EmbeddedDialogs.NotifyAsync(this, "Install the collector in " + game.Text.Trim() +
                "?\n\nNew characters start with local export and a visible strip at 2 FPS. Existing addon files will be backed up.",
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try
            {
                BundledAssets.InstallAddon(game.Text.Trim(), settings.StateDirectory);
                gameStatus.Text = "Addon installed. Start or restart WoW to load it.";
            }
            catch (Exception error) { _ = EmbeddedDialogs.NotifyAsync(this, error.Message, Text); }
        };
        save.Click += (_, _) =>
        {
            try
            {
                var result = settings.WithGame(game.Text.Trim(), export.Text.Trim()) with {
                    AdviceEffort = Choice(adviceEffort, settings.AdviceEffort),
                    NavigationEffort = Choice(navigationEffort, settings.NavigationEffort),
                    Model = Choice(model, settings.Model), NavigationModel = Choice(navigationModel, settings.NavigationModel) };
                result.Validate();
                Settings = result; this.AcceptInside();
            }
            catch (Exception error) { _ = EmbeddedDialogs.NotifyAsync(this, error.Message, Text); }
        };
        async Task HandleAccountAsync(AccountAction action)
        {
            var advice = Choice(model, settings.Model);
            var navigation = Choice(navigationModel, settings.NavigationModel);
            adviceEffort.Enabled = navigationEffort.Enabled = false;
            model.Enabled = navigationModel.Enabled = false;
            model.Items.Clear();
            navigationModel.Items.Clear();
            accountButtons.Enabled = false; guide.Enabled = false;
            try
            {
                if (!await authentication.ConnectAsync(action, text => account.Text = text, lifetime.Token)) return;
                if (action != AccountAction.Check) AccountSignedIn?.Invoke();
                var models = await authentication.ReadModelsAsync(lifetime.Token);
                if (IsDisposed) return;
                catalog = models;
                Populate(model, models, advice, mixed: true);
                Populate(navigationModel, models, navigation);
                account.Text += " Web search enabled.";
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (ProviderRejectedException error) { if (!IsDisposed) account.Text += " " + error.Message; }
            catch (Exception) { if (!IsDisposed) account.Text = "Account check failed. Reopen Settings and retry sign-in."; }
            finally { if (!IsDisposed) { accountButtons.Enabled = true; guide.Enabled = true; } }
        }
        Shown += async (_, _) => await HandleAccountAsync(AccountAction.Check);
        signin.Click += async (_, _) => await HandleAccountAsync(AccountAction.SignIn);
        check.Click += async (_, _) => await HandleAccountAsync(AccountAction.Check);
        switchAccount.Click += async (_, _) => await HandleAccountAsync(AccountAction.Switch);
        WowTheme.Apply(this);
        account.TextChanged += (_, _) => FitContent();
        Shown += (_, _) => FitContent();
        FitContent();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            lifetime.Cancel(); authentication.Dispose(); lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
