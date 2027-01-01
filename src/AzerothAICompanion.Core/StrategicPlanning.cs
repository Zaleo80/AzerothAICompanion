using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record PlanningIntention(string Id, string Text, string Scope, long CreatedAt, long ExpiresAt)
{
    public string ObjectiveId { get; init; } = "";
    public string ObjectiveTitle { get; init; } = "";
}
public sealed record PlanningIntentSnapshot(int SchemaVersion, string CharacterId, string SessionId,
    string Revision, long CapturedAt, IReadOnlyList<PlanningIntention> Intentions)
{
    public long ObjectiveRevision { get; init; }
}
public sealed record GoalPlanDecision(string IntentionId, string Disposition, List<int> AdviceSteps,
    string Reason, string NextMilestone, string ReconsiderWhen);
public sealed record StrategicReview(string IntentRevision, List<GoalPlanDecision> Goals)
{
    // Bound by Windows after validation. The provider cannot supply or rewrite the original intentions.
    public PlanningIntentSnapshot? IntentSnapshot { get; init; }
}

/// <summary>Connects explicit intentions to the existing shared itinerary, without creating work or editing memory.</summary>
public static class StrategicPlanning
{

    public static List<PlanningIntention> StatedIntentions(CharacterState state, long now)
    {
        var effective = PlayerMemory.Project(state, now);
        var current = PlayerMemory.Current(state, now);
        var intentions = new List<PlanningIntention>();
        var weighted = GoalPreferences.Effective(state);
        if (effective.Preferences.Playstyle is { Goals.Length: > 0 } profile && !string.IsNullOrWhiteSpace(profile.Goals)
            && !(weighted.StructuredSelectionConfirmed && weighted.InitialGoalsTextHash == NavigationNetworks.Fingerprint(profile.Goals)))
        {
            var correction = current.LastOrDefault(entry => entry.ProfileField == "goals"
                && entry.ProfileSavedAt == (state.Preferences.Playstyle?.SavedAt ?? 0));
            intentions.Add(new(correction?.Id ?? "profile:" + profile.SavedAt + ":goals", profile.Goals,
                "goal", correction?.CreatedAt ?? profile.SavedAt, 0));
        }
        intentions.AddRange(current.Where(entry => entry.Scope is "goal" or "session")
            .Select(entry => new PlanningIntention(entry.Id, entry.Text, entry.Scope, entry.CreatedAt, entry.ExpiresAt)));
        intentions.AddRange(weighted.Goals.Where(goal => !goal.Rejected).Select(goal => new PlanningIntention("weighted:" + goal.Id,
            goal.Title + (goal.OriginalText.Length > 0 ? "\n" + goal.OriginalText : ""), "goal", state.Preferences.Playstyle?.SavedAt ?? 0, 0)));
        var local = state.Preferences.GoalPreferences;
        if (local.SelectedSessionId == state.SessionId && local.SelectedSessionUntil > now && !state.History.Any(entry => entry.SessionId == state.SessionId
            && entry.Event.Kind == "session_ended" && entry.Event.ObservedAt >= local.SelectedSessionAt))
            intentions.AddRange(local.Suggestions.Where(value => value.Status == "Selected" && (value.Scope == "session" || value.Kind == "Session"))
                .Select(value => new PlanningIntention("session-goal:" + value.Id, value.Title + "\n" + value.Description, "session", local.SelectedSessionAt, local.SelectedSessionUntil)));
        return intentions;
    }

    public static PlanningIntentSnapshot Capture(CharacterState state, long now)
    {
        PlayerObjectives.Validate(state);
        var effective = PlayerMemory.Project(state, now);
        var current = PlayerMemory.Current(state, now);
        var managed = state.Objectives.Items.Where(objective => objective.Status != ObjectiveStatus.Proposed).ToList();
        var goals = GameplayProgression.Planning(state).Goals.ToDictionary(goal => "weighted:" + goal.Id);
        var sourceIds = managed.Where(item => !goals.TryGetValue(PlayerObjectives.SourceReference(item), out var goal)
                || !GoalTypes.Continues(goal, item))
            .Select(PlayerObjectives.SourceReference).Where(id => id.Length > 0).ToHashSet(StringComparer.Ordinal);
        var intentions = StatedIntentions(state, now).Where(intention => !sourceIds.Contains(intention.Id)
            && (!intention.Id.StartsWith("weighted:", StringComparison.Ordinal) || goals.ContainsKey(intention.Id))).ToList();
        intentions.AddRange(managed.Where(objective => objective.Status is ObjectiveStatus.Accepted or ObjectiveStatus.Active or ObjectiveStatus.Blocked
                && PlayerObjectives.InScope(objective, state, now) && GameplayProgression.Applicable(state, objective)).Select(objective => new PlanningIntention(objective.Id,
                objective.Definition.Title + (objective.Definition.Description.Length > 0 ? "\n" + objective.Definition.Description : ""),
                objective.Definition.Scope == "session" ? "session" : "goal", objective.CreatedAt, objective.ExpiresAt)
                { ObjectiveId = objective.Id, ObjectiveTitle = objective.Definition.Title }));
        // Exclude the clock and gameplay telemetry. Expiry/session-end changes the effective set itself.
        var identity = JsonSerializer.Serialize(new
        {
            state.CharacterId, state.SessionId, Gameplay = GameplayProgression.Context(state), Client = SqliteKnowledgeStore.ClientKey(state),
            Preferences = effective.Preferences with { GoalPreferences = GoalPreferences.PlanningProfile(state, now) }, effective.PlayerNotes,
            Memory = current.Select(entry => new { entry.Id, entry.Scope, entry.Text, entry.CreatedAt, entry.ExpiresAt, entry.ProfileField })
            , Objectives = managed.Select(objective => new { objective.Id, objective.Definition, objective.Status, objective.Revision,
                objective.Source.ReferenceId, objective.BlockingReason, objective.ExpiresAt })
        }, Protocol.Json);
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return new(1, state.CharacterId, state.SessionId, revision, now, intentions.AsReadOnly()) { ObjectiveRevision = state.Objectives.Revision };
    }

    internal static JsonNode Schema() => JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"properties":{
          "intentRevision":{"type":"string"},
          "goals":{"type":"array","maxItems":769,"items":{"type":"object","additionalProperties":false,
            "properties":{"intentionId":{"type":"string"},
              "disposition":{"type":"string","enum":["Advancing","Deferred","Blocked","Respected"]},
              "adviceSteps":{"type":"array","maxItems":10,"items":{"type":"integer"},"description":"All selected itinerary numbers advancing this intention, including conditional later actions. This list alone assigns the intention to selected steps. Deferred, Blocked and Respected require an empty list."},
              "reason":{"type":"string","maxLength":1200},"nextMilestone":{"type":"string","maxLength":1200},
              "reconsiderWhen":{"type":"string","maxLength":1200,"description":"For Deferred or Blocked give a concrete condition for reconsidering this goal."}},
            "required":["intentionId","disposition","adviceSteps","reason","nextMilestone","reconsiderWhen"]}}},
          "required":["intentRevision","goals"]}
        """)!;

    internal static void ConstrainReview(JsonNode schema, PlanningIntentSnapshot intent)
    {
        var fields = schema["properties"]!;
        fields["intentRevision"]!["enum"] = new JsonArray(intent.Revision);
        var goals = fields["goals"]!;
        var decision = goals["items"]!["properties"]!;
        goals["description"] = "Decide the complete feasible itinerary before assigning numbers. Advancing commits to emitting every referenced action. If no action is supported, use no Advancing decisions and leave all adviceSteps empty.";
        if (intent.Intentions.All(item => item.Scope != "session"))
            decision["disposition"]!["enum"] = new JsonArray("Advancing", "Deferred", "Blocked");
    }

    internal static StrategicReview? Read(JsonNode? value, string nextSteps)
    {
        if (value is null) return null; // Existing saved advice and older provider fixtures remain readable.
        StrategicReview? review;
        try { review = value.Deserialize<StrategicReview>(Protocol.Json); }
        catch (JsonException) { throw new ProtocolException("Invalid strategic goal review."); }
        var steps = MainAdvice.Actions(nextSteps).Select(action => action.Number).ToHashSet();
        bool Text(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 1200;
        if (review is null || review.IntentRevision is not { Length: 64 } || review.Goals is null || review.Goals.Count > 769
            || review.Goals.Any(goal => goal is null || goal.IntentionId is not { Length: > 0 and <= 200 }
                || goal.Disposition is not ("Advancing" or "Deferred" or "Blocked" or "Respected")
                || !Text(goal.Reason) || !Text(goal.NextMilestone) || goal.ReconsiderWhen is null || goal.ReconsiderWhen.Length > 1200
                || goal.Disposition is "Deferred" or "Blocked" && !Text(goal.ReconsiderWhen)
                || goal.AdviceSteps is null || goal.AdviceSteps.Count > MainAdvice.Capacity
                || goal.AdviceSteps.Distinct().Count() != goal.AdviceSteps.Count
                || goal.AdviceSteps.Any(step => !steps.Contains(step))
                || (goal.Disposition == "Advancing") != (goal.AdviceSteps.Count > 0))
            || review.Goals.Select(goal => goal.IntentionId).Distinct(StringComparer.Ordinal).Count() != review.Goals.Count)
            throw new ProtocolException("Incomplete strategic goal review or invalid action references.");
        return review;
    }

    public static Recommendation Bind(CharacterState captured, Recommendation answer, long capturedAt)
    {
        if (answer.Advice?.StrategicReview is null) return answer;
        return BindSnapshot(Capture(captured,capturedAt),answer);
    }

    // The strategic review owns the step links. Project them before validating source hashes.
    // A shared stop does not imply that every supporting activity advances every objective.
    internal static Recommendation LinkSelected(CharacterState captured, Recommendation bound, IReadOnlySet<string> projected)
    {
        if (projected.Count == 0 || bound.Advice?.Itinerary is not { } itinerary ||
            bound.StrategyResponse is not { } strategy) return bound;
        var active = captured.Objectives.Items.Where(o => o.Status == ObjectiveStatus.Active)
            .ToDictionary(o => o.Id, StringComparer.Ordinal);
        var goals = GameplayProgression.Planning(captured).Goals.ToDictionary(g => g.Id, StringComparer.Ordinal);
        var members = strategy.Opportunities.ToLookup(o => o.AdviceStep);
        var actions = itinerary.Actions.ToDictionary(a => a.Number);
        StrategicOpportunity Link(StrategicOpportunity member)
        {
            if (member.AdviceStep <= 0 || !projected.Contains(member.Id) || member.ObjectiveIds is not { Count: 0 }
                || !actions.TryGetValue(member.AdviceStep, out var action)) return member;
            var shared = members[member.AdviceStep].Skip(1).Any();
            var links = (action.ObjectiveIds ?? []).Where(id => active.TryGetValue(id, out var objective)
                && (!shared || member.Contributions?.Any(c => c is { Value: > 0 } &&
                    goals.TryGetValue(c.GoalId, out var goal) && GameplayProgression.Linked(goal, objective)) == true)).ToList();
            // The complete review remains on the action even for a larger set of objectives.
            return links.Count <= 64 ? member with { ObjectiveIds = links } : member;
        }
        return bound with { StrategyResponse = strategy with { Opportunities = strategy.Opportunities.Select(Link).ToList() } };
    }

    internal static void ValidateMemberLinks(ItineraryAction action, StrategicOpportunity member)
    {
        if (member.ObjectiveIds is null) throw new ProtocolException("Missing strategic objective links.");
        foreach (var objectiveId in member.ObjectiveIds.Where(id => !(action.ObjectiveIds ?? []).Contains(id)))
            throw new ProtocolException($"Strategic opportunity '{member.Id}' at adviceStep {action.Number} references objective '{objectiveId}', "
                + "but that objective's Advancing strategicReview decision does not include this step. Pending advice is not applied.");
    }

    internal static Recommendation BindSnapshot(PlanningIntentSnapshot snapshot, Recommendation answer)
    {
        if (answer.Advice?.StrategicReview is not { } review) return answer;
        Read(JsonSerializer.SerializeToNode(review, Protocol.Json), answer.Advice.NextSteps);
        var indexed = snapshot.Intentions.ToDictionary(intention => intention.Id, StringComparer.Ordinal);
        if (review.IntentRevision != snapshot.Revision || !indexed.Keys.ToHashSet(StringComparer.Ordinal)
                .SetEquals(review.Goals.Select(goal => goal.IntentionId))
            || review.Goals.Any(goal => goal.Disposition == "Respected" && indexed[goal.IntentionId].Scope != "session"))
            throw new ProtocolException("Strategic review must cover exactly this request's active goals and session wishes.");
        var itinerary = answer.Advice.Itinerary;
        if (itinerary is not null)
            itinerary = itinerary with { Actions = itinerary.Actions.Select(action => action with { ObjectiveIds = review.Goals
                .Where(goal => goal.AdviceSteps.Contains(action.Number)).Select(goal => indexed[goal.IntentionId].ObjectiveId)
                .Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToList() }).ToList() };
        // Reject inconsistent explicit links before a revision can displace a usable draft.
        if (itinerary is not null && answer.StrategyResponse is { } strategy)
        {
            if (strategy.Opportunities is not { Count: <= 128 } || strategy.Opportunities.Any(o => o is null))
                throw new ProtocolException("Invalid strategic opportunities.");
            foreach (var action in itinerary.Actions)
                foreach (var member in strategy.Opportunities.Where(o => o.AdviceStep == action.Number))
                    ValidateMemberLinks(action, member);
        }
        return answer with { Advice = answer.Advice with { StrategicReview = review with { IntentSnapshot = snapshot }, Itinerary = itinerary } };
    }
}
