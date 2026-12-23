using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public static class RecommendationLifecycle
{
    public static RecommendationBaseline MinimalBaseline(CharacterState state, long now, IReadOnlyList<ExpectedOutcomeCriterion> criteria,
        IReadOnlyList<StepQuestRequirement> quests, IEnumerable<int> requiredItems)
    {
        var baseline = Baseline(state, now); var reserved = StrategicResources.Capture(state, now).ItemReservations.Keys.Concat(requiredItems).ToHashSet();
        var keys = criteria.Select(criterion => criterion.Kind + ":" + criterion.Target).ToHashSet(StringComparer.Ordinal);
        return baseline with { Items = baseline.Items.Where(pair => reserved.Contains(pair.Key)).ToDictionary(),
            Quests = baseline.Quests.Where(pair => quests.Any(requirement => requirement.QuestId == pair.Key)).ToDictionary(),
            Facts = baseline.Facts.Where(pair => keys.Contains(pair.Key)).ToDictionary(),
            EquipmentHash = criteria.Any(criterion => criterion.Kind == "Equipment") ? baseline.EquipmentHash : "",
            TalentsHash = criteria.Any(criterion => criterion.Kind == "Talent") ? baseline.TalentsHash : "",
            RecipesHash = criteria.Any(criterion => criterion.Kind == "Recipe") ? baseline.RecipesHash : "",
            FlightsHash = criteria.Any(criterion => criterion.Kind == "Flight") ? baseline.FlightsHash : "" };
    }
    public static bool Terminal(RecommendationStatus status) => status is RecommendationStatus.Resolved or RecommendationStatus.Expired
        or RecommendationStatus.Invalidated or RecommendationStatus.Superseded;

    public static RecommendationBaseline Baseline(CharacterState state, long now) => new(SqliteKnowledgeStore.ClientKey(state) ?? "",
        state.SessionId, now, StrategicResources.CarriedMoney(state), StrategicResources.CarriedItems(state),
        (state.Sections.GetValueOrDefault("quests")?.Data?["active"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(row => int.TryParse(row["id"]?.ToString(), out var id) && id > 0).GroupBy(row => int.Parse(row["id"]!.ToString()))
            .ToDictionary(group => group.Key, group => QuestActions.Ready(group.Last())),
        SectionHash(state, "equipment"), SectionHash(state, "talents"), SectionHash(state, "recipes"), SectionHash(state, "travel"), [])
        { Facts = OutcomeFacts.Capture(state), SectionTimes = state.Sections.Where(pair => new[] { "character", "inventory", "equipment", "talents", "recipes", "travel", "quests" }.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value.ObservedAt) };

    internal static string SectionHash(CharacterState state, string name) => state.Sections.TryGetValue(name, out var section)
        ? NavigationNetworks.Fingerprint(JsonSerializer.Serialize(new { section.Status, section.Data }, Protocol.Json)) : "";

    public static RecommendationRecord Change(RecommendationRecord record, string action, string reason, long now, long until = 0)
    {
        if (Terminal(record.Status)) throw new ProtocolException("This recommendation is historical. New work requires a current plan.");
        var target = action switch
        {
            "Validate" when record.Status == RecommendationStatus.Generated => RecommendationStatus.Validated,
            "Queue" when record.Status == RecommendationStatus.Validated => RecommendationStatus.Queued,
            "Present" when record.Status is RecommendationStatus.Queued or RecommendationStatus.Deferred => RecommendationStatus.Presented,
            "Accept" when record.Status is RecommendationStatus.Presented or RecommendationStatus.Deferred => RecommendationStatus.Accepted,
            "Defer" when record.Status is RecommendationStatus.Presented or RecommendationStatus.Accepted or RecommendationStatus.InProgress => RecommendationStatus.Deferred,
            "Dismiss" when record.Status is RecommendationStatus.Queued or RecommendationStatus.Presented or RecommendationStatus.Accepted or RecommendationStatus.Deferred => RecommendationStatus.Dismissed,
            "Start" when record.Status == RecommendationStatus.Accepted => RecommendationStatus.InProgress,
            "Resolve" when record.Status is RecommendationStatus.Accepted or RecommendationStatus.InProgress or RecommendationStatus.Presented => RecommendationStatus.Resolved,
            "ReportFailure" when record.Status is RecommendationStatus.Accepted or RecommendationStatus.InProgress or RecommendationStatus.Presented => RecommendationStatus.Resolved,
            "Invalidate" => RecommendationStatus.Invalidated,
            "Supersede" => RecommendationStatus.Superseded,
            _ => throw new ProtocolException("This recommendation transition is not permitted.")
        };
        return record with { Status = target, StateReason = reason, UpdatedAt = now,
            PresentedAt = target == RecommendationStatus.Presented ? now : record.PresentedAt,
            DeferUntil = target == RecommendationStatus.Deferred ? Math.Clamp(until > now ? until : now + 900, now + 1, now + 86400) : 0,
            ManualConfirmedAt = target == RecommendationStatus.Resolved ? now : record.ManualConfirmedAt };
    }

    public static CharacterState Apply(CharacterState state, StrategyCommand command, long now)
    {
        var records = state.Strategy.Recommendations.ToList(); var index = records.FindIndex(record => record.Id == command.Id);
        if (index < 0) throw new ProtocolException("Select a recommendation belonging to this character.");
        records[index] = Change(records[index], command.Action, command.Text, now, command.Until);
        var evidence = state.Strategy.Evidence;
        if (command.Action is "Accept" or "Dismiss" or "Defer") evidence = [.. evidence.Append(new BehavioralEvidence(
            "feedback:" + command.Id + ":" + now, "ExplicitFeedback", command.Action, records[index].Rationale,
            command.Id, now, state.SessionId, records[index].PresentedAt > 0 && records[index].ExpiresAt > now,
            state.Strategy.Plan?.Steps.FirstOrDefault(step => step.Id == records[index].StepId)?.DependsOn.Count > 0)).TakeLast(512)];
        var outcomes = state.Strategy.Outcomes;
        if (command.Action is "Dismiss" or "Resolve" or "ReportFailure") outcomes = [.. outcomes.Append(new OutcomeRecord("manual:" + command.Id + ":" + now, command.Id,
            records[index].ObjectiveIds.FirstOrDefault() ?? "", command.Action == "Dismiss" ? "NotFollowed" : command.Action == "ReportFailure" ? "Unsuccessful" : "Successful", "PlayerConfirmed", now,
            SqliteKnowledgeStore.ClientKey(state) ?? "", state.SessionId, ["feedback:" + command.Id + ":" + now],
            command.Action == "Dismiss" ? "The player explicitly dismissed this recommendation; no failure is inferred."
                : command.Action == "ReportFailure" ? "The player explicitly reported an attempted action that did not achieve its expected result. The cause remains unknown; no game observation or goal completion is created."
                : "The player confirmed completion; this is not a game observation.", [])).TakeLast(512)];
        return state with { Strategy = state.Strategy with { Recommendations = records, Evidence = evidence, Outcomes = outcomes, Revision = state.Strategy.Revision + 1 } };
    }

    public static CharacterState Reconcile(CharacterState state, long now)
    {
        var records = state.Strategy.Recommendations.Select(record =>
        {
            if (Terminal(record.Status)) return record;
            if (record.ExpiresAt <= now) return record with { Status = RecommendationStatus.Expired, UpdatedAt = now, StateReason = "Recommendation validity ended." };
            if (record.Baseline.ClientKey != SqliteKnowledgeStore.ClientKey(state)) return record with
                { Status = RecommendationStatus.Invalidated, UpdatedAt = now, StateReason = "The client context changed; revalidation is required." };
            if (record.Baseline.SessionId != state.SessionId) return record with
                { Status = RecommendationStatus.Invalidated, UpdatedAt = now, StateReason = "The gameplay session changed. Retained advice requires revalidation; login does not request it automatically." };
            if (record.ObjectiveIds.Any(id => !state.Objectives.Items.Any(objective => objective.Id == id && objective.Status == ObjectiveStatus.Active
                && PlayerObjectives.InScope(objective, state, now) && GameplayProgression.Applicable(state, objective)))) return record with
                { Status = RecommendationStatus.Invalidated, UpdatedAt = now, StateReason = "A linked objective is no longer active." };
            if (record.Status == RecommendationStatus.Deferred && record.DeferUntil <= now) return record with
                { Status = RecommendationStatus.Queued, UpdatedAt = now, StateReason = "The explicit deferral ended; presentation still requires the intervention policy." };
            return record;
        }).ToList();
        return records.Where((record, index) => record != state.Strategy.Recommendations[index]).Any()
            ? state with { Strategy = state.Strategy with { Recommendations = records } } : state;
    }
}

public sealed record GameplayActivity(string Kind, string Confidence, string Reason);
public static class StrategicIntervention
{
    public static GameplayActivity Classify(CharacterState state, long now)
    {
        var telemetry = state.Telemetry is { Status: "available" or "partial", ObservedAt: > 0 } observed
            && now - observed.ObservedAt is >= 0 and <= 3 ? observed.Data : null;
        if (telemetry?["combat"]?.ToString() == "true") return new("Combat", "Observed", "Fresh supported combat flag.");
        if (telemetry?["dead"]?.ToString() == "true" || telemetry?["isDead"]?.ToString() == "true") return new("Dead", "Observed", "Fresh supported death flag.");
        if (telemetry?["inInstance"]?.ToString() == "true") return new("Dungeon", "Observed", "Fresh supported instance flag; no encounter or completion is inferred.");
        if (telemetry?["interacting"]?.ToString() == "true") return new("Interaction", "Observed", "A supported vendor, trainer, bank or profession window is open.");
        if (state.BlockedAtExport) return new("InteractionOrCombat", "Conservative", "The exported context is blocked; do not assume an idle player.");
        if (PriorityScheduling.IsUnloadedSnapshot(state)) return new("Logout", "Observed", "The retained lifecycle ends this session.");
        var instance = state.Sections.GetValueOrDefault("instance");
        if (instance is { Status: "available" or "partial" } && now - instance.ObservedAt is >= 0 and <= 120
            && instance.Data?["inInstance"]?.ToString() == "true") return new("Dungeon", "Observed", "An instance is observed; no encounter or completion is inferred.");
        var progression = state.Sections.GetValueOrDefault("progression");
        if (progression is { Status: "available" or "partial" } && now - progression.ObservedAt is >= 0 and <= 120
            && progression.Data?["currentInstance"]?["kind"]?.ToString() is "party" or "raid")
            return new("Dungeon", "Observed", "An instance is observed; no encounter or completion is inferred.");
        if (telemetry?["onTaxi"]?.ToString() == "true") return new("Travel", "Observed", "Fresh taxi observation.");
        if (telemetry is not null) return new("World", "Partial", "Fresh location telemetry is available; activity intent remains unknown.");
        return new("Unknown", "Unknown", "No fresh supported activity classifier is available.");
    }

    public static InterventionDecision Decide(CharacterState state, RecommendationRecord recommendation, long now, bool playerRequested = false,
        long? unblockedAt = null)
    {
        var context = Classify(state, now); var profile = GoalPreferences.Effective(state);
        if (context.Kind == "Unknown" && unblockedAt is long at && now - at is >= 0 and <= 3
            && at >= state.ExportedAt && !PriorityScheduling.ContextPending(state))
            context = new("Unblocked", "Partial", "Fresh collector frame reports no combat or interaction.");
        string Decision(string disposition, string reason) => disposition + "\n" + reason;
        var result = playerRequested ? Decision("Present", "The player explicitly requested assistance.")
            : RecommendationLifecycle.Terminal(recommendation.Status) || recommendation.ExpiresAt <= now ? Decision("Discard", "The recommendation is no longer valid.")
            : recommendation.Status == RecommendationStatus.Dismissed ? Decision("Suppress", "The player dismissed this recommendation.")
            : recommendation.Status == RecommendationStatus.Deferred && recommendation.DeferUntil > now ? Decision("Defer", "The player's deferral is still active.")
            : profile.Companion == CompanionMode.OnDemand ? Decision("Suppress", "On-demand assistance permits explicit requests only.")
            : GoalPreferences.Muted(profile, state, now) ? Decision("Defer", "The player temporarily muted unsolicited guidance.")
            : context.Kind is "Combat" or "Dungeon" or "Dead" or "InteractionOrCombat" or "Interaction" ? Decision("Defer", "Unrelated unsolicited guidance waits for a suitable observed context.")
            : context.Kind == "Unknown" && recommendation.Severity < 2 ? Decision("Defer", "Unknown activity context requires conservative presentation.")
            : profile.Companion == CompanionMode.Minimal && recommendation.Severity < 2 ? Decision("Suppress", "Minimal assistance suppresses routine suggestions.")
            : profile.Companion == CompanionMode.Balanced && recommendation.Severity < 1 ? Decision("Suppress", "Balanced assistance keeps informational findings in the dashboard.")
            : BudgetExceeded(state, profile.Companion, now) ? Decision("Defer", "The companion's presentation cooldown or notification budget is in effect.")
            : Decision("Present", "Valid guidance fits the selected companion mode and observed context.");
        var parts = result.Split('\n', 2); return new(recommendation.Id, parts[0], parts[1], now, context.Kind, context.Confidence);
    }

    private static bool BudgetExceeded(CharacterState state, CompanionMode mode, long now)
    {
        var recent = state.Strategy.Interventions.Where(decision => decision.Decision == "Present" && decision.RecordedAt > now - 3600)
            .DistinctBy(decision => (decision.RecordedAt, Plan: state.Strategy.Recommendations.FirstOrDefault(record => record.Id == decision.RecommendationId)?.PlanId ?? decision.RecommendationId)).ToList();
        var hourly = mode switch { CompanionMode.Minimal => 3, CompanionMode.Balanced => 8, CompanionMode.Proactive => 16, CompanionMode.Detailed => 20, _ => 0 };
        var cooldown = mode switch { CompanionMode.Minimal => 600, CompanionMode.Balanced => 180, CompanionMode.Proactive => 90, _ => 60 };
        return recent.Count >= hourly || recent.Any(decision => decision.RecordedAt > now - cooldown);
    }

    public static CharacterState Present(CharacterState state, long now, bool playerRequested, long? unblockedAt = null)
    {
        var decisions = new List<InterventionDecision>(); var records = new List<RecommendationRecord>();
        // Related actions from one accepted plan are a single notification batch, retaining individual diagnostics.
        foreach (var record in state.Strategy.Recommendations)
        {
            if (record.Status is not (RecommendationStatus.Queued or RecommendationStatus.Deferred)) { records.Add(record); continue; }
            var decision = Decide(state, record, now, playerRequested, unblockedAt);
            var last = state.Strategy.Interventions.LastOrDefault(old => old.RecommendationId == record.Id);
            if (last is null || last.Decision != decision.Decision || last.Reason != decision.Reason || last.Context != decision.Context) decisions.Add(decision);
            records.Add(decision.Decision == "Present" ? record with { Status = RecommendationStatus.Presented,
                PresentedAt = now, UpdatedAt = now, StateReason = decision.Reason } : record);
        }
        return decisions.Count == 0 ? state : state with { Strategy = state.Strategy with { Recommendations = records,
            Interventions = [.. state.Strategy.Interventions.Concat(decisions).TakeLast(512)], Metrics = state.Strategy.Metrics with
            { RecommendationsPresented = state.Strategy.Metrics.RecommendationsPresented + decisions.Count(decision => decision.Decision == "Present") } } };
    }
}

public static class OutcomeFacts
{
    public static Dictionary<string, long> Capture(CharacterState state)
    {
        var facts = new Dictionary<string, long>(StringComparer.Ordinal);
        JsonObject? Data(string name) => state.Sections.GetValueOrDefault(name) is { Status: "available" or "partial" } section ? section.Data : null;
        if (long.TryParse(Data("inventory")?["freeSlots"]?.ToString(), out var slots) && slots >= 0) facts["Bags:free"] = slots;
        if (StrategicResources.CarriedMoney(state) is { } money) facts["Gold:carried"] = money;
        foreach (var row in (Data("equipment")?["slots"] as JsonArray ?? []).OfType<JsonObject>())
            if (int.TryParse(row["itemId"]?.ToString(), out var item) && item > 0) facts["Equipment:" + item] = 1;
        var talents = Data("talents");
        if (talents?["hasStagedChanges"]?.ToString() != "true")
            foreach (var row in (talents?["allocatedNodes"] as JsonArray ?? []).Concat(talents?["purchasableEntries"] as JsonArray ?? []).OfType<JsonObject>())
                if (int.TryParse(row["nodeId"]?.ToString(), out var node) && node > 0 && long.TryParse((row["ranksPurchased"] ?? row["currentRank"])?.ToString(), out var rank) && rank >= 0)
                    facts["Talent:" + node] = Math.Max(rank, facts.GetValueOrDefault("Talent:" + node));
        void Recipes(JsonNode? value)
        {
            if (value is JsonObject obj)
            {
                if (int.TryParse(obj["recipeId"]?.ToString(), out var recipe) && recipe > 0) facts["Recipe:" + recipe] = 1;
                foreach (var child in obj) Recipes(child.Value);
            }
            else if (value is JsonArray array) foreach (var child in array) Recipes(child);
        }
        Recipes(Data("recipes"));
        foreach (var flight in TravelEvidence.Merge(state).Flights.Where(flight => flight.Undiscovered == false && flight.Evidence is "TaxiWindow" or "TaxiQuote")) facts["Flight:" + flight.Id] = 1;
        return facts;
    }
}

public static class StrategicOutcomes
{
    public static CharacterState ConfirmNavigation(CharacterState state, IReadOnlyList<string> newlyConfirmed, long now)
    {
        foreach (var record in state.Strategy.Recommendations.Where(record => !RecommendationLifecycle.Terminal(record.Status)
            && record.OutcomeCriteria.Count > 0 && record.OutcomeCriteria.All(criterion => criterion.Kind == "Navigation" && newlyConfirmed.Contains(criterion.Target))).ToList())
            state = RecommendationLifecycle.Apply(state, new("Resolve", record.Id, "The player confirmed the linked navigation stop locally."), now);
        return state;
    }
    public static CharacterState Observe(CharacterState state, IReadOnlyList<HistoricalEvent> events, long now)
    {
        var records = state.Strategy.Recommendations.ToList(); var outcomes = state.Strategy.Outcomes.ToList();
        var client = SqliteKnowledgeStore.ClientKey(state); var resources = StrategicResources.Capture(state, now);
        for (var index = 0; index < records.Count; index++)
        {
            var recommendation = records[index];
            if (RecommendationLifecycle.Terminal(recommendation.Status) || recommendation.Baseline.ClientKey != client
                || recommendation.Baseline.SessionId != state.SessionId) continue;
            var proofs = recommendation.Proofs.ToList();
            foreach (var requirement in recommendation.SuccessCriteria)
            {
                var entry = events.FirstOrDefault(entry => entry.SessionId == state.SessionId && entry.Event.ObservedAt >= recommendation.CreatedAt
                    && entry.Event.Key == requirement.QuestId.ToString() && (entry.Event.Kind == "quest_turned_in"
                        || requirement.Phase == "Pickup" && entry.Event.Kind == "quest_accepted"
                        || requirement.Phase == "Objective" && entry.Event.Kind == "quest_objectives_completed"));
                if (entry is null || entry.Event.ObservedAt > now + 300) continue;
                var criterionId = "quest:" + requirement.QuestId + ":" + requirement.Phase;
                if (proofs.All(proof => proof.CriterionId != criterionId)) proofs.Add(new(criterionId, entry.SessionId + ":" + entry.Event.Sequence,
                    NavigationNetworks.Fingerprint(JsonSerializer.Serialize(entry.Event, Protocol.Json)), entry.Event.ObservedAt));
            }
            var facts = OutcomeFacts.Capture(state);
            foreach (var criterion in recommendation.OutcomeCriteria)
            {
                if (proofs.Any(proof => proof.CriterionId == criterion.Id) || criterion.Kind == "Navigation") continue;
                var key = criterion.Kind + ":" + criterion.Target;
                var sectionName = criterion.Kind switch { "Equipment" => "equipment", "Bags" => "inventory", "Talent" => "talents", "Recipe" => "recipes", "Flight" => "travel", "Gold" => "character", _ => "" };
                var section = state.Sections.GetValueOrDefault(sectionName);
                if (section is null || section.ObservedAt <= recommendation.Baseline.ObservedAt || section.ObservedAt > now + 300
                    || !facts.TryGetValue(key, out var value) || value < criterion.Amount) continue;
                var baselineKnown = recommendation.Baseline.Facts.TryGetValue(key, out var before) && before < criterion.Amount;
                var changedEquipment = criterion.Kind == "Equipment" && recommendation.Baseline.EquipmentHash.Length > 0
                    && recommendation.Baseline.EquipmentHash != RecommendationLifecycle.SectionHash(state, sectionName) && !recommendation.Baseline.Facts.ContainsKey(key);
                var learned = events.Any(entry => entry.SessionId == state.SessionId && entry.Event.ObservedAt > recommendation.Baseline.ObservedAt
                    && entry.Event.ObservedAt <= now + 300 && criterion.Kind == "Recipe" && entry.Event.Kind == "recipe_learned" && entry.Event.Key == criterion.Target);
                var flight = criterion.Kind == "Flight" && !recommendation.Baseline.Facts.ContainsKey(key) && TravelEvidence.Merge(state).Flights.Any(value => value.Id == criterion.Target
                    && value.Undiscovered == false && value.Evidence is "TaxiWindow" or "TaxiQuote" && value.ObservedAt > recommendation.Baseline.ObservedAt);
                if (!baselineKnown && !changedEquipment && !learned && !flight) continue;
                proofs.Add(new(criterion.Id, "section:" + sectionName, RecommendationLifecycle.SectionHash(state, sectionName), section.ObservedAt));
            }
            var evidence = proofs.Select(proof => proof.SourceId + ":" + proof.ContentHash).Distinct().ToList(); var matched = proofs.Count;
            var unintended = new List<string>();
            foreach (var pair in resources.ItemReservations)
                if (recommendation.Baseline.Items.TryGetValue(pair.Key, out var before) && (resources.CarriedItems.TryGetValue(pair.Key, out var after)
                    || state.Sections.GetValueOrDefault("inventory")?.Status == "available" && (after = 0) == 0)
                    && after < before && after < pair.Value) unintended.Add("The observed carried quantity of reserved item " + pair.Key + " fell below its reservation; the cause is unknown.");
            if (recommendation.Baseline.MoneyCopper is { } oldMoney && resources.CarriedCopper is { } money
                && money < oldMoney && money < resources.GoldReserved) unintended.Add("Observed carried money fell below accepted reserves; spending intent and cause are unknown.");
            if (matched == 0 && unintended.Count == 0) continue;
            records[index] = recommendation with { Proofs = proofs };
            var result = matched == recommendation.SuccessCriteria.Count + recommendation.OutcomeCriteria.Count && matched > 0 ? "Successful" : matched > 0 ? "Partial" : "Unknown";
            var id = "outcome:" + NavigationNetworks.Fingerprint(recommendation.Id + ":" + string.Join("|", evidence.Order()) + ":" + string.Join("|", unintended));
            if (outcomes.Any(outcome => outcome.Id == id)) continue;
            outcomes.Add(new(id, recommendation.Id, recommendation.ObjectiveIds.FirstOrDefault() ?? "", result, "CausalityUnknown",
                proofs.Count > 0 ? proofs.Max(proof => proof.ObservedAt) : now,
                client ?? "", state.SessionId, evidence, result == "Successful" ? "The expected results were observed; this does not prove the advice was followed."
                    : result == "Partial" ? "Some expected phases were observed; the remaining outcome is unknown." : "A resource change was observed without an established attempt or cause.", unintended));
            if (result == "Successful") records[index] = records[index] with { Status = RecommendationStatus.Resolved, OutcomeId = id,
                UpdatedAt = now, StateReason = "Expected phases were observed; causal attribution remains unknown." };
        }
        var learning = state.Strategy.Evidence.ToList();
        foreach (var outcome in outcomes.Where(outcome => state.Strategy.Outcomes.All(old => old.Id != outcome.Id)))
        {
            var record = records.FirstOrDefault(record => record.Id == outcome.RecommendationId);
            if (record is null || outcome.Result is not ("Successful" or "Partial")) continue;
            learning.Add(new("learning:" + NavigationNetworks.Fingerprint(outcome.Id)[..32], "OutcomeReview", outcome.Result,
                record.Category + ": " + record.ExpectedOutcome + ". Result achieved; enjoyment and causal attribution remain unknown.",
                outcome.Id, outcome.ObservedAt, outcome.SessionId, record.PresentedAt > 0,
                state.Strategy.Plan?.Steps.FirstOrDefault(step => step.Id == record.StepId)?.DependsOn.Count > 0));
        }
        return state with { Strategy = state.Strategy with { Recommendations = records, Outcomes = outcomes.TakeLast(512).ToList(), Evidence = learning.TakeLast(512).ToList(),
            Metrics = state.Strategy.Metrics with { OutcomesObserved = outcomes.Count(outcome => outcome.Result is "Successful" or "Partial"),
                UnknownOutcomes = outcomes.Count(outcome => outcome.Result == "Unknown") } } };
    }
}
