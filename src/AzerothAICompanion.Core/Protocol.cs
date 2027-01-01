using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

public static class Protocol
{
    public const int SchemaVersion = 1;
    public const int MaximumExchangeBytes = 2_000_000;
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        MaxDepth = 32
    };

    public static ContextUpdate Read(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumExchangeBytes)
            throw new ProtocolException("Exchange exceeds the 2 MB limit.");
        var update = JsonSerializer.Deserialize<ContextUpdate>(json, Json)
            ?? throw new ProtocolException("An exchange object is required.");
        if (update.SchemaVersion != SchemaVersion || update.Type is not ("snapshot" or "delta"))
            throw new ProtocolException("Unsupported schema or update type.");
        if (string.IsNullOrWhiteSpace(update.CharacterId) || string.IsNullOrWhiteSpace(update.SessionId)
            || string.IsNullOrWhiteSpace(update.BatchId) || update.CharacterId.Length > 200
            || update.SessionId.Length > 200 || update.BatchId.Length > 200)
            throw new ProtocolException("Valid character, session and batch identifiers are required.");
        if (update.BaseVersion < 0 || update.SnapshotVersion <= update.BaseVersion || update.ObservedAt <= 0
            || update.Sections is null || update.Events is null || update.Question?.Length > 4000)
            throw new ProtocolException("Invalid versions, timestamp, sections, events or question.");
        foreach (var (name, section) in update.Sections)
            if (string.IsNullOrWhiteSpace(name) || section is null || section.ObservedAt <= 0
                || section.Status is not ("available" or "unavailable" or "partial" or "stale"))
                throw new ProtocolException("Invalid observed section.");
        if (update.Events.Any(e => e is null || e.Sequence <= 0 || e.ObservedAt <= 0
            || string.IsNullOrWhiteSpace(e.Kind)))
            throw new ProtocolException("Invalid gameplay event.");
        return update;
    }
}

public sealed record ObservedSection(string Status, long ObservedAt, JsonObject? Data, string? Diagnostic = null);
public sealed record GameplayEvent(long Sequence, string Kind, string? Key, long ObservedAt,
    JsonNode? Previous = null, JsonNode? Current = null);
public sealed record HistoricalEvent(string SessionId, GameplayEvent Event, long ReceivedAt = 0);
public enum RequestPurpose { Assessment, Chat }
public sealed record ContextUpdate(int SchemaVersion, string Type, string CharacterId, string SessionId,
    string BatchId, long BaseVersion, long SnapshotVersion, long ObservedAt,
    Dictionary<string, ObservedSection> Sections, List<GameplayEvent> Events, string? Question = null,
    RequestPurpose Purpose = RequestPurpose.Assessment, ChatLocationContext? ChatLocation = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<ChatImage>? ChatImages = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<NavigationMapImage>? NavigationMapImages = null,
    [property: System.Text.Json.Serialization.JsonIgnore] ChatObjectiveContext? ChatObjective = null,
    [property: System.Text.Json.Serialization.JsonIgnore] CharacterSetupContext? CharacterSetup = null,
    [property: System.Text.Json.Serialization.JsonIgnore] string[]? ConcurrentActivities = null,
    [property: JsonIgnore] bool MapSearch = false)
{
    [JsonIgnore] internal AdviceRevision? RevisionRequest { get; init; }
}
internal sealed record AdviceRevision(string[] Gaps, RevisionAction[] DraftActions,
    AdviceCoverage.GroupInstanceLead? GroupCheckpoint = null, QuestAreas.DestinationLead? DestinationCheckpoint = null,
    string? DestinationSearchQuery = null)
{
    public QuestAreas.DestinationLead? DestinationAlternative { get; init; }
    public string? DestinationAlternativeSearchQuery { get; init; }
    [JsonIgnore] internal StrategicOpportunity[] RetainedResearch { get; init; } = [];
}
internal sealed record RevisionAction(string Id, int Number, string Action, string Condition, string[] DependsOn,
    bool ManualOnly, StepQuestRequirement[] Requirements, bool RequiresDestination, bool MissingDestination,
    string[] CapturedDestinationKeys, RevisionBenefit[] Benefits, PlanBenefit[] RelatedBenefits);
internal sealed record RevisionBenefit(string Id, string Domain, string ExpectedOutcome, OpportunityContribution[] Contributions, long? CostCopper,
    double? DurationSeconds, Dictionary<int, long> RequiredItems, RevisionOutcome[] Outcomes, string? ObservationSection,
    string[]? ResearchSourceUrls = null, string[]? ObjectiveIds = null, bool RetainVerifiedResearch = false);
internal sealed record RevisionOutcome(string Kind, string Target, long Amount);
public sealed record Citation(string Title, string Url);
public sealed record Recommendation(string Text, List<Citation> Sources, string ProviderResponseId, bool ContextRebuilt = false,
    bool WebResearchPerformed = false, AdviceSections? Advice = null, List<MapPoi>? MapPins = null,
    List<int>? PlannedQuestIds = null, NavigationNetwork? NavigationNetwork = null, List<int>? OpportunisticQuestIds = null,
    List<int>? AbandonQuestIds = null, ChatJourney? ChatJourney = null, PlayerMemoryUpdate? Memory = null)
{
    [JsonIgnore] internal string[] ReviewGaps { get; init; } = [];
    [JsonIgnore] internal AdviceCoverage.GroupInstanceLead? GroupCheckpoint { get; init; }
    [JsonIgnore] internal QuestAreas.DestinationLead? DestinationCheckpoint { get; init; }
    [JsonIgnore] internal QuestAreas.DestinationLead? DestinationAlternative { get; init; }
    [JsonIgnore] internal bool SelectionConflict { get; init; }
    [JsonIgnore] internal string[] ConflictingReviewDomains { get; init; } = [];
    [JsonIgnore] internal int[] ConflictingActivitySteps { get; init; } = [];
    [JsonIgnore] internal int? UnverifiedResearchStep { get; init; }
    [JsonIgnore] internal bool AppendPins { get; init; }
    [JsonIgnore] internal bool UnresolvedBindings { get; init; }
    [JsonIgnore] internal List<int> UnresolvedDestinationSteps { get; init; } = [];
    [JsonIgnore] internal bool NoRouteEvidence { get; init; }
    [JsonIgnore] internal bool DestinationUnresolved { get; init; }
    [JsonIgnore] internal Dictionary<int, List<PlanBenefit>> RelatedBenefits { get; init; } = [];
    [JsonIgnore] internal List<ResearchKnowledge>? CapturedResearch { get; init; }
    [JsonIgnore] internal StrategicOpportunity[] RevisionResearch { get; init; } = [];
    public StrategicResponse? StrategyResponse { get; init; }
    [JsonIgnore] internal List<WorldFact> Findings { get; init; } = [];
    public List<StrategyProposal> StrategicToolProposals { get; init; } = [];
    public List<GoalSuggestion> SetupSuggestions { get; init; } = [];
    [JsonIgnore] internal List<GameplayInterest> SetupInterests { get; init; } = [];
    internal SetupRole? SetupSoloRole { get; init; }
    internal SetupRole? SetupGroupRole { get; init; }
    public PreferenceProposal? ToolPreferenceProposal { get; init; }
    public StrategicResponse? ToolDevelopment { get; init; }
    public List<StepEdit> StepEdits { get; init; } = [];
    public PreferenceCommand? ExplicitSessionCommand { get; init; }
}
public sealed record Receipt(int SchemaVersion, string CharacterId, string SessionId, string BatchId,
    long SnapshotVersion, long GeneratedAt, string Text, List<Citation> Sources, bool WebResearchPerformed = false,
    AdviceSections? Advice = null, List<MapPoi>? MapPins = null, bool Applied = true,
    RequestPurpose? Purpose = null, ChatJourney? ChatJourney = null,
    [property: System.Text.Json.Serialization.JsonIgnore] CharacterPreferences? SetupDraft = null);
public sealed record ConversationTurn(string Question, string Answer, AdviceSections? Advice = null, RequestPurpose? Purpose = null,
    string? PlayerNoteId = null, ChatJourney? ChatJourney = null, int ImageCount = 0, ChatObjectiveContext? ChatObjective = null);
public sealed record CachedReceipt(string Fingerprint, Receipt Receipt);
public sealed record InterruptedRequest(string BatchId, AdviceWorkKind Kind, long RetriedAt);
public sealed record PlayerNote(string Id, long CreatedAt, string Text);
public sealed record DesktopReply(int SchemaVersion, string RequestId, Receipt? Recommendation, string? Error);
public sealed record CharacterState
{
    [JsonIgnore] public SessionActivity? Activity { get; init; }
    [JsonIgnore] public long? ExpectedSharedStrategyVersion { get; init; }
    [JsonIgnore] internal List<WorldFact>? WorldFacts { get; init; }
    [JsonIgnore] internal IReadOnlyList<GameDataRecord> QuestLeads { get; init; } = [];
    public string CharacterId { get; init; } = "";
    public string SessionId { get; init; } = "";
    public long Version { get; init; }
    public Dictionary<string, ObservedSection> Sections { get; init; } = [];
    public List<HistoricalEvent> History { get; init; } = [];
    public List<ConversationTurn> Conversation { get; init; } = [];
    public List<ConversationTurn> BackgroundConversation { get; init; } = [];
    public List<ChatWindow> ChatWindows { get; init; } = [ChatWindow.Default];
    public string ActiveChatWindow { get; init; } = ChatWindow.Default.Id;
    public bool ChatHistoryCleared { get; init; }
    public int ConversationSchemaVersion { get; init; }
    public List<PlayerNote> PlayerNotes { get; init; } = [];
    public List<PlayerMemoryEntry> PlayerMemory { get; init; } = [];
    public Dictionary<string, CachedReceipt> Receipts { get; init; } = [];
    public string? UncertainBatchId { get; init; }
    public string? DeferredLogoutFingerprint { get; init; }
    public List<InterruptedRequest> InterruptedRequests { get; init; } = [];
    public string? ConcurrentNavigationBatchId { get; init; }
    public AdviceWorkKind UncertainWorkKind { get; init; } = AdviceWorkKind.Advice;
    public string? ChatUncertainBatchId { get; init; }
    public string? ProviderResponseId { get; init; }
    public int RequestsSinceRefresh { get; init; }
    public string? LastExportId { get; init; }
    public long ExportedAt { get; init; }
    public long ImportedAt { get; init; }
    public long CollectorRevision { get; init; }
    // Persisted under its original name; all compact partial imports require this full revision.
    public long QuestContextRevision { get; init; }
    public PriorityEventNotice? PriorityNotice { get; init; }
    public List<long> AutomaticAttempts { get; init; } = [];
    public long AssessedAt { get; init; }
    public string? LastAdviceBatchId { get; init; }
    public long AssessedVersion { get; init; }
    public Dictionary<string, ObservedSection> AssessedSections { get; init; } = [];
    public long? ReloadReviewSequence { get; init; }
    public List<HistoricalEvent> PendingEvents { get; init; } = [];
    public long? FirstPendingAt { get; init; }
    public long? LastPendingAt { get; init; }
    public long LastAutomaticAttemptAt { get; init; }
    public PendingAutomaticRefresh? PendingAutomaticRefresh { get; init; }
    public PendingAutomaticRefresh? ChecklistRefresh { get; init; }
    public string? AssessedChecklistWindow { get; init; }
    public string? CompletedAutomaticRefreshKey { get; init; }
    public NavigationRefreshTicket? NavigationRefresh { get; init; }
    public long RetryAfter { get; init; }
    public string? FailedAdviceBatchFingerprint { get; init; }
    public bool AdviceAwaitingDestination { get; init; }
    public bool BlockedAtExport { get; init; }
    public ObservedSection? Telemetry { get; init; }
    public ObservedSection? MapObservation { get; init; }
    public List<TrainingIdentity> ShownTraining { get; init; } = [];
    public AdviceSections Advice { get; init; } = new();
    public List<MapPoi> AdviceMapPins { get; init; } = [];
    public List<MapPoi> ChatMapPins { get; init; } = [];
    public List<ResearchKnowledge> ChatMapReferences { get; init; } = [];
    public long ChatPinsAt { get; init; }
    public string? ChatPinsClientKey { get; init; }
    public List<ResearchKnowledge> Research { get; init; } = [];
    public List<ItemReference> ItemReferences { get; init; } = [];
    public ObjectivePlan Plan { get; init; } = ObjectivePlan.Empty;
    public ObjectiveLedger Objectives { get; init; } = new();
    public StrategicState Strategy { get; init; } = new();
    [JsonIgnore] public PlayerStrategyProfile? SharedStrategy { get; init; }
    public CharacterPreferences Preferences { get; init; } = new();
    public List<RequestedStep> RequestedSteps { get; init; } = [];
    public List<NextStepCheck> NextStepChecks { get; init; } = [];
    public List<int> PreferredObjectiveOrder { get; init; } = [];
    public List<int> OpportunisticQuestIds { get; init; } = [];
    public List<int> SuggestedAbandonQuestIds { get; init; } = [];
    public NavigationNetwork? NavigationNetwork { get; init; }
    public ChatJourney? ChatJourney { get; init; }
    public NavigationAdviceContext? NavigationAdviceContext { get; init; }
    public NavigationOptions NavigationOptions { get; init; } = new();
    public List<MarketAsk> MarketHistory { get; init; } = [];
    public List<MapVisit> Visits { get; init; } = [];
    public PlayHistory? PlayHistory { get; init; }
    public TrendAdjustment? TrendAdjustment { get; init; }
    public TravelKnowledge? TravelKnowledge { get; init; }
}

public sealed class ProtocolException(string message) : Exception(message)
{
    internal int? UnverifiedResearchStep { get; init; }
}
public class ProviderRejectedException(string message) : Exception(message);

/// <summary>A completed reply was rejected locally; its outcome is known and needs no uncertainty review.</summary>
public sealed class RecommendationRejectedException(string batchId, string message) : ProviderRejectedException(message)
{
    public string BatchId { get; } = batchId;
}
