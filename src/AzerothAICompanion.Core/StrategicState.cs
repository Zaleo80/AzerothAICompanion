using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

public sealed record PlayerStrategyProfile(string Id, long Version, string Description, GoalPreferenceProfile Preferences);
public interface IPlayerStrategyStore
{
    Task<PlayerStrategyProfile> LoadPlayerStrategyAsync(CancellationToken token, bool retail = false);
    Task SavePlayerStrategyAsync(PlayerStrategyProfile profile, long expectedVersion, CancellationToken token);
    Task SaveStrategicStateAsync(CharacterState state, PlayerStrategyProfile profile, long expectedVersion, CancellationToken token);
}
public sealed record StrategyProvenance(string Origin, string SourceId, string ClientKey, long ObservedAt,
    long ExpiresAt, string ContentHash, List<Citation>? Citations = null, bool SearchObserved = false);
public sealed record DevelopmentProfile(string DesiredCharacter = "", string FutureRoles = "", string FutureBuilds = "",
    string ProfessionAmbitions = "", string ReputationAmbitions = "", string EconomicAmbitions = "", string ServerRules = "");
public sealed record DevelopmentMilestone(string Id, string ObjectiveId, string Title, string Requirements,
    string Benefit, string Readiness, string Status, List<string> Dependencies, StrategyProvenance Source,
    long CreatedAt, long UpdatedAt)
{
    public List<DevelopmentRequirement> RequirementCriteria { get; init; } = [];
}
public sealed record DevelopmentRequirement(string Id, string Kind, string Target, long Minimum, string Description);
public sealed record ResourceReservation(string Id, string ObjectiveId, string Kind, int ItemId, long Amount,
    string Purpose, string Role, bool Accepted, StrategyProvenance Source, long CreatedAt)
{
    public long AcceptedAt { get; init; }
}
public sealed record GearRetention(int ItemId, string Classification, string Role, string ObjectiveId,
    string Reason, StrategyProvenance Source);
public sealed record ResourceAvailability(long? CarriedCopper, long GoldReserved, long? SpendableCopper,
    Dictionary<int, long> CarriedItems, Dictionary<int, long> ItemReservations, Dictionary<int, long> AvailableItems,
    List<string> Conflicts);
public sealed record OpportunityContribution(string GoalId, int Value);
// The provider identifies the public target and points to a captured private observation.
// The host checks both independently. An anchor does not award credit or change player state.
public sealed record GameplayCheck(string ContentId, string Phase, string Requirement, string Section,
    long ObservedAt, string Field, string Value, int? RegionId = null, long? StartsAt = null, long? EndsAt = null);
public sealed record StrategicOpportunity(string Id, string Domain, string Description, List<string> ObjectiveIds,
    List<string> Dependencies, List<string> ConflictKeys, List<OpportunityContribution> Contributions,
    List<string> ConstraintTags, string ExpectedOutcome, double? DurationSeconds, long? CostCopper,
    double Confidence, int Urgency, List<string> DestinationKeys, List<StepQuestRequirement> SuccessCriteria,
    Dictionary<int, long> RequiredItems, StrategyProvenance Source)
{
    public int AdviceStep { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ElementId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActivityId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplayCheck? GameplayCheck { get; init; }
    public List<ExpectedOutcomeCriterion> OutcomeCriteria { get; init; } = [];
}
public sealed record ExpectedOutcomeCriterion(string Id, string Kind, string Target, long Amount, string Description)
{
    internal static readonly string[] NumericTargetKinds = ["Equipment", "Talent", "Recipe"];
    internal static readonly string[] IdentityTargetKinds = ["Flight", "Navigation"];
    internal const string FreeBagSlots = "free";
    internal const string CarriedGold = "carried";
}
public sealed record OutcomeCriterionProof(string CriterionId, string SourceId, string ContentHash, long ObservedAt);
public sealed record OpportunityDecision(string OpportunityId, bool Eligible, long Score, string Reason);
public sealed record StrategicPlanStep(string Id, int Number, List<string> ObjectiveIds, List<string> OpportunityIds,
    List<string> DependsOn, List<string> DestinationKeys, string ExpectedOutcome, List<StepQuestRequirement> SuccessCriteria,
    long? CostCopper, Dictionary<int, long> RequiredItems, string Rationale)
{
    public List<PlanBenefit> RelatedBenefits { get; init; } = [];
}
public sealed record PlanBenefit(string Domain, string GoalId);
public sealed record StrategicHorizon(string Horizon, string ObjectiveId, string MilestoneId, string Description,
    string Condition, StrategyProvenance Source);
public sealed record StrategicPlan(string Id, long Version, string ContextRevision, string ClientKey, string SessionId,
    long CreatedAt, List<StrategicPlanStep> Steps, List<StrategicHorizon> Horizons, string Rationale);

[JsonConverter(typeof(JsonStringEnumConverter<RecommendationStatus>))]
public enum RecommendationStatus { Generated, Validated, Queued, Presented, Accepted, Deferred, Dismissed, InProgress, Resolved, Expired, Invalidated, Superseded }
public sealed record RecommendationBaseline(string ClientKey, string SessionId, long ObservedAt, long? MoneyCopper,
    Dictionary<int, long> Items, Dictionary<int, bool> Quests, string EquipmentHash, string TalentsHash,
    string RecipesHash, string FlightsHash, List<string> EvidenceIds)
{
    public Dictionary<string, long> Facts { get; init; } = [];
    public Dictionary<string, long> SectionTimes { get; init; } = [];
}
public sealed record RecommendationRecord(string Id, string PlanId, string StepId, string Category, string Action,
    string Rationale, List<string> ObjectiveIds, int Priority, int Severity, double Confidence,
    List<StepQuestRequirement> SuccessCriteria, string ExpectedOutcome, long CreatedAt, long ExpiresAt,
    RecommendationStatus Status, long UpdatedAt, string StateReason, RecommendationBaseline Baseline,
    List<string> AlternativeReasons, List<string> DestinationKeys)
{
    public long DeferUntil { get; init; }
    public long PresentedAt { get; init; }
    public long? ManualConfirmedAt { get; init; }
    public string OutcomeId { get; init; } = "";
    public List<ExpectedOutcomeCriterion> OutcomeCriteria { get; init; } = [];
    public List<OutcomeCriterionProof> Proofs { get; init; } = [];
    public List<StrategyProvenance> Sources { get; init; } = [];
}
public sealed record InterventionDecision(string RecommendationId, string Decision, string Reason, long RecordedAt,
    string Context, string Confidence);
public sealed record OutcomeRecord(string Id, string RecommendationId, string ObjectiveId, string Result,
    string Attribution, long ObservedAt, string ClientKey, string SessionId, List<string> EvidenceIds,
    string Explanation, List<string> UnintendedConsequences);
public sealed record BehavioralEvidence(string Id, string Kind, string Subject, string Context, string SourceId,
    long ObservedAt, string SessionId, bool OpportunityAvailable, bool PrerequisiteDriven);
public sealed record StrategyProposal(string Id, string Kind, string Title, string Description, string ParentObjectiveId,
    string SourceQuote, string Reason, long CreatedAt, string Status = "Proposed");
public sealed record StrategyMetrics(long Assessments = 0, long PlansAccepted = 0, long PlansRejected = 0,
    long RecommendationsPresented = 0, long DuplicatesAvoided = 0, long OutcomesObserved = 0, long UnknownOutcomes = 0);
public sealed record StrategicState
{
    public int SchemaVersion { get; init; } = 1;
    public long Revision { get; init; }
    public SessionWindow? SessionWindow { get; init; }
    public DevelopmentProfile Development { get; init; } = new();
    public List<DevelopmentMilestone> Milestones { get; init; } = [];
    public List<ResourceReservation> Reservations { get; init; } = [];
    public List<GearRetention> Gear { get; init; } = [];
    public List<StrategicOpportunity> Opportunities { get; init; } = [];
    public List<OpportunityDecision> OpportunityDecisions { get; init; } = [];
    public StrategicPlan? Plan { get; init; }
    public List<RecommendationRecord> Recommendations { get; init; } = [];
    public List<InterventionDecision> Interventions { get; init; } = [];
    public List<OutcomeRecord> Outcomes { get; init; } = [];
    public List<BehavioralEvidence> Evidence { get; init; } = [];
    public List<StrategyProposal> Proposals { get; init; } = [];
    public StrategyMetrics Metrics { get; init; } = new();
    public PendingStrategicPresentation? PendingPresentation { get; init; }
    public long PresentedAt { get; init; }
    public bool LegacyGoldReservationMigrated { get; init; }
}
public sealed record PendingStrategicPresentation(AdviceSections Advice, List<MapPoi> MapPins, List<ResearchKnowledge> Research,
    NavigationNetwork? Network, StrategicPlan Plan, string GoalRevision, string ClientKey, long CreatedAt, long ExpiresAt)
{
    public string ObservationsRevision { get; init; } = "";
    public long AssessedAt { get; init; }
    public long AssessedVersion { get; init; }
    public string? BatchId { get; init; }
    public Dictionary<string, ObservedSection> AssessedSections { get; init; } = [];
}
public sealed record StrategicResponse(List<StrategicOpportunity> Opportunities, List<DevelopmentMilestone> Milestones,
    List<ResourceReservation> Reservations, List<GearRetention> Gear, List<StrategicHorizon> Horizons,
    List<StrategyProposal> Proposals, PreferenceProposal? PreferenceProposal = null);
public sealed record StrategyCommand(string Action, string Id = "", string Text = "", string ObjectiveId = "",
    int ItemId = 0, long Amount = 0, string Kind = "", string Role = "", long Until = 0,
    DevelopmentProfile? Development = null, PreferenceCommand? Preference = null, string Scope = "character",
    GoalPreferenceProfile? Profile = null);
