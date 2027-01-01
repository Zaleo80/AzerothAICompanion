using System.Text.Json;
using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

[JsonConverter(typeof(JsonStringEnumConverter<CompanionMode>))]
public enum CompanionMode { OnDemand, Minimal, Balanced, Proactive, Detailed }
[JsonConverter(typeof(JsonStringEnumConverter<PreferenceAdaptation>))]
public enum PreferenceAdaptation { Manual, Suggest, AutomaticUnlocked }
public static class GoalTypes
{
    public static readonly IReadOnlyList<string> Values = Array.AsReadOnly(new[] { "Achievement", "Habit", "Aspiration" });
    public const string Guidance = "Achievement is a measurable one-time outcome. Habit is recurring behaviour. Aspiration is an ongoing direction without a finish line.";

    // Keep an ongoing intention after completing a milestone. Explicit reset schedules still govern availability.
    internal static bool Continues(WeightedGoal goal, PlayerObjective? objective) =>
        goal.GoalType is "Habit" or "Aspiration" && objective is { Status: ObjectiveStatus.Completed }
        && !objective.Definition.Maintain && objective.Definition.RepeatHours == 0
        && objective.Definition.Activity?.Reset is not ("Daily" or "Weekly");
}
public sealed record WeightedGoal(string Id, string Title, int Weight, bool Locked = false, bool Rejected = false,
    string ObjectiveId = "", string ParentId = "", string OriginalText = "", string Origin = "Player")
{
    public string Timing { get; init; } = "Both";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GoalType { get; init; }
}
public sealed record PreferenceProposal(string Id, long ProfileVersion, Dictionary<string, int> Weights,
    string Reason, List<string> EvidenceIds, double Confidence, long CreatedAt);
public sealed record SessionFocus(string GoalId, string SessionId, long CreatedAt, long ExpiresAt);
public sealed record GoalSuggestion(string Id, string Title, string Description, string Kind, string Scope,
    string Origin, string SourceQuote, string Reason, bool Complementary, string Status = "Proposed", string ParentId = "")
{
    public string Timing { get; init; } = "Both";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GoalType { get; init; }
    // Request-owned claims; the host resolves these before publishing a canonical private draft.
    public List<string> EquivalentIds { get; init; } = [];
    public List<GoalSuggestionSource> ReconciledFrom { get; init; } = [];
}
public sealed record GoalSuggestionSource(string Id, string Title, string Description, string Kind, string Scope,
    string Origin, string SourceQuote, string Reason, bool Complementary, string Status, string ParentId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GoalType { get; init; }
}
public sealed record GoalPreferenceProfile
{
    public bool Equals(GoalPreferenceProfile? other) => other is not null &&
        JsonSerializer.Serialize(this, Protocol.Json) == JsonSerializer.Serialize(other, Protocol.Json);
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(JsonSerializer.Serialize(this, Protocol.Json));
    public int SchemaVersion { get; init; } = 1;
    public long Version { get; init; }
    public string Scope { get; init; } = "character";
    public List<WeightedGoal> Goals { get; init; } = [];
    public List<string> HardConstraints { get; init; } = [];
    public CompanionMode Companion { get; init; } = CompanionMode.Balanced;
    public bool CompanionOverride { get; init; }
    public PreferenceAdaptation Adaptation { get; init; } = PreferenceAdaptation.Manual;
    public bool AdaptationOverride { get; init; }
    public int MaximumAutomaticAdjustment { get; init; } = 200;
    public long MutedUntil { get; init; }
    public string MutedSessionId { get; init; } = "";
    public SessionFocus? Focus { get; init; }
    public List<PreferenceProposal> Proposals { get; init; } = [];
    public List<GoalSuggestion> Suggestions { get; init; } = [];
    // Keep an empty legacy profile byte-compatible for planning and edit revisions.
    [JsonIgnore] public List<GameplayInterest> Interests { get; init; } = [];
    [JsonPropertyName("interests"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<GameplayInterest>? SavedInterests
    {
        get => Interests.Count == 0 ? null : Interests;
        init => Interests = value ?? [];
    }
    public int GoalReviewVersion { get; init; }
    public bool RelativeBalance { get; init; }
    public bool StructuredSelectionConfirmed { get; init; }
    public string InitialGoalsTextHash { get; init; } = "";
    public string SelectedSessionId { get; init; } = "";
    public long SelectedSessionAt { get; init; }
    public long SelectedSessionUntil { get; init; }
}
public sealed record PreferenceCommand(string Action, string GoalId = "", int Weight = 0, string Text = "",
    string ObjectiveId = "", string ParentId = "", bool Flag = false, CompanionMode? Companion = null,
    PreferenceAdaptation? Adaptation = null, long Until = 0);

/// <summary>Exact integer allocation. Locks and exclusions are constraints, never scoring suggestions.</summary>
public static class GoalPreferences
{
    public const int Total = 10000;
    public const int MaximumGoals = 64;

    public static void Validate(GoalPreferenceProfile profile)
    {
        if (profile is null || profile.SchemaVersion != 1 || profile.Version < 0 || profile.GoalReviewVersion is < 0 or > GoalSuggestions.ReviewVersion || profile.Scope is not ("player" or "character")
            || !Enum.IsDefined(profile.Companion) || !Enum.IsDefined(profile.Adaptation)
            || profile.MaximumAutomaticAdjustment is < 1 or > 1000 || profile.MutedUntil < 0
            || profile.Goals is null || profile.Goals.Count > MaximumGoals || profile.HardConstraints is null
            || profile.HardConstraints.Count > 64 || profile.HardConstraints.Any(text => string.IsNullOrWhiteSpace(text) || text.Length > 1000)
            || profile.Proposals is null || profile.Proposals.Count > 64
            || profile.MutedSessionId is null || profile.MutedSessionId.Length > 200
            || profile.InitialGoalsTextHash is null || profile.InitialGoalsTextHash.Length > 64)
            throw new ProtocolException("Invalid goal preference profile.");
        GoalSuggestions.Validate(profile.Suggestions);
        GameplayInterests.Validate(profile.Interests);
        if (profile.SelectedSessionId is null || profile.SelectedSessionId.Length > 200 || profile.SelectedSessionAt < 0 || profile.SelectedSessionUntil < 0
            || profile.SelectedSessionUntil > 0 && (profile.SelectedSessionUntil <= profile.SelectedSessionAt || profile.SelectedSessionUntil > profile.SelectedSessionAt + PlayerMemory.MaximumSessionSeconds))
            throw new ProtocolException("Invalid session preference selection.");
        ValidateGoals(profile.Goals);
        var relative = profile.Goals.Where(goal => !goal.Rejected).ToList();
        if (profile.RelativeBalance && relative.Count > 0 && (relative.Min(goal => goal.Weight) <= 0 || relative.Max(goal => goal.Weight) > 2 * relative.Min(goal => goal.Weight)))
            throw new ProtocolException("Keep every selected goal positive and within twice the importance of the others.");
        if (profile.Focus is { } focus && (focus.CreatedAt <= 0 || focus.ExpiresAt <= focus.CreatedAt
            || focus.ExpiresAt > focus.CreatedAt + PlayerMemory.MaximumSessionSeconds || string.IsNullOrWhiteSpace(focus.SessionId)
            || string.IsNullOrWhiteSpace(focus.GoalId) || focus.GoalId.Length > 100
            || profile.Goals.Any(goal => !goal.Rejected) && !profile.Goals.Any(goal => goal.Id == focus.GoalId && !goal.Rejected)))
            throw new ProtocolException("Invalid temporary goal focus.");
        foreach (var proposal in profile.Proposals)
            if (proposal is null || string.IsNullOrWhiteSpace(proposal.Id) || proposal.Id.Length > 100
                || proposal.ProfileVersion < 0 || proposal.Weights is null || proposal.Weights.Count > MaximumGoals
                || proposal.Weights.Any(pair => pair.Value is < 0 or > Total) || string.IsNullOrWhiteSpace(proposal.Reason)
                || proposal.Reason.Length > 2000 || proposal.EvidenceIds is null || proposal.EvidenceIds.Count > 64
                || !double.IsFinite(proposal.Confidence) || proposal.Confidence is < 0 or > 1 || proposal.CreatedAt <= 0)
                throw new ProtocolException("Invalid preference proposal.");
    }

    private static void ValidateGoals(IReadOnlyList<WeightedGoal> goals, bool requireTotal = true)
    {
        if (goals is null || goals.Count > MaximumGoals || goals.Any(goal => goal is null || string.IsNullOrWhiteSpace(goal.Id)
            || !GameplayProgression.Timings.Contains(goal.Timing) || goal.Id.Length > 100 || string.IsNullOrWhiteSpace(goal.Title) || goal.Title.Length > 200
            || goal.GoalType != null && !GoalTypes.Values.Contains(goal.GoalType)
            || goal.Weight is < 0 or > Total || goal.Rejected && goal.Weight != 0 || goal.ObjectiveId is null || goal.ObjectiveId.Length > 100
            || goal.ParentId is null || goal.ParentId.Length > 100 || goal.OriginalText is null || goal.OriginalText.Length > 4000
            || goal.Origin is not ("Player" or "ExplicitStatement" or "Suggested"))
            || goals.Select(goal => goal.Id).Distinct(StringComparer.Ordinal).Count() != goals.Count)
            throw new ProtocolException("Invalid weighted goals.");
        var active = goals.Where(goal => !goal.Rejected).ToList();
        if (requireTotal && active.Count > 0 && active.Sum(goal => goal.Weight) != Total)
            throw new ProtocolException("Active goal weights must total exactly 100%. Locks cannot be silently changed.");
        var indexed = goals.ToDictionary(goal => goal.Id, StringComparer.Ordinal);
        foreach (var goal in goals)
        {
            var seen = new HashSet<string> { goal.Id }; var parent = goal.ParentId;
            while (parent.Length > 0)
            {
                if (!indexed.TryGetValue(parent, out var ancestor) || !seen.Add(parent))
                    throw new ProtocolException("Invalid goal hierarchy.");
                if (!goal.Rejected && !ancestor.Rejected)
                    throw new ProtocolException("Parent and child goals cannot both use the same weight budget.");
                parent = ancestor.ParentId;
            }
        }
    }

    // Largest remainder, with ordinal IDs as stable ties. Zero bases share equally.
    private static Dictionary<string, int> Allocate(IReadOnlyList<WeightedGoal> goals, int budget)
    {
        if (goals.Count == 0)
        {
            if (budget != 0) throw new ProtocolException("Unlock another goal to redistribute the remaining balance.");
            return [];
        }
        var sum = goals.Sum(goal => (long)goal.Weight);
        var denominator = sum == 0 ? goals.Count : sum;
        var shares = goals.Select(goal =>
        {
            var numerator = (long)budget * (sum == 0 ? 1 : goal.Weight);
            return (goal.Id, Whole: (int)(numerator / denominator), Remainder: numerator % denominator);
        }).ToList();
        var result = shares.ToDictionary(share => share.Id, share => share.Whole, StringComparer.Ordinal);
        foreach (var share in shares.OrderByDescending(share => share.Remainder).ThenBy(share => share.Id, StringComparer.Ordinal)
            .Take(budget - shares.Sum(share => share.Whole))) result[share.Id]++;
        return result;
    }

    public static List<WeightedGoal> SetWeight(IReadOnlyList<WeightedGoal> goals, string id, int requested)
    {
        ValidateGoals(goals);
        var selected = goals.SingleOrDefault(goal => goal.Id == id && !goal.Rejected)
            ?? throw new ProtocolException("Select an active goal.");
        if (selected.Locked) throw new ProtocolException("Unlock this goal before changing its weight.");
        var locked = goals.Where(goal => !goal.Rejected && goal.Locked).Sum(goal => goal.Weight);
        var others = goals.Where(goal => !goal.Rejected && !goal.Locked && goal.Id != id).ToList();
        var available = Total - locked;
        var weight = others.Count == 0 ? available : Math.Clamp(requested, 0, available);
        var allocation = Allocate(others, available - weight);
        var result = goals.Select(goal => goal.Id == id ? goal with { Weight = weight }
            : allocation.TryGetValue(goal.Id, out var share) ? goal with { Weight = share } : goal).ToList();
        ValidateGoals(result); return result;
    }

    public static List<WeightedGoal> Normalize(IReadOnlyList<WeightedGoal> goals)
    {
        ValidateGoals(goals, false);
        var active = goals.Where(goal => !goal.Rejected).ToList(); if (active.Count == 0) return goals.ToList();
        var locked = active.Where(goal => goal.Locked).Sum(goal => goal.Weight);
        if (locked > Total) throw new ProtocolException("Locked goal weights exceed the total budget. Unlock them before normalizing.");
        var allocation = Allocate(active.Where(goal => !goal.Locked).ToList(), Total - locked);
        var result = goals.Select(goal => allocation.TryGetValue(goal.Id, out var share) ? goal with { Weight = share } : goal).ToList();
        ValidateGoals(result); return result;
    }

    public static GoalPreferenceProfile Apply(GoalPreferenceProfile profile, PreferenceCommand command, string session, long now)
    {
        Validate(profile);
        if (command is null || now <= 0 || command.Text is null || command.Text.Length > 4000 || command.GoalId is null)
            throw new ProtocolException("Invalid preference edit.");
        var goals = profile.Goals.ToList(); var index = goals.FindIndex(goal => goal.Id == command.GoalId);
        var result = profile;
        switch (command.Action)
        {
            case "Weight": goals = SetWeight(goals, command.GoalId, command.Weight); break;
            case "Lock" when index >= 0 && !goals[index].Rejected: goals[index] = goals[index] with { Locked = command.Flag }; break;
            case "Rename" when index >= 0 && !string.IsNullOrWhiteSpace(command.Text) && command.Text.Length <= 200:
                goals[index] = goals[index] with { Title = command.Text }; break;
            case "Add" when index < 0 && goals.Count < MaximumGoals && !string.IsNullOrWhiteSpace(command.GoalId)
                && command.GoalId.Length <= 100 && !string.IsNullOrWhiteSpace(command.Text) && command.Text.Length <= 200:
            {
                var active = goals.Where(goal => !goal.Rejected).ToList();
                var available = Total - active.Where(goal => goal.Locked).Sum(goal => goal.Weight);
                if (active.Count > 0 && active.All(goal => goal.Locked) && command.Weight > 0)
                    throw new ProtocolException("Unlock a goal before giving this new goal part of the balance.");
                var weight = active.Count == 0 ? Total : Math.Clamp(command.Weight, 0, available);
                var allocation = Allocate(active.Where(goal => !goal.Locked).ToList(), available - weight);
                goals = goals.Select(goal => allocation.TryGetValue(goal.Id, out var share) ? goal with { Weight = share } : goal).ToList();
                goals.Add(new(command.GoalId, command.Text, weight, ObjectiveId: command.ObjectiveId,
                    ParentId: command.ParentId, OriginalText: command.Text)); break;
            }
            case "Reject" when index >= 0 && !goals[index].Rejected:
            {
                goals[index] = goals[index] with { Rejected = true, Weight = 0, Locked = false };
                var active = goals.Where(goal => !goal.Rejected).ToList();
                var available = Total - active.Where(goal => goal.Locked).Sum(goal => goal.Weight);
                var allocation = active.Count == 0 ? new Dictionary<string, int>() : Allocate(active.Where(goal => !goal.Locked).ToList(), available);
                goals = goals.Select(goal => allocation.TryGetValue(goal.Id, out var share) ? goal with { Weight = share } : goal).ToList(); break;
            }
            case "Companion" when command.Companion is { } mode: result = result with { Companion = mode, CompanionOverride = true }; break;
            case "Adaptation" when command.Adaptation is { } adaptation: result = result with { Adaptation = adaptation, AdaptationOverride = true }; break;
            case "Constraint":
                if (string.IsNullOrWhiteSpace(command.Text) || command.Text.Length > 1000) throw new ProtocolException("Describe the constraint in your own words.");
                result = result with { HardConstraints = command.Flag ? [.. result.HardConstraints, command.Text]
                    : result.HardConstraints.Where(text => text != command.Text).ToList() }; break;
            case "Focus" when profile.Scope == "character" && index >= 0 && !goals[index].Rejected:
                result = result with { Focus = new(command.GoalId, session, now,
                    Math.Min(command.Until > now ? command.Until : now + PlayerMemory.MaximumSessionSeconds, now + PlayerMemory.MaximumSessionSeconds)) }; break;
            case "ClearFocus": result = result with { Focus = null }; break;
            case "Mute" when profile.Scope == "character": result = result with { MutedUntil = Math.Clamp(command.Until, 0, now + PlayerMemory.MaximumSessionSeconds), MutedSessionId = session }; break;
            default: throw new ProtocolException("This preference change is not permitted.");
        }
        if (result.Focus is { } focus && !goals.Any(goal => goal.Id == focus.GoalId && !goal.Rejected)) result = result with { Focus = null };
        return Record(profile, result with { Goals = goals });
    }

    public static GoalPreferenceProfile Record(GoalPreferenceProfile before, GoalPreferenceProfile after)
    {
        after = after with { Suggestions = after.Suggestions.Select(suggestion => after.Goals.FirstOrDefault(goal => goal.Id == suggestion.Id) is { } goal
            && suggestion.Kind is "Goal" or "Objective" or "MandatoryObjective" && suggestion.Scope != "session"
                ? suggestion with { Title = goal.Title, Timing = goal.Timing, GoalType = goal.GoalType, Status = goal.Rejected ? "Rejected" : "Selected" } : suggestion).ToList() };
        Validate(after);
        // Keep the concurrency token without retaining earlier profile contents.
        if (before == (after with { Version = before.Version })) return before;
        return after with { Version = checked(before.Version + 1) };
    }

    public static bool FocusActive(GoalPreferenceProfile profile, CharacterState state, long now) => profile.Focus is { } focus
        && profile.Goals.Any(goal => goal.Id == focus.GoalId && !goal.Rejected) && focus.SessionId == state.SessionId && focus.ExpiresAt > now && !state.History.Any(entry => entry.SessionId == focus.SessionId
            && entry.Event.Kind == "session_ended" && entry.Event.ObservedAt >= focus.CreatedAt);

    public static GoalPreferenceProfile Effective(CharacterState state)
    {
        var shared = state.SharedStrategy; var character = state.Preferences.GoalPreferences;
        var selected = HasOwnBalance(character) ? character : shared?.Preferences ?? character;
        return selected with { Scope = "character", Companion = character.CompanionOverride ? character.Companion : shared?.Preferences.Companion ?? character.Companion,
            Interests = character.Interests,
            Suggestions = ReferenceEquals(selected, character) ? character.Suggestions
                : [.. selected.Suggestions.Where(s => s.Kind != "Avoidance"), .. character.Suggestions.Where(s => s.Kind == "Avoidance")],
            Adaptation = character.AdaptationOverride ? character.Adaptation : shared?.Preferences.Adaptation ?? character.Adaptation,
            Focus = character.Focus, MutedUntil = character.MutedUntil, MutedSessionId = character.MutedSessionId,
            HardConstraints = (shared?.Preferences.HardConstraints ?? []).Concat(character.HardConstraints).Distinct(StringComparer.Ordinal).ToList() };
    }
    public static bool HasOwnBalance(GoalPreferenceProfile profile) => profile.Goals.Count > 0 || profile.StructuredSelectionConfirmed;

    public static GoalPreferenceProfile PlanningProfile(CharacterState state, long now)
    {
        var profile = Effective(state);
        return profile with { Version = 0, Proposals = [],
            Suggestions = profile.Suggestions.Where(s => s.Kind == "Avoidance" && s.Status == "Selected").ToList(), Companion = CompanionMode.Balanced,
            CompanionOverride = false, Adaptation = PreferenceAdaptation.Manual, AdaptationOverride = false, MaximumAutomaticAdjustment = 200,
            Focus = FocusActive(profile, state, now) ? profile.Focus : null, MutedUntil = 0, MutedSessionId = "",
            SelectedSessionId = "", SelectedSessionAt = 0, SelectedSessionUntil = 0 };
    }

    public static GoalPreferenceProfile Propose(GoalPreferenceProfile profile, PreferenceProposal proposal,
        IReadOnlyList<BehavioralEvidence> evidence, long now)
    {
        Validate(profile);
        Validate(profile with { Proposals = [proposal] });
        if (proposal.ProfileVersion != profile.Version || proposal.Confidence is < 0 or > 1 || !double.IsFinite(proposal.Confidence)
            || proposal.EvidenceIds.Count == 0 || proposal.EvidenceIds.Any(id => evidence.All(entry => entry.Id != id))
            || !profile.Goals.Where(goal => !goal.Rejected).Select(goal => goal.Id).ToHashSet(StringComparer.Ordinal).SetEquals(proposal.Weights.Keys)
            || proposal.Weights.Values.Any(weight => weight is < 0 or > Total) || proposal.Weights.Values.Sum() != Total
            || profile.Goals.Where(goal => !goal.Rejected && goal.Locked).Any(goal => proposal.Weights[goal.Id] != goal.Weight))
            throw new ProtocolException("The preference proposal has stale scope, unsupported evidence or conflicts with locks.");
        if (profile.Adaptation == PreferenceAdaptation.Manual) return profile;
        var independent = evidence.Where(entry => proposal.EvidenceIds.Contains(entry.Id) && entry.OpportunityAvailable && !entry.PrerequisiteDriven
            && entry.Kind is "ExplicitFeedback" or "OutcomeReview").DistinctBy(entry => entry.SourceId).ToList();
        var small = profile.Goals.Where(goal => !goal.Rejected).All(goal => Math.Abs(proposal.Weights[goal.Id] - goal.Weight) <= profile.MaximumAutomaticAdjustment);
        if (profile.Adaptation == PreferenceAdaptation.AutomaticUnlocked && small && proposal.Confidence >= .8
            && independent.Count >= 3 && independent.Any(entry => entry.Kind == "ExplicitFeedback")
            && independent.Select(entry => entry.SessionId).Distinct(StringComparer.Ordinal).Count() >= 2)
        {
            var goals = profile.Goals.Select(goal => proposal.Weights.TryGetValue(goal.Id, out var weight) ? goal with { Weight = weight } : goal).ToList();
            return Record(profile, profile with { Goals = goals });
        }
        if (profile.Proposals.Any(old => old.Id == proposal.Id)) return profile;
        if (profile.Proposals.Count >= 64) throw new ProtocolException("Review existing preference proposals before adding more.");
        return profile with { Proposals = [.. profile.Proposals, proposal] };
    }

    public static GoalPreferenceProfile ReviewProposal(GoalPreferenceProfile profile, string id, bool accept)
    {
        var proposal = profile.Proposals.SingleOrDefault(proposal => proposal.Id == id) ?? throw new ProtocolException("Select a current preference proposal.");
        if (!accept) return Record(profile, profile with { Proposals = profile.Proposals.Where(proposal => proposal.Id != id).ToList() });
        if (proposal.ProfileVersion != profile.Version || profile.Goals.Where(goal => !goal.Rejected && goal.Locked)
            .Any(goal => !proposal.Weights.TryGetValue(goal.Id, out var weight) || weight != goal.Weight))
            throw new ProtocolException("This proposal conflicts with newer preferences or locks; request a fresh evaluation.");
        var goals = profile.Goals.Select(goal => proposal.Weights.TryGetValue(goal.Id, out var weight) ? goal with { Weight = weight } : goal).ToList();
        return Record(profile, profile with { Goals = goals, Proposals = profile.Proposals.Where(proposal => proposal.Id != id).ToList() });
    }

    public static bool Muted(GoalPreferenceProfile profile, CharacterState state, long now) => profile.MutedUntil > now
        && profile.MutedSessionId == state.SessionId && !state.History.Any(entry => entry.SessionId == profile.MutedSessionId
            && entry.Event.Kind == "session_ended" && entry.Event.ObservedAt >= profile.MutedUntil - PlayerMemory.MaximumSessionSeconds);

    public static object Context(CharacterState state, long now)
    {
        var profile = Effective(state);
        return new { profile.Version, profile.Scope, Progress = GameplayProgression.Balance(state),
            Goals = profile.Goals.Select(goal => goal with { ObjectiveId = GameplayProgression.Primary(state, goal) is { } objective
                && !GoalTypes.Continues(goal, objective) ? objective.Id : "" }),
            profile.HardConstraints, profile.Companion,
            GameplayInterests = AzerothAICompanion.Core.GameplayInterests.Context(state, now),
            PreferToAvoid = ActivityPreferences.Resolve(state, now) is { Count: > 0 } avoided ? avoided : null,
            Learned = PlayTrends.Active(state, now),
            profile.Adaptation, Focus = FocusActive(profile, state, now) ? GameplayProgression.Planning(state).Focus : null,
            SharedProfileId = state.SharedStrategy?.Id, SharedVersion = state.SharedStrategy?.Version,
            CharacterOverridesSharedWeights = HasOwnBalance(state.Preferences.GoalPreferences),
            Policy = "Use only applicable objectives and Active progress entries with planningWeight for contributions. Preserve saved weights and locks. Zero differs from rejection. Never adapt inactive goals or infer disinterest from completion. Respect hard constraints. Successors require player intent or review." };
    }
}
