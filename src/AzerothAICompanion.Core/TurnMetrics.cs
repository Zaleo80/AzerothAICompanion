using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// One local sample per accepted turn. No text, quest IDs, coordinates or player identity in the sample.
internal sealed record TurnMetrics(string Edition, string Outcome, TokenUsage? Usage, long Window,
    long LastInput, int Target, long DurationMs, int Searches, int Lookups, List<string> Restored, TurnLinks? Links)
{
    public int IdentifiedSearches { get; init; }
    public int RepeatedSearches { get; init; }
    public int ReusedPages { get; init; }
    public string? LocationResult { get; init; }
}

internal sealed record TurnLinks
{
    public List<string> Reviewed { get; init; } = [];
    public List<string> Feasible { get; init; } = [];
    public List<string> GoalLinked { get; init; } = [];
    public List<string> Selected { get; init; } = [];
    public List<string> Shared { get; init; } = [];
    public List<string> Secondary { get; init; } = [];
    public List<string> NavigationBenefits { get; init; } = [];
    public List<string> ChatBenefits { get; init; } = [];
    public List<string> Navigation { get; init; } = [];
    public List<string> ChatStep { get; init; } = [];
    public List<string> ChatMatch { get; init; } = [];
    public int Steps { get; set; }
    public bool? ConcreteResult { get; init; }
    public int? CombinedSteps { get; set; }
    public int Accounted { get; set; }
    public int Routed { get; set; }
    public int TravelSteps { get; set; }
    public bool HasChatRoute { get; set; }
    public bool HasPins { get; set; }
    public bool? ResearchedWithSources { get; set; }
    public bool HasProposal { get; set; }
    public bool Unresolved { get; set; }

    internal static TurnLinks? Capture(CharacterState state, ContextUpdate request, Recommendation? reply,
        JsonObject? review, string activity, long? capturedAt = null)
    {
        if (reply is null) return null;
        try
        {
            var links = new TurnLinks
            {
                ConcreteResult = activity switch
                {
                    "Advice" => reply.Advice?.Itinerary?.Actions.Count > 0 && !reply.UnresolvedBindings,
                    "Navigation" => reply.NavigationNetwork?.Stops.Count > 0 && !reply.NoRouteEvidence,
                    "Map search" => reply.MapPins?.Count > 0,
                    "Onboarding" => reply.SetupSuggestions.Count > 0,
                    _ => null
                },
                HasChatRoute = reply.ChatJourney is not null,
                HasPins = reply.MapPins?.Count > 0,
                ResearchedWithSources = reply.WebResearchPerformed && reply.Sources.Count > 0,
                HasProposal = (reply.ToolPreferenceProposal ?? reply.StrategyResponse?.PreferenceProposal) is not null,
                Unresolved = reply.UnresolvedBindings || reply.NoRouteEvidence
            };
            if (activity == "Advice")
            {
                var goals = GameplayProgression.Planning(state).Goals.Where(g => !g.Rejected && g.Weight > 0)
                    .Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
                var actions = reply.Advice?.Itinerary?.Actions ?? [];
                var selected = (reply.StrategyResponse?.Opportunities ?? []).Where(o =>
                    actions.Any(a => a.Number == o.AdviceStep)).ToList();
                links.Steps = actions.Count;
                links.Secondary.AddRange(reply.RelatedBenefits.Values.SelectMany(items => items)
                    .Select(b => b.Domain).Distinct());
                links.CombinedSteps = selected.GroupBy(o => o.AdviceStep)
                    .Count(group => group.Select(o => o.Domain).Distinct().Count() > 1);
                links.Accounted = selected.Select(o => o.AdviceStep).Distinct().Count();
                foreach (var domain in StrategicOpportunities.Domains)
                {
                    if (review?.ContainsKey(domain) == true)
                    {
                        links.Reviewed.Add(domain);
                        if (review[domain] is JsonArray benefits)
                        {
                            links.Feasible.Add(domain);
                            if (benefits.OfType<JsonObject>().Any(b => goals.Contains(b["goalId"]?.ToString() ?? "") &&
                                int.TryParse(b["value"]?.ToString(), out var benefit) && benefit > 0 && benefit <= GoalPreferences.Total))
                                links.GoalLinked.Add(domain);
                        }
                    }
                    var members = selected.Where(o => o.Domain == domain).ToList();
                    if (members.Count == 0) continue;
                    links.Selected.Add(domain);
                    var objectives = members.SelectMany(o => o.ObjectiveIds).ToHashSet(StringComparer.Ordinal);
                    var contributions = members.SelectMany(o => o.Contributions)
                        .Where(c => c.Value > 0 && goals.Contains(c.GoalId)).Select(c => c.GoalId).ToHashSet(StringComparer.Ordinal);
                    if (selected.Any(other => other.Domain != domain && (members.Any(o => o.AdviceStep == other.AdviceStep)
                        || other.ObjectiveIds.Any(objectives.Contains)
                        || other.Contributions.Any(c => c.Value > 0 && contributions.Contains(c.GoalId)))))
                        links.Shared.Add(domain);
                }
            }
            else if (activity is "Navigation" or "Chat" or "Chat route")
                links.MatchPlan(state, request, reply, activity, capturedAt ?? request.ObservedAt);
            return links;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NullReferenceException or ProtocolException)
        {
            // Diagnostics must never turn incomplete optional metadata into a failed reply.
            return null;
        }
    }

    private void MatchPlan(CharacterState state, ContextUpdate request, Recommendation reply, string activity, long now)
    {
        var fingerprint = NavigationNetworks.Fingerprint(RequestedSteps.Text(state));
        var network = reply.NavigationNetwork;
        var objective = request.ChatObjective;
        var goals = PlanLinks.Active(state);
        foreach (var (action, number, step, members) in PlanLinks.Selected(state, now))
        {
            var domains = members.Select(o => o.Domain).Distinct().ToList();
            void Mark(List<string> list)
            {
                list.AddRange(domains.Except(list).ToArray());
                var target = activity == "Navigation" ? NavigationBenefits : ChatBenefits;
                target.AddRange(PlanLinks.CurrentBenefits(step, members, goals).Select(b => b.Domain).Except(target).ToArray());
            }
            if (activity == "Navigation")
            {
                if (!action.RequiresDestination) continue;
                TravelSteps++;
                if (network?.AdviceFingerprint == fingerprint && network.Stops.Any(stop => stop.AdviceStep == number))
                {
                    Routed++;
                    Mark(Navigation);
                }
                continue;
            }
            if (objective?.CharacterId == state.CharacterId && objective.Number == number &&
                objective.AdviceFingerprint == fingerprint && objective.AssessedAt == state.AssessedAt)
                Mark(ChatStep);
            // Chat journeys have their own numbering. Only compare explicit quest and phase identities.
            if (action.Requirements.Any(q => reply.MapPins?.Any(p => p.QuestId == q.QuestId && p.QuestPhase == q.Phase) == true
                || reply.ChatJourney?.Network.Stops.Any(s => s.QuestId == q.QuestId && s.QuestPhase == q.Phase) == true))
                Mark(ChatMatch);
        }
    }
}

