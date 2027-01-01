using System.Text.Json;

namespace AzerothAICompanion.Core;

public static class StrategicValidation
{
    private static bool Text(string? text, int limit, bool empty = true) => text is not null && text.Length <= limit && (empty || !string.IsNullOrWhiteSpace(text));
    private static bool Id(string? id) => Text(id, 100, false) && !id!.Any(char.IsControl);
    private static bool Ids(List<string>? ids, int max = 64) => ids is not null && ids.Count <= max && ids.All(Id)
        && ids.Distinct(StringComparer.Ordinal).Count() == ids.Count;

    internal static bool ValidCosts(StrategicOpportunity? opportunity) =>
        opportunity is not null && opportunity.CostCopper is not (< 0 or > 1_000_000_000_000)
        && opportunity.RequiredItems is { Count: <= 64 }
        && opportunity.RequiredItems.All(pair => pair.Key > 0 && pair.Value is > 0 and <= 1_000_000_000);

    public static void Source(StrategyProvenance source)
    {
        if (source is null || source.Origin is not ("Player" or "Observation" or "Research" or "Model") || !Id(source.SourceId)
            || !Text(source.ClientKey, 150) || source.ObservedAt <= 0 || source.ExpiresAt < 0
            || source.ExpiresAt > 0 && source.ExpiresAt <= source.ObservedAt || source.ContentHash is not { Length: 64 } || !source.ContentHash.All(Uri.IsHexDigit)
            || source.Citations?.Count > 32 || (source.Citations ?? []).Any(citation => citation is null || !Text(citation.Title, 300, false)
                || !Uri.TryCreate(citation.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0))
            throw new ProtocolException("Invalid strategic source provenance.");
    }

    public static void Opportunity(StrategicOpportunity opportunity)
    {
        if (opportunity is not null && !StrategicOpportunities.Domains.Contains(opportunity.Domain))
            throw new ProtocolException($"Invalid strategic opportunity '{opportunity.Id}': domain '{opportunity.Domain}'; expected {string.Join(", ", StrategicOpportunities.Domains)}.");
        if (opportunity is null || !Id(opportunity.Id) || !StrategicOpportunities.Domains.Contains(opportunity.Domain)
            || !Text(opportunity.Description, 2000, false) || !Ids(opportunity.ObjectiveIds) || !Ids(opportunity.Dependencies)
            || !Ids(opportunity.ConflictKeys) || !Ids(opportunity.DestinationKeys, 32) || opportunity.Contributions is null || opportunity.Contributions.Count > 64
            || opportunity.Contributions.Any(contribution => contribution is null || !Id(contribution.GoalId) || contribution.Value is < 0 or > 10000)
            || opportunity.Contributions.Select(contribution => contribution.GoalId).Distinct(StringComparer.Ordinal).Count() != opportunity.Contributions.Count
            || opportunity.ConstraintTags is null || opportunity.ConstraintTags.Count > 64 || opportunity.ConstraintTags.Any(tag => !Text(tag, 1000, false))
            || !Text(opportunity.ExpectedOutcome, 2000, false) || opportunity.DurationSeconds is { } duration && (!double.IsFinite(duration) || duration is < 0 or > 604800)
            || !ValidCosts(opportunity) || !double.IsFinite(opportunity.Confidence) || opportunity.Confidence is < 0 or > 1
            || opportunity.Urgency is < 0 or > 3 || opportunity.SuccessCriteria is null || opportunity.SuccessCriteria.Count > 32
            || opportunity.SuccessCriteria.Any(requirement => requirement is null || requirement.QuestId <= 0 || requirement.Phase is not ("Pickup" or "Objective" or "TurnIn"))
            || opportunity.AdviceStep is < 0 or > 10)
            throw new ProtocolException("Invalid strategic opportunity.");
        if (!GameplayAssessment.Matches(opportunity.Domain, opportunity.ElementId, opportunity.ActivityId))
            throw new ProtocolException("Gameplay activity does not match the assessed element and review key.");
        if (opportunity.GameplayCheck is { } check && (opportunity.ElementId is null ||
            !Id(check.ContentId) || !Id(check.Phase) || !Id(check.Section) || !Text(check.Requirement, 300, false) ||
            !Id(check.Field) || !Id(check.Value) || check.ObservedAt <= 0 || !GameplayEvidence.ValidWindow(check)))
            throw new ProtocolException("Invalid gameplay content, observation or occurrence.");
        Criteria(opportunity.OutcomeCriteria);
        Source(opportunity.Source);
    }

    private static void Criteria(List<ExpectedOutcomeCriterion> criteria)
    {
        if (criteria is null || criteria.Count > 32 || criteria.Any(criterion => criterion is null || !Id(criterion.Id)
            || !Id(criterion.Target) || criterion.Amount is < 1 or > 1_000_000_000_000 || !Text(criterion.Description, 2000, false)
            || !ValidOutcomeTarget(criterion)))
            throw new ProtocolException("Invalid expected outcome criteria.");
        Unique(criteria.Select(criterion => criterion.Id));
    }

    private static bool ValidOutcomeTarget(ExpectedOutcomeCriterion criterion) => criterion.Kind switch
    {
        "Bags" => criterion.Target == ExpectedOutcomeCriterion.FreeBagSlots,
        "Gold" => criterion.Target == ExpectedOutcomeCriterion.CarriedGold,
        var kind when ExpectedOutcomeCriterion.NumericTargetKinds.Contains(kind) =>
            int.TryParse(criterion.Target, out var id) && id > 0,
        var kind => ExpectedOutcomeCriterion.IdentityTargetKinds.Contains(kind)
    };

    public static void State(CharacterState state)
    {
        var strategy = state.Strategy;
        if (strategy is null || strategy.SchemaVersion != 1 || strategy.Revision < 0 || strategy.Development is null
            || !Text(strategy.Development.DesiredCharacter, 4000) || !Text(strategy.Development.FutureRoles, 2000)
            || !Text(strategy.Development.FutureBuilds, 4000) || !Text(strategy.Development.ProfessionAmbitions, 2000)
            || !Text(strategy.Development.ReputationAmbitions, 2000) || !Text(strategy.Development.EconomicAmbitions, 2000)
            || !Text(strategy.Development.ServerRules, 4000) || strategy.Milestones is null || strategy.Milestones.Count > 128
            || strategy.Reservations is null || strategy.Reservations.Count > 256 || strategy.Gear is null || strategy.Gear.Count > 256
            || strategy.Opportunities is null || strategy.Opportunities.Count > 128 || strategy.Recommendations is null || strategy.Recommendations.Count > 256
            || strategy.Outcomes is null || strategy.Outcomes.Count > 512 || strategy.Interventions is null || strategy.Interventions.Count > 512
            || strategy.Evidence is null || strategy.Evidence.Count > 512 || strategy.Proposals is null || strategy.Proposals.Count > 128
            || strategy.OpportunityDecisions is null || strategy.OpportunityDecisions.Count > 128 || strategy.Metrics is null)
            throw new ProtocolException("Invalid strategic state or bounded collection.");
        if (strategy.Plan is { } plan)
        {
            if (!Id(plan.Id) || plan.Version < 1 || plan.ContextRevision is not { Length: 64 } || !Text(plan.ClientKey, 150)
                || !Text(plan.SessionId, 200) || plan.CreatedAt <= 0 || plan.Steps is null || plan.Steps.Count > MainAdvice.Capacity
                || plan.Horizons is null || plan.Horizons.Count > 32 || !Text(plan.Rationale, 4000, false)) throw new ProtocolException("Invalid strategic plan.");
            var earlier = new HashSet<string>();
            for (var index = 0; index < plan.Steps.Count; index++)
            {
                var step = plan.Steps[index];
                if (step is null || !Id(step.Id) || step.Number != index + 1 || !Ids(step.ObjectiveIds) || !Ids(step.OpportunityIds)
                    || !Ids(step.DependsOn) || step.DependsOn.Any(id => !earlier.Contains(id)) || !earlier.Add(step.Id) || !Ids(step.DestinationKeys, 32)
                    || !Text(step.ExpectedOutcome, 4000, false) || step.CostCopper is < 0 or > 1_000_000_000_000 || step.RequiredItems is null || step.RequiredItems.Count > 64
                    || step.RequiredItems.Any(pair => pair.Key <= 0 || pair.Value <= 0) || step.SuccessCriteria is null || step.SuccessCriteria.Count > 32
                    || step.RelatedBenefits is null || step.RelatedBenefits.Count >= StrategicOpportunities.Domains.Length
                    || step.RelatedBenefits.Any(b => b is null || !Id(b.GoalId) || !StrategicOpportunities.Domains.Contains(b.Domain))
                    || step.RelatedBenefits.Select(b => b.Domain).Distinct().Count() != step.RelatedBenefits.Count
                    || !Text(step.Rationale, 4000, false)) throw new ProtocolException("Invalid strategic plan step or prerequisites.");
            }
        }
        foreach (var opportunity in strategy.Opportunities) Opportunity(opportunity);
        Unique(strategy.Opportunities.Select(opportunity => opportunity.Id));
        foreach (var milestone in strategy.Milestones)
        {
            if (milestone is null || !Id(milestone.Id) || !Text(milestone.ObjectiveId, 100) || !Text(milestone.Title, 200, false)
                || !Text(milestone.Requirements, 4000) || !Text(milestone.Benefit, 2000, false) || !Text(milestone.Readiness, 2000)
                || milestone.Status is not ("Proposed" or "Supported" or "Blocked" or "Completed" or "Rejected")
                || !Ids(milestone.Dependencies) || milestone.CreatedAt <= 0 || milestone.UpdatedAt < milestone.CreatedAt)
                throw new ProtocolException("Invalid development milestone.");
            Source(milestone.Source);
        }
        Unique(strategy.Milestones.Select(milestone => milestone.Id));
        StrategicDevelopment.Validate(strategy.Milestones);
        foreach (var reservation in strategy.Reservations)
        {
            if (reservation is null || !Id(reservation.Id) || !Text(reservation.ObjectiveId, 100)
                || reservation.Kind is not ("Gold" or "Item" or "Gear") || reservation.Amount is <= 0 or > 1_000_000_000_000
                || reservation.Kind == "Gold" && reservation.ItemId != 0 || reservation.Kind != "Gold" && reservation.ItemId <= 0
                || !Text(reservation.Purpose, 2000, false) || !Text(reservation.Role, 200) || reservation.CreatedAt <= 0 || reservation.AcceptedAt < 0)
                throw new ProtocolException("Invalid resource reservation.");
            Source(reservation.Source);
        }
        Unique(strategy.Reservations.Select(reservation => reservation.Id));
        foreach (var gear in strategy.Gear)
        {
            if (gear is null || gear.ItemId <= 0 || gear.Classification is not ("EquipNow" or "KeepSecondaryRole" or "KeepUpcomingContent" or "TemporaryUpgrade" or "SellDisenchant" or "NeedsEvaluation")
                || !Text(gear.Role, 200) || !Text(gear.ObjectiveId, 100) || !Text(gear.Reason, 2000, false))
                throw new ProtocolException("Invalid gear retention finding.");
            Source(gear.Source);
        }
        foreach (var recommendation in strategy.Recommendations)
        {
            if (recommendation is null || !Id(recommendation.Id) || !Id(recommendation.PlanId) || !Id(recommendation.StepId)
                || !Text(recommendation.Action, 4000, false) || !Text(recommendation.Rationale, 4000, false) || !Ids(recommendation.ObjectiveIds)
                || !Text(recommendation.Category, 100, false) || recommendation.Priority is < 0 or > 100 || recommendation.Severity is < 0 or > 3
                || !double.IsFinite(recommendation.Confidence) || recommendation.Confidence is < 0 or > 1 || recommendation.CreatedAt <= 0
                || recommendation.ExpiresAt <= recommendation.CreatedAt || !Enum.IsDefined(recommendation.Status)
                || recommendation.Baseline is null || recommendation.Baseline.ObservedAt <= 0 || !Text(recommendation.StateReason, 4000)
                || recommendation.AlternativeReasons is null || recommendation.AlternativeReasons.Count > 16 || !Ids(recommendation.DestinationKeys, 32)
                || recommendation.SuccessCriteria is null || recommendation.SuccessCriteria.Count > 32)
                throw new ProtocolException("Invalid recommendation lifecycle record.");
            Criteria(recommendation.OutcomeCriteria);
            if (recommendation.Sources is null || recommendation.Sources.Count > 128) throw new ProtocolException("Invalid recommendation sources.");
            foreach (var source in recommendation.Sources) Source(source);
            if (recommendation.Proofs is null || recommendation.Proofs.Count > 64 || recommendation.Proofs.Any(proof => proof is null || !Id(proof.CriterionId)
                || !Text(proof.SourceId, 300, false) || proof.ContentHash is not { Length: 64 } || proof.ObservedAt <= 0)
                || recommendation.Baseline.Facts is null || recommendation.Baseline.Facts.Count > 10000)
                throw new ProtocolException("Invalid recommendation baseline or outcome proof.");
        }
        Unique(strategy.Recommendations.Select(recommendation => recommendation.Id));
        foreach (var proposal in strategy.Proposals)
            if (proposal is null || !Id(proposal.Id) || proposal.Kind is not ("Goal" or "SubObjective" or "Preference" or "Development" or "ObjectiveEdit")
                || !Text(proposal.Title, 200, false) || !Text(proposal.Description, 4000) || !Text(proposal.ParentObjectiveId, 100)
                || !Text(proposal.SourceQuote, 4000) || !Text(proposal.Reason, 2000, false) || proposal.CreatedAt <= 0
                || proposal.Status is not ("Proposed" or "Accepted" or "Rejected")) throw new ProtocolException("Invalid strategic proposal.");
        Unique(strategy.Proposals.Select(proposal => proposal.Id));
        foreach (var outcome in strategy.Outcomes)
            if (outcome is null || !Id(outcome.Id) || !Id(outcome.RecommendationId) || !Text(outcome.ObjectiveId, 100)
                || outcome.Result is not ("Successful" or "Partial" or "Unsuccessful" or "NotFollowed" or "Superseded" or "Invalidated" or "Unknown")
                || outcome.Attribution is not ("CausalityUnknown" or "PlayerConfirmed") || outcome.ObservedAt <= 0 || !Text(outcome.ClientKey, 150)
                || !Text(outcome.SessionId, 200, false) || outcome.EvidenceIds is null || outcome.EvidenceIds.Count > 64 || !Text(outcome.Explanation, 4000)
                || outcome.UnintendedConsequences is null || outcome.UnintendedConsequences.Count > 256)
                throw new ProtocolException("Invalid outcome evidence.");
        Unique(strategy.Outcomes.Select(outcome => outcome.Id));
        foreach (var evidence in strategy.Evidence)
            if (evidence is null || !Id(evidence.Id) || !Text(evidence.Subject, 2000) || !Text(evidence.Context, 4000) || !Text(evidence.SourceId, 200, false)
                || !Text(evidence.SessionId, 200, false) || evidence.ObservedAt <= 0 || evidence.Kind is not ("ExplicitFeedback" or "SessionSummary" or "OutcomeReview"))
                throw new ProtocolException("Invalid behavioural evidence.");
    }

    public static void Unique(IEnumerable<string> ids)
    { var list = ids.ToList(); if (list.Distinct(StringComparer.Ordinal).Count() != list.Count) throw new ProtocolException("Duplicate strategic identifiers."); }

    public static StrategicResponse BindSources(CharacterState captured, StrategicResponse response, List<Citation> citations,
        bool searched, string requestId, long now) =>
        BindSources(captured, response, citations, searched, requestId, now, out _);

    internal static StrategicResponse BindSources(CharacterState captured, StrategicResponse response, List<Citation> citations,
        bool searched, string requestId, long now, out List<OpportunityDecision> ranking,
        bool omitUnverifiedAlternatives = false, IReadOnlyList<StrategicOpportunity>? retainedResearch = null)
    {
        if (response is null || response.Opportunities is null || response.Opportunities.Count > 128 || response.Milestones is null || response.Milestones.Count > 128
            || response.Reservations is null || response.Reservations.Count > 128 || response.Gear is null || response.Gear.Count > 128
            || response.Horizons is null || response.Horizons.Count > 32 || response.Proposals is null || response.Proposals.Count > 32)
            throw new ProtocolException("Invalid bounded strategic response.");
        var oldSources = captured.Strategy.Opportunities.Select(opportunity => opportunity.Source).Concat(captured.Strategy.Milestones.Select(milestone => milestone.Source))
            .Concat(captured.Strategy.Reservations.Select(reservation => reservation.Source)).Concat(captured.Strategy.Gear.Select(gear => gear.Source))
            .Concat(captured.Strategy.Plan?.Horizons.Select(horizon => horizon.Source) ?? []).ToList();
        static string Hash<T>(T value)
        {
            var json = JsonSerializer.SerializeToNode(value, Protocol.Json)!.AsObject();
            foreach (var key in new[] { "source", "status", "createdAt", "updatedAt", "accepted", "acceptedAt", "adviceStep" }) json.Remove(key);
            return NavigationNetworks.Fingerprint(json.ToJsonString(Protocol.Json));
        }
        StrategyProvenance Bind<T>(T value, StrategyProvenance proposed)
        {
            // These new facts receive a host-owned hash below. An empty model placeholder is not
            // evidence and need not reject an otherwise valid researched/reasoned fact. Observation
            // and reused-source hashes remain exact and are never repaired or renewed here.
            var placeholderHash = new string('0', 64);
            if (proposed is { Origin: "Research" or "Model", ContentHash: "" })
                proposed = proposed with { ContentHash = placeholderHash };
            // New proposals use host-owned lifetimes. An equal timestamp on a
            // placeholder is not reused evidence. Research still needs observed citations below.
            if (proposed is { Origin: "Research" or "Model" } && proposed.ContentHash == placeholderHash &&
                proposed.ExpiresAt == proposed.ObservedAt)
                proposed = proposed with { ExpiresAt = 0 };
            Source(proposed);
            var hash = Hash(value);
            if (value is StrategicOpportunity { AdviceStep: > 0 } selected &&
                retainedResearch?.FirstOrDefault(old => old.Id == selected.Id && old.AdviceStep == selected.AdviceStep
                    && old.Source.Origin == "Research" && old.Source.SourceId == requestId
                    && proposed.SourceId == requestId && proposed.ContentHash == hash && old.Source.ContentHash == hash
                    && StrategicSources.Current(old.Source, captured, now)) is { } retained)
                return retained.Source;
            var old = oldSources.FirstOrDefault(source => source.SourceId == proposed.SourceId && source.ContentHash == proposed.ContentHash
                && (proposed.Origin == "Observation" || source.ContentHash == hash));
            if (old is not null && StrategicSources.Current(old, captured, now)) return old;
            if (proposed.Origin == "Research")
            {
                if (!searched || proposed.Citations is not { Count: > 0 } || proposed.Citations.Any(citation => citations.All(consulted => consulted.Url != citation.Url)))
                    throw new ProtocolException("Strategic research needs observed search and consulted citations.")
                    {
                        UnverifiedResearchStep = (value as StrategicOpportunity)?.AdviceStep
                    };
                return proposed with { SourceId = requestId, ClientKey = SqliteKnowledgeStore.ClientKey(captured) ?? "", ObservedAt = now,
                    ExpiresAt = value is StrategicOpportunity { GameplayCheck.EndsAt: { } end } && end > now
                        ? Math.Min(now + 7 * 86400, end) : now + 7 * 86400, SearchObserved = true, ContentHash = hash };
            }
            if (proposed.Origin == "Observation")
            {
                if (!captured.Sections.TryGetValue(proposed.SourceId, out var section) || section.Status is not ("available" or "partial")
                    || proposed.ContentHash != RecommendationLifecycle.SectionHash(captured, proposed.SourceId))
                    throw new ProtocolException("Strategic observation provenance does not match the captured section.");
                return proposed with { ClientKey = SqliteKnowledgeStore.ClientKey(captured) ?? "", ObservedAt = section.ObservedAt,
                    SearchObserved = false, ExpiresAt = 0, Citations = [] };
            }
            if (proposed.Origin != "Model") throw new ProtocolException("The model cannot create player confirmation or observation proof.");
            return proposed with { SourceId = requestId, ClientKey = SqliteKnowledgeStore.ClientKey(captured) ?? "", ObservedAt = now,
                ExpiresAt = now + 86400, SearchObserved = false, Citations = [], ContentHash = hash };
        }
        List<MapPoi>? pins = null;
        var restored = new Dictionary<string,StrategicOpportunity>(StringComparer.Ordinal);
        StrategicOpportunity RestoreCachedStop(StrategicOpportunity proposed)
        {
            if (searched || proposed.AdviceStep <= 0 || proposed.Source is not { Origin:"Research", Citations:{ Count:>0 } } source
                || proposed.DestinationKeys is not { Count:>0 } keys
                || source.Citations.Any(c => !citations.Any(current => current.Url == c.Url))) return proposed;
            bool SameResearch(StrategicOpportunity o) => o.Source.SourceId == source.SourceId
                && o.Source.Origin == "Research" && o.Source.ClientKey == source.ClientKey
                && o.Source.Citations is {} links && links.SequenceEqual(source.Citations)
                && StrategicSources.Current(o.Source,captured,now) && Hash(o) == o.Source.ContentHash;
            var old = captured.Strategy.Opportunities.FirstOrDefault(o => o.Id == proposed.Id && SameResearch(o));
            if (old is null || old.DestinationKeys.Count != keys.Count
                || !captured.Strategy.Opportunities.Any(o => o.Source.ContentHash == source.ContentHash && SameResearch(o)
                    && o.DestinationKeys.SequenceEqual(old.DestinationKeys) && o.SuccessCriteria.SequenceEqual(old.SuccessCriteria)))
                return proposed;
            pins ??= ResearchMapPins.Evidence(captured,now);
            MapPoi? Unique(string key)
            {
                var matches = pins.Where(p => p.Id == key || p.ItineraryKey == key).Take(2).ToList();
                return matches.Count == 1 ? matches[0] : null;
            }
            for (int i=0; i<keys.Count; i++)
                if (Unique(keys[i]) is not {} point || Unique(old.DestinationKeys[i]) != point
                    || !source.Citations.Any(c => c.Url == point.SourceUrl)) return proposed;
            // Discard the new summary, forecast and key spelling. Reuse only the original
            // content, with its original evidence and expiry, on an exact match.
            var original = proposed with { Description = old.Description, ExpectedOutcome = old.ExpectedOutcome, DestinationKeys = old.DestinationKeys };
            if (Hash(original with { ObjectiveIds = old.ObjectiveIds }) != old.Source.ContentHash) return proposed;
            restored[proposed.Id] = proposed;
            if (Hash(original) == old.Source.ContentHash) return old with { AdviceStep = proposed.AdviceStep };
            // Linking new goals is a planning decision. Keep the separately
            // verified destination and never extend its research lifetime.
            return original with { Source = source with { Origin = "Model" } };
        }
        var candidates = response.Opportunities.Select(RestoreCachedStop).ToList();
        // A repeated alternative has no selected spend. Only discard a shadow
        // when the selected accounting was independently matched above.
        candidates.RemoveAll(o => o.AdviceStep == 0 && restored.TryGetValue(o.Id,out var chosen)
            && o.Source.SourceId == chosen.Source.SourceId && o.Source.ContentHash == chosen.Source.ContentHash
            && Hash(o with { RequiredItems = chosen.RequiredItems }) == Hash(chosen));
        var dependencies = candidates.SelectMany(o => o.Dependencies).ToHashSet(StringComparer.Ordinal);
        candidates.RemoveAll(o => o.AdviceStep == 0 && !dependencies.Contains(o.Id) && o.Source.Origin == "Research"
            && restored.Values.Any(selected => selected.Source.SourceId == o.Source.SourceId
                && Hash(o with { Id = selected.Id }) == Hash(selected)));
        var bound = response with
        {
            Opportunities = BindOpportunities(candidates, opportunity => Bind(opportunity, opportunity.Source),
                omitUnverifiedAlternatives),
            Milestones = response.Milestones.Select(milestone => milestone with { Source = Bind(milestone, milestone.Source), Status = "Proposed", CreatedAt = now, UpdatedAt = now }).ToList(),
            Reservations = response.Reservations.Select(reservation => reservation with { Source = Bind(reservation, reservation.Source), Accepted = false, AcceptedAt = 0, CreatedAt = now }).ToList(),
            Gear = response.Gear.Select(gear => gear with { Source = Bind(gear, gear.Source) }).ToList(),
            // Optional forecasts cannot borrow an activity's proof. In a cached
            // turn omit unsupported forecasts before binding the remaining ones.
            Horizons = response.Horizons.Where(horizon => searched || horizon.Source.Origin != "Research"
                || captured.Strategy.Plan?.Horizons.Any(old => old.Source.Origin == "Research"
                    && old.Source.SourceId == horizon.Source.SourceId && old.Source.ContentHash == horizon.Source.ContentHash
                    && Hash(horizon) == old.Source.ContentHash && StrategicSources.Current(old.Source,captured,now)) == true)
                .Select(horizon => horizon with { Source = Bind(horizon, horizon.Source) }).ToList(),
            Proposals = response.Proposals.Select(proposal => proposal with { Status = "Proposed", CreatedAt = now }).ToList()
        };
        var candidate = captured with { Strategy = captured.Strategy with { Opportunities = bound.Opportunities,
            Milestones = bound.Milestones.Concat(captured.Strategy.Milestones).DistinctBy(value => value.Id).ToList(),
            Reservations = bound.Reservations, Gear = bound.Gear, Proposals = bound.Proposals } };
        State(candidate);
        var objectives = captured.Objectives.Items.Select(objective => objective.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in bound.Opportunities.SelectMany(opportunity => opportunity.ObjectiveIds)
            .Concat(bound.Reservations.Select(reservation => reservation.ObjectiveId)).Concat(bound.Milestones.Select(milestone => milestone.ObjectiveId))
            .Concat(bound.Gear.Select(gear => gear.ObjectiveId)).Where(id => id.Length > 0))
            if (!objectives.Contains(id)) throw new ProtocolException("Strategic facts reference an objective outside this character.");
        foreach (var proposal in bound.Proposals.Where(proposal => proposal.Kind == "SubObjective"))
            if (!objectives.Contains(proposal.ParentObjectiveId)) throw new ProtocolException("Subordinate objectives need an existing parent and explicit review.");
        foreach (var gear in bound.Gear.Where(gear => gear.Classification == "SellDisenchant"))
            if (StrategicResources.Capture(captured, now).ItemReservations.GetValueOrDefault(gear.ItemId) > 0)
                throw new ProtocolException("The strategic response recommends disposing of a reserved item.");
        var carried = StrategicResources.CarriedItems(captured);
        foreach (var gear in bound.Gear.Where(gear => gear.Classification == "SellDisenchant"))
            if (carried.GetValueOrDefault(gear.ItemId) <= 0) throw new ProtocolException("Disposal advice requires a confirmed carried item; bank and unknown ownership are insufficient.");
        foreach (var horizon in bound.Horizons)
            if (!Text(horizon.Description, 4000, false) || !Text(horizon.Condition, 2000) || horizon.Horizon is not ("Immediate" or "Session" or "Upcoming" or "LongTerm")
                || horizon.ObjectiveId.Length > 0 && !objectives.Contains(horizon.ObjectiveId)) throw new ProtocolException("Invalid strategic planning horizon.");
        foreach (var milestone in bound.Milestones)
            if (milestone.Dependencies.Any(id => !bound.Milestones.Any(value => value.Id == id) && !captured.Strategy.Milestones.Any(value => value.Id == id)))
                throw new ProtocolException("A development milestone has an unknown prerequisite.");
        var planning = GameplayProgression.Planning(captured);
        foreach (var opportunity in bound.Opportunities)
            if (opportunity.Contributions.Any(value => planning.Goals.All(goal => goal.Id != value.GoalId || goal.Rejected)))
                throw new ProtocolException("An opportunity references an unknown or excluded weighted goal.");
        ranking = StrategicOpportunities.Rank(candidate, bound.Opportunities, now);
        return bound;
    }

    private static List<StrategicOpportunity> BindOpportunities(List<StrategicOpportunity> candidates,
        Func<StrategicOpportunity, StrategyProvenance> bind, bool omitUnverifiedAlternatives)
    {
        if (!omitUnverifiedAlternatives || !candidates.Any(candidate => candidate.AdviceStep > 0))
            return candidates.Select(candidate => candidate with { Source = bind(candidate) }).ToList();

        // Validate identity before omitting an optional proposition. A duplicate
        // must never disappear simply because one copy lacks verified evidence.
        Unique(candidates.Select(candidate => candidate.Id));
        var byId = candidates.ToDictionary(candidate => candidate.Id, StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal);
        var remaining = new Queue<string>(candidates.Where(candidate => candidate.AdviceStep > 0)
            .Select(candidate => candidate.Id));
        while (remaining.TryDequeue(out var id))
            if (required.Add(id) && byId.TryGetValue(id, out var candidate))
                foreach (var dependency in candidate.Dependencies) remaining.Enqueue(dependency);

        var kept = new List<StrategicOpportunity>();
        var omitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            try { kept.Add(candidate with { Source = bind(candidate) }); }
            catch (ProtocolException error) when (error.UnverifiedResearchStep == 0 && !required.Contains(candidate.Id))
            {
                omitted.Add(candidate.Id);
            }
        }

        // Remove optional descendants too. The dependency closure above ensures
        // every selected action and its prerequisites still undergo normal validation.
        if (omitted.Count == 0) return kept;
        var dependents = kept.SelectMany(candidate => candidate.Dependencies
                .Select(dependency => (Dependency: dependency, candidate.Id)))
            .ToLookup(link => link.Dependency, link => link.Id, StringComparer.Ordinal);
        foreach (var id in omitted) remaining.Enqueue(id);
        while (remaining.TryDequeue(out var id))
            foreach (var dependent in dependents[id])
                if (omitted.Add(dependent)) remaining.Enqueue(dependent);
        kept.RemoveAll(candidate => omitted.Contains(candidate.Id));
        return kept;
    }
}
