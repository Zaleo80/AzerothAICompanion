using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;
internal sealed class SettingsDialog : Form
{
    internal event EventHandler? PreferredHeightChanged;
    internal int PreferredHeight { get; private set; }
    public BridgeSettings Settings { get; private set; }
    private readonly SubscriptionSignIn authentication;
    internal event Action? AccountSignedIn;
    private readonly CancellationTokenSource lifetime = new();
    private bool resourcesDisposed;
    public SettingsDialog(BridgeSettings settings, ICodexRpc? sharedRpc = null, Action<Uri>? openBrowser = null)
    {
        settings = settings.WithCompanionEnabled();
        Settings = settings;
        authentication = new(settings, browse: openBrowser, sharedRpc: sharedRpc);
        Text = "AzerothAICompanion — ChatGPT settings";
        ClientSize = new Size(730, 500);
        StartPosition = FormStartPosition.CenterParent;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(18), AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(layout);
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
        void FitContent()
        {
            PreferredHeight = layout.GetPreferredSize(new Size(ClientSize.Width, 0)).Height + LogicalToDeviceUnits(12);
            if (TopLevel)
                Height = Math.Min(Screen.FromControl(this).WorkingArea.Height, PreferredHeight + Height - ClientSize.Height);
            PreferredHeightChanged?.Invoke(this, EventArgs.Empty);
        }
        var save = new Button { Text = "Save settings", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        actions.Controls.Add(save); actions.Controls.Add(cancel);
        layout.Controls.Add(actions); layout.SetColumnSpan(actions, 2);
        AcceptButton = save; CancelButton = cancel;
        save.Click += (_, _) =>
        {
            try
            {
                var result = settings with {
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
            accountButtons.Enabled = false;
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
            finally { if (!IsDisposed) { accountButtons.Enabled = true; } }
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
