using System.Diagnostics;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class InstallationWizard : Form
{
    private enum Stage { Welcome, Account, Addon, Launch, Waiting }
    private Stage stage;
    private readonly SubscriptionSignIn signIn;
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer poll = new() { Interval = 500 };
    private readonly Label heading = new() { Name = "SetupHeading", AutoSize = true, Font = QuestTypography.Heading(19) };
    private readonly Label body = new() { Name = "SetupInstructions", AutoSize = true, MaximumSize = new(580, 0), Margin = new(4, 15, 4, 12) };
    private readonly Label status = new() { Name = "SetupStatus", AutoSize = true, MaximumSize = new(580, 0), Margin = new(4, 12, 4, 8), UseMnemonic = false };
    private readonly Label command = new() { Name = "SetupReload", Text = "/acc update or /accupdate", AutoSize = true, Font = new("Consolas", 21, FontStyle.Bold) };
    private readonly QuestSetupButton next = new() { Name = "SetupNext", AutoSize = true, Padding = new(12, 5, 12, 5) };
    private readonly QuestSetupButton alternate = new() { Name = "SetupAlternate", AutoSize = true, Padding = new(6, 5, 6, 5) };
    private readonly QuestSetupButton back = new() { Name = "SetupBack", Text = "Back", AutoSize = true, Padding = new(6, 5, 6, 5) };
    private readonly QuestSetupButton later = new() { Name = "SetupLater", Text = "Set up later", DialogResult = DialogResult.Cancel, AutoSize = true, Padding = new(6, 5, 6, 5) };
    private readonly QuestSetupProgress trail = new() { Dock = DockStyle.Top, Height = 68, Margin = new(0, 0, 0, 12) };
    private readonly Func<string?> imported;
    private readonly Action<BridgeSettings> save;
    private readonly Action launch;
    private BridgeSettings settings;
    private bool signedIn;
    private readonly Dictionary<string, string> selected = new();
    private readonly HashSet<string> excluded = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> installed = new(StringComparer.OrdinalIgnoreCase);
    private string SelectedFolders => string.Join("\r\n", selected.Values);
    private readonly FlowLayoutPanel editions = new() { AutoSize = true, WrapContents = false, BackColor = Color.Transparent };
    private readonly IEnumerable<string> discovered;
    private string accountSummary = "";
    internal string? CharacterId { get; private set; }

    internal InstallationWizard(BridgeSettings initial, Action<BridgeSettings> save, Func<string?> imported,
        Func<ICodexRpc>? authentication = null, Action<Uri>? browser = null, Action? launch = null, ICodexRpc? sharedRpc = null,
        IEnumerable<string>? games = null)
    {
        settings = initial;
        discovered = games ?? BundledAssets.FindGames();
        this.save = save;
        this.imported = imported;
        this.launch = launch ?? OpenBattleNet;
        signIn = new(initial, authentication, browser, sharedRpc);
        Name = "InstallationWizard";
        Text = "AzerothAICompanion — Getting started";
        Font = new("Segoe UI", 11);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new(720, 560);
        MinimumSize = new(675, 500);
        MaximizeBox = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new(20, 14, 20, 16) };
        layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100));
        layout.RowStyles.Add(new(SizeType.AutoSize));
        var paper = new QuestBriefingPage { Dock = DockStyle.Fill, Padding = new(28, 22, 28, 18), Margin = new(0, 0, 0, 14) };
        var page = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        page.Controls.AddRange([heading, body, editions, command, status]);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        actions.Controls.AddRange([next, alternate, back, later]);
        paper.Controls.Add(page);
        layout.Controls.Add(trail); layout.Controls.Add(paper); layout.Controls.Add(actions);
        Controls.Add(layout);
        WowTheme.Apply(this);
        page.BackColor = Color.Transparent;
        foreach (var label in new[] { heading, body, command, status })
        {
            label.BackColor = Color.Transparent;
            label.UseCompatibleTextRendering = true;
        }
        heading.ForeColor = command.ForeColor = Color.FromArgb(109, 32, 19);
        body.ForeColor = Color.FromArgb(48, 31, 16);
        body.Font = QuestTypography.Body(13);
        status.Font = QuestTypography.Body(12, FontStyle.Bold);
        CancelButton = later;
        next.Click += async (_, _) => await AdvanceAsync();
        alternate.Click += async (_, _) =>
        {
            if (stage == Stage.Launch) { ShowStage(Stage.Waiting); return; }
            using var picker = new GamePathDialog(settings.GameDirectory);
            if (await picker.ShowInsideAsync(this) != DialogResult.OK) return;
            if (!BundledAssets.Supported(picker.SelectedPath)) { status.Text = "Choose the _forever_ or _retail_ folder inside World of Warcraft."; return; }
            settings = settings.WithGame(picker.SelectedPath, BundledAssets.FindExports(picker.SelectedPath).FirstOrDefault() ?? "");
            ShowStage(Stage.Welcome);
        };
        back.Click += (_, _) => ShowStage(stage - 1);
        poll.Tick += (_, _) => CheckImport();
        ShowStage(Stage.Welcome);
    }

    private void ShowEditions()
    {
        selected.Clear();
        while (editions.Controls.Count > 0) editions.Controls[0].Dispose();
        foreach (var group in BundledAssets.GameChoices(settings, discovered).GroupBy(BundledAssets.Product))
        {
            if (group.Key is not { } product) continue;
            var folder = group.First();
            var option = new CheckBox
            {
                Name = "Setup" + product, Text = product, AutoSize = true, ForeColor = body.ForeColor,
                Checked = !excluded.Contains(folder), AccessibleDescription = folder
            };
            if (option.Checked) selected[product] = folder;
            option.CheckedChanged += (_, _) =>
            {
                if (option.Checked)
                {
                    excluded.Remove(folder);
                    selected[product] = folder;
                }
                else
                {
                    excluded.Add(folder);
                    selected.Remove(product);
                }
                ShowStage(stage, refreshChoices: false);
            };
            editions.Controls.Add(option);
        }
        editions.Visible = editions.Controls.Count > 0;
    }

    private void ShowStage(Stage value, bool refreshChoices = true)
    {
        stage = value;
        poll.Stop();
        trail.SelectStage((int)stage);
        alternate.Visible = stage is Stage.Welcome or Stage.Launch;
        alternate.Text = stage == Stage.Welcome ? "Choose another folder" : "I'll open WoW myself";
        back.Visible = stage != Stage.Welcome;
        command.Visible = stage == Stage.Waiting;
        next.Visible = stage != Stage.Waiting;
        next.Enabled = true;
        status.ForeColor = Color.FromArgb(76, 46, 22);
        status.Text = "";
        if (stage is Stage.Welcome or Stage.Addon)
        {
            if (refreshChoices) ShowEditions();
        }
        else editions.Visible = false;
        switch (stage)
        {
            case Stage.Welcome:
                heading.Text = "Welcome, adventurer";
                body.Text = "Let’s connect World of Warcraft and ChatGPT. Then we’ll help you set up your first character.";
                next.Enabled = selected.Count > 0;
                status.Text = next.Enabled ? SelectedFolders
                    : editions.Controls.Count > 0 ? "Select at least one game to continue."
                    : "We couldn’t find WoW. Choose your _forever_ or _retail_ folder to continue.";
                if (editions.Controls.Count == 0) alternate.Text = "Choose WoW folder";
                next.Text = "Continue";
                break;
            case Stage.Account:
                heading.Text = "Connect ChatGPT";
                body.Text = "Sign in to get advice for your character. We’ll check web search and select a model automatically. You can change it in ChatGPT → Settings.";
                next.Text = signedIn ? "Continue" : "Sign in with ChatGPT";
                if (signedIn) status.Text = "Signed in with ChatGPT.";
                break;
            case Stage.Addon:
                heading.Text = "Install the addon";
                body.Text = "The companion reads updates from a strip in WoW (2 FPS for new characters). Keep the entire strip visible on screen. Don’t cover it with windows or overlays.";
                next.Enabled = selected.Count > 0;
                status.Text = accountSummary + (next.Enabled ? SelectedFolders : "Select at least one game.") + "\r\nExisting addon files will be backed up. Saved characters stay intact.";
                next.Text = next.Enabled && selected.Values.All(installed.Contains) ? "Continue"
                    : selected.Count > 1 ? "Install / update both" : "Install / update addon";
                break;
            case Stage.Launch:
                heading.Text = "Start World of Warcraft";
                body.Text = $"Addon installed for {string.Join(" and ", selected.Keys)}. Open Battle.net, select {(selected.Count > 1 ? "either game" : selected.Keys.Single())} and click Play. Restart WoW if it was already open.";
                status.Text = "Keep the companion open for updates while you play. If it’s closed, the addon still collects data. Use /acc update or /accupdate to save, or log out.";
                next.Text = "Start World of Warcraft";
                break;
            case Stage.Waiting:
                heading.Text = "Waiting for your character…";
                body.Text = "Enter the world. For better advice, open what you can:\r\n"
                    + "1.   Each profession’s recipe list, with filters cleared.\r\n"
                    + "2.   Your character’s bank at a banker.\r\n"
                    + "3.   The Flight Map at a flight master.\r\n"
                    + "Let each window load, then close it. You can skip any step.\r\n\r\n"
                    + "In WoW chat, enter either command below.";
                status.Text = "First character only. For others, use Character → Add new character.";
                poll.Start();
                break;
        }
        AcceptButton = stage is Stage.Addon or Stage.Waiting ? null : next;
        next.BackColor = next.Enabled ? WowTheme.Gold : WowTheme.Surface;
        alternate.BackColor = next.Enabled ? WowTheme.Surface : WowTheme.Gold;
    }

    private BridgeSettings SelectedSettings()
    {
        var result = settings;
        // Apply the current game last to preserve the startup preference when both are selected.
        foreach (var (product, folder) in selected.OrderBy(pair => pair.Value.Equals(settings.GameDirectory, StringComparison.OrdinalIgnoreCase)))
        {
            var export = folder == settings.GameDirectory ? settings.SavedVariablesPath
                : settings.GameFolders.GetValueOrDefault(product) == folder ? settings.AccountFiles.GetValueOrDefault(product) : null;
            result = result.WithGame(folder, export ?? BundledAssets.FindExports(folder).FirstOrDefault() ?? "");
        }
        return result;
    }

    private async Task AdvanceAsync()
    {
        next.Enabled = back.Enabled = alternate.Enabled = false;
        var token = lifetime.Token;
        try
        {
            switch (stage)
            {
                case Stage.Welcome:
                    settings = SelectedSettings();
                    save(settings);
                    ShowStage(Stage.Account);
                    break;
                case Stage.Account:
                    if (!signedIn) signedIn = await signIn.ConnectAsync(AccountAction.SignIn, text => status.Text = text, token);
                    if (!signedIn || token.IsCancellationRequested) break;
                    status.ForeColor = Color.FromArgb(76, 46, 22);
                    status.Text = "Checking available ChatGPT models and web search…";
                    var models = await signIn.ReadModelsAsync(token);
                    token.ThrowIfCancellationRequested();
                    accountSummary = "ChatGPT connected · " + models.Resolve(settings.Model) + "\r\n";
                    ShowStage(Stage.Addon);
                    break;
                case Stage.Addon:
                    var targets = selected.Select(pair =>
                    {
                        var game = BundledAssets.Resolve(pair.Value);
                        if (game.Product != pair.Key) throw new IOException("Game folder changed. Go back and check the selection.");
                        return game;
                    }).ToArray();
                    var updated = SelectedSettings();
                    BundledAssets.InstallSelected(targets, settings.StateDirectory, _ => save(updated));
                    settings = updated;
                    installed.UnionWith(selected.Values);
                    ShowStage(Stage.Launch);
                    break;
                case Stage.Launch:
                    launch();
                    ShowStage(Stage.Waiting);
                    break;
            }
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            status.ForeColor = Color.DarkRed;
            if (stage == Stage.Account && signedIn)
            {
                next.Text = "Check again";
                status.Text = error is ProviderRejectedException ? error.Message
                    : "Couldn’t load your models. Check your connection and try again.";
                return;
            }
            status.Text = stage switch
            {
                Stage.Account => "Sign-in failed. Check your connection and try again.",
                Stage.Launch => "Couldn’t open Battle.net. Start it yourself and choose “I'll open WoW myself”.",
                _ => error.Message
            };
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        finally { if (!IsDisposed) next.Enabled = back.Enabled = alternate.Enabled = true; }
    }

    private void CheckImport()
    {
        if (stage != Stage.Waiting || imported() is not { Length: > 0 } id) return;
        poll.Stop();
        CharacterId = id;
        this.AcceptInside();
    }

    private static void OpenBattleNet()
    {
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            var root = Environment.GetFolderPath(folder);
            if (root.Length == 0) continue;
            var path = Path.Combine(root, "Battle.net", "Battle.net Launcher.exe");
            if (!File.Exists(path)) continue;
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)! });
            return;
        }
        throw new FileNotFoundException("Battle.net launcher not found.");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !lifetime.IsCancellationRequested)
        {
            poll.Dispose();
            lifetime.Cancel();
            signIn.Dispose();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
