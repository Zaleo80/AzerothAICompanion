using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;

namespace AzerothAICompanion.Core;

public sealed class ChatGptAdvisor(ICodexRpc rpc, string model, string workspace, IReadOnlyList<AdvisorMap>? maps = null,
    Action<TokenUsageReport>? reportUsage = null, Action<LlmCommunication>? reportCommunication = null,
    Func<CharacterState, IEnumerable<GameDataRecord>>? referenceData = null, TimeProvider? clock = null,
    RetailAtlas? retailAtlas = null) : IAdvisor, INavigationRepairPolicy
{
    private long Now => (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();
    internal TimeSpan NotificationIdleTimeout {get;init;} = TimeSpan.FromMinutes(2);
    public bool Available => IntelligenceClient.CanPrepare;
    public bool CanRepairNavigation(bool automatic) => Available;
    private readonly ConcurrentDictionary<string, (string ThreadId, long Version,bool Pathfinding,string? ClientKey,TokenUsage? Usage,bool Refresh)> conversations = new();
    public const string GameBoundaryPolicy = "The addon only observes supported game context and exports it outward. "
        + "The application must never send commands, AI replies, scripts, macros, acknowledgements or gameplay input back into WoW. "
        + "Keep recommendations in Windows for permitted player-controlled actions. "
        + "Bypassing Blizzard's EULA, cheating, botting and exploiting bugs are prohibited. Never recommend or facilitate "
        + "these activities or work around game restrictions. Do not claim Blizzard approval. "
        + "Withheld or restricted player positions must remain unavailable; map identities and area names do not authorize estimating them. "
        + "Apply these as background behavior rules, not a reminder to append to player-facing replies. "
        + "If a request requires a prohibited action, briefly decline that action and offer a permitted alternative.";

    public async Task<Recommendation> RecommendAsync(CharacterState context, ContextUpdate update,
        CancellationToken cancellationToken)
    {
        if (context.CharacterId != update.CharacterId) throw new ProtocolException("Character identity mismatch.");
        if (!context.Preferences.LlmRequestsEnabled) throw new ProviderRejectedException(ObservationEngine.LlmDisabledMessage);
        if (!Available) throw new ProviderRejectedException(ObservationEngine.EngineUnavailable);
        cancellationToken.ThrowIfCancellationRequested();
        var gameContext = GameProduct.ResearchContext(context);
        var edition = GameProduct.Retail(context) ? "Retail" : "Forever";
        using var routeScope = GameProduct.Retail(context) ? RetailAtlas.PinRoutes(context,retailAtlas) : null;
        var editionMaps = context.CharacterId == ObservationEngine.GeneralChat ? null :
            maps?.Where(m => m.Edition == edition &&
                (!Uri.TryCreate(m.SourceUrl, UriKind.Absolute, out var url) ||
                    !GameProduct.ConflictingSource(url, GameProduct.Retail(context)))).ToList();
        // Filter only the request view. Keep the player's original local evidence intact.
        context = context with { Research = CharacterResearch.Read(context).Where(entry =>
            entry.ClientKey == SqliteKnowledgeStore.ClientKey(context)
            && Uri.TryCreate(entry.Location.SourceUrl, UriKind.Absolute, out var source)
            && !GameProduct.ConflictingSource(source, GameProduct.Retail(context))).ToList() };
        var effectivePlayerMemory = PlayerMemory.Context(context, update.ObservedAt);
        var playerContext = PlayerMemory.Project(context, update.ObservedAt);
        var images = ChatImages.Capture(update.ChatImages, update.Purpose == RequestPurpose.Chat);
        var referenceImages = NavigationMapImages.Capture(context, update, Now);
        void Trace(string stage, object payload) => reportCommunication?.Invoke(new("chatgpt", model, context.CharacterId,
            update.BatchId, update.Purpose == RequestPurpose.Chat ? "Chat"
                : NavigationRequests.IsNavigationOnly(update.Question, context) ? "Navigation" : "Advice",
            stage, images.Length == 0 && referenceImages.Length == 0 ? JsonSerializer.Serialize(payload, Protocol.Json)
                : SqliteLlmDebugStore.Sanitize(JsonSerializer.Serialize(payload, Protocol.Json))));
        GameDataSnapshot gameData;
        var capturedAt = Now;
        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var bank = context.Preferences.IsBankAlt && update.CharacterSetup is null;
        var knowledge = bank || context.WorldFacts is null || update.CharacterSetup is not null ? null : new KnowledgeRequest(context,update,capturedAt);
        if (update.CharacterSetup is not null || context.CharacterId == ObservationEngine.GeneralChat)
            gameData = new([], SqliteKnowledgeStore.ClientKey(context), capturedAt);
        else
        using (RouteSources.Pin(context))
        using (PublicReferenceAssets.Pin())
        {
            var records = GameDataReferences.Capture(context).Concat(GameDataSnapshot.CharacterRecords(context, capturedAt));
            if (knowledge is not null) records=records.Concat(knowledge.Records);
            if (referenceData is not null) records = records.Concat(referenceData(context));
            else records = records.Concat((editionMaps ?? []).Select(map => new GameDataRecord("maps", map.Id.ToString(), map.Name,
                map, new("Available renderer map metadata; source build unspecified") { Edition = map.Edition }, map.Id)));
            gameData = new(records, SqliteKnowledgeStore.ClientKey(context), capturedAt);
        }
        if (await SubscriptionAccount.AccountStatusAsync(rpc, cancellationToken) != "chatgpt")
            throw new ProviderRejectedException("Sign in with ChatGPT in bridge setup. API-key authentication is not supported and will not be used as a fallback.");

        var chat = update.Purpose == RequestPurpose.Chat;
        var navigation = !chat && NavigationRequests.IsNavigationOnly(update.Question, context);
        var navigationScope = navigation ? NavigationRequestContext.For(context, Now, retailAtlas: retailAtlas) : null;
        if (navigationScope is not null) referenceImages = referenceImages.Where(map => navigationScope.MapIds.Contains(map.MapId)).ToArray();
        var navigationRepair = navigation && update.Question?.EndsWith(NavigationRequests.RepairSuffix, StringComparison.Ordinal) == true;
        var strategicTools = bank || navigation ? null : new StrategicToolSession(context, update, capturedAt);
        var full = bank || navigation || chat || update.Type == "snapshot" || context.RequestsSinceRefresh >= 8
            || !conversations.TryGetValue(update.CharacterId, out var active)
            || active.Refresh || active.Version != update.BaseVersion || context.ProviderResponseId != "codex:" + active.ThreadId
            || active.Pathfinding!=context.NavigationOptions.Enabled
            || active.ClientKey!=SqliteKnowledgeStore.ClientKey(context);
        var task = bank ? (chat ? "bankChat" : "bank") : update.CharacterSetup is not null ? "setup"
            : navigation ? "navigation" : chat ? "chat" : "advice";
        var spec = new TaskSpec(1, Guid.NewGuid(), task, context.NavigationOptions.Enabled,
            navigation && RouteSources.Available(context), (navigation ? navigationScope!.FilterMaps(editionMaps) : editionMaps)?.Count > 0,
            context.Preferences.BankAlt?.HasBankAlt == true, GameProduct.Retail(context), navigationRepair,
            RoutineAdvice(context, update), MainAdvice.Limit(context), !full);
        var plan = await IntelligenceClient.PrepareAsync(spec, cancellationToken);
        string threadId;
        int toolBytes = 0;
        if (full)
        {
            var instructions = plan.Instructions + (context.CharacterId == ObservationEngine.GeneralChat
                ? "\nNo game edition is selected. Ask which edition applies before giving edition-specific guidance."
                : "\nUse only sources explicitly applicable to " + (spec.Retail ? "Retail" : "Forever")
                    + " and verify version and build against gameContext for every lookup. Exclude ambiguous and mixed-edition facts.");
            var dynamicTools = plan.Tools.Contains("lookup") ? GameDataToolSession.Definitions() : new JsonArray();
            foreach (var tool in StrategicToolSession.Definitions().OfType<JsonObject>())
            {
                var group = tool["name"]!.GetValue<string>() switch
                {
                    "strategy_propose_goals" => "goals",
                    "strategy_propose_session" => "session",
                    _ => "strategy"
                };
                if (plan.Tools.Contains(group)) dynamicTools.Add(tool.DeepClone());
            }
            if (reportCommunication is not null) toolBytes = JsonSerializer.SerializeToUtf8Bytes(dynamicTools, Protocol.Json).Length;
            var threadRequest = new
            {
                model, modelProvider = "openai", cwd = workspace, ephemeral = true,
                sandbox = "read-only", approvalPolicy = "never", serviceTier = "default",
                baseInstructions = instructions, developerInstructions = "",
                dynamicTools,
                config = new Dictionary<string, object> { ["web_search"] = "live" }
            };
            Trace("Instructions", new { method = "thread/start", parameters = threadRequest });
            var started = await rpc.RequestAsync("thread/start", threadRequest, cancellationToken);
            Trace("Thread started", started);
            threadId = started["thread"]?["id"]?.GetValue<string>()
                ?? throw new ProtocolException("Codex did not create an advisor conversation.");
        }
        else threadId = conversations[update.CharacterId].ThreadId;
        var inputStarted=System.Diagnostics.Stopwatch.GetTimestamp();
        var setupDraft = update.CharacterSetup?.Draft;
        var intent = !bank && !chat && !navigation ? StrategicPlanning.Capture(context, update.ObservedAt) : null;
        var input = navigation ? "" : bank ? JsonSerializer.Serialize(new
        {
            gameContext,
            context.CharacterId, sections = CompactAdviceContext.Sections(context, null, plan.SectionLimit, plan.ScalarLimit),
            carriedBags = CompactAdviceContext.ChatBags(context), gameData = gameData.Index,
            inventorySpace = CompactAdviceContext.InventorySummary(context, new HashSet<int>()),
            constraints = GoalPreferences.Effective(context).HardConstraints,
            question = chat ? update.Question : "Review stock and recommend profitable dispositions."
        }, Protocol.Json) : setupDraft is not null ? JsonSerializer.Serialize(new
        {
            characterSetup = new
            {
                gameContext,
                description = setupDraft.Playstyle?.Describe(),
                goals = GoalSuggestions.Current(setupDraft.GoalPreferences).Select(item => new
                {
                    item.Id, item.Title, item.Description, item.Kind, item.Timing, item.Status,
                    item.Origin, item.SourceQuote, item.Complementary, item.ParentId,
                    balance = setupDraft.GoalPreferences.Goals.Where(goal => goal.Id == item.Id)
                        .Select(goal => new { goal.Locked, goal.Weight, goal.ObjectiveId }).FirstOrDefault()
                }),
                setupDraft.GoalPreferences.HardConstraints
            }
        }, Protocol.Json) : full ? JsonSerializer.Serialize(new
        {
            gameContext,
            context.CharacterId, sections = CompactAdviceContext.Sections(context, null, plan.SectionLimit, plan.ScalarLimit),
            sessionActivity = SessionActivity.Context(context),
            recentConversation = chat ? ConversationHistory.ManualProviderContext(context) : ConversationHistory.BackgroundProviderContext(context),
            effectivePlayerMemory,
            gameData = gameData.Index, priorResearch = knowledge?.Summary,
            currentLocation = chat ? update.ChatLocation : null,
            carriedBags = CompactAdviceContext.ChatBags(context),
            selectedObjective = chat ? update.ChatObjective : null,
            chatMapAnnotations = chat ? ChatMapAnnotations.Read(context, Now) : null,
            cachedChatNavigation = chat && ChatJourneys.Current(context, context.ChatJourney, Now) ? context.ChatJourney!.Network : null,
            observedEvents = update.Events.Where(e=>e.Kind!="bag_gear_changed").ToList(),
            routineBagChanges = update.Events.Count(e=>e.Kind=="bag_gear_changed"),
            playerSuppliedNotes = playerContext.PlayerNotes,
            currentAdvice = ItemRetention.Current(context.Advice, context) with { StrategicReview = null, JourneyReview = null, PreparationReview = null },
            progressionVoice = !chat && !navigation ? CharacterVoice.Context(playerContext) : null,
            preparationPlanning = !chat && !navigation ? CompactAdviceContext.Preparation(context, gameData.CapturedAt) : null,
            journeyPlanningPolicy = plan.Journey,
            questAreas = task is "advice" or "chat" ? QuestAreas.Context(context, capturedAt) : null,
            inventorySpace = chat ? CompactAdviceContext.InventorySummary(context) : null,
            strategicIntent = intent,
            playerObjectives = chat ? CompactAdviceContext.ChatObjectives(context,update.ObservedAt)
                : CompactAdviceContext.Objectives(context, update.ObservedAt),
            strategicContext = chat ? CompactAdviceContext.ChatStrategy(context,update.ObservedAt)
                : CompactAdviceContext.Strategy(context, update.ObservedAt),
            questPlanning = QuestDifficulty.PlanningContext(context), persistentPlan = context.Plan,
            opportunisticQuestIds = context.OpportunisticQuestIds,
            abandonQuestIds = context.SuggestedAbandonQuestIds,
            characterPreferences = CompactAdviceContext.Preferences(playerContext.Preferences),
            requestedSteps = RequestedSteps.Context(context, Now),
            nextStepChecklist = chat ? NextStepChecklist.Current(context, Now).Select(check => new
                { check.Number, check.Text, check.CreatedAt, check.CompletedAt, check.CompletionSource, check.ManualOnly, check.Requirements })
                : CompactAdviceContext.Checklist(context,Now), travelPlanning = CompactAdviceContext.Travel(context,gameData),
            pathfindingEnabled = context.NavigationOptions.Enabled, update.Question
        }, Protocol.Json) : DeltaInput(context, update, gameData, knowledge, intent!, plan, gameContext);
        JsonNode? measuredScope=null;
        if (navigation)
        {
            var navigationInput = JsonNode.Parse(NavigationRequests.Input(context, Now, referenceImages, navigationRepair, navigationScope))!.AsObject();
            navigationInput["gameContext"] = JsonSerializer.SerializeToNode(gameContext, Protocol.Json);
            measuredScope=navigationInput["researchScope"];
            // Retail supplies a bounded lookup index. Keep full catalogues out of requests.
            if (navigationScope?.Atlas is null) navigationInput.Remove("flightReferences");
            navigationInput["gameData"] = JsonSerializer.SerializeToNode(gameData.Index, Protocol.Json);
            if (SessionActivity.Context(context) is { } focus) navigationInput["sessionActivity"] = focus;
            input = navigationInput.ToJsonString(Protocol.Json);
        }
        var schema = bank ? BankAdvice.Schema() : setupDraft is not null ? JsonNode.Parse("""
            {"type":"object","properties":{"text":{"type":"string","maxLength":1000}},"required":["text"],"additionalProperties":false}
            """)!.AsObject() : navigation ? NavigationRequests.Schema() : chat ? ChatFormat.Schema(context.NavigationOptions.Enabled) : AdviceFormat.Schema(false);
        if (intent is not null) StrategicPlanning.ConstrainReview(schema["properties"]!["strategicReview"]!, intent);
        if (knowledge is not null) WorldFinding.AddSchema(schema);
        if (update.ConcurrentActivities is { Length: > 0 } activities)
        {
            var payload = JsonNode.Parse(input)!.AsObject();
            payload["otherRequestsInProgressAtCapture"] = JsonSerializer.SerializeToNode(activities, Protocol.Json);
            input = payload.ToJsonString(Protocol.Json);
        }
        var budget = RequestContextBudget.For(task);
        input = budget.Project(input, context, full ? null : update.Sections, plan);
        if (reportCommunication is not null)
            Trace("Context budget", budget.Measure(input, plan, schema, toolBytes));
        RuntimeMeasurements.Record("Provider input",System.Diagnostics.Stopwatch.GetElapsedTime(inputStarted).TotalMilliseconds,System.Text.Encoding.UTF8.GetByteCount(input));
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = input });
        foreach (var image in images) content.Add(new JsonObject { ["type"] = "image", ["url"] = image.DataUrl });
        foreach (var map in referenceImages) content.Add(new JsonObject { ["type"] = "image", ["url"] = map.Image.DataUrl });
        using var subscription = rpc.SubscribeNotifications(threadId);
        var lookups=0;
        var tools = new GameDataToolSession(gameData, (stage,payload) =>
        {
            if (stage=="Local data lookup") Interlocked.Increment(ref lookups);
            Trace(stage,payload);
        }, strategicTools,compactItems:!navigation);
        using var toolScope = rpc.RegisterTools(threadId, tools, cancellationToken);
        var turnRequest = new
        {
            threadId, input = content,
            effort = plan.Effort,
            outputSchema = schema, serviceTierForTurn = "default"
        };
        Trace("Request", new { method = "turn/start", parameters = turnRequest });
        var turn = await rpc.RequestAsync("turn/start", turnRequest, cancellationToken);
        Trace("Accepted", turn);
        var turnId = turn["turn"]?["id"]?.GetValue<string>()
            ?? throw new ProtocolException("Codex did not return a turn identifier.");
        toolScope.BindTurn(turnId);
        var usageScope = "thread:" + threadId + ":turn:" + turnId;
        reportUsage?.Invoke(new("chatgpt", usageScope, null));
        string? response = null;
        var research = false;
        TokenUsage? cumulative = null;
        long lastInput=0, contextWindow=0;
        var searches=0;
        using var idle = new CancellationTokenSource(NotificationIdleTimeout);
        using var maximum = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,idle.Token,maximum.Token);
        var completed = false;
        string? routeResult=null;
        try
        {
            await foreach (var notification in subscription.ReadAllAsync(timeout.Token))
            {
                var parameters = notification["params"];
                if (parameters?["threadId"]?.GetValue<string>() != threadId) continue;
                // Another concurrent turn cannot keep this request waiting indefinitely.
                if (parameters?["turnId"]?.GetValue<string>()==turnId || parameters?["turn"]?["id"]?.GetValue<string>()==turnId)
                    idle.CancelAfter(IdleLimit(!chat && !navigation, searches, lastInput, contextWindow));
                var method = notification["method"]?.GetValue<string>();
                if (method == "thread/tokenUsage/updated" && parameters?["turnId"]?.GetValue<string>() == turnId)
                    Trace("Usage", notification);
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() is "webSearch" or "agentMessage")
                    Trace(parameters["item"]!["type"]!.GetValue<string>() == "webSearch" ? "Search" : "Response", notification);
                if (method == "thread/tokenUsage/updated" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && TokenUsage.Read(parameters["tokenUsage"]?["total"]) is { } usage)
                {
                    cumulative=usage;
                    if (TokenUsage.Read(parameters["tokenUsage"]?["last"]) is {} last)
                        lastInput=last.InputTokens;
                    if (long.TryParse(parameters["tokenUsage"]?["modelContextWindow"]?.ToString(),out var window) && window>0)
                        contextWindow=window;
                    idle.CancelAfter(IdleLimit(!chat && !navigation, searches, lastInput, contextWindow));
                    reportUsage?.Invoke(new("chatgpt", "thread:" + threadId, usage, usageScope));
                }
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() == "webSearch")
                {
                    searches++;
                    research = true;
                    knowledge?.ObserveSearch(parameters["item"]!);
                }
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() == "agentMessage")
                    response = parameters["item"]?["text"]?.GetValue<string>();
                if (method != "turn/completed" || parameters?["turn"]?["id"]?.GetValue<string>() != turnId) continue;
                Trace("Turn completed", notification);
                if (parameters["turn"]?["status"]?.GetValue<string>() != "completed")
                    throw new ProtocolException("ChatGPT did not complete this assessment. Check plan limits or sign-in; the pending batch is retained.");
                completed = true;
                var answer = response is null ? null : JsonNode.Parse(response)?.AsObject();
                if (navigation) answer = NavigationRequests.ExpandResponse(answer)?.AsObject();
                if (!bank && !chat && !navigation && answer?["strategicReview"] is null)
                    throw new ProtocolException("The assessment omitted its strategic goal review; pending changes are retained.");
                if (!bank && !chat && !navigation && answer?["strategy"] is null)
                    throw new ProtocolException("The assessment omitted its shared strategic plan; pending changes are retained.");
                var (text, sections) = bank ? (BankAdvice.Read(answer, context), (AdviceSections?)null) : chat ? (ChatFormat.Parse(answer), (AdviceSections?)null) : AdviceFormat.Parse(answer);
                if (!navigation && sections?.SessionChoices is { Count: >= 2 } choices && answer?["sessionReview"] is JsonObject review)
                    sections = sections with { SessionChoices = await AdventureChoice.RankAlternativesAsync(context, choices, review, cancellationToken) };
                var sources = new List<Citation>();
                foreach (var source in answer?["sources"]?.AsArray() ?? [])
                {
                    var url = source?["url"]?.GetValue<string>();
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                    {
                        if (context.CharacterId != ObservationEngine.GeneralChat && GameProduct.ConflictingSource(uri, spec.Retail))
                            throw new ProtocolException("A cited source targets a different game edition. Previous guidance is retained.");
                        sources.Add(new(source?["title"]?.GetValue<string>() ?? url!, url!));
                    }
                }
                var previous = conversations.GetValueOrDefault(update.CharacterId);
                var requestUsage = full ? cumulative : previous.ThreadId==threadId ? TokenUsage.Difference(cumulative,previous.Usage) : null;
                var findings = knowledge?.Collect(answer,sources,Now,Trace,tools.RetrievedFacts,requestUsage) ?? [];
                if (bank)
                {
                    var bankReview = new Recommendation(text, sources.Distinct().ToList(), "codex:" + threadId, true,
                        research, Advice: chat ? null : new(Inventory: text), MapPins: []);
                    Measure(bankReview, requestUsage);
                    return bankReview;
                }
                if (!chat && !navigation) conversations[update.CharacterId] = (threadId, update.SnapshotVersion,context.NavigationOptions.Enabled,SqliteKnowledgeStore.ClientKey(context),cumulative,RefreshThread(lastInput,contextWindow));
                if (chat)
                {
                    if (setupDraft is not null)
                    {
                        var analysis = new Recommendation(text, [], "codex:" + threadId, full, research)
                            { SetupSuggestions = strategicTools!.SetupSuggestions };
                        Measure(analysis, requestUsage);
                        return analysis;
                    }
                    var reply = new Recommendation(text, sources.Distinct().ToList(), "codex:" + threadId, full, research,
                    MapPins: AdviceFormat.ReadPins(answer, sources, research),
                    ChatJourney: ChatJourneys.Read(answer, context, sources, research, Now),
                    Memory: PlayerMemory.Read(answer)) { StepEdits = answer?["stepEdits"]?.Deserialize<List<StepEdit>>(Protocol.Json) ?? [],
                        Findings = findings,
                        StrategicToolProposals = strategicTools?.ObjectiveProposals ?? [], ToolPreferenceProposal = strategicTools?.PreferenceProposal,
                        ToolDevelopment = strategicTools?.Development, ExplicitSessionCommand = strategicTools?.ExplicitSessionCommand };
                    Measure(reply,requestUsage);
                    return reply;
                }
                var recommendation = new Recommendation(text, sources.Distinct().ToList(), "codex:" + threadId, full, research, sections,
                    AdviceFormat.ReadPins(answer, sources, research), AdviceFormat.ReadPlan(answer),
                    NavigationMapImages.PreserveExpiry(NavigationNetworks.Read(answer, sources, research, context,
                        Now, NavigationRequests.IsNavigationOnly(update.Question,context), reuseCachedGraph: navigation), referenceImages),
                    OpportunisticQuestIds: AdviceFormat.ReadPlan(answer,"opportunisticQuestIds"),
                    AbandonQuestIds: AdviceFormat.ReadPlan(answer,"abandonQuestIds"));
                if (navigation) recommendation = ReplyEvidence.ValidateNavigation(recommendation,answer?["navigationNetwork"]);
                if (!navigation) recommendation = recommendation with { Findings = findings, StrategyResponse = StrategicResponseFormat.Read(answer?["strategy"]),
                    StrategicToolProposals = strategicTools?.ObjectiveProposals ?? [], ToolPreferenceProposal = strategicTools?.PreferenceProposal,
                    ToolDevelopment = strategicTools?.Development, ExplicitSessionCommand = strategicTools?.ExplicitSessionCommand };
                if (!navigation)
                {
                    recommendation = ReplyEvidence.Reconcile(context,recommendation,answer,Now,Trace);
                    ProgressionItineraries.ValidateBindings(context,recommendation,Now);
                    JourneyPlanning.Validate(context, recommendation);
                    recommendation = StrategicPlanning.Bind(context, recommendation, update.ObservedAt);
                }
                var result = NavigationRequests.Normalize(recommendation,update.Question,context);
                if (navigation) routeResult=result.NavigationNetwork is null ? "No route" : "Validated network";
                Measure(result,requestUsage);
                return result;

                void Measure(Recommendation result,TokenUsage? requestUsage) => Trace("Request outcome", new {
                    searches, lookups, lookupResultBytes = tools.ResultBytes, lastInput, contextWindow, full,
                    refreshNext = !chat && !navigation && RefreshThread(lastInput,contextWindow),
                    result.UnresolvedBindings,result.NoRouteEvidence,
                    durationMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                    inputBytes = System.Text.Encoding.UTF8.GetByteCount(input), requestUsage, research,
                    citations = result.Sources.Count, candidates = findings.Count,
                    stepsChanged = navigation || chat ? (bool?)null : result.Advice?.NextSteps is {Length:>0} steps
                        && steps != context.Advice.NextSteps,
                    nodes = result.NavigationNetwork?.Nodes.Count, edges = result.NavigationNetwork?.Edges.Count
                });
            }
            throw new ProtocolException("ChatGPT disconnected before completing the assessment.");
        }
        catch (Exception error) when (completed && error is ProtocolException or JsonException)
        {
            if (!chat && !navigation) conversations.TryRemove(update.CharacterId, out _);
            throw new RecommendationRejectedException(update.BatchId, error is ProtocolException ? error.Message
                : "The completed ChatGPT reply had invalid structured data. Pending changes are retained.");
        }
        catch (OperationCanceledException) when (!completed && timeout.IsCancellationRequested)
        {
            // Interrupt only this accepted turn. Cancellation cannot recall already transmitted context.
            var interrupted = false;
            using var interruptTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await rpc.RequestAsync("turn/interrupt", new { threadId, turnId }, interruptTimeout.Token);
                interrupted = true;
                Trace("Interrupted", new { threadId, turnId });
            }
            catch (Exception error) when (error is IOException or ProtocolException or ProviderRejectedException
                or OperationCanceledException or TimeoutException or InvalidOperationException)
            { Trace("Interrupt failed", new { threadId, turnId, ErrorType = error.GetType().Name }); }
            var prior = conversations.GetValueOrDefault(update.CharacterId);
            var requestUsage = full ? cumulative : prior.ThreadId==threadId ? TokenUsage.Difference(cumulative,prior.Usage) : null;
            if (!chat && !navigation) conversations.TryRemove(update.CharacterId, out _);
            if(!cancellationToken.IsCancellationRequested)
            {
                var message=idle.IsCancellationRequested
                    ? "ChatGPT stopped reporting progress. The request was stopped after the inactivity limit. Review ChatGPT → Recovery before trying again."
                    : "ChatGPT exceeded the ten-minute request limit. Review ChatGPT → Recovery before trying again.";
                Trace("Timeout",new { Reason=idle.IsCancellationRequested?"No progress":"Maximum duration",threadId,turnId,
                    idleSeconds=IdleLimit(!chat && !navigation,searches,lastInput,contextWindow).TotalSeconds,
                    durationMs=(long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                    searches, lookups, lookupResultBytes = tools.ResultBytes, lastInput, contextWindow, full, requestUsage, responseReceived=response is not null });
                throw new TimeoutException(message);
            }
            if (interrupted) throw new InterruptedTurn(cancellationToken);
            throw;
        }
        finally
        {
            if (navigation) Trace("Navigation measurement", new {
                outcome=routeResult ?? (completed ? "Rejected" : "Interrupted"),
                durationMs=(long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                inputBytes=System.Text.Encoding.UTF8.GetByteCount(input), searches, lookups,
                usage=cumulative, repair=navigationRepair, scope=measuredScope
            });
        }
    }

    internal static bool RoutineAdvice(CharacterState state, ContextUpdate update) =>
        state.AssessedAt>0 && state.Advice.Itinerary is { Structured:true } && !PlayerObjectives.PlanChanged(state)
        && update.Events.Count>0 && update.Events.Any(e=>PriorityScheduling.IsQuestChange(e.Kind))
        && update.Events.All(e=>e.Kind=="session_ended" || !PriorityScheduling.IsPriority(e.Kind) || PriorityScheduling.IsQuestChange(e.Kind));

    // Allow a busy research turn time to finish structured output after its last tool round.
    // Silent starts, Chat, navigation and the absolute turn deadline are unchanged.
    internal TimeSpan IdleLimit(bool advice, int searches, long lastInput, long window) =>
        advice && searches>0 && RefreshThread(lastInput,window)
            ? NotificationIdleTimeout + NotificationIdleTimeout/2 : NotificationIdleTimeout;

    // The total includes repeated tool rounds. The final prompt size measures
    // how much history would be carried into the next authorized assessment.
    internal static bool RefreshThread(long lastInput,long window) =>
        lastInput>0 && window>0 && lastInput>=window*0.15;

    private string DeltaInput(CharacterState context, ContextUpdate update, GameDataSnapshot gameData, KnowledgeRequest? knowledge,
        PlanningIntentSnapshot intent, Plan plan, object gameContext)
    {
        var playerContext = PlayerMemory.Project(context, update.ObservedAt);
        var input = JsonSerializer.SerializeToNode(update, Protocol.Json)!.AsObject();
        input["gameContext"] = JsonSerializer.SerializeToNode(gameContext, Protocol.Json);
        input["events"] = JsonSerializer.SerializeToNode(update.Events.Where(e=>e.Kind!="bag_gear_changed"),Protocol.Json);
        input["sessionActivity"] = SessionActivity.Context(context);
        input["routineBagChanges"] = update.Events.Count(e=>e.Kind=="bag_gear_changed");
        input["sections"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Sections(context, update.Sections, plan.SectionLimit, plan.ScalarLimit),Protocol.Json);
        input["playerSuppliedNotes"] = JsonSerializer.SerializeToNode(playerContext.PlayerNotes, Protocol.Json);
        input["effectivePlayerMemory"] = JsonSerializer.SerializeToNode(PlayerMemory.Context(context, update.ObservedAt), Protocol.Json);
        input["gameData"] = JsonSerializer.SerializeToNode(gameData.Index, Protocol.Json);
        if(knowledge is not null) input["priorResearch"]=JsonSerializer.SerializeToNode(knowledge.Summary,Protocol.Json);
        input["questPlanning"] = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(context), Protocol.Json);
        if (plan.Task == "advice")
            input["questAreas"] = JsonSerializer.SerializeToNode(QuestAreas.Context(context, gameData.CapturedAt), Protocol.Json);
        input["persistentPlan"] = JsonSerializer.SerializeToNode(context.Plan, Protocol.Json);
        input["opportunisticQuestIds"] = JsonSerializer.SerializeToNode(context.OpportunisticQuestIds, Protocol.Json);
        input["abandonQuestIds"] = JsonSerializer.SerializeToNode(context.SuggestedAbandonQuestIds, Protocol.Json);
        input["characterPreferences"] = CompactAdviceContext.Preferences(playerContext.Preferences);
        input["requestedSteps"] = JsonSerializer.SerializeToNode(RequestedSteps.Context(context, Now),Protocol.Json);
        input["nextStepChecklist"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Checklist(context,Now),Protocol.Json);
        input["stepPolicy"] = plan.Step;
        input["journeyPlanningPolicy"] = plan.Journey;
        input["strategicIntent"] = JsonSerializer.SerializeToNode(intent, Protocol.Json);
        input["playerObjectives"] = CompactAdviceContext.Objectives(context, update.ObservedAt);
        input["strategicContext"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Strategy(context, update.ObservedAt), Protocol.Json);
        input["progressionVoice"] = CharacterVoice.Context(playerContext);
        input["preparationPlanning"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Preparation(context, gameData.CapturedAt),Protocol.Json);
        input["carriedBags"] = JsonSerializer.SerializeToNode(CompactAdviceContext.ChatBags(context), Protocol.Json);
        input["currentAdvice"] = JsonSerializer.SerializeToNode(ItemRetention.Current(context.Advice, context) with { StrategicReview = null, JourneyReview = null, PreparationReview = null }, Protocol.Json);
        input["travelPlanning"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Travel(context,gameData), Protocol.Json);
        input["pathfindingEnabled"] = context.NavigationOptions.Enabled;
        return input.ToJsonString(Protocol.Json);
    }
}
