using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace AzerothAICompanion.Bridge;

internal sealed class RuntimeSettings(BridgeSettings settings)
{
    private BridgeSettings current = settings;
    internal sealed record VisibleClient(string Folder, string? Product, bool Missing);
    internal volatile VisibleClient? Visible;
    public BridgeSettings Current { get => Volatile.Read(ref current); set => Volatile.Write(ref current, value); }
    internal void FollowVisibleGame(BridgeSettings snapshot, IReadOnlyList<VisibleGame> windows)
    {
        if (!ReferenceEquals(snapshot, Current)) return;
        if (!snapshot.EnableVisualLocationCapture || windows.Count == 0) { Visible = null; return; }
        var foreground = windows.Any(w => w.Foreground);
        var candidates = windows.Where(w => !foreground || w.Foreground)
            .Select(w => Path.TrimEndingDirectorySeparator(w.Directory)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        if (candidates.Length != 1) { Visible = new("", null, false); return; }
        var folder = candidates[0];
        var client = new VisibleClient(folder, BundledAssets.Product(folder), !BundledAssets.HasAddon(folder));
        Visible = client;
        if (folder.Equals(Path.TrimEndingDirectorySeparator(snapshot.GameDirectory), StringComparison.OrdinalIgnoreCase)
            || client.Product is not { } product || client.Missing) return;

        // Only switch between products. Never silently replace a chosen installation or account.
        if (BundledAssets.Product(snapshot.GameDirectory) is not { } previous || product == previous) return;
        if (snapshot.GameFolders.TryGetValue(product, out var saved) && !string.IsNullOrEmpty(saved)
            && !folder.Equals(Path.TrimEndingDirectorySeparator(saved), StringComparison.OrdinalIgnoreCase)) return;
        var export = snapshot.AccountFiles.GetValueOrDefault(product);
        if (string.IsNullOrWhiteSpace(export))
        {
            var files = BundledAssets.FindExports(folder);
            if (files.Count > 1) return;
            export = files.FirstOrDefault() ?? "";
        }
        // Keep the explicit startup preference on disk. A simultaneous settings edit always wins.
        Interlocked.CompareExchange(ref current, snapshot.WithGame(folder, export), snapshot);
    }

    internal string ResolveExport()
    {
        var snapshot = Current;
        if (snapshot.SavedVariablesPath.Length > 0 || snapshot.GameDirectory.Length == 0) return snapshot.SavedVariablesPath;
        var path = BundledAssets.FindExports(snapshot.GameDirectory).FirstOrDefault();
        if (path is null) return "";
        // Pin the first account until the user explicitly changes it. Never overwrite an open settings edit.
        Interlocked.CompareExchange(ref current, snapshot with { SavedVariablesPath = path }, snapshot);
        return Current.SavedVariablesPath;
    }
}

internal sealed class SubscriptionAdvisor(RuntimeSettings settings, ICodexRpc rpc) : IAdvisor, INavigationRepairPolicy
{
    public bool Available => IntelligenceClient.CanPrepare;
    public bool CanRepairNavigation(bool automatic) => !automatic || settings.Current.AutomaticAdvice;
    private readonly object routeGate = new();
    private readonly Dictionary<string, IAdvisor> advisors = new();
    private void RecordUsage(TokenUsageReport report)
    {
        try { new SqliteTokenUsageStore(settings.Current.StateDirectory).Record(report); }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        { /* Usage persistence must not interrupt an otherwise valid assessment. */ }
    }
    public async Task<Recommendation> RecommendAsync(CharacterState context, ContextUpdate update, CancellationToken token)
    {
        if (update.Purpose == RequestPurpose.Chat && update.ChatLocation is { } location)
            update = update with { ChatLocation = location with { MapName = MapCatalog.For(context).FirstOrDefault(map => map.Id == location.MapId)?.Name } };
        var current = settings.Current;
        if (update.Purpose != RequestPurpose.Chat && NavigationRequests.IsNavigationOnly(update.Question, context))
            update = update with { NavigationMapImages = GameProduct.Retail(context) || LocalTerrain.Available(context) ? [] : BundledNavigationMaps.For(context, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) };
        var debug = new SqliteLlmDebugStore(current.StateDirectory);
        var navigation = update.Purpose != RequestPurpose.Chat && NavigationRequests.IsNavigationOnly(update.Question, context);
        var activity = LlmCommunication.ActivityFor(context, update.Purpose == RequestPurpose.Chat, navigation,
            update.CharacterSetup is not null, update.MapSearch, update.Question);
        var models = await SubscriptionModels.ReadAsync(rpc, token);
        var choice = models.Choose(rpc, navigation ? current.NavigationModel : current.Model, activity,
            SqliteKnowledgeStore.ClientKey(context) ?? context.CharacterId, update,
            navigation ? current.NavigationEffort : current.AdviceEffort, captured: context);
        SelectionFeedback.Current?.Begin(choice);
        var selectedModel = choice.Name;
        var effort = choice.Effort;
        var atlas = GameProduct.Retail(context) ? RetailAtlas.For(context) : null;
        var key = (atlas is not null ? "Retail:" + SqliteKnowledgeStore.ClientKey(context) + ":" + atlas.Revision : context.CharacterId == ObservationEngine.GeneralChat ? "General" : "Forever:" + GameFiles.Forever) + ":" + current.StateDirectory + ":" + current.CodexWorkspace + ":" + selectedModel + ":" + effort + ":" + (activity == "Navigation" ? "navigation" : "advice");
        IAdvisor selected;
        lock (routeGate)
        {
          if (!advisors.TryGetValue(key, out selected!))
          {
            var maps = context.CharacterId == ObservationEngine.GeneralChat ? [] : (atlas is not null ? atlas.World : MapCatalog.WorldMaps).Select(m => new AdvisorMap(m.Id, m.Name, m.ImageSource, m.SourceUrl, atlas is null ? "Forever" : "Retail")).ToArray();
            selected = new ChatGptAdvisor(rpc, selectedModel, current.CodexWorkspace, maps, RecordUsage, debug.Record,
                state => GameDataReferenceCatalog.Capture(state, current.StateDirectory, atlas), retailAtlas: atlas, effortOverride: effort);
            advisors.Add(key, selected);
          }
        }
        debug.Record(new("chatgpt", selectedModel, update.CharacterId, update.BatchId, activity,
            context.UncertainBatchId is not null && update.Purpose != RequestPurpose.Chat ? "Retry" : "Started",
            System.Text.Json.JsonSerializer.Serialize(new { update.Question, update.SnapshotVersion, modelSelection = choice.Reason,
                effortOverride = effort,
                retryOf = update.Purpose == RequestPurpose.Chat ? null : context.UncertainBatchId }, Protocol.Json)));
        try
        {
            var result = await selected.RecommendAsync(context, update, token);
            debug.Record(new("chatgpt", selectedModel, update.CharacterId, update.BatchId, activity,
                "Reply received", System.Text.Json.JsonSerializer.Serialize(result, Protocol.Json)));
            return result;
        }
        catch (Exception error)
        {
            if (error is RecommendationRejectedException && SelectionFeedback.Current is null) choice.Rejected();
            debug.Record(new("chatgpt", selectedModel, update.CharacterId, update.BatchId, activity,
                error is OperationCanceledException ? "Interrupted" : "Error",
                "No complete result was captured. " + error.GetType().Name
                    + (error is ProtocolException or ProviderRejectedException ? ": " + error.Message : "")));
            throw;
        }
    }
}

internal sealed partial class BridgeWorker : BackgroundService
{
    private readonly RuntimeSettings settings;
    private readonly SqliteCharacterStore store;
    private readonly ObservationEngine engine;
    private readonly ILogger<BridgeWorker> logger;
    private readonly WowheadItemResolver? itemResolver;
    public BridgeWorker(RuntimeSettings settings, SqliteCharacterStore store, ObservationEngine engine,
        ILogger<BridgeWorker> logger, WowheadItemResolver? itemResolver = null)
    {
        this.settings = settings; this.store = store; this.engine = engine; this.logger = logger; this.itemResolver = itemResolver;
        engine.StateChanged += Publish;
        engine.ReadUnblockedAt = ReadUnblockedAt;
    }
    private void Publish(CharacterState state)
    {
        if (state.CharacterId == ObservationEngine.GeneralChat || state.Preferences.Playstyle is not null || !HasProfiles)
            Characters[state.CharacterId] = state;
        if (state.CharacterId != ObservationEngine.GeneralChat && state.Preferences.Playstyle is not null)
            foreach (var other in Characters.Values.Where(c => c.CharacterId != ObservationEngine.GeneralChat && c.Preferences.Playstyle is null))
                Characters.TryRemove(new KeyValuePair<string,CharacterState>(other.CharacterId,other));
    }
    // Session choices can change between stored observations and while a replacement plan is in flight.
    internal List<CharacterState> AdviceCharacters() => Characters.Values.Select(engine.WithSessionFocus).ToList();
    internal void ResetFocus(CharacterState state) => engine.ResetFocus(state);
    internal void FollowRecommendation(CharacterState state) => engine.FollowRecommendation(state);
    public ConcurrentDictionary<string, CharacterState> Characters { get; } = new();
    public string Status { get; private set; } = "Chat is available without WoW context. Configure sign-in in Settings.";
    public bool Busy => WorkBusy || ChatBusy;
    public bool WorkBusy => requestGate.CurrentCount == 0 || navigationGate.CurrentCount == 0;
    internal bool IsRunning(AdviceWorkKind kind) => (kind == AdviceWorkKind.Navigation ? navigationGate : requestGate).CurrentCount == 0;
    public bool ChatBusy => chatGate.CurrentCount < ChatWindow.Limit;
    private sealed record WorkProgress(string CharacterId, string Reason, long Started, bool Automatic, bool Recovery);
    private volatile WorkProgress? adviceProgress;
    private volatile WorkProgress? navigationProgress;
    internal string ProgressFor(string id)
    {
        var current = adviceProgress?.CharacterId == id ? adviceProgress : navigationProgress;
        if (current is null || current.CharacterId != id || !WorkBusy) return "";
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(current.Started);
        var reason = WorkKind == AdviceWorkKind.Navigation && current.Automatic && !current.Recovery
            ? "Missing travel facts" : current.Reason;
        return $"{reason} · {(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
    }
    public AdviceWorkKind WorkKind => adviceProgress is not null ? AdviceWorkKind.Advice
        : navigationProgress is not null ? AdviceWorkKind.Navigation : AdviceWorkKind.None;
    public string? WorkCharacterId => (adviceProgress ?? navigationProgress)?.CharacterId;
    private readonly SemaphoreSlim navigationGate = new(1, 1);
    private readonly SemaphoreSlim requestGate = new(1, 1);
    private readonly SemaphoreSlim chatGate = new(ChatWindow.Limit, ChatWindow.Limit);
    private readonly CancellationTokenSource shutdown = new();
    private int disposed;
    private string? previousHash;
    private string? previousPath;
    private sealed record Baselines(string Directory, string File, IReadOnlyList<string> Values);
    private Baselines? savedContexts;
    internal IReadOnlyList<string> SavedContexts
    {
        get
        {
            var active = settings.Current;
            var saved = Volatile.Read(ref savedContexts);
            return saved != null && saved.Directory == active.GameDirectory && saved.File == active.SavedVariablesPath
                ? saved.Values : Array.Empty<string>();
        }
    }
    private readonly List<Task> automaticRequests = [];
    private Task? itemLookup;
    private readonly ConcurrentDictionary<(string CharacterId, int Partial), ObservationExport> pendingVisualContext = new();
    private readonly ConcurrentDictionary<string, PriorityEventNotice> priorityNotices = new();
    internal void QueuePriorityEvent(PriorityEventNotice notice) => priorityNotices.AddOrUpdate(notice.CharacterId, notice, (_, old) => notice.ObservedAt >= old.ObservedAt ? notice : old);
    private readonly ConcurrentDictionary<string, (bool Blocked, long At)> visualBlocked = new();
    internal void QueueVisualContext(ObservationExport export) => pendingVisualContext.AddOrUpdate((export.CharacterId, export.IsQuestChange ? 1 : export.IsPartialChange ? 2 : 0), export,
        (_, old) => export.ObservedAt > old.ObservedAt || export.ObservedAt == old.ObservedAt && export.CollectorRevision >= old.CollectorRevision ? export : old);
    internal async Task ImportPendingVisualAsync(CancellationToken token)
    {
        // A compact update must not coalesce away the full export establishing its session.
        foreach (var key in pendingVisualContext.Keys.OrderBy(key => key.Partial))
            if (pendingVisualContext.TryRemove(key, out var visual) && settings.Current.EnableVisualContextImport)
                await ImportVisualAsync(visual, token);
    }
    internal void ObserveVisualBlocked(string id, bool blocked, long at) => visualBlocked[id] = (blocked, at);
    private long? ReadUnblockedAt(string id) => settings.Current.EnableVisualContextImport && settings.Current.EnableVisualLocationCapture
        && visualBlocked.TryGetValue(id, out var signal) && !signal.Blocked ? signal.At : null;
    public string? LastCharacterId { get; private set; }
    private string? pendingLogin;
    internal string? TakeLogin()
    {
        var id = Interlocked.Exchange(ref pendingLogin, null);
        return id is not null && Characters.TryGetValue(id, out var state)
            && !PriorityScheduling.IsUnloadedSnapshot(state) ? id : null;
    }

    private void ObserveLogin(CharacterState? previous, CharacterState state, ObservationExport export)
    {
        // A collector session can span several logins. Only a newly accepted lifecycle
        // marker from the visual stream may override manual profile browsing.
        var marker = export.Events.Where(e => PriorityScheduling.IsCharacterLifecycle(e.Kind)).MaxBy(e => e.Sequence);
        if (marker is not { Kind: "session_loaded" or "session_started" } || state.SessionId != export.SessionId
            || previous?.History.Any(h => h.SessionId == export.SessionId && h.Event.Sequence == marker.Sequence) == true)
            return;
        var latest = state.History.Where(h => h.SessionId == export.SessionId && PriorityScheduling.IsCharacterLifecycle(h.Event.Kind))
            .MaxBy(h => h.Event.Sequence);
        if (latest?.Event == marker)
            Interlocked.Exchange(ref pendingLogin, state.CharacterId);
    }
    private string? lastImportedCharacter;
    internal string? ImportedCharacter => Volatile.Read(ref lastImportedCharacter);

    private void RecordImport(CharacterState state)
    {
        LastCharacterId = state.CharacterId;
        // A saved export can finish the installation guide, but cannot establish who is logged in.
        if (state.CharacterId != ObservationEngine.GeneralChat)
            Volatile.Write(ref lastImportedCharacter, state.CharacterId);
    }
    public Receipt? LastRecommendation { get; private set; }

    internal async Task LoadProfilesAsync(CancellationToken token)
    {
        var restored = new List<CharacterState>();
        foreach (var id in await store.CharacterIdsAsync(token))
            if (await engine.ReadAsync(id,token) is { } saved) restored.Add(saved);
        foreach (var state in restored.OrderByDescending(s => s.Preferences.Playstyle is not null))
        {
            var id = state.CharacterId;
            Publish(state);
            if (Characters.ContainsKey(id) && state.UncertainBatchId is { } interrupted)
                new SqliteLlmDebugStore(settings.Current.StateDirectory).Record(new("chatgpt",
                    settings.Current.Model, id, interrupted, state.UncertainWorkKind == AdviceWorkKind.Navigation ? "Navigation" : "Advice",
                    "Interrupted", "An earlier request has no captured completion. Pending changes are retained."));
        }
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await LoadProfilesAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            do
            {
                foreach (var id in priorityNotices.Keys)
                    if (priorityNotices.TryRemove(id, out var notice) && settings.Current.EnableVisualContextImport)
                        if (Accepts(id) && (settings.Current.GameDirectory.Length == 0
                            || BridgeSettings.MatchesId(id,BundledAssets.Product(settings.Current.GameDirectory))))
                            await engine.ObservePriorityAsync(notice, token);
                await ImportPendingVisualAsync(token);
                await ImportOnceAsync(token);
                if (itemResolver is not null && (itemLookup is null || itemLookup.IsCompleted))
                    itemLookup = RefreshItemsAsync(token);
                var current = settings.Current;
                // Require recent exported evidence before acting automatically. Older data is usable manually.
                automaticRequests.RemoveAll(task => task.IsCompletedSuccessfully);
                if (engine.AdvisorAvailable && current.AutomaticAdvice && !IsRunning(AdviceWorkKind.Advice))
                {
                    var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    var product = BundledAssets.Product(current.GameDirectory);
                    var eligible = Characters.Values.Where(s =>
                        (current.GameDirectory.Length == 0 || BridgeSettings.MatchesId(s.CharacterId, product)) &&
                        s.CharacterId != ObservationEngine.GeneralChat && !s.Preferences.IsBankAlt
                        && s.Preferences.Playstyle is not null && s.Preferences.LlmRequestsEnabled && s.Sections.Count > 0
                        && PriorityScheduling.HasRecentContext(s, now)
                        && (!current.EnableVisualContextImport || current.EnableVisualLocationCapture
                            && visualBlocked.TryGetValue(s.CharacterId, out var live) && !live.Blocked
                            && now - live.At <= 3)).ToList();
                    CharacterState? ready = null;
                    foreach (var state in eligible)
                    {
                        // A new major event can need advice while research for an older route is still running.
                        if (IsRunning(AdviceWorkKind.Navigation) &&
                            (navigationProgress?.CharacterId != state.CharacterId || !SessionScheduling.HasWork(state))) continue;
                        var prepared = await engine.PrepareAutomaticRefreshAsync(state.CharacterId, token, resumeInterrupted: true,
                            unblockedAt: ReadUnblockedAt(state.CharacterId));
                        if (ObservationEngine.AutomaticReady(prepared, now, resumeInterrupted: true)) { ready = prepared; break; }
                    }
                    if (ready is not null) automaticRequests.Add(AutomaticAsync(ready.CharacterId, token));
                }
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            await Task.WhenAll(automaticRequests);
            if (itemLookup is not null) await itemLookup;
        }
    }

    private async Task RefreshItemsAsync(CancellationToken token)
    {
        try
        {
            foreach (var state in Characters.Values)
            {
                if (!await itemResolver!.ResolveAsync(state, token)) continue;
                if (await engine.RefreshItemReferencesAsync(state.CharacterId, token) is not { } updated) continue;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        { logger.LogWarning("Item reference lookup: {ErrorType}", error.GetType().Name); }
    }

    internal async Task ImportOnceAsync(CancellationToken token)
    {
        var path = settings.ResolveExport();
        var source = settings.Current;
        if (path.Length == 0 || path != source.SavedVariablesPath || !File.Exists(path)) return;
        try
        {
            if (new FileInfo(path).Length > 16_000_000) throw new ProtocolException("Context file exceeds 16 MB.");
            var first = await File.ReadAllTextAsync(path, token);
            await Task.Delay(150, token);
            var second = await File.ReadAllTextAsync(path, token);
            if (first != second || settings.Current != source) return; // Poll again after the game completes its write.
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(first)));
            var enrollment = registration;
            if (hash == previousHash && path == previousPath && enrollment == lastRegistration && HasProfiles == hadProfiles) return;
            lastRegistration = enrollment; hadProfiles = HasProfiles;
            var anchors = LuaExchange.ReadVisualBaselines(first).Where(json => IncludeBaseline(json,enrollment)).ToList();
            if (!System.Text.RegularExpressions.Regex.IsMatch(first, @"(?m)^(?:AzerothAICompanion|AIAssistant)Export\s*="))
            {
                if (anchors.Count == 0) throw new ProtocolException("No saved character export.");
                Volatile.Write(ref savedContexts, new Baselines(source.GameDirectory, path, anchors));
                previousHash = hash; previousPath = path;
                return;
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(first, @"(?m)^(?:AzerothAICompanion|AIAssistant)Export\s*=\s*nil(?:\s|$)"))
            {
                Volatile.Write(ref savedContexts, new Baselines(source.GameDirectory, path, anchors));
                previousHash = hash; previousPath = path;
                Status = "Waiting for a saved character. " + FirstCharacterTips.Reminder + " General chat is available.";
                return;
            }
            var json = LuaExchange.ReadExport(first);
            var export = ObservationProtocol.Read(json);
            if (!settings.Current.Matches(export)) throw new ProtocolException("Saved context does not match the selected game or character.");
            // Even when newer visual context is already imported, its reload delta can still
            // refer to this exact complete saved baseline. Do not roll back character state.
            if (Accepts(export.CharacterId) || enrollment is not null) anchors.Add(json);
            Volatile.Write(ref savedContexts, new Baselines(source.GameDirectory, path, anchors));
            enrollment?.Observe(export);
            if (!Accepts(export.CharacterId))
            {
                previousHash = hash; previousPath = path;
                return;
            }
            if (Characters.TryGetValue(export.CharacterId, out var newer) && export.ObservedAt < newer.ExportedAt)
            { previousHash = hash; previousPath = path; return; }
            var state = await engine.ImportAsync(export, token);
            RecordImport(state);
            previousHash = hash; previousPath = path;
            Status = "Imported saved WoW observations. Use /ai update in WoW chat to save a new snapshot.";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ProtocolException)
        {
            Status = error is ProtocolException ? error.Message : "Waiting for a complete, readable WoW context export.";
            logger.LogWarning("Context import: {ErrorType}", error.GetType().Name);
        }
    }

    internal async Task ImportVisualAsync(ObservationExport export, CancellationToken token)
    {
        try
        {
            if (!settings.Current.Matches(export)) return;
            registration?.Observe(export);
            if (!Accepts(export.CharacterId)) return;
            Characters.TryGetValue(export.CharacterId, out var previous);
            if (previous is not null && export.ObservedAt < previous.ExportedAt) return;
            // The context feed has no coordinates. Preserve the separately saved map observations.
            export = export with { Telemetry = previous?.Telemetry, Map = export.Map ?? previous?.MapObservation };
            var state = await engine.ImportAsync(export, token);
            ObserveLogin(previous, state, export);
            RecordImport(state);
            if (!Busy) Status = "Imported visual game context.";
        }
        catch (Exception error) when (error is ProtocolException or System.Text.Json.JsonException)
        { logger.LogWarning("Visual context import: {ErrorType}", error.GetType().Name); }
    }

    public async Task<Receipt> AskAsync(string id, string text, string? note, bool automatic, CancellationToken token,
        bool chat = false, VisualLocationPacket? location = null, IReadOnlyList<ChatImage>? images = null,
        ChatObjectiveContext? objective = null, CharacterSetupContext? setup = null, bool mapSearch = false, string? chatWindow = null)
    {
        using var requestLifetime = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        token = requestLifetime.Token;
        var state = automatic ? await engine.ReadAsync(id, token) : Characters.GetValueOrDefault(id);
        var kind = chat ? AdviceWorkKind.None : ObservationEngine.ResolveWorkKind(state, text, automatic);
        var navigation = kind == AdviceWorkKind.Navigation;
        var lane = chat ? chatGate : navigation ? navigationGate : requestGate;
        if (!await lane.WaitAsync(0, token)) throw new ProviderRejectedException(chat
            ? "A Chat request is already running. Please wait for its reply."
            : "Advice or navigation research is already running. Chat remains available.");
        using var feedback = new SelectionFeedback();
        if (setup is null) LastCharacterId = id;
        try
        {
            if (!chat)
            {
                var progress = new WorkProgress(id, state is not null
                    ? AdviceWorkStatus.Reason(state, kind, automatic) : "Requested update",
                    System.Diagnostics.Stopwatch.GetTimestamp(), automatic, state?.UncertainBatchId is not null);
                if (navigation) navigationProgress = progress;
                else adviceProgress = progress;
                Status = AdviceWorkStatus.Text(kind);
            }
            var target = setup is not null && registration?.Draft is { } draft && draft.CharacterId == id
                ? engine.ForSetupDraft(draft) : engine;
            var receipt = await target.AskAsync(id, text, note, automatic, token, chat, location, images, objective, setup, mapSearch, chatWindow);
            feedback.Complete(receipt.Applied);
            new SqliteLlmDebugStore(settings.Current.StateDirectory).Record(new("chatgpt",
                navigation ? settings.Current.NavigationModel : settings.Current.Model, id, receipt.BatchId,
                LlmCommunication.ActivityFor(state, chat, navigation, setup is not null, mapSearch, text),
                receipt.Applied ? "Applied" : "Superseded", "{}"));
            if (!chat) { LastRecommendation = receipt; Status = !receipt.Applied
                ? receipt.Text : "Reply ready. Game observations remain based on the last saved export."; }
            return receipt;
        }
        catch (Exception error)
        {
            feedback.Complete(false, error is RecommendationRejectedException);
            if (error is RecommendationRejectedException rejected)
                new SqliteLlmDebugStore(settings.Current.StateDirectory).Record(new("chatgpt",
                    navigation ? settings.Current.NavigationModel : settings.Current.Model,
                    id, rejected.BatchId, LlmCommunication.ActivityFor(state, chat, navigation, setup is not null, mapSearch, text),
                    "Rejected", rejected.Message + " Pending changes and previous advice are retained; no recovery review is required."));
            if (!chat && error is RecommendationRejectedException)
            {
                Status = "";
                throw;
            }
            var message = Characters.TryGetValue(id, out var current) && !current.Preferences.LlmRequestsEnabled
                ? ObservationEngine.LlmDisabledMessage
                : error is ProviderRejectedException or ProtocolException or TimeoutException ? error.Message
                : "AI request did not complete. Check sign-in, connectivity and Recovery; pending changes are retained.";
            if (!chat) Status = message;
            logger.LogWarning("AI request: {ErrorType}", error.GetType().Name);
            throw new ProviderRejectedException(message);
        }
        finally
        {
            if (navigation) navigationProgress = null;
            else if (!chat) adviceProgress = null;
            lane.Release();
        }
    }

    private async Task AutomaticAsync(string id, CancellationToken token)
    {
        try { await AskAsync(id, AutomaticRefresh.AssessmentQuestion, null, true, token); }
        catch (Exception error) when (error is ProviderRejectedException or OperationCanceledException) { }
    }

    public override async Task StopAsync(CancellationToken token)
    {
        // Complete cancellation bookkeeping before instance ownership can pass to another desktop.
        await shutdown.CancelAsync();
        await base.StopAsync(token);
        await requestGate.WaitAsync(token);
        requestGate.Release();
        await navigationGate.WaitAsync(token);
        navigationGate.Release();
        for (var i = 0; i < ChatWindow.Limit; i++) await chatGate.WaitAsync(token);
        chatGate.Release(ChatWindow.Limit);
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        shutdown.Cancel();
        engine.StateChanged -= Publish;
        base.Dispose();
        shutdown.Dispose();
    }

    public async Task RecoverAsync(string id)
    {
        if (Busy) throw new ProviderRejectedException("Wait for the current request before recovery.");
        await engine.RecoverAsync(id, CancellationToken.None);
        Status = "Uncertainty cleared. Pending gameplay changes are preserved.";
    }

    internal async Task ChangeChatWindowAsync(string id, ChatWindowCommand command)
    {
        await engine.ChangeChatWindowAsync(id, command, shutdown.Token);
    }

    internal async Task SaveNavigationOptionsAsync(string id, NavigationOptions options)
    {
        await engine.SaveNavigationOptionsAsync(id, options, CancellationToken.None);
        Status = "Travel options saved. Navigation recalculates locally.";
    }

    internal async Task CancelRequestedStepAsync(string id, string key)
    {
        Publish(await engine.CancelRequestedStepAsync(id, key, CancellationToken.None));
    }

    internal async Task SetNextStepCompleteAsync(string id,string key,bool complete)
    {
        Publish(await engine.SetNextStepCompleteAsync(id,key,complete,CancellationToken.None));
    }

    internal async Task SaveCharacterPreferencesAsync(string id,CharacterPreferences preferences)
    {
        await engine.SavePreferencesAsync(id,preferences,CancellationToken.None);
        if (preferences.GoalPreferences.Scope == "player") foreach (var other in Characters.Keys.Where(other => other != id))
            if (await engine.ReadAsync(other, CancellationToken.None) is { } refreshed) Publish(refreshed);
        Status=preferences.LlmRequestsEnabled ? "Character preferences saved. They apply to the next assessment." : ObservationEngine.LlmDisabledMessage;
    }

    internal async Task SaveMemoryReviewAsync(string id,string expected,PlayerMemoryChange change)
    {
        Publish(await engine.SaveMemoryReviewAsync(id,expected,change,CancellationToken.None));
        Status="Player memory saved locally. It applies to the next requested assessment.";
    }

    internal async Task<CharacterState> SaveObjectiveAsync(string id, string expected, ObjectiveCommand command)
    {
        var updated = await engine.SaveObjectiveAsync(id, expected, command, CancellationToken.None);
        Publish(updated); Status = "Objective saved locally. Update advice to apply it to a new shared journey.";
        return updated;
    }

    internal async Task<CharacterState> SaveStrategyAsync(string id, string expected, StrategyCommand command)
    {
        var updated = await engine.SaveStrategyAsync(id, expected, command, CancellationToken.None);
        Publish(updated);
        if (command.Scope == "player") foreach (var other in Characters.Keys.Where(other => other != id))
            if (await engine.ReadAsync(other, CancellationToken.None) is { } refreshed) Publish(refreshed);
        Status = "Gameplay profile saved locally. Update advice to apply it to a new shared journey.";
        return updated;
    }
}
