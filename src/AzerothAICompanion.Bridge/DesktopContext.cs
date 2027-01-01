using Microsoft.Extensions.Logging;
using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;
internal sealed class DesktopContext : ApplicationContext
{
    private readonly BridgeWorker worker;
    private readonly ICodexRpc? accountRpc;
    private readonly RuntimeSettings settings;
    private readonly string configPath;
    private readonly VisualLocationReceiver? visualLocation;
    private readonly SubscriptionUsageMonitor? subscriptionUsage;
    private MapForm? window;
    private readonly ILogger<DesktopContext>? logger;

    private void PlayAdviceSound() => _ = Task.Run(() =>
    {
        try
        {
            using var wave = AdviceChime.Create();
            using var player = new System.Media.SoundPlayer(wave);
            player.PlaySync();
            logger?.LogInformation("Advice chime playback finished.");
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException
            or TimeoutException or System.ComponentModel.Win32Exception)
        {
            logger?.LogWarning(error, "Advice chime failed. Trying the system notification sound.");
            System.Media.SystemSounds.Asterisk.Play();
        }
    });
    private readonly PublicResourceStartup startupPublicResources=new();
    internal Form? Window => window;
    public DesktopContext(BridgeWorker worker, RuntimeSettings settings, string configPath, VisualLocationReceiver? visualLocation = null,
        SingleInstanceActivation? activation = null, SubscriptionUsageMonitor? subscriptionUsage = null, ILogger<DesktopContext>? logger = null,
        bool showInstallationGuide = false, ICodexRpc? accountRpc = null)
    {
        this.worker = worker; this.settings = settings; this.configPath = configPath; this.visualLocation = visualLocation;
        this.subscriptionUsage = subscriptionUsage;
        this.accountRpc = accountRpc;
        this.logger = logger;
        ShowWindow();
        if (showInstallationGuide) window!.BeginInvoke(new Action(GuideInstallation));
        activation?.Listen(ShowWindow, () => window?.Close());
    }
    private async void Configure()
    {
        if (worker.Busy) { _ = EmbeddedDialogs.NotifyAsync(window, "Wait for the current AI request before changing connection settings.", "AzerothAICompanion"); return; }
        using var dialog = new SettingsDialog(settings.Current, accountRpc);
        if (subscriptionUsage is not null)
            dialog.AccountSignedIn += () => _ = subscriptionUsage.RefreshAsync(CancellationToken.None);
        if (await dialog.ShowInsideAsync(window) != DialogResult.OK) return;
        var choices = dialog.Settings;
        try { SaveConnection(settings.Current with { Model = choices.Model, NavigationModel = choices.NavigationModel,
            AdviceEffort = choices.AdviceEffort, NavigationEffort = choices.NavigationEffort }); }
        catch (Exception error) { _ = EmbeddedDialogs.NotifyAsync(window, error.Message, "AzerothAICompanion"); return; }
    }
    private async void ConfigureWow()
    {
        if (worker.Busy) { await EmbeddedDialogs.NotifyAsync(window, "Wait for the current AI request before changing game settings."); return; }
        using var dialog = new WowSettingsDialog(settings.Current);
        if (await dialog.ShowInsideAsync(window) != DialogResult.OK) return;
        try { SaveConnection(dialog.Settings); }
        catch (Exception error) { await EmbeddedDialogs.NotifyAsync(window, error.Message, "WoW settings"); return; }
        if (dialog.StartGuide) GuideInstallation();
    }
    private void SaveConnection(BridgeSettings value)
    {
        value.Save(configPath);
        settings.Current = value;
    }
    private async void GuideInstallation()
    {
        if (window is not { IsDisposed: false }) return;
        using var guide = new InstallationWizard(settings.Current, SaveConnection, () => worker.ImportedCharacter, sharedRpc: accountRpc);
        if (await guide.ShowInsideAsync(window) != DialogResult.OK || guide.CharacterId is not { } id || window.IsDisposed) return;
        try
        {
            if (settings.Current.InstallationSetupCompleted != true)
                SaveConnection(settings.Current with { InstallationSetupCompleted = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await EmbeddedDialogs.NotifyAsync(window, error.Message, "Installation setup");
        }
        if (!window.IsDisposed) window.SelectCharacter(id);
    }
    private void ShowWindow()
    {
        if (window is null || window.IsDisposed)
        {
            var replies = new System.Collections.Concurrent.ConcurrentDictionary<string, DesktopReply>();
            async Task<string> SendAsync(string id, string text, bool keep, bool chat, IReadOnlyList<ChatImage>? images = null,
                ChatObjectiveContext? objective = null)
            {
                var requestId = Guid.NewGuid().ToString("N");
                var windowId = chat ? worker.Characters.GetValueOrDefault(id)?.ActiveChatWindow ?? ChatWindow.Default.Id : null;
                var location = chat ? visualLocation?.Read(id) : null;
                var receipt = await Task.Run(() => worker.AskAsync(id,
                    text,
                    keep ? text : null, false, CancellationToken.None, chat, location, images, objective, chatWindow: windowId));
                replies[requestId] = new(1, requestId, receipt, null);
                return requestId;
            }
            // Keep the tested conversation renderer, but connect directly to the in-process worker.
            var conversation = new AdviceView(
                () => (worker.LastRecommendation, worker.Status),
                (id, text, keep) => SendAsync(id, text, keep, false),
                requestId => replies.TryRemove(requestId, out var reply) ? reply : null,
                worker.AdviceCharacters, Configure, async id =>
                {
                    if (await EmbeddedDialogs.NotifyAsync(window, "An interrupted request may already have used your provider allowance. Clear the uncertainty marker and allow another attempt?", "AzerothAICompanion recovery",
                        MessageBoxButtons.YesNo) == DialogResult.Yes) await worker.RecoverAsync(id);
                }, compact: true,
                sendChat: (id, text, keep) => SendAsync(id, text, keep, true), readWorkBusy: () => worker.WorkBusy,
                readWorkKind: () => worker.WorkKind, readWorkCharacter: () => worker.WorkCharacterId,
                changeWindow: worker.ChangeChatWindowAsync, isRunning: worker.IsRunning, readModel: () =>
                    subscriptionUsage?.Current is { Preference: not null } active ? active.Model : "ChatGPT",
                readAutomaticAdvice: () => settings.Current.AutomaticAdvice,
                sendChatImages: (id, text, keep, images) => SendAsync(id, text, keep, true, images),
                sendChatRequest: (id, text, keep, images, objective) => SendAsync(id, text, keep, true, images, objective));
            conversation.NewAdviceSound += PlayAdviceSound;
            conversation.RecommendationChosen += worker.FollowRecommendation;
            conversation.FocusReset += worker.ResetFocus;
            conversation.CancelStepRequested += async (id,key) =>
            {
                try { await worker.CancelRequestedStepAsync(id,key); }
                catch(Exception error) { _ = EmbeddedDialogs.NotifyAsync(window, error.Message,"Next steps"); }
            };
            conversation.StepCompletionRequested += async (id,key,complete) =>
            {
                try {await worker.SetNextStepCompleteAsync(id,key,complete);}
                catch(Exception error) {_ = EmbeddedDialogs.NotifyAsync(window, error.Message,"Next steps");}
            };
            window = new MapForm(() => worker.Characters.Values.ToList(), settings.Current.StateDirectory,
                worker.LastCharacterId ?? ObservationEngine.GeneralChat, id => visualLocation?.Read(id),
                () => visualLocation?.Status ?? "Visual prototype disabled.", conversation, worker.SaveCharacterPreferencesAsync, worker.SaveNavigationOptionsAsync,
                readSubscriptionUsage: () => subscriptionUsage?.Current,
                readGameDataReception: id => visualLocation?.ReceivingGameData(id)==true,
                readActiveCharacter: () => visualLocation?.ActiveCharacterId,
                beginRegistration: worker.BeginRegistration, takeLogin: worker.TakeLogin, gameDirectory: () => settings.Current.GameDirectory,
                readReceptionStatistics: id => visualLocation?.ReadReception(id) ?? new(),
                discussCharacterSetup: (id, text, setup) => Task.Run(() => worker.AskAsync(id, text, null, false,
                    CancellationToken.None, chat: true, setup: setup)),
                startupPublicResources:startupPublicResources,saveMemoryReview:worker.SaveMemoryReviewAsync, saveObjective:worker.SaveObjectiveAsync, saveStrategy:worker.SaveStrategyAsync,
                readWorkProgress: worker.ProgressFor, readActiveWork: id => worker.WorkBusy && worker.WorkCharacterId == id ? worker.WorkKind : AdviceWorkKind.None,
                readAutomaticAdvice: () => settings.Current.AutomaticAdvice,
                foreverArtworkDirectory: () =>
                {
                    var current = settings.Current;
                    return BundledAssets.IsForever(current.GameDirectory) ? current.GameDirectory
                        : current.GameFolders.GetValueOrDefault("Forever");
                });
            window.OpenWowSettings = ConfigureWow;
            window.SelectInstallation = id =>
            {
                if (!GameProduct.IsPlayer(id)) return;
                var current = settings.Current;
                var product = GameProduct.RetailId(id) ? "Retail" : "Forever";
                if (BundledAssets.Product(current.GameDirectory) == product ||
                    !current.GameFolders.TryGetValue(product, out var path) || BundledAssets.Product(path) != product) return;
                try { SaveConnection(current.WithGame(path, current.AccountFiles.GetValueOrDefault(product) ?? "")); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
                { _ = EmbeddedDialogs.NotifyAsync(window, error.Message, "Game connection"); }
            };
            window.SearchWithAi = (id, query, token) => Task.Run(() =>
                worker.AskAsync(id, query, null, false, token, chat: true, mapSearch: true), token);
            MainForm = window; // Closing the shell ends the UI loop and shuts down the hosted workers.
        }
        window.Show();
        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        window.Activate();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { window?.Dispose(); }
        base.Dispose(disposing);
    }
}
