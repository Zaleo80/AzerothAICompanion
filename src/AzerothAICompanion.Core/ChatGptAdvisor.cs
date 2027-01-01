using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;

namespace AzerothAICompanion.Core;

public sealed class ChatGptAdvisor(ICodexRpc rpc, string model, string workspace, IReadOnlyList<AdvisorMap>? maps = null,
    Action<TokenUsageReport>? reportUsage = null, Action<LlmCommunication>? reportCommunication = null,
    Func<CharacterState, IEnumerable<GameDataRecord>>? referenceData = null, TimeProvider? clock = null,
    RetailAtlas? retailAtlas = null, string? effortOverride = null) : IAdvisor, INavigationRepairPolicy
{
    private long Now => (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds();
    internal TimeSpan NotificationIdleTimeout {get;init;} = TimeSpan.FromMinutes(2);
    internal TimeSpan ResearchIdleTimeout { get; init; } = TimeSpan.FromMinutes(5);
    internal TimeSpan TurnLimit { get; init; } = TimeSpan.FromMinutes(10);
    internal TimeSpan AdviceWritingGrace { get; init; } = TimeSpan.FromMinutes(5);
    public bool Available => IntelligenceClient.CanPrepare;
    public bool CanRepairNavigation(bool automatic) => Available;
    private sealed record Conversation(string ThreadId, long Version, bool Pathfinding, string? ClientKey,
        TokenUsage? Usage, bool Refresh, long Occupied, ModelWindows Session);
    private readonly ConcurrentDictionary<string, Conversation> conversations = new();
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
        using var routeScope = GameProduct.Retail(context) ? RetailAtlas.PinRoutes(context,retailAtlas) : PublicNavigationData.Pin();
        var editionMaps = context.CharacterId == ObservationEngine.GeneralChat ? null :
            maps?.Where(m => m.Edition == edition &&
                (!Uri.TryCreate(m.SourceUrl, UriKind.Absolute, out var url) ||
                    !GameProduct.ConflictingSource(url, GameProduct.Retail(context)))).ToList();
        // Filter only the request view. Keep the player's original local evidence intact.
        var capturedAt = Now;
        var researchView = CharacterResearch.Read(context);
        if (update.Purpose == RequestPurpose.Assessment && update.CharacterSetup is null && !context.Preferences.IsBankAlt
            && !NavigationRequests.IsNavigationOnly(update.Question,context))
            researchView.AddRange(ResearchMapPins.JourneyStops(context,capturedAt));
        context = context with { Research = researchView.Where(entry =>
            !AdviceMaps.Conflicts(editionMaps, entry.Location.MapId, entry.Location.Name)
            && entry.ClientKey == SqliteKnowledgeStore.ClientKey(context)
            && Uri.TryCreate(entry.Location.SourceUrl, UriKind.Absolute, out var source)
            && !GameProduct.ConflictingSource(source, GameProduct.Retail(context))).ToList() };
        var effectivePlayerMemory = PlayerMemory.Context(context, update.ObservedAt);
        var playerContext = PlayerMemory.Project(context, update.ObservedAt);
        var images = ChatImages.Capture(update.ChatImages, update.Purpose == RequestPurpose.Chat);
        var referenceImages = NavigationMapImages.Capture(context, update, Now);
        var chat = update.Purpose == RequestPurpose.Chat;
        var navigation = !chat && NavigationRequests.IsNavigationOnly(update.Question, context);
        var activity = LlmCommunication.ActivityFor(context, chat, navigation, update.CharacterSetup is not null,
            update.MapSearch, update.Question);
        void Trace(string stage, object payload) => reportCommunication?.Invoke(new("chatgpt", model, context.CharacterId,
            update.BatchId, activity,
            stage, images.Length == 0 && referenceImages.Length == 0 ? JsonSerializer.Serialize(payload, Protocol.Json)
                : SqliteLlmDebugStore.Sanitize(JsonSerializer.Serialize(payload, Protocol.Json))));
        GameDataSnapshot gameData;
        var startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var mapSearch = update.MapSearch && update.Purpose == RequestPurpose.Chat && update.CharacterSetup is null;
        var chatDestination = chat && !mapSearch && update.CharacterSetup is null && NavigationRequests.HasChatDestination(update.Question);
        var localRoute = chatDestination && RouteSources.Available(context);
        var bank = context.Preferences.IsBankAlt && update.CharacterSetup is null && !mapSearch && !navigation && !chatDestination;
        var lookupOnly = bank || mapSearch || localRoute;
        var knowledge = lookupOnly || context.WorldFacts is null || update.CharacterSetup is not null ? null : new KnowledgeRequest(context,update,capturedAt);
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

        var navigationScope = navigation ? NavigationRequestContext.For(context, Now, retailAtlas: retailAtlas) : null;
        if (navigationScope is not null) referenceImages = referenceImages.Where(map => navigationScope.MapIds.Contains(map.MapId)).ToArray();
        var navigationRepair = navigation && update.Question?.EndsWith(NavigationRequests.RepairSuffix, StringComparison.Ordinal) == true;
        var strategicTools = lookupOnly || navigation ? null : new StrategicToolSession(context, update, capturedAt);
        var windows = ModelWindows.For(rpc);
        var active = conversations.GetValueOrDefault(update.CharacterId);
        var full = bank || navigation || chat || update.Type == "snapshot" || context.RequestsSinceRefresh >= 8
            || active is null || active.Session != windows
            || active.Refresh || active.Version != update.BaseVersion || context.ProviderResponseId != "codex:" + active.ThreadId
            || active.Pathfinding!=context.NavigationOptions.Enabled
            || active.ClientKey!=SqliteKnowledgeStore.ClientKey(context);
        var task = bank ? (chat ? "bankChat" : "bank") : update.CharacterSetup is not null ? "setup"
            : navigation || localRoute ? "navigation" : chat ? "chat" : "advice";
        var checkEvidence = task is "chat" or "advice" or "bank" or "bankChat";
        var receipts = knowledge?.Receipts ?? new ResearchCheck();
        bool SupportsCachedFact(string url, IReadOnlySet<string> retrieved) =>
            knowledge?.Supports(url, retrieved, Now) == true;
        var spec = new TaskSpec(1, Guid.NewGuid(), task, context.NavigationOptions.Enabled,
            localRoute || navigation && RouteSources.Available(context), (navigation ? navigationScope!.FilterMaps(editionMaps) : editionMaps)?.Count > 0,
            context.Preferences.BankAlt?.HasBankAlt == true, GameProduct.Retail(context), navigationRepair,
            RoutineAdvice(context, update), MainAdvice.Limit(context), !full);
        var plan = await IntelligenceClient.PrepareAsync(spec, cancellationToken);
        var travelEnabled = task == "advice" && context.NavigationOptions.Enabled && plan.Tools.Contains("lookup");
        AdviceTravelLookup? travel = null;
        string threadId;
        int toolBytes = 0, instructionBytes = 0;
        if (full)
        {
            var instructions = plan.Instructions + (context.CharacterId == ObservationEngine.GeneralChat
                ? "\nNo game edition is selected. Ask which edition applies before giving edition-specific guidance."
                : "\nUse only sources explicitly applicable to " + (spec.Retail ? "Retail" : "Forever")
                    + " and verify version and build against gameContext for every lookup. Exclude ambiguous and mixed-edition facts.");
            if (context.CharacterId != ObservationEngine.GeneralChat && task != "setup")
                instructions += "\n" + CharacterVoice.ReplyStyle;
            if (!bank && !mapSearch && !localRoute && update.CharacterSetup is null)
                instructions += "\nUse acceptedPlanLinks as background for the same itinerary. Respect shared prerequisites, item needs and spending across domains. Missing cost is unknown. A plan proves neither location nor completion. "
                    + (navigation ? "Research only requested destinations by displayStep. Keep the order and budget. Never add stops for other benefits."
                        : chat ? "Relate relevant answers to the current step and its other benefits. Distinguish current location from origin and destination. Keep independent Chat routes and their numbering separate."
                        : "Reassess links against current evidence. Verify missing decision-critical facts by web search with applicable citations. Defer unsupported actions without discarding independent supported steps.");
            if (mapSearch)
                instructions += "\nSearch the web for the requested entity and verify its exact location and applicable version. Return every supported matching pin with its cited coordinate source. Leave unsupported positions out.";
            instructions += "\n" + AssessmentContract.Guidance(mapSearch ? "mapSearch" : task);
            if (localRoute)
                instructions += "\nThis is one explicit Chat destination lookup. For each missing step perform live web search now. "
                    + "Verify the destination against gameContext and cite the exact coordinate source. A local lookup or supplied URL alone cannot authorize a new Chat route. "
                    + "Use live game sources only. Exclude PTR, forever-ptr, beta and Classic URLs, including guides. "
                    + "Only return sourced destination nodes and manual stops. Windows solves walking locally. If unresolved, explain in text.";
            var dynamicTools = plan.Tools.Contains("lookup") ? GameDataToolSession.Definitions() : new JsonArray();
            foreach (var tool in StrategicToolSession.Definitions(update.CharacterSetup).OfType<JsonObject>())
            {
                var group = tool["name"]!.GetValue<string>() switch
                {
                    "strategy_propose_goals" => "goals",
                    "strategy_propose_session" => "session",
                    _ => "strategy"
                };
                if (!lookupOnly && plan.Tools.Contains(group)) dynamicTools.Add(tool.DeepClone());
            }
            if (checkEvidence && plan.Tools.Contains("lookup"))
            {
                dynamicTools.Add(ResearchCheck.VerificationTool());
                if (travelEnabled) dynamicTools.Add(AdviceTravelLookup.Definition());
                if (!chat || mapSearch) instructions += "\n" + ResearchCheck.Guidance;
                if (task == "advice") instructions += "\nWindows determines the overall evidence mode from the final citations and observed searches.";
            }
            if (chat && !mapSearch && checkEvidence) instructions += "\n" + ResearchCheck.ChatGuidance;
            if (!navigation && !bank && !mapSearch && !localRoute && update.CharacterSetup is null)
                instructions += "\n" + ResearchCheck.DevelopmentGuidance;
            toolBytes = JsonSerializer.SerializeToUtf8Bytes(dynamicTools, Protocol.Json).Length;
            instructionBytes = System.Text.Encoding.UTF8.GetByteCount(instructions);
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
            windows.Observe(model, started["modelContextWindow"] ?? started["thread"]?["modelContextWindow"]);
            threadId = started["thread"]?["id"]?.GetValue<string>()
                ?? throw new ProtocolException("Codex did not create an advisor conversation.");
        }
        else threadId = active!.ThreadId;
        var inputStarted=System.Diagnostics.Stopwatch.GetTimestamp();
        var setupDraft = update.CharacterSetup?.Draft;
        var intent = !bank && !chat && !navigation ? StrategicPlanning.Capture(context, update.ObservedAt) : null;
        var destinationSteps = localRoute ? ChatJourneys.DestinationSteps(update.Question!) : null;
        var input = navigation ? "" : localRoute ? ChatJourneys.DestinationInput(context, destinationSteps!, capturedAt, gameContext, gameData.Index)
        : mapSearch ? JsonSerializer.Serialize(new
        {
            gameContext, update.Question, currentLocation = update.ChatLocation, gameData = gameData.Index,
            sections = CompactAdviceContext.Sections(context, null, plan.SectionLimit, plan.ScalarLimit)
                .Where(pair => pair.Key is "character" or "professions" or "client").ToDictionary()
        }, Protocol.Json) : bank ? JsonSerializer.Serialize(BankAdvice.Input(playerContext, update, plan, gameContext, gameData.Index), Protocol.Json)
        : setupDraft is not null ? JsonSerializer.Serialize(new
        {
            characterSetup = new
            {
                gameContext,
                description = setupDraft.Playstyle?.Describe(),
                goals = GoalSuggestions.Current(setupDraft.GoalPreferences).Select(item => new
                {
                    item.Id, item.Title, item.Description, item.Kind, item.GoalType, item.Timing, item.Status,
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
            development = CompactAdviceContext.Development(context),
            carriedBags = CompactAdviceContext.ChatBags(context),
            selectedObjective = chat ? update.ChatObjective : null,
            acceptedPlanLinks = PlanLinks.Context(context, capturedAt),
            chatMapAnnotations = chat ? ChatMapAnnotations.Read(context, Now) : null,
            cachedChatNavigation = chat && ChatJourneys.Current(context, context.ChatJourney, Now) ? context.ChatJourney!.Network : null,
            observedEvents = CompactAdviceContext.Events(update.Events),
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
            pathfindingEnabled = context.NavigationOptions.Enabled, update.Question, update.RevisionRequest
        }, Protocol.Json) : DeltaInput(context, update, gameData, knowledge, intent!, plan, gameContext);
        JsonNode? measuredScope=null;
        if (navigation)
        {
            var navigationInput = JsonNode.Parse(NavigationRequests.Input(context, Now, referenceImages, navigationRepair, navigationScope))!.AsObject();
            navigationInput["gameContext"] = JsonSerializer.SerializeToNode(gameContext, Protocol.Json);
            measuredScope=navigationInput["researchScope"];
            if (measuredScope?["missingSteps"] is JsonArray { Count: > 0 })
                navigationInput["unverifiedMapLeads"] = JsonSerializer.SerializeToNode(
                    NavigationRequestContext.MapLeads(context, editionMaps), Protocol.Json);
            // Retail supplies a bounded lookup index. Keep full catalogues out of requests.
            if (navigationScope?.Atlas is null) navigationInput.Remove("flightReferences");
            navigationInput["gameData"] = JsonSerializer.SerializeToNode(gameData.Index, Protocol.Json);
            if (SessionActivity.Context(context) is { } focus) navigationInput["sessionActivity"] = focus;
            input = navigationInput.ToJsonString(Protocol.Json);
        }
        var schema = bank ? BankAdvice.Schema(chat) : setupDraft is not null ? SetupRole.Schema()
            : navigation || localRoute ? NavigationRequests.Schema() : chat ? ChatFormat.Schema(context.NavigationOptions.Enabled, mapSearch) : AdviceFormat.Schema(false);
        IReadOnlySet<int>? unmarkedHandIns = null;
        JsonArray? questLocalityLeads = null;
        var openingDestinationResearch = false;
        var openingGroupResearch = false;
        var groupLeads = Array.Empty<AdviceCoverage.GroupInstanceLead>();
        if (intent is not null)
        {
            AdviceFormat.ConstrainAssessment(schema, context, intent);
            AdviceMaps.Bind(schema, editionMaps);
            StrategicResponseFormat.ShareAdviceEvidenceSchemas(schema, context);
            var payload = JsonNode.Parse(input)!.AsObject();
            if (payload["questAreas"]?["handInsWithoutMarker"] is JsonArray handIns)
                unmarkedHandIns = handIns.Select(id => id!.GetValue<int>()).ToHashSet();
            groupLeads = AdviceCoverage.Project(payload, context, update, capturedAt, gameData);
            if (travelEnabled)
            {
                travel = strategicTools!.BindTravel(payload);
                if (travel != null) instructionBytes += System.Text.Encoding.UTF8.GetByteCount(AdviceTravelLookup.Guidance);
            }
            questLocalityLeads = payload["sessionBrief"]?["questResearchLeads"] as JsonArray;
            openingDestinationResearch = payload["sessionBrief"]?["openingDestinationResearch"] is JsonArray { Count: > 0 };
            if (openingDestinationResearch)
                instructionBytes += System.Text.Encoding.UTF8.GetByteCount(AdviceCoverage.OpeningDestinationGuidance);
            openingGroupResearch = payload["sessionBrief"]?["openingGroupResearch"] is JsonArray { Count: > 0 };
            if (openingGroupResearch)
                instructionBytes += System.Text.Encoding.UTF8.GetByteCount(AdviceCoverage.OpeningGroupGuidance);
            AdviceCoverage.BindOptions(schema, payload);
            GameplayAssessment.Bind(schema, context, capturedAt, payload);
            input = payload.ToJsonString(Protocol.Json);
        }
        if (knowledge is not null) WorldFinding.AddSchema(schema);

        if (checkEvidence) ResearchCheck.AddSchema(schema, deriveAdviceMode: intent is not null);
        if (intent is not null) AdviceCoverage.BindDestinationCorrection(schema, update.RevisionRequest);
        if (update.ConcurrentActivities is { Length: > 0 } activities)
        {
            var payload = JsonNode.Parse(input)!.AsObject();
            payload["otherRequestsInProgressAtCapture"] = JsonSerializer.SerializeToNode(activities, Protocol.Json);
            input = payload.ToJsonString(Protocol.Json);
        }
        var budget = RequestContextBudget.For(task).Fit(windows.Read(model), full ? 0 : active!.Occupied,
            (long)instructionBytes + toolBytes + JsonSerializer.SerializeToUtf8Bytes(schema, Protocol.Json).Length);
        input = budget.Project(input, context, full ? null : update.Sections, plan);
        if (reportCommunication is not null)
            Trace("Context budget", budget.Measure(input, plan, schema, toolBytes, instructionBytes));
        RuntimeMeasurements.Record("Provider input",System.Diagnostics.Stopwatch.GetElapsedTime(inputStarted).TotalMilliseconds,System.Text.Encoding.UTF8.GetByteCount(input));
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = input });
        if (openingDestinationResearch)
            content.Add(new JsonObject { ["type"] = "text", ["text"] = AdviceCoverage.OpeningDestinationGuidance });
        if (openingGroupResearch)
            content.Add(new JsonObject { ["type"] = "text", ["text"] = AdviceCoverage.OpeningGroupGuidance });
        if (intent is not null)
            content.Add(new JsonObject { ["type"] = "text", ["text"] = AdviceCoverage.Assignment });
        if (travel != null)
            content.Add(new JsonObject { ["type"] = "text", ["text"] = AdviceTravelLookup.Guidance });
        if (navigation && referenceImages.Length == 0 && measuredScope?["missingSteps"] is JsonArray { Count: > 0 })
            content.Add(new JsonObject { ["type"] = "text", ["text"] = """
                Resolve the missing travel steps now. Start with a live web search for the specific
                destination, quest ID, phase and coordinates in gameContext's edition. Verify each
                endpoint with a matching direct citation. Try another applicable public database
                when the first guide only names the destination. Exclude PTR, beta and Classic.
                navigationArea describes known geography, not a restriction to the origin map.
                Check unverifiedMapLeads against the destination source and game_data_query maps.
                Only return verified stops. Leave non-travel preparation out of the route.
                """ });
        foreach (var image in images) content.Add(new JsonObject { ["type"] = "image", ["url"] = image.DataUrl });
        foreach (var map in referenceImages) content.Add(new JsonObject { ["type"] = "image", ["url"] = map.Image.DataUrl });
        using var subscription = rpc.SubscribeNotifications(threadId);
        var lookups=0;
        var tools = new GameDataToolSession(gameData, (stage,payload) =>
        {
            if (stage=="Local data lookup") Interlocked.Increment(ref lookups);
            Trace(stage,payload);
        }, strategicTools,compactItems:!navigation)
        {
            Advice = task == "advice",
            Travel = travel,
            SearchReceipts = checkEvidence && plan.Tools.Contains("lookup") ? receipts : null,
            SupportsCachedAdviceSource = task == "advice" && knowledge is not null ? SupportsCachedFact : null
        };
        using var toolScope = rpc.RegisterTools(threadId, tools, cancellationToken);
        var turnRequest = new
        {
            threadId, input = content,
            effort = effortOverride ?? plan.Effort,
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
        long lastInput=0, contextWindow=budget.Window, occupied=0;
        var restored = new List<string>();
        var projectedMembers = new HashSet<string>(StringComparer.Ordinal);
        Recommendation? parsed = null;
        JsonObject? domains = null;
        string? locationResult = null;
        var searches=0;
        var identifiedSearches = 0;
        var outputUpdates = 0;
        var actions = new HashSet<string>(StringComparer.Ordinal);
        using var idle = new CancellationTokenSource(NotificationIdleTimeout);
        var turnStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var deadline = TurnLimit;
        using var maximum = new CancellationTokenSource(deadline);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,idle.Token,maximum.Token);

        void WritingAdvice(bool writing)
        {
            if (task != "advice") return;
            // Both deadlines start with this turn. No delta buys a fresh grace period.
            var limit = writing ? TurnLimit + AdviceWritingGrace : TurnLimit;
            if (limit == deadline) return;
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(turnStarted);
            if (elapsed >= deadline || elapsed >= limit)
            {
                maximum.Cancel();
                timeout.Token.ThrowIfCancellationRequested();
            }
            deadline = limit;
            maximum.CancelAfter(deadline - elapsed);
        }
        var completed = false;
        string? routeResult=null;
        try
        {
            await foreach (var notification in subscription.ReadAllAsync(timeout.Token))
            {
                timeout.Token.ThrowIfCancellationRequested();
                var parameters = notification["params"];
                if (parameters?["threadId"]?.GetValue<string>() != threadId) continue;
                // Another concurrent turn cannot keep this request waiting indefinitely.
                if (parameters?["turnId"]?.GetValue<string>()==turnId || parameters?["turn"]?["id"]?.GetValue<string>()==turnId)
                    idle.CancelAfter(IdleLimit(!chat && !navigation, searches, lastInput, contextWindow));
                var method = notification["method"]?.GetValue<string>();
                if (method == CodexNotifications.OutputProgress)
                {
                    if (parameters?["turnId"]?.GetValue<string>() != turnId) continue;
                    WritingAdvice(true);
                    if (++outputUpdates == 1)
                        Trace("Receiving output", new { elapsedMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                            deadlineSeconds = deadline.TotalSeconds });
                    continue;
                }
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() is "webSearch" or "dynamicToolCall")
                    WritingAdvice(false);
                if (method == "thread/tokenUsage/updated" && parameters?["turnId"]?.GetValue<string>() == turnId)
                {
                    Trace("Usage", notification);
                    windows.Observe(model, parameters["tokenUsage"]?["modelContextWindow"]);
                    contextWindow = windows.Read(model);
                }
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() is "webSearch" or "agentMessage")
                    Trace(parameters["item"]!["type"]!.GetValue<string>() == "webSearch" ? "Search" : "Response", notification);
                if (method == "thread/tokenUsage/updated" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && TokenUsage.Read(parameters["tokenUsage"]?["total"]) is { } usage)
                {
                    cumulative=usage;
                    if (TokenUsage.Read(parameters["tokenUsage"]?["last"]) is {} last)
                    {
                        lastInput=last.InputTokens;
                        occupied = last.TotalTokens;
                    }
                    idle.CancelAfter(IdleLimit(!chat && !navigation, searches, lastInput, contextWindow));
                    reportUsage?.Invoke(new("chatgpt", "thread:" + threadId, usage, usageScope));
                }
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() == "webSearch")
                {
                    searches++;
                    // The first completed search can be the last event before writing.
                    idle.CancelAfter(IdleLimit(!chat && !navigation, searches, lastInput, contextWindow));
                    // Count identical visible actions only. The provider owns live search execution.
                    if (parameters["item"]?["action"] is JsonObject action &&
                        (action["queries"] is JsonArray { Count: > 0 } || action["query"] is JsonValue || action["url"] is JsonValue))
                    {
                        identifiedSearches++;
                        actions.Add(action.ToJsonString());
                    }
                    research = true;
                    if (knowledge is not null) knowledge.ObserveSearch(parameters["item"]!);
                    else if (checkEvidence) receipts.Observe(parameters["item"]!);
                }
                if (method == "item/completed" && parameters?["turnId"]?.GetValue<string>() == turnId
                    && parameters["item"]?["type"]?.GetValue<string>() == "agentMessage")
                    response = parameters["item"]?["text"]?.GetValue<string>();
                if (method != "turn/completed" || parameters?["turn"]?["id"]?.GetValue<string>() != turnId) continue;
                Trace("Turn completed", notification);
                if (parameters["turn"]?["status"]?.ToString() == "failed"
                    && parameters["turn"]?["error"]?["codexErrorInfo"]?.ToString() == "modelNotFound")
                {
                    SubscriptionModels.Reject(rpc, model);
                    if (!chat && !navigation) conversations.TryRemove(update.CharacterId, out _);
                    throw new ProviderRejectedException("ChatGPT rejected the selected model. The next request will use an available model.");
                }
                if (parameters["turn"]?["status"]?.GetValue<string>() != "completed")
                    throw new ProtocolException("ChatGPT did not complete this assessment. Check plan limits or sign-in; the pending batch is retained.");
                completed = true;
                var answer = response is null ? null : JsonNode.Parse(response,
                    documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
                var deferredOmittedFollowUp = false;
                if (intent is not null && answer is not null)
                {
                    if (task == "advice")
                    {
                        GameplayAssessment.Unpack(answer, schema);
                        receipts.ResolveAdviceSourceReferences(answer);
                    }
                    AdviceMaps.Resolve(answer, editionMaps);
                    answer.Remove("optionsByGoal");
                    SessionQuestLinks.Expand(answer);
                    deferredOmittedFollowUp = task == "advice" && SessionQuestLinks.DeferOmittedFollowUp(answer, restored);
                    SessionQuestLinks.ProjectSelections(answer, restored, update.RevisionRequest?.GroupCheckpoint,
                        task == "advice" ? QuestDifficulty.ObservedGroupQuestIds(context) : null, groupLeads);
                    if (checkEvidence && !answer.ContainsKey("researchCheck"))
                        answer["researchCheck"] = receipts.AdviceMode(answer["sources"] as JsonArray);
                }
                if (checkEvidence && answer is not null) receipts.CheckActivities(answer, mapSearch, Trace);
                QuestAreas.DestinationLead? destinationCheckpoint = null, destinationAlternative = null;
                string[] reviewExclusions = [];
                var reviewGaps = task == "advice" && answer is not null
                    ? AdviceCoverage.Inspect(answer, context, research, unmarkedHandIns,
                        update.RevisionRequest is null ? capturedAt : null, out destinationCheckpoint,
                        out destinationAlternative, questLocalityLeads, out reviewExclusions) : Array.Empty<string>();
                string[]? completedSessionGaps = null;
                QuestAreas.DestinationLead? completedCheckpoint = null, completedAlternative = null;
                if (task == "advice" && update.RevisionRequest is null && reviewGaps.Length > 0 &&
                    answer?["independentReview"]?["continuation"]?.ToString() == "Complete" && reviewExclusions.Length == 0)
                    completedSessionGaps = AdviceCoverage.Inspect(answer, context, research, unmarkedHandIns, capturedAt,
                        out completedCheckpoint, out completedAlternative, questLocalityLeads, out _, compareCompletedSession: true);
                if (deferredOmittedFollowUp)
                    reviewGaps = [..reviewGaps, "An optional follow-up was reviewed but missing from the itinerary. Keep it deferred " +
                        "unless its action, requirements and any destination can be supported."];

                var groupCheckpoint = reviewGaps.Length > 0 && update.RevisionRequest is null
                    ? AdviceCoverage.GroupCheckpoint(context, answer, groupLeads) : null;
                var unresolved = task == "advice" && ResearchCheck.RetainDestinations(context, answer, Now);
                var orderedPairs = task == "advice" ? answer?["independentReview"]?["pairs"] as JsonArray : null;
                if (intent is not null && answer is not null)
                {
                    domains = answer["sessionReview"] as JsonObject;
                    AssessmentContract.Expand(answer, schema, restored, projectedMembers);
                }
                if (navigation) answer = NavigationRequests.ExpandResponse(answer)?.AsObject();
                if (mapSearch) locationResult = "Incomplete response";
                if (!bank && !chat && !navigation && answer?["strategicReview"] is null)
                    throw new ProtocolException("The assessment omitted its strategic goal review; pending changes are retained.");
                if (!bank && !chat && !navigation && answer?["strategy"] is null)
                    throw new ProtocolException("The assessment omitted its shared strategic plan; pending changes are retained.");
                if (mapSearch && (answer?["mapPins"] is not JsonArray || answer["sources"] is not JsonArray))
                    throw new ProtocolException("The provider returned an incomplete map search result.");
                if (mapSearch)
                    locationResult = answer!["mapPins"] is JsonArray { Count: 0 }
                        ? "Evidence not validated / " + ChatFormat.LocationResult(answer, [], 0)
                        : "Evidence not validated";
                if (localRoute && answer is not null && string.IsNullOrWhiteSpace(answer["text"]?.ToString()))
                    answer["text"] = answer["navigationAdvice"]?.DeepClone();
                var evidence = answer?["researchCheck"]?.ToString();
                answer?.Remove("researchCheck");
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
                var network = navigation ? NavigationNetworks.Read(answer, sources, research, context, Now, true, reuseCachedGraph: true) : null;
                if (navigation && answer is not null) NavigationRequests.RestoreSummary(answer, network, restored);
                var (text, sections) = mapSearch ? (string.Empty, (AdviceSections?)null)
                    : bank ? (BankAdvice.Read(answer, context, chat), (AdviceSections?)null) : chat ? (ChatFormat.Parse(answer), (AdviceSections?)null) : AdviceFormat.Parse(answer);
                if (!navigation && sections?.SessionChoices is { Count: >= 2 } choices && answer?["sessionReview"] is JsonObject review)
                    sections = sections with { SessionChoices = await AdventureChoice.RankAlternativesAsync(context, choices, review, cancellationToken, capturedAt) };
                if (checkEvidence)
                {
                    var retrieved = tools.RetrievedFacts;
                    var now = Now;
                    var route = chat && answer?["chatRoute"] is JsonObject;
                    var planned = route ? NavigationReferences.PlanningContext(context, now) : null;
                    var previous = route && ChatJourneys.Current(context, context.ChatJourney, now)
                        ? context.ChatJourney!.Network : null;
                    if (chat && !mapSearch && !research && evidence == "Inconclusive")
                        throw new ProtocolException(ResearchCheck.ChatFailure(context, text));
                    receipts.Validate(evidence, sources, url => SupportsCachedFact(url, retrieved)
                        || (!chat && ResearchMapPins.ForPlan(context, now).Any(pin => pin.SourceUrl == url))
                        || planned?.Sources.Any(c => c.Url == url) == true
                        || previous?.Sources.Any(c => c.Url == url) == true, mapSearch);
                }
                var requestUsage = full ? cumulative : TokenUsage.Difference(cumulative, active?.Usage);
                var findings = knowledge?.Collect(answer,sources,Now,Trace,tools.RetrievedFacts,requestUsage) ?? [];
                if (mapSearch)
                {
                    var lookup = new Recommendation(text, sources.Distinct().ToList(), "codex:" + threadId, full, research,
                        MapPins: AdviceFormat.ReadPinRows(answer!, sources, research, mapSearch: true));
                    locationResult = ChatFormat.LocationResult(answer!, sources, lookup.MapPins!.Count);
                    Measure(lookup, requestUsage);
                    return lookup;
                }
                if (bank)
                {
                    var bankReview = new Recommendation(text, sources.Distinct().ToList(), "codex:" + threadId, true,
                        research, Advice: chat ? null : new(Inventory: text), MapPins: []);
                    Measure(bankReview, requestUsage);
                    return bankReview;
                }
                if (!chat && !navigation) conversations[update.CharacterId] = new(threadId, update.SnapshotVersion,
                    context.NavigationOptions.Enabled, SqliteKnowledgeStore.ClientKey(context), cumulative,
                    RefreshThread(lastInput, contextWindow), occupied, windows);
                if (chat)
                {
                    if (setupDraft is not null)
                    {
                        var analysis = new Recommendation(text, [], "codex:" + threadId, full, research)
                        {
                            SetupSuggestions = strategicTools!.SetupSuggestions,
                            SetupInterests = strategicTools.SetupInterests,
                            SetupSoloRole = answer?["soloRole"]?.Deserialize<SetupRole>(Protocol.Json),
                            SetupGroupRole = answer?["groupRole"]?.Deserialize<SetupRole>(Protocol.Json)
                        };
                        Measure(analysis, requestUsage);
                        return analysis;
                    }
                    if (localRoute)
                    {
                        var journey = ChatJourneys.ReadDestination(answer!, destinationSteps!, context, sources, research, Now);
                        var destination = new Recommendation(journey is null ? "No verified route was added. " + text : text,
                            sources.Distinct().ToList(), "codex:" + threadId, full, research, ChatJourney: journey);
                        Measure(destination, requestUsage);
                        return destination;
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
                    NavigationMapImages.PreserveExpiry(navigation ? network : NavigationNetworks.Read(answer, sources, research, context,
                        Now, NavigationRequests.IsNavigationOnly(update.Question,context)), referenceImages),
                    OpportunisticQuestIds: AdviceFormat.ReadPlan(answer,"opportunisticQuestIds"),
                    AbandonQuestIds: AdviceFormat.ReadPlan(answer,"abandonQuestIds"));
                if (navigation) recommendation = ReplyEvidence.ValidateNavigation(recommendation,answer?["navigationNetwork"]);
                if (!navigation) recommendation = recommendation with { Findings = findings, StrategyResponse = StrategicResponseFormat.Read(answer?["strategy"], context),
                    StrategicToolProposals = strategicTools?.ObjectiveProposals ?? [], ToolPreferenceProposal = strategicTools?.PreferenceProposal,
                    ToolDevelopment = strategicTools?.Development, ExplicitSessionCommand = strategicTools?.ExplicitSessionCommand };
                var journeyGaps = Array.Empty<string>();
                if (!navigation)
                {
                    recommendation = ReplyEvidence.Reconcile(context, recommendation, answer, Now, Trace,
                        compactActivities: projectedMembers, orderedPairs: orderedPairs);
                    ProgressionItineraries.ValidateBindings(context,recommendation,Now);
                    journeyGaps = JourneyPlanning.ValidateDraft(context, recommendation);
                    recommendation = StrategicPlanning.Bind(context, recommendation, update.ObservedAt);
                    recommendation = StrategicPlanning.LinkSelected(context, recommendation, projectedMembers);
                    recommendation = recommendation with
                    {
                        RelatedBenefits = PlanLinks.Benefits(answer, recommendation.StrategyResponse, PlanLinks.Active(context))
                    };
                }
                var result = NavigationRequests.Normalize(recommendation,update.Question,context);
                if (reviewExclusions.Length > 0)
                    result = result with { SelectionConflict = true, ConflictingReviewDomains = reviewExclusions };
                if (journeyGaps.Length > 0)
                {
                    result = result with { SelectionConflict = true };
                    reviewGaps = [..journeyGaps, ..reviewGaps];
                }
                if (task == "advice" && QuestActions.EvidenceConflict(context, result) is { } questConflict)
                {
                    result = result with { SelectionConflict = true };
                    reviewGaps = [questConflict, ..reviewGaps];
                }
                if (task == "advice" && !result.SelectionConflict)
                {
                    result = TravelAdvice.QuarantineIdentityConflicts(context, result, projectedMembers);
                    if (result.ConflictingActivitySteps.Length > 0)
                    {
                        reviewGaps = [$"The original draft had conflicting activity IDs in steps {string.Join(", ", result.ConflictingActivitySteps)}. " +
                            "Return each activity once with unique IDs. Keep independently supported work and rebuild disputed steps from captured evidence.", ..reviewGaps];
                        Trace("Quarantined advice activity IDs", new { steps = result.ConflictingActivitySteps });
                    }
                }
                if (task == "advice" && !result.SelectionConflict && result.Advice?.Itinerary is { Structured: true }
                    && result.StrategyResponse is { } talentDraft)
                {
                    var unsupported = TalentAdvice.Unverified(context, talentDraft.Opportunities);
                    if (unsupported.Count > 0)
                    {
                        var steps = talentDraft.Opportunities.Where(member => unsupported.Contains(member.Id))
                            .Select(member => member.AdviceStep).Distinct().Order().ToArray();
                        var priorConflicts = result.ConflictingActivitySteps;
                        result = TravelAdvice.QuarantineActivities(context, result, unsupported);
                        // Preserve the fact that the first reduction also omitted work. If the
                        // remaining draft is invalid, its current numbers own the correction.
                        if (!result.SelectionConflict && priorConflicts.Length > 0)
                            result = result with { ConflictingActivitySteps = [..priorConflicts, ..result.ConflictingActivitySteps] };
                        reviewGaps = [$"Talent work in draft steps {string.Join(", ", steps)} lacks a verified next rank or sufficient points. " +
                            "Use the captured node rank, cost and matching currency. Keep independent actions and defer unverified purchases.", ..reviewGaps];
                        Trace("Quarantined advice talent allocation", new { steps });
                    }
                }
                if (task == "advice" && update.RevisionRequest is not null)
                    result = AdviceCoverage.RestoreRetainedResearch(context, update, result, Now);
                if (task == "advice" && result.StrategyResponse is { Opportunities.Count: > 0 } proposal &&
                    !(result.SelectionConflict && result.ConflictingActivitySteps.Length > 0))
                {
                    // Evaluate the same sourced candidates before spending the single repair slot.
                    // Commit still binds the original evidence against the latest accepted state.
                    try
                    {
                        var checkedAt = Now;
                        var preview = StrategicValidation.BindSources(context, proposal, result.Sources, research,
                            update.BatchId, checkedAt, out var ranking,
                            omitUnverifiedAlternatives: result.Advice?.Itinerary is { Structured: true, Actions.Count: > 0 },
                            retainedResearch: result.RevisionResearch);
                        var chosen = preview.Opportunities.Where(o => o.AdviceStep > 0).ToArray();
                        if (reportCommunication is not null)
                        {
                            // Compare only candidates bound to this turn. Diagnostics have no commit authority.
                            var comparison = context with { Strategy = context.Strategy with { Opportunities = preview.Opportunities } };
                            Trace("Gameplay comparison", GameplayCandidates.Compare(comparison, checkedAt, chosen));
                            Trace("Gameplay evidence", GameplayEvidence.Outcomes(comparison, checkedAt));
                        }
                        if (StrategicOrchestrator.SelectionConflict(context, chosen, ranking, checkedAt) is { } conflict)
                        {
                            result = result with { SelectionConflict = true };
                            reviewGaps = [conflict + " Defer conflicting work. Respect constraints, keep conditional rewards separate from costs and preserve independent actions.", ..reviewGaps];
                        }
                        else if (update.RevisionRequest is null)
                            result = result with { RevisionResearch = chosen.Where(member =>
                                member.Source.Origin == "Research" && member.Source.SourceId == update.BatchId).ToArray() };
                    }
                    catch (ProtocolException error) when (error.UnverifiedResearchStep is { } unsupportedStep &&
                        result.Advice?.Itinerary?.Actions.Count > 0)
                    {
                        // A correction can rebuild from the captured context even if no draft action survives.
                        // Commit still requires the original source checks.
                        result = result with { SelectionConflict = true, UnverifiedResearchStep = unsupportedStep };
                        var evidenceTarget = unsupportedStep == 0 ? "An unselected opportunity" : $"Draft step {unsupportedStep}";
                        reviewGaps = [$"{evidenceTarget} lacks verified research citations. Verify the fact or rebuild from captured evidence. Remove unsupported details throughout the advice.", ..reviewGaps];
                    }
                }
                // A partially researched route alone does not authorize a new request. If another
                // gap already qualifies, use the same repair to cover unresolved stops as well.
                if (task == "advice" && reviewGaps.Length > 0)
                {
                    var missing = MainAdvice.MissingDestinations(context, result, Now);
                    if (missing.Count > 0)
                        reviewGaps = [..reviewGaps, "Verify missing destinations for travel actions or retain independent steps."];
                    else if (!unresolved && !result.SelectionConflict && !result.UnresolvedBindings && !deferredOmittedFollowUp &&
                        result.ConflictingActivitySteps.Length == 0 &&
                        result.Advice?.Itinerary is { Structured: true, Actions.Count: > 0 } &&
                        completedSessionGaps is { } material && material.Length < reviewGaps.Length)
                    {
                        Trace("Deferred optional advice review", new { all = reviewGaps, material });
                        reviewGaps = material;
                        destinationCheckpoint = completedCheckpoint;
                        destinationAlternative = completedAlternative;
                    }
                    if (result.Advice?.Itinerary?.Actions.Any(action => action.RequiresDestination && !missing.Contains(action.Number)) == true)
                        destinationCheckpoint = destinationAlternative = null;
                }
                if (reviewGaps.Length > 0)
                {
                    Trace("Advice coverage gaps", new { reviewGaps, repair = update.RevisionRequest is not null });
                    result = result with
                    {
                        ReviewGaps = reviewGaps,
                        GroupCheckpoint = groupCheckpoint,
                        DestinationCheckpoint = destinationCheckpoint,
                        DestinationAlternative = destinationAlternative
                    };
                }
                if (unresolved) result = result with { DestinationUnresolved = true };
                if (navigation) routeResult=result.NavigationNetwork is null ? "No route" : "Validated network";
                Measure(result,requestUsage);
                return result;

                void Measure(Recommendation result,TokenUsage? requestUsage)
                {
                    parsed = result;
                    Trace("Request outcome", new {
                        searches, lookups, outputUpdates, lookupResultBytes = tools.ResultBytes, lastInput, contextWindow, full,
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
            var requestUsage = full ? cumulative : TokenUsage.Difference(cumulative, active?.Usage);
            if (!chat && !navigation) conversations.TryRemove(update.CharacterId, out _);
            if(!cancellationToken.IsCancellationRequested)
            {
                var message=idle.IsCancellationRequested
                    ? "ChatGPT stopped reporting progress. The request was stopped after the inactivity limit. Review ChatGPT → Recovery before trying again."
                    : "ChatGPT exceeded the request time limit. Review ChatGPT → Recovery before trying again.";
                Trace("Timeout",new { Reason=idle.IsCancellationRequested?"No progress":"Maximum duration",threadId,turnId,
                    idleSeconds=IdleLimit(!chat && !navigation,searches,lastInput,contextWindow).TotalSeconds,
                    deadlineSeconds=deadline.TotalSeconds,
                    durationMs=(long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                    searches, lookups, outputUpdates, lookupResultBytes = tools.ResultBytes, lastInput, contextWindow, full, requestUsage, responseReceived=response is not null });
                if (interrupted && update.RevisionRequest is not null)
                {
                    Trace("Advice correction stopped", new { reason = "Confirmed timeout interrupt", useOriginal = true });
                    throw new InterruptedCorrectionTimeoutException();
                }
                throw new TimeoutException(message);
            }
            if (interrupted) throw new InterruptedTurn(cancellationToken);
            throw;
        }
        finally
        {
            if (reportCommunication is not null)
            {
                var usage = full ? cumulative : TokenUsage.Difference(cumulative, active?.Usage);
                var outcome = parsed is not null ? "Parsed" : completed ? "Rejected" :
                    timeout.IsCancellationRequested ? "Interrupted" : "Failed";
                var metrics = new TurnMetrics(context.CharacterId == ObservationEngine.GeneralChat ? "General" : edition,
                    outcome, usage, contextWindow, lastInput,
                    budget.TargetTokens, (long)System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                    searches, lookups, restored, TurnLinks.Capture(context, update, parsed, domains, activity, capturedAt))
                    { Effort = turnRequest.effort, LocationResult = locationResult, ReusedPages = tools.ReusedPages,
                        IdentifiedSearches = identifiedSearches, RepeatedSearches = identifiedSearches - actions.Count };
                if (SelectionFeedback.Current is { } feedback) feedback.Metrics = metrics;
                Trace("Model metrics", metrics);
            }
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
            ? ResearchIdleTimeout : NotificationIdleTimeout;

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
        input["acceptedPlanLinks"] = JsonSerializer.SerializeToNode(PlanLinks.Context(context, gameData.CapturedAt), Protocol.Json);
        input["events"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Events(update.Events), Protocol.Json);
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
        input["development"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Development(context),Protocol.Json);
        input["carriedBags"] = JsonSerializer.SerializeToNode(CompactAdviceContext.ChatBags(context), Protocol.Json);
        input["currentAdvice"] = JsonSerializer.SerializeToNode(ItemRetention.Current(context.Advice, context) with { StrategicReview = null, JourneyReview = null, PreparationReview = null }, Protocol.Json);
        input["travelPlanning"] = JsonSerializer.SerializeToNode(CompactAdviceContext.Travel(context,gameData), Protocol.Json);
        input["pathfindingEnabled"] = context.NavigationOptions.Enabled;
        return input.ToJsonString(Protocol.Json);
    }
}
