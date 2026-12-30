namespace AzerothAICompanion.Core;

// Only the winning assessment can change the active itinerary. A deferred stop
// is prose, never a checklist item, a map target or an independent request.
internal static class TravelAdvice
{
    private const string Reason = "The destination or a prerequisite stop still needs verification.";

    internal static HashSet<int> Deferred(CharacterState state, Recommendation answer, long now)
    {
        var deferred = MainAdvice.MissingDestinations(state, answer, now);
        if (deferred.Count == 0) return deferred;
        ExpandDependencies(answer, deferred, new(StringComparer.Ordinal));
        return deferred;
    }

    // Accounted activities can have prerequisites of their own, including
    // indirect ones through an unselected opportunity.
    private static void ExpandDependencies(Recommendation answer, HashSet<int> deferred, HashSet<string> blocked)
    {
        var actions = answer.Advice!.Itinerary!.Actions;
        var members = answer.StrategyResponse?.Opportunities ?? [];
        bool changed;
        do
        {
            changed = false;
            foreach (var member in members)
                if (blocked.Contains(member.Id) || deferred.Contains(member.AdviceStep) || member.Dependencies.Any(blocked.Contains))
                {
                    changed |= blocked.Add(member.Id);
                    if (member.AdviceStep > 0) changed |= deferred.Add(member.AdviceStep);
                }
            var ids = actions.Where(a => deferred.Contains(a.Number)).Select(a => a.Id).ToHashSet();
            foreach (var action in actions.Where(a => a.DependsOn.Any(ids.Contains)))
                changed |= deferred.Add(action.Number);
        } while (changed);
    }

    private static string Describe(ItineraryAction action) =>
        string.IsNullOrWhiteSpace(action.Condition) || action.Text.Contains(action.Condition, StringComparison.OrdinalIgnoreCase)
            ? action.Text : action.Text + " " + action.Condition;

    internal static Recommendation RetainDeferred(CharacterState state, Recommendation first, Recommendation chosen, long now)
    {
        if (first.SelectionConflict || first.Advice?.Itinerary is not { } before ||
            chosen.Advice?.Itinerary is not { } after) return chosen;
        var deferred = Deferred(state, first, now);
        var later = before.Actions.Where(a => deferred.Contains(a.Number) && !after.Actions.Any(b => b.Id == a.Id
                || b.Text == a.Text || a.Requirements.Count > 0 && b.Requirements.SequenceEqual(a.Requirements)))
            .Select(Describe).ToList();
        return later.Count == 0 ? chosen : chosen with
        {
            Advice = chosen.Advice with { Itinerary = after with { DeferredTravel = later } }
        };
    }

    internal static Recommendation Select(CharacterState state, Recommendation answer, long now)
    {
        if (answer.DestinationUnresolved || answer.Advice?.Itinerary is not { Structured: true } plan) return answer;
        var deferred = Deferred(state, answer, now);
        if (deferred.Count == 0) return answer;
        if (deferred.Count == plan.Actions.Count) return answer with { DestinationUnresolved = true };
        return RetainActions(state, answer, plan, deferred);
    }

    internal static Recommendation QuarantineIdentityConflicts(CharacterState state, Recommendation answer,
        IReadOnlySet<string> compactActivities)
    {
        if (compactActivities.Count == 0 || answer.Advice?.Itinerary is not { Structured: true }
            || answer.StrategyResponse is not { } strategy
            || strategy.Opportunities.Any(member => member is null || member.Dependencies is null)) return answer;
        var duplicates = strategy.Opportunities.GroupBy(member => member.Id, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any()).ToArray();
        if (duplicates.Length == 0 || duplicates.Any(group => !compactActivities.Contains(group.Key)
                || group.Count(member => member.AdviceStep > 0) != 1)) return answer;

        return QuarantineActivities(state, answer, duplicates.Select(group => group.Key).ToHashSet(StringComparer.Ordinal));
    }

    internal static Recommendation QuarantineActivities(CharacterState state, Recommendation answer, HashSet<string> blocked)
    {
        if (blocked.Count == 0 || answer.Advice?.Itinerary is not { Structured: true } plan ||
            answer.StrategyResponse?.Opportunities is not { } opportunities ||
            opportunities.Any(member => member is null || member.Dependencies is null)) return answer;
        MainAdvice.Validate(answer.Advice.NextSteps, MainAdvice.Limit(state));
        HashSet<int> deferred = [];
        ExpandDependencies(answer, deferred, blocked);
        if (deferred.Count == 0) return answer;
        var excluded = deferred.Order().ToArray();
        // Keep the invalid draft for terminal validation if the bounded correction fails.
        // Its disputed steps are excluded from the correction input.
        if (deferred.Count == plan.Actions.Count)
            return answer with { ConflictingActivitySteps = excluded, SelectionConflict = true };
        return RetainActions(state, answer with { ConflictingActivitySteps = excluded }, plan, deferred, blocked);
    }

    private static Recommendation RetainActions(CharacterState state, Recommendation answer,
        ProgressionItinerary plan, HashSet<int> deferred, HashSet<string>? blocked = null)
    {
        var kept = plan.Actions.Where(a => !deferred.Contains(a.Number)).ToList();
        var reason = blocked is null ? Reason : "This action still needs consistent activity accounting.";
        var reconsiderWhen = blocked is null ? "When the stop is verified." : "When the activity has consistent accounting.";

        var numbers = kept.Select((a, i) => (a.Number, Next: i + 1)).ToDictionary(p => p.Number, p => p.Next);
        List<int> Remap(List<int> steps) => steps.Where(numbers.ContainsKey).Select(n => numbers[n]).ToList();
        var itinerary = plan with
        {
            Actions = kept.Select(a => a with { Number = numbers[a.Number] }).ToList(),
            DeferredTravel = blocked is null
                ? [..plan.DeferredTravel ?? [], ..plan.Actions.Where(a => deferred.Contains(a.Number)).Select(Describe)]
                : plan.DeferredTravel
        };
        var advice = answer.Advice!;
        if (advice.JourneyReview is { } journey)
        {
            var quests = journey.Quests.Select(q => q with { AdviceSteps = Remap(q.AdviceSteps) })
                .Select(q => q.AdviceSteps.Count == 0 && q.Role is "Primary" or "Opportunity"
                    ? q with { Role = "Deferred", Reason = reason } : q).ToList();
            var horizon = journey.Horizon.Select(h => h with { AdviceSteps = Remap(h.AdviceSteps) })
                .Select(h => h.AdviceSteps.Count == 0 && h.Disposition == "Included"
                    ? h with { Disposition = "Deferred", Reason = reason } : h).ToList();
            advice = advice with { JourneyReview = journey with { Quests = quests, Horizon = horizon } };
        }
        if (advice.StrategicReview is { } review)
        {
            var goals = review.Goals.Select(g => g with { AdviceSteps = Remap(g.AdviceSteps) })
                .Select(g => g.AdviceSteps.Count == 0 && g.Disposition == "Advancing"
                    ? g with { Disposition = "Deferred", Reason = reason, ReconsiderWhen = reconsiderWhen } : g).ToList();
            advice = advice with { StrategicReview = review with { Goals = goals } };
        }
        var dropped = plan.Actions.Where(a => deferred.Contains(a.Number)).SelectMany(a => a.Requirements)
            .Select(r => r.QuestId).Except(kept.SelectMany(a => a.Requirements).Select(r => r.QuestId)).ToHashSet();
        if (advice.JourneyReview is { } updated)
            dropped = updated.Quests.Where(q => q.Role == "Deferred").Select(q => q.QuestId).ToHashSet();
        var result = answer with
        {
            Advice = advice with
            {
                Itinerary = itinerary, NextSteps = itinerary.Text,
                StepCompletion = advice.StepCompletion?.Where(d => numbers.ContainsKey(d.AdviceStep))
                    .Select(d => d with { AdviceStep = numbers[d.AdviceStep] }).ToList()
            },
            PlannedQuestIds = answer.PlannedQuestIds?.Where(id => !dropped.Contains(id)).ToList(),
            OpportunisticQuestIds = answer.OpportunisticQuestIds?.Where(id => !dropped.Contains(id)).ToList(),
            StrategyResponse = answer.StrategyResponse is not { } strategy ? null : strategy with
            {
                Opportunities = strategy.Opportunities.Where(o => blocked is null || !blocked.Contains(o.Id))
                    .Select(o => o with { AdviceStep = numbers.GetValueOrDefault(o.AdviceStep) }).ToList()
            },
            RelatedBenefits = answer.RelatedBenefits.Where(p => numbers.ContainsKey(p.Key)).ToDictionary(p => numbers[p.Key], p => p.Value),
            RevisionResearch = answer.RevisionResearch.Where(o => numbers.ContainsKey(o.AdviceStep))
                .Select(o => o with { AdviceStep = numbers[o.AdviceStep] }).ToArray(),
            NavigationNetwork = null, UnresolvedBindings = blocked is null || answer.UnresolvedBindings,
            UnresolvedDestinationSteps = blocked is null ? [] : answer.UnresolvedDestinationSteps
                .Where(numbers.ContainsKey).Select(step => numbers[step]).ToList()
        };
        if (blocked is not null)
        {
            // Free-form copy has no reliable link to the removed activity. Only
            // the independently accounted actions and their own pins are reusable.
            var keys = kept.SelectMany(action => action.DestinationKeys).ToHashSet(StringComparer.Ordinal);
            result = result with
            {
                Text = itinerary.Text,
                Advice = result.Advice! with
                {
                    Quests = "", Professions = "", Gear = "", Inventory = "", Navigation = "", PreparationReview = null,
                    SessionChoices = null, SessionOpening = "", SessionQuestion = ""
                },
                MapPins = answer.MapPins?.Where(pin => keys.Contains(pin.Id)
                    || pin.ItineraryKey is { } key && keys.Contains(key)).ToList()
            };
        }
        JourneyPlanning.Validate(state, result);
        return result;
    }
}
