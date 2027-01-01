using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>One local coordinator around the existing authorized assessment and accepted map itinerary.</summary>
public static class StrategicOrchestrator
{
    public static string EditToken(CharacterState state) => NavigationNetworks.Fingerprint(JsonSerializer.Serialize(new
        { state.CharacterId, state.SessionId, state.Preferences.GoalPreferences, state.Strategy.Revision, Shared = state.SharedStrategy?.Version }, Protocol.Json));
    private static string ObservationsRevision(CharacterState state) => NavigationNetworks.Fingerprint(string.Join("|",
        new[] { "quests", "completedQuests", "equipment", "talents", "professions", "inventory", "recipes", "character" }.Select(name => RecommendationLifecycle.SectionHash(state, name))));
    public static string PlanningRevision(CharacterState state, long now) => NavigationNetworks.Fingerprint(JsonSerializer.Serialize(new
    {
        Intent = StrategicPlanning.Capture(state, now).Revision,
        Preferences = GoalPreferences.PlanningProfile(state, now),
        state.Strategy.Development, state.Strategy.SessionWindow,
        Reservations = state.Strategy.Reservations.Where(reservation => StrategicResources.ReservationActive(state, reservation, now))
    }, Protocol.Json));

    public static object Context(CharacterState state, long now)
    {
        var opportunities = StrategicOpportunities.Aggregate(state, now);
        return new
        {
            state.CharacterId, state.SessionId, StateVersion = state.Version, Revision = PlanningRevision(state, now), CapturedAt = now,
            Gameplay = GameplayProgression.Context(state), Preferences = GoalPreferences.Context(state, now), Objectives = PlayerObjectives.Context(state, now),
            state.Strategy.Development,
            Milestones = state.Strategy.Milestones.Select(milestone => new { Value = milestone, Current = StrategicSources.Current(milestone.Source, state, now), Assessment = StrategicDevelopment.Assess(state, milestone, now) }),
            Resources = StrategicResources.Capture(state, now), Reservations = state.Strategy.Reservations,
            Gear = state.Strategy.Gear.Where(gear => StrategicSources.Current(gear.Source, state, now)),
            Opportunities = opportunities, Ranking = StrategicOpportunities.Rank(state, opportunities, now),
            GameplayCandidates = GameplayCandidates.Context(state, now, opportunities),
            GeographicGroups = StrategicOpportunities.Groups(state, opportunities, now),
            Plan = state.Strategy.Plan is { } plan ? plan with
                { Steps = plan.Steps.Select(step => step with { RelatedBenefits = [] }).ToList() } : null,
            Recommendations = state.Strategy.Recommendations.Where(record => !RecommendationLifecycle.Terminal(record.Status)).TakeLast(64),
            Outcomes = state.Strategy.Outcomes.TakeLast(32), Evidence = state.Strategy.Evidence.TakeLast(64),
            ObservationSources = state.Sections.Select(pair => new { Id = pair.Key, pair.Value.Status, pair.Value.ObservedAt,
                Hash = RecommendationLifecycle.SectionHash(state, pair.Key) }).ToList(),
            Activity = StrategicIntervention.Classify(state, now), state.Strategy.Metrics,
            Policy = "One immutable selected-character context. Intent, forecasts, observed facts, outcomes and causal uncertainty remain distinct. No field authorizes a new request."
        };
    }

    internal static string? SelectionConflict(CharacterState state, IReadOnlyList<StrategicOpportunity> chosen,
        IReadOnlyList<OpportunityDecision> ranking, long now)
    {
        if (StrategicResources.PlanConflict(StrategicResources.Capture(state, now), chosen) is { } cost) return cost;
        Dictionary<string, long>? currentOutcomes = null;
        foreach (var member in chosen.OrderBy(o => o.AdviceStep))
        {
            var decision = ranking.FirstOrDefault(d => d.OpportunityId == member.Id);
            if (decision is not { Eligible: true })
                return $"Step {member.AdviceStep}: " + (decision?.Reason ?? "The activity is missing its eligibility check.");
            if (member.GameplayCheck?.EndsAt is { } end &&
                chosen.Where(o => o.AdviceStep <= member.AdviceStep).Sum(o => o.DurationSeconds ?? 0) > end - now)
                return $"Step {member.AdviceStep} would miss its regional occurrence after earlier actions.";
            // An item-only outcome must describe a change. Later steps may restore gear after a prior action.
            if (member is { AdviceStep: 1, Domain: "Gear", OutcomeCriteria.Count: > 0 } &&
                member.OutcomeCriteria.All(criterion => criterion.Kind == "Equipment" &&
                    (currentOutcomes ??= OutcomeFacts.Capture(state)).TryGetValue("Equipment:" + criterion.Target, out var worn) &&
                    worn >= criterion.Amount))
                return $"Step {member.AdviceStep}: Current equipment already satisfies every declared equipment outcome.";
        }
        if (ActivityReview.Window(state, now) is { } window &&
            chosen.Sum(o => o.DurationSeconds ?? 0) > window.EndsAt - now)
            return "The selected itinerary exceeds the remaining session time.";
        return null;
    }

    public static CharacterState Commit(CharacterState previous, CharacterState updated, CharacterState captured,
        Recommendation answer, string requestId, long now, bool automatic, bool unsolicitedAllowed, long? unblockedAt = null)
    {
        var response = answer.StrategyResponse;
        var strategy = updated.Strategy;
        if (response is not null)
        {
            var milestones = Merge(strategy.Milestones, response.Milestones, item => item.Id, item => item.Source,
                (old, next) => old.Status is "Completed" or "Rejected" ? old : next with { Status = old.Status, CreatedAt = old.CreatedAt });
            var reservations = Merge(strategy.Reservations, response.Reservations, item => item.Id, item => item.Source,
                (old, next) => old.Accepted ? old : next);
            var gear = Merge(strategy.Gear, response.Gear, item => item.ItemId + ":" + item.Role, item => item.Source, (_, next) => next);
            strategy = strategy with { Milestones = milestones.TakeLast(128).ToList(), Reservations = reservations.TakeLast(256).ToList(),
                Gear = gear.TakeLast(256).ToList(), Opportunities = response.Opportunities,
                Proposals = strategy.Proposals.Concat(response.Proposals).DistinctBy(proposal => proposal.Id).TakeLast(128).ToList() };
        }
        updated = updated with { Strategy = strategy };
        var opportunities = StrategicOpportunities.Aggregate(updated, now);
        var ranking = StrategicOpportunities.Rank(updated, opportunities, now);
        var itinerary = ProgressionItineraries.Suggested(updated);
        var numbers = itinerary.Actions.Select(action => action.Number).ToHashSet();
        var chosen = opportunities.Where(opportunity => opportunity.AdviceStep > 0).ToList();
        if (response is not null && response.Opportunities.Any(o => o.AdviceStep > 0 && chosen.All(current => current.Id != o.Id)))
            throw new ProtocolException("A selected or supporting activity lost its source or eligibility before commit.");
        if (response is not null && itinerary.Actions.Any(action => chosen.All(opportunity => opportunity.AdviceStep != action.Number)))
            throw new ProtocolException("Each selected itinerary step needs a validated strategic opportunity and shared resource accounting.");
        if (chosen.Any(o => !numbers.Contains(o.AdviceStep)))
            throw new ProtocolException("A selected activity points outside the current itinerary.");
        if (SelectionConflict(updated, chosen, ranking, now) is { } conflict)
            throw new ProtocolException(conflict);
        if (updated.Advice.SessionChoices is { Count: > 0 })
            updated = updated with { Advice = updated.Advice with { SessionChoices = SessionMenu.Options(updated, now) } };
        var context = PlanningRevision(updated, now);
        var same = previous.Strategy.Plan is { } existing && previous.Advice.Itinerary?.Actions.Count == itinerary.Actions.Count
            && ProgressionItineraries.ConfirmationScope(previous with { RequestedSteps = [] }) == ProgressionItineraries.ConfirmationScope(updated with { RequestedSteps = [] })
            && existing.ContextRevision == context;
        var planId = same ? previous.Strategy.Plan!.Id : "plan:" + requestId;
        var planReason = !string.IsNullOrWhiteSpace(updated.Advice.JourneyReview?.Priorities)
            ? updated.Advice.JourneyReview.Priorities : "The accepted shared itinerary.";
        var steps = itinerary.Actions.Select(action =>
        {
            var members = chosen.Where(opportunity => opportunity.AdviceStep == action.Number).ToList();
            foreach (var member in members)
                StrategicPlanning.ValidateMemberLinks(action, member);
            var reason = string.Join(" ", updated.Advice.StrategicReview?.Goals.Where(goal => goal.AdviceSteps.Contains(action.Number)).Select(goal => goal.Reason) ?? []);
            return new StrategicPlanStep(action.Id, action.Number, action.ObjectiveIds ?? [], members.Select(opportunity => opportunity.Id).ToList(),
                action.DependsOn, action.DestinationKeys, members.Count > 0 ? string.Join("; ", members.Select(opportunity => opportunity.ExpectedOutcome)) : action.Text,
                action.Requirements, members.All(opportunity => opportunity.CostCopper is not null) ? members.Sum(opportunity => opportunity.CostCopper ?? 0) : null,
                members.SelectMany(opportunity => opportunity.RequiredItems).GroupBy(pair => pair.Key).ToDictionary(group => group.Key, group => group.Sum(pair => pair.Value)),
                reason.Length > 0 ? reason : planReason)
            {
                RelatedBenefits = answer.RelatedBenefits.GetValueOrDefault(action.Number) ?? []
            };
        }).ToList();
        var plan = new StrategicPlan(planId, same ? previous.Strategy.Plan!.Version : (previous.Strategy.Plan?.Version ?? 0) + 1,
            context, SqliteKnowledgeStore.ClientKey(updated) ?? "", updated.SessionId, same ? previous.Strategy.Plan!.CreatedAt : now,
            steps, response?.Horizons ?? previous.Strategy.Plan?.Horizons ?? [], planReason);
        var records = strategy.Recommendations.ToList(); var activeIds = new HashSet<string>(); long duplicates = 0;
        foreach (var step in steps)
        {
            var action = itinerary.Actions.Single(action => action.Id == step.Id);
            var members = chosen.Where(opportunity => opportunity.AdviceStep == step.Number).ToList();
            var outcomes = members.SelectMany(opportunity => opportunity.OutcomeCriteria).DistinctBy(criterion => criterion.Id).ToList();
            var baseline = RecommendationLifecycle.MinimalBaseline(captured, now, outcomes, action.Requirements, step.RequiredItems.Keys);
            var id = "rec:" + NavigationNetworks.Fingerprint(updated.CharacterId + ":" + JsonSerializer.Serialize(new
                { action.Id, action.Requirements, action.DestinationKeys, Objectives = action.ObjectiveIds,
                    Outcomes = members.SelectMany(value => value.OutcomeCriteria).Select(value => new { value.Kind, value.Target, value.Amount }).OrderBy(value => value.Kind).ThenBy(value => value.Target) }, Protocol.Json))[..32];
            var old = records.FindIndex(record => record.Id == id);
            if (old >= 0 && records[old].Status is RecommendationStatus.Expired or RecommendationStatus.Invalidated or RecommendationStatus.Superseded)
            { id = "rec:" + NavigationNetworks.Fingerprint(id + ":" + requestId)[..32]; old = records.FindIndex(record => record.Id == id); }
            activeIds.Add(id);
            if (old >= 0) { records[old] = records[old] with { PlanId = planId }; duplicates++; continue; }
            records.Add(new(id, planId, step.Id, members.FirstOrDefault()?.Domain ?? "Journey", action.Text,
                step.Rationale, step.ObjectiveIds, step.ObjectiveIds.Select(objective => updated.Objectives.Items.FirstOrDefault(item => item.Id == objective)?.Definition.Priority ?? 0).DefaultIfEmpty().Max(),
                members.Select(opportunity => opportunity.Urgency).DefaultIfEmpty(1).Max(), members.Select(opportunity => opportunity.Confidence).DefaultIfEmpty(.5).Min(),
                action.Requirements, step.ExpectedOutcome, now, Math.Min(now + 86400,
                    members.Where(opportunity => opportunity.Source.ExpiresAt > 0).Select(opportunity => opportunity.Source.ExpiresAt).DefaultIfEmpty(now + 86400).Min()),
                RecommendationStatus.Queued, now, "Validated against the captured goals, itinerary and shared resources.", baseline,
                ranking.Where(decision => decision.Eligible && members.All(opportunity => opportunity.Id != decision.OpportunityId)).Take(4)
                    .Select(decision => decision.OpportunityId + ": score " + decision.Score + "; " + decision.Reason).ToList(), action.DestinationKeys)
                { OutcomeCriteria = outcomes, Sources = members.Select(opportunity => opportunity.Source).DistinctBy(source => (source.Origin, source.SourceId, source.ContentHash)).ToList() });
        }
        records = records.Select(record => !activeIds.Contains(record.Id) && !RecommendationLifecycle.Terminal(record.Status)
            ? record with { Status = RecommendationStatus.Superseded, UpdatedAt = now, StateReason = "A different complete shared plan was accepted." } : record).TakeLast(256).ToList();
        updated = updated with { Strategy = strategy with { Plan = plan, PendingPresentation = null, Recommendations = records, OpportunityDecisions = ranking,
            Revision = strategy.Revision + 1, Metrics = strategy.Metrics with { Assessments = strategy.Metrics.Assessments + 1,
                PlansAccepted = strategy.Metrics.PlansAccepted + (same ? 0 : 1), DuplicatesAvoided = strategy.Metrics.DuplicatesAvoided + duplicates } } };
        updated = RecommendationLifecycle.Reconcile(updated, now);
        updated = StrategicIntervention.Present(updated, now, !automatic, unblockedAt);
        var present = updated.Strategy.Recommendations.Where(record => activeIds.Contains(record.Id)).Any(record => record.Status == RecommendationStatus.Presented);
        if (automatic && (!unsolicitedAllowed || !present) && steps.Count > 0)
        {
            var pending = new PendingStrategicPresentation(updated.Advice, updated.AdviceMapPins, updated.Research, updated.NavigationNetwork,
                plan, context, plan.ClientKey, now, now + 86400) { ObservationsRevision = ObservationsRevision(captured),
                    AssessedAt = updated.AssessedAt, AssessedVersion = updated.AssessedVersion, BatchId = updated.LastAdviceBatchId, AssessedSections = updated.AssessedSections };
            updated = updated with { Advice = previous.Advice, AdviceMapPins = previous.AdviceMapPins, NavigationNetwork = previous.NavigationNetwork,
                NavigationAdviceContext = previous.NavigationAdviceContext, NavigationRefresh = previous.NavigationRefresh,
                AssessedAt = previous.AssessedAt, AssessedVersion = previous.AssessedVersion, LastAdviceBatchId = previous.LastAdviceBatchId,
                AssessedSections = previous.AssessedSections,
                Strategy = updated.Strategy with
                { Plan = previous.Strategy.Plan, PendingPresentation = pending } };
        }
        StrategicValidation.State(updated); return updated;
    }

    private static List<T> Merge<T>(IReadOnlyList<T> old, IReadOnlyList<T> incoming, Func<T, string> id,
        Func<T, StrategyProvenance> source, Func<T, T, T> replace)
    {
        var result = old.ToList();
        foreach (var next in incoming)
        {
            var index = result.FindIndex(item => id(item) == id(next));
            if (index < 0) result.Add(next);
            else if (source(next).ObservedAt >= source(result[index]).ObservedAt) result[index] = replace(result[index], next);
        }
        return result;
    }

    public static CharacterState Refresh(CharacterState state, long now, bool unsolicitedAllowed, long? unblockedAt = null)
    {
        StrategicValidation.State(state);
        state = RecommendationLifecycle.Reconcile(state, now);
        if (state.Strategy.PendingPresentation is not { } pending) return state;
        if (pending.ExpiresAt <= now || pending.ClientKey != SqliteKnowledgeStore.ClientKey(state)
            || pending.GoalRevision != PlanningRevision(state, now) || pending.ObservationsRevision != ObservationsRevision(state))
            return state with { Strategy = state.Strategy with { PendingPresentation = null } };
        if (!unsolicitedAllowed || !state.Preferences.LlmRequestsEnabled) return state;
        var refreshed = StrategicIntervention.Present(state, now, false, unblockedAt);
        if (!refreshed.Strategy.Recommendations.Any(record => record.PlanId == pending.Plan.Id && record.Status == RecommendationStatus.Presented)) return refreshed;
        var published = refreshed with { Advice = pending.Advice, AdviceMapPins = pending.MapPins, Research = pending.Research,
            NavigationNetwork = pending.Network, AssessedAt = pending.AssessedAt, AssessedVersion = pending.AssessedVersion, LastAdviceBatchId = pending.BatchId,
            AssessedSections = pending.AssessedSections,
            Strategy = refreshed.Strategy with { Plan = pending.Plan, PendingPresentation = null, PresentedAt = now } };
        if (MainAdvice.DestinationKey(state) != MainAdvice.DestinationKey(published)) published = published with
            { NavigationRefresh = NavigationScope.For(published, now) == NavigationMapScope.CrossMap ? new(MainAdvice.DestinationKey(published), now, NavigationNetworks.Goals(published)) : null };
        return ClassTraining.Publish(published);
    }

    public static CharacterState Observe(CharacterState state, IReadOnlyList<HistoricalEvent> events, long now)
    {
        state = StrategicOutcomes.Observe(state, events, now);
        var evidence = state.Strategy.Evidence.ToList();
        foreach (var entry in events.Where(entry => entry.Event.Kind == "session_ended"))
        {
            var id = "session:" + NavigationNetworks.Fingerprint(entry.SessionId + ":" + entry.Event.Sequence)[..32];
            if (evidence.Any(item => item.Id == id)) continue;
            evidence.Add(new(id, "SessionSummary", "Session boundary", "A session boundary with the retained advice, goals and explicit feedback; not a preference by itself.",
                id, entry.Event.ObservedAt, entry.SessionId, state.Strategy.Recommendations.Any(record => record.PresentedAt > 0), false));
        }
        var milestones = state.Strategy.Milestones.Select(milestone => milestone.Status is "Supported" or "Blocked"
            && state.Objectives.Items.Any(objective => objective.Id == milestone.ObjectiveId && objective.Status == ObjectiveStatus.Completed)
            ? milestone with { Status = "Completed", UpdatedAt = now } : milestone).ToList();
        return state with { Strategy = state.Strategy with { Evidence = evidence.TakeLast(512).ToList(), Milestones = milestones } };
    }

    public static CharacterState Apply(CharacterState state, StrategyCommand command, long now)
    {
        if (state.CharacterId == ObservationEngine.GeneralChat || command is null || command.Text is null || command.Text.Length > 16000)
            throw new ProtocolException("Select a character and provide a valid strategic edit.");
        if (command.Action == "Preference" && command.Preference is { Action: "Focus" or "ClearFocus" or "Mute" } temporaryCommand)
        {
            var temporary = GoalPreferences.Apply(GoalPreferences.Effective(state), temporaryCommand, state.SessionId, now);
            state = state with { Preferences = state.Preferences with { GoalPreferences = state.Preferences.GoalPreferences with
                { Focus = temporary.Focus, MutedUntil = temporary.MutedUntil, MutedSessionId = temporary.MutedSessionId } } };
        }
        else if (command.Action == "Preference" && command.Preference is { } preference)
            state = state with { Preferences = state.Preferences with { GoalPreferences = GoalPreferences.Apply(state.Preferences.GoalPreferences, preference, state.SessionId, now) } };
        else if (command.Action == "UseSharedBalance")
            state = state with { Preferences = state.Preferences with { GoalPreferences = GoalPreferences.Record(state.Preferences.GoalPreferences,
                state.Preferences.GoalPreferences with { Goals = [], StructuredSelectionConfirmed = false,
                    Suggestions = state.Preferences.GoalPreferences.Suggestions.Where(value => value.Scope == "session" || value.Kind is "Session" or "Avoidance").ToList() }) } };
        else if (command.Action == "Profile" && command.Profile is { } profile)
            state = state with { Preferences = state.Preferences with { GoalPreferences = GoalPreferences.Record(state.Preferences.GoalPreferences,
                profile with { Scope = "character" }) } };
        else if (command.Action is "Reserve" or "AcceptReservation" or "ReleaseReservation") return StrategicResources.Apply(state, command, now);
        else if (command.Action.StartsWith("Recommendation.", StringComparison.Ordinal))
            return RecommendationLifecycle.Apply(state, command with { Action = command.Action[15..] }, now);
        else if (command.Action == "SessionWindow")
        {
            if (command.Scope != "character" || string.IsNullOrEmpty(state.SessionId) || command.Amount is < 0 or > 720
                || command.Text.Length > 1000) throw new ProtocolException("Use 1–720 minutes for this character or zero to clear.");
            state = state with { Strategy = state.Strategy with { SessionWindow = command.Amount == 0 ? null
                : new(state.SessionId, now, now + command.Amount * 60, command.Text.Trim()) } };
        }
        else if (command.Action == "Development" && command.Development is { } development)
            state = state with { Strategy = state.Strategy with { Development = development } };
        else if (command.Action is "AcceptMilestone" or "RejectMilestone")
        {
            var milestones = state.Strategy.Milestones.ToList(); var index = milestones.FindIndex(milestone => milestone.Id == command.Id);
            if (index < 0) throw new ProtocolException("Select a milestone belonging to this character.");
            milestones[index] = milestones[index] with { Status = command.Action == "AcceptMilestone" ? "Supported" : "Rejected", UpdatedAt = now };
            state = state with { Strategy = state.Strategy with { Milestones = milestones } };
        }
        else if (command.Action is "AcceptProposal" or "RejectProposal")
        {
            var proposals = state.Strategy.Proposals.ToList(); var index = proposals.FindIndex(proposal => proposal.Id == command.Id && proposal.Status == "Proposed");
            if (index < 0) throw new ProtocolException("Select a current strategic proposal.");
            var proposal = proposals[index];
            if (command.Action == "AcceptProposal" && proposal.Kind == "ObjectiveEdit")
            {
                var edit = JsonSerializer.Deserialize<ObjectiveCommand>(proposal.Description, Protocol.Json) ?? throw new ProtocolException("Invalid objective edit.");
                state = PlayerObjectives.Apply(state, edit, now);
            }
            if (command.Action == "AcceptProposal" && proposal.Kind is "Goal" or "SubObjective")
                state = PlayerObjectives.Apply(state, new("Create", "objective:" + Guid.NewGuid().ToString("N"),
                    new(proposal.Title, proposal.Description, proposal.ParentObjectiveId)), now);
            proposals[index] = proposal with { Status = command.Action == "AcceptProposal" ? "Accepted" : "Rejected" };
            state = state with { Strategy = state.Strategy with { Proposals = proposals } };
        }
        else if (command.Action is "AcceptPreferenceProposal" or "RejectPreferenceProposal")
            state = state with { Preferences = state.Preferences with { GoalPreferences = GoalPreferences.ReviewProposal(state.Preferences.GoalPreferences,
                command.Id, command.Action == "AcceptPreferenceProposal") } };
        else throw new ProtocolException("Unknown strategic edit.");
        state = state with { Strategy = state.Strategy with { Revision = state.Strategy.Revision + 1 }, ProviderResponseId = null, RequestsSinceRefresh = 0 };
        state.Preferences.Validate(); StrategicValidation.State(state); return state;
    }
}
