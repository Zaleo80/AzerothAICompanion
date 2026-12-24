using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Project selected work only. Display numbers include player-inserted steps.
internal static class PlanLinks
{
    // Optional annotations can never establish an action, score, cost, destination or completion.
    internal static Dictionary<int, List<PlanBenefit>> Benefits(JsonObject? response,
        StrategicResponse? strategy, HashSet<string> active)
    {
        var result = new Dictionary<int, List<PlanBenefit>>();
        if (strategy is null || response?["sessionReview"] is not JsonObject review ||
            response["itinerary"] is not JsonArray actions) return result;
        foreach (var action in actions.OfType<JsonObject>())
        {
            if (action["relatedDomains"] is not JsonArray claims ||
                action["number"] is not JsonValue number || !number.TryGetValue<int>(out var step) || step <= 0) continue;
            var members = strategy.Opportunities.Where(o => o.AdviceStep == step).ToList();
            var verified = new List<PlanBenefit>();
            foreach (var claim in claims.OfType<JsonObject>().Take(StrategicOpportunities.Domains.Length - 1))
            {
                if (claim["domain"] is not JsonValue name || !name.TryGetValue<string>(out var domain) ||
                    claim["goalId"] is not JsonValue id || !id.TryGetValue<string>(out var goal) ||
                    !active.Contains(goal) || !StrategicOpportunities.Domains.Contains(domain) ||
                    review[domain] is not JsonArray benefits || !benefits.OfType<JsonObject>().Any(b =>
                        b["goalId"]?.ToString() == goal && b["value"] is JsonValue score &&
                        score.TryGetValue<int>(out var value) && value > 0 && value <= GoalPreferences.Total)) continue;
                var benefit = new PlanBenefit(domain, goal);
                if (Supported(benefit, members) && verified.All(b => b.Domain != domain)) verified.Add(benefit);
            }
            if (verified.Count > 0) result[step] = verified;
        }
        return result;
    }

    private static bool Supported(PlanBenefit benefit, List<StrategicOpportunity> members) =>
        members.All(o => o.Domain != benefit.Domain) && members.Any(o => o.Contributions.Any(c =>
            c.GoalId == benefit.GoalId && c.Value > 0 && c.Value <= GoalPreferences.Total));

    internal static HashSet<string> Active(CharacterState state) => GameplayProgression.Planning(state).Goals
        .Where(g => !g.Rejected && g.Weight > 0).Select(g => g.Id).ToHashSet(StringComparer.Ordinal);

    internal static List<PlanBenefit> CurrentBenefits(StrategicPlanStep step, List<StrategicOpportunity> members,
        HashSet<string> goals) => step.RelatedBenefits.Where(b => goals.Contains(b.GoalId) &&
            StrategicOpportunities.Domains.Contains(b.Domain) && Supported(b, members)).ToList();

    internal static IEnumerable<(ItineraryAction Action, int Number, StrategicPlanStep Step,
        List<StrategicOpportunity> Members)> Selected(CharacterState state, long now)
    {
        var plan = state.Strategy.Plan;
        // A pending presentation can already own the new opportunity list while the prior
        // plan is still displayed. Identical IDs do not authorize mixing these versions.
        if (state.Strategy.PendingPresentation is not null || plan is null ||
            plan.SessionId != state.SessionId || string.IsNullOrEmpty(plan.ClientKey)
            || plan.ClientKey != SqliteKnowledgeStore.ClientKey(state)
            || state.Advice.Itinerary is not { Structured: true } itinerary
            || itinerary.Text != state.Advice.NextSteps.Trim()) yield break;
        foreach (var action in itinerary.Actions.Take(MainAdvice.Limit(state)))
        {
            var step = plan.Steps.Find(s => s.Id == action.Id && s.Number == action.Number);
            if (step is null || step.OpportunityIds.Count == 0) continue;
            var members = state.Strategy.Opportunities.Where(o => o.AdviceStep == action.Number
                && step.OpportunityIds.Contains(o.Id) && StrategicSources.Current(o.Source, state, now)).ToList();
            if (members.Count != step.OpportunityIds.Count ||
                members.Select(m => m.Id).Distinct().Count() != members.Count) continue;
            yield return (action, RequestedSteps.DisplayNumber(state.RequestedSteps, action.Number), step, members);
        }
    }

    internal static object? Context(CharacterState state, long now)
    {
        var selected = Selected(state, now).ToList();
        if (selected.Count == 0) return null;
        var goals = Active(state);
        // Only project relationships between existing validated steps. Sharing a key
        // never establishes route geometry, ordering, completion or a new benefit.
        var goalIds = selected.ToDictionary(row => row.Number, row => row.Members
            .SelectMany(m => m.Contributions).Where(c => c.Value > 0 && goals.Contains(c.GoalId))
            .Select(c => c.GoalId).ToHashSet(StringComparer.Ordinal));
        return selected.Select(row => new
        {
            displayStep = row.Number, suggestedStep = row.Action.Number,
            plannedCostCopper = row.Step.CostCopper, requiredItems = row.Step.RequiredItems,
            prerequisites = selected.Where(p => row.Step.DependsOn.Contains(p.Action.Id) ||
                row.Members.Any(m => m.Dependencies.Any(p.Step.OpportunityIds.Contains)) && p.Number < row.Number)
                .Select(p => p.Number),
            activities = row.Members.Count > 1 ? row.Members.Select(m => new
            {
                m.Domain, m.Description, m.ObjectiveIds
            }) : null,
            relatedBenefits = CurrentBenefits(row.Step, row.Members, goals),
            sharedWith = selected.Where(other => other.Number != row.Number).Select(other => new
            {
                displayStep = other.Number,
                sameGoal = goalIds[row.Number].Overlaps(goalIds[other.Number]),
                sameObjective = row.Step.ObjectiveIds.Intersect(other.Step.ObjectiveIds, StringComparer.Ordinal).Any(),
                sameDestinationKey = row.Action.DestinationKeys.Intersect(other.Action.DestinationKeys, StringComparer.Ordinal).Any(),
                sameQuestPhase = row.Action.Requirements.Any(q => other.Action.Requirements.Any(r =>
                    r.QuestId == q.QuestId && r.Phase == q.Phase))
            }).Where(link => link.sameGoal || link.sameObjective || link.sameDestinationKey || link.sameQuestPhase),
            row.Action.RequiresDestination, row.Action.Requirements,
            benefits = row.Members.GroupBy(m => m.Domain).Select(group => new
            {
                domain = group.Key, goals = group.SelectMany(m => m.Contributions)
                    .Where(c => c.Value > 0 && goals.Contains(c.GoalId)).Select(c => c.GoalId).Distinct()
            })
        });
    }
}
