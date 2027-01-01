using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public static class StrategicResources
{
    public static CharacterState MigrateLegacyReserve(CharacterState state)
    {
        if (state.Strategy.LegacyGoldReservationMigrated || state.NavigationNetwork is not { } graph) return state;
        var reservations = state.Strategy.Reservations.ToList();
        if (graph.ReservedCopper > 0 && reservations.All(value => value.Id != "reserve:legacy-transport"))
            reservations.Add(new("reserve:legacy-transport", "", "Gold", 0, graph.ReservedCopper,
                "Budget retained from the previous travel plan. Review or release this reserve when its purpose changes.", "", true,
                new("Model", "legacy-transport", graph.ClientKey, graph.ResearchedAt, graph.ExpiresAt,
                    NavigationNetworks.Fingerprint("legacy-reserve:" + graph.ReservedCopper)), graph.ResearchedAt));
        return state with { Strategy = state.Strategy with { Reservations = reservations, LegacyGoldReservationMigrated = true } };
    }
    public static long TravelReserve(CharacterState state, long now, long legacyReserve)
    {
        var reserve = Capture(state, now).GoldReserved;
        var actions = state.Strategy.Opportunities.Where(opportunity => opportunity.Domain != "Travel"
            && state.Strategy.Plan?.Steps.Any(step => step.OpportunityIds.Contains(opportunity.Id)
                && !state.NextStepChecks.Any(check => check.Number == RequestedSteps.DisplayNumber(state.RequestedSteps, step.Number) && !check.Key.StartsWith("requested:", StringComparison.Ordinal) && check.CompletedAt is not null)) == true)
            .Sum(opportunity => opportunity.CostCopper ?? 0);
        // A legacy research reserve and an explicit ledger may describe the same purpose. Never double-count it.
        return checked((state.Strategy.LegacyGoldReservationMigrated ? reserve : Math.Max(legacyReserve, reserve)) + actions);
    }
    public static long? CarriedMoney(CharacterState state) => state.Sections.GetValueOrDefault("character")
        is { Status: "available" or "partial", Data: { } data } && long.TryParse(data["moneyCopper"]?.ToString(), out var money)
        && money >= 0 ? money : null;

    internal static IEnumerable<JsonObject> CarriedItemRows(CharacterState state)
    {
        var section = new[] { "inventory", "bags" }.Select(name => state.Sections.GetValueOrDefault(name))
            .FirstOrDefault(section => section is { Status: "available" or "partial", Data: { } data } && (data["contents"] is JsonArray || data["items"] is JsonArray));
        return (section?.Data?["contents"] as JsonArray ?? section?.Data?["items"] as JsonArray ?? []).OfType<JsonObject>();
    }

    public static Dictionary<int, long> CarriedItems(CharacterState state)
    {
        var result = new Dictionary<int, long>(); var seen = new HashSet<string>();
        foreach (var row in CarriedItemRows(state))
        {
            if (!int.TryParse(row["itemId"]?.ToString(), out var id) || id <= 0
                || !long.TryParse((row["stackCount"] ?? row["count"] ?? row["quantity"])?.ToString(), out var count) || count is < 0 or > 1_000_000_000) continue;
            if (row["bag"] is { } bag && row["slot"] is { } slot && !seen.Add(bag + ":" + slot)) continue;
            result[id] = result.GetValueOrDefault(id) + count;
        }
        return result;
    }

    public static bool ReservationActive(CharacterState state, ResourceReservation reservation, long now) => reservation.Accepted
        && (reservation.ObjectiveId.Length == 0 || state.Objectives.Items.Any(objective => objective.Id == reservation.ObjectiveId
            && objective.Status is ObjectiveStatus.Accepted or ObjectiveStatus.Active or ObjectiveStatus.Blocked
            && PlayerObjectives.InScope(objective, state, now)));

    public static ResourceAvailability Capture(CharacterState state, long now)
    {
        var items = CarriedItems(state); var money = CarriedMoney(state);
        var reservations = state.Strategy.Reservations.Where(reservation => ReservationActive(state, reservation, now)).ToList();
        var gold = reservations.Where(reservation => reservation.Kind == "Gold").Sum(reservation => reservation.Amount);
        var held = reservations.Where(reservation => reservation.Kind is "Item" or "Gear")
            .GroupBy(reservation => reservation.ItemId).ToDictionary(group => group.Key, group => group.Sum(reservation => reservation.Amount));
        var available = items.ToDictionary(pair => pair.Key, pair => Math.Max(0, pair.Value - held.GetValueOrDefault(pair.Key)));
        var conflicts = new List<string>();
        if (money is { } known && gold > known) conflicts.Add("The observed carried money is below the accepted gold reservations.");
        foreach (var pair in held)
            if (!items.TryGetValue(pair.Key, out var count)) conflicts.Add("Carried quantity is unknown for reserved item " + pair.Key + ".");
            else if (pair.Value > count) conflicts.Add("The observed carried quantity is below the reservation for item " + pair.Key + ".");
        return new(money, gold, money is { } value ? Math.Max(0, value - gold) : null, items, held, available, conflicts);
    }

    public static string? CheckCost(ResourceAvailability availability, long? cost, IReadOnlyDictionary<int, long> items)
    {
        if (cost is < 0) return "The cost is invalid.";
        if (cost > 0 && availability.SpendableCopper is null) return "Carried funds are unknown.";
        if (cost is { } known && availability.SpendableCopper is { } spendable && known > spendable)
            return "The action would spend money reserved for another objective.";
        foreach (var pair in items)
            if (pair.Key <= 0 || pair.Value < 0 || !availability.AvailableItems.TryGetValue(pair.Key, out var available) || pair.Value > available)
                return "The action would consume reserved or unconfirmed carried items.";
        return null;
    }

    internal static string? PlanConflict(ResourceAvailability resources, IEnumerable<StrategicOpportunity> opportunities)
    {
        if (opportunities is null || opportunities.Any(o => !StrategicValidation.ValidCosts(o)))
            throw new ProtocolException("Invalid strategic opportunity costs.");
        // Enforce known commitments and leave the full plan cost unknown when a quote is missing.
        long knownSubtotal = 0;
        var used = new Dictionary<int, long>();
        foreach (var member in opportunities.Where(o => o.AdviceStep > 0).OrderBy(o => o.AdviceStep))
        {
            if (member.CostCopper is { } cost) knownSubtotal = checked(knownSubtotal + cost);
            foreach (var (id, count) in member.RequiredItems)
                used[id] = checked(used.GetValueOrDefault(id) + count);
            if (CheckCost(resources, knownSubtotal, used) is not { } reason) continue;
            var missing = used.FirstOrDefault(item => item.Value > resources.AvailableItems.GetValueOrDefault(item.Key));
            return $"Step {member.AdviceStep}: {reason}" + (missing.Key == 0 ? "" :
                $" Item {missing.Key} needs {missing.Value} in total, {resources.AvailableItems.GetValueOrDefault(missing.Key)} available.");
        }
        return null;
    }

    public static CharacterState Apply(CharacterState state, StrategyCommand command, long now)
    {
        var reservations = state.Strategy.Reservations.ToList();
        if (command.Action == "Reserve")
        {
            if (reservations.Count >= 256 || reservations.Any(reservation => reservation.Id == command.Id)
                || command.Kind is not ("Gold" or "Item" or "Gear") || command.Amount is <= 0 or > 1_000_000_000_000
                || command.Kind != "Gold" && command.ItemId <= 0 || command.Kind == "Gold" && command.ItemId != 0
                || string.IsNullOrWhiteSpace(command.Text) || command.Text.Length > 2000 || command.Role.Length > 200
                || command.ObjectiveId.Length > 0 && !state.Objectives.Items.Any(objective => objective.Id == command.ObjectiveId))
                throw new ProtocolException("Invalid resource reservation.");
            reservations.Add(new(command.Id, command.ObjectiveId, command.Kind, command.ItemId, command.Amount,
                command.Text, command.Role, true, new("Player", command.Id, SqliteKnowledgeStore.ClientKey(state) ?? "", now, 0,
                    NavigationNetworks.Fingerprint(command.Text)), now) { AcceptedAt = now });
        }
        else
        {
            var index = reservations.FindIndex(reservation => reservation.Id == command.Id);
            if (index < 0) throw new ProtocolException("Select a reservation belonging to this character.");
            if (command.Action == "AcceptReservation") reservations[index] = reservations[index] with { Accepted = true, AcceptedAt = now };
            else if (command.Action == "ReleaseReservation") reservations.RemoveAt(index);
            else throw new ProtocolException("Unknown reservation action.");
        }
        return state with { Strategy = state.Strategy with { Reservations = reservations, Revision = state.Strategy.Revision + 1 },
            ProviderResponseId = null, RequestsSinceRefresh = 0 };
    }
}

public interface IStrategicOpportunityProvider
{
    string Domain { get; }
    IReadOnlyList<StrategicOpportunity> Capture(CharacterState state, long now);
}

/// <summary>Domain adapters return validated source facts; one orchestrator synthesizes the actual journey.</summary>
public sealed class StoredOpportunityProvider(string domain) : IStrategicOpportunityProvider
{
    public string Domain => domain;
    public IReadOnlyList<StrategicOpportunity> Capture(CharacterState state, long now) => state.Strategy.Opportunities
        .Where(opportunity => opportunity.Domain == domain && StrategicSources.Current(opportunity.Source, state, now)
            && GameplayEvidence.Objection(state, opportunity, now) is null).ToList();
}

public static class StrategicSources
{
    public static bool Current(StrategyProvenance source, CharacterState state, long now) => source is not null
        && source.ObservedAt > 0 && source.ObservedAt <= now + 300 && (source.ExpiresAt == 0 || source.ExpiresAt > now)
        && (source.Origin == "Player" || source.ClientKey == SqliteKnowledgeStore.ClientKey(state))
        && (source.Origin != "Observation" || source.ContentHash == RecommendationLifecycle.SectionHash(state, source.SourceId))
        && (source.Origin != "Research" || source.SearchObserved && source.ExpiresAt > source.ObservedAt
            && source.ExpiresAt <= source.ObservedAt + 7 * 86400 && source.Citations is { Count: > 0 }
            && source.Citations.All(c => Uri.TryCreate(c?.Url, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https" && !GameProduct.ConflictingSource(uri, GameProduct.Retail(state))));
}

public static class StrategicOpportunities
{
    // Independent assessment keys. GameplayCatalog groups these under the 14 gameplay domains.
    public static readonly string[] Domains = [.. GameplayCatalog.ReviewKeys];
    public static IReadOnlyList<IStrategicOpportunityProvider> Providers { get; } = Domains.Select(domain =>
        (IStrategicOpportunityProvider)new StoredOpportunityProvider(domain)).ToList();

    public static List<StrategicOpportunity> Aggregate(CharacterState state, long now) => Providers.SelectMany(provider => provider.Capture(state, now))
        .GroupBy(opportunity => opportunity.Id, StringComparer.Ordinal).Select(group => group.OrderByDescending(opportunity => opportunity.Source.ObservedAt).First())
        .OrderBy(opportunity => opportunity.Id, StringComparer.Ordinal).ToList();

    public static List<OpportunityDecision> Rank(CharacterState state, IReadOnlyList<StrategicOpportunity> opportunities, long now)
    {
        var profile = GameplayProgression.Planning(state); var resources = StrategicResources.Capture(state, now);
        var hardConstraints = profile.HardConstraints.Concat(state.Objectives.Items.Where(objective => PlayerObjectives.InScope(objective, state, now)
            && GameplayProgression.Applicable(state, objective) && objective.Status is ObjectiveStatus.Active or ObjectiveStatus.Accepted or ObjectiveStatus.Blocked)
            .SelectMany(objective => (objective.Definition.Constraints ?? []).Concat(objective.Definition.Mandatory ? new[] { objective.Id, objective.Definition.Title } : [])))
            .ToHashSet(StringComparer.Ordinal);
        var goals = profile.Goals.Where(goal => !goal.Rejected).ToDictionary(goal => goal.Id, StringComparer.Ordinal);
        var candidates = opportunities.ToDictionary(opportunity => opportunity.Id, StringComparer.Ordinal);
        var avoided = ActivityPreferences.Resolve(state, now).Select(p => p.Domain).ToHashSet();
        var interests = opportunities.ToDictionary(o => o.Id, o => GameplayAssessment.Interest(state, now, o));
        var learned = PlayTrends.Active(state, now)?.Goals.Where(g => g.Examples is not { Length: > 0 })
            .ToDictionary(g => g.Domain, g => g.Relevance);
        var decisions = new Dictionary<string, OpportunityDecision>(StringComparer.Ordinal);
        var visiting = new HashSet<string>();
        OpportunityDecision Decide(StrategicOpportunity opportunity)
        {
            if (decisions.TryGetValue(opportunity.Id, out var existing)) return existing;
            if (!visiting.Add(opportunity.Id)) throw new ProtocolException("Strategic opportunity prerequisites contain a cycle.");
            string? reason = !StrategicSources.Current(opportunity.Source, state, now) ? "Source evidence is expired or incompatible." : null;
            if (AdviceCoverage.Excluded(profile, opportunity.Domain))
                reason ??= "Explicitly excluded activity.";
            reason ??= GameplayEvidence.Objection(state, opportunity, now);
            if (ActivityReview.Window(state, now) is { } window && opportunity.DurationSeconds > window.EndsAt - now)
                reason ??= "Estimated duration exceeds the remaining session.";
            if (opportunity.Contributions.Count > 0 && opportunity.Contributions.All(c => !goals.ContainsKey(c.GoalId)))
                reason ??= "All contributing goals are inactive.";
            reason ??= opportunity.ConstraintTags.FirstOrDefault(hardConstraints.Contains);
            if (reason is not null && hardConstraints.Contains(reason)) reason = "Conflicts with the player's hard constraint or mandatory objective: " + reason;
            if (opportunity.ObjectiveIds.Any(id => !state.Objectives.Items.Any(objective => objective.Id == id
                && objective.Status == ObjectiveStatus.Active && GameplayProgression.Applicable(state, objective) && PlayerObjectives.InScope(objective, state, now)))) reason ??= "A linked objective is not active or eligible.";
            foreach (var dependency in opportunity.Dependencies)
                if (!candidates.TryGetValue(dependency, out var prerequisite)) reason ??= "A prerequisite opportunity is unavailable.";
                else if (!Decide(prerequisite).Eligible) reason ??= "A prerequisite opportunity is blocked.";
            reason ??= StrategicResources.CheckCost(resources, opportunity.CostCopper, opportunity.RequiredItems);
            long score = 0;
            foreach (var contribution in opportunity.Contributions)
                if (goals.TryGetValue(contribution.GoalId, out var goal)) score += (long)goal.Weight * contribution.Value;
            // These are general trade-off factors, not quest/class/profession dispatch rules.
            score = (long)(score * Math.Clamp(opportunity.Confidence, 0, 1));
            score += opportunity.ObjectiveIds.Sum(id => (long)(state.Objectives.Items.FirstOrDefault(objective => objective.Id == id)?.Definition.Priority ?? 0) * 10000);
            score += opportunity.Urgency * 1000L;
            if (GoalPreferences.FocusActive(profile, state, now) && profile.Focus is { } focus
                && opportunity.Contributions.Any(contribution => contribution.GoalId == focus.GoalId)) score += GoalPreferences.Total * 10000L;
            score -= (long)Math.Min(10_000_000, opportunity.DurationSeconds ?? 0);
            score -= Math.Min(10_000_000, opportunity.CostCopper ?? 0);
            visiting.Remove(opportunity.Id);
            return decisions[opportunity.Id] = new(opportunity.Id, reason is null, score, reason ?? "Eligible under current goals, constraints and reserved resources.");
        }
        foreach (var opportunity in opportunities) Decide(opportunity);
        return decisions.Values.OrderByDescending(decision => decision.Eligible)
            .ThenBy(decision => interests[decision.OpportunityId] is < 0 ||
                interests[decision.OpportunityId] is null && avoided.Contains(candidates[decision.OpportunityId].Domain))
            .ThenByDescending(decision => decision.Score)
            .ThenByDescending(decision => interests[decision.OpportunityId] ?? 0)
            .ThenByDescending(decision => decision.Eligible ? learned?.GetValueOrDefault(candidates[decision.OpportunityId].Domain) ?? 0 : 0)
            .ThenBy(decision => decision.OpportunityId, StringComparer.Ordinal).ToList();
    }

    public static List<StrategicOpportunity> Select(CharacterState state, IReadOnlyList<StrategicOpportunity> opportunities, long now)
    {
        var ranked = Rank(state, opportunities, now); var indexed = opportunities.ToDictionary(opportunity => opportunity.Id);
        var remainingSeconds = ActivityReview.Window(state, now)?.EndsAt - now;
        var selected = new List<StrategicOpportunity>(); var conflicts = new HashSet<string>();
        var resources = StrategicResources.Capture(state, now); long spent = 0; var used = new Dictionary<int, long>();
        void Add(StrategicOpportunity opportunity)
        {
            if (selected.Any(item => item.Id == opportunity.Id) || selected.Count >= MainAdvice.Limit(state)
                || opportunity.ConflictKeys.Any(conflicts.Contains)) return;
            foreach (var dependency in opportunity.Dependencies) Add(indexed[dependency]);
            if (opportunity.Dependencies.Any(id => selected.All(item => item.Id != id)) || selected.Count >= MainAdvice.Limit(state)) return;
            var nextItems = used.ToDictionary(pair => pair.Key, pair => pair.Value);
            foreach (var pair in opportunity.RequiredItems) nextItems[pair.Key] = nextItems.GetValueOrDefault(pair.Key) + pair.Value;
            var cost = spent + (opportunity.CostCopper ?? 0);
            if (StrategicResources.CheckCost(resources, cost, nextItems) is not null) return;
            if (opportunity.DurationSeconds is { } duration && remainingSeconds is { } remaining)
            {
                if (duration > remaining) return;
                remainingSeconds = remaining - (long)Math.Ceiling(duration);
            }
            selected.Add(opportunity); spent = cost; used = nextItems; conflicts.UnionWith(opportunity.ConflictKeys);
        }
        foreach (var decision in ranked.Where(decision => decision.Eligible)) Add(indexed[decision.OpportunityId]);
        return selected;
    }

    public static object Groups(CharacterState state, IReadOnlyList<StrategicOpportunity> opportunities, long now)
    {
        var pins = ResearchMapPins.ForPlan(state, now);
        return opportunities.SelectMany(opportunity => opportunity.DestinationKeys.Select(key => new { Opportunity = opportunity.Id,
                Pin = pins.FirstOrDefault(pin => pin.Id == key || pin.ItineraryKey == key) }))
            .Where(item => item.Pin is not null).GroupBy(item => item.Pin!.MapId)
            .Select(group => new { MapId = group.Key, Opportunities = group.Select(item => item.Opportunity).Distinct().ToList(),
                Policy = "A map group is a planning aid, not proof of proximity or a safe route. The existing native solver chooses travel." }).ToList();
    }
}
