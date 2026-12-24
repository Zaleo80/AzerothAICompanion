using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Operate on parsed projections only. The original response stays in the local record.
internal static class ReplyEvidence
{
    internal static Recommendation Reconcile(CharacterState state, Recommendation answer, JsonObject? raw,
        long now, Action<string,object> trace)
    {
        if (answer.Advice is not {} advice) return answer;
        if (advice.JourneyReview is {} review)
        {
            var citations = answer.Sources.Select(c => c.Url).ToHashSet(StringComparer.Ordinal);
            var supported = review.Horizon.Where(stage => stage.SourceUrls.All(citations.Contains)).ToList();
            if (supported.Count != review.Horizon.Count)
            {
                trace("Omitted horizon stages", new { count = review.Horizon.Count - supported.Count });
                advice = advice with { JourneyReview = review with { Horizon = supported } };
            }
        }
        if (advice.Itinerary is not { Structured:true } itinerary) return answer with { Advice = advice };

        // A false replacement flag preserves the old list. Only append explicitly
        // selected additions with independent search and citation evidence.
        answer = ResolveDependencies(answer,itinerary,trace);
        var existing = ResearchMapPins.Evidence(state,now);
        if (answer.MapPins is null && answer.WebResearchPerformed && raw?["replaceMapPins"] is JsonValue flag
            && flag.TryGetValue<bool>(out var replace) && !replace && raw["mapPins"] is JsonArray { Count: > 0 })
        {
            var additional = AdviceFormat.ReadPins(raw,answer.Sources,true,allowAdditions:true)!
                .Where(pin => pin.Geometry is "Point" or "Area" && pin.ItineraryKey is {} key
                    && itinerary.Actions.Any(a => a.RequiresDestination && a.DestinationKeys.Contains(key) && Compatible(a,pin)
                        && (pin.NextStep || ResearchMapPins.MatchesPhase(a,pin)))
                    && !existing.Any(p => p.Id == key || p.ItineraryKey == key))
                .GroupBy(pin => pin.ItineraryKey).Where(group => group.Count()==1).Select(group=>group.Single()).ToList();
            if (additional.Count>0)
            {
                answer = answer with { MapPins = additional, AppendPins = true };
                trace("Additional sourced destinations",new { count = additional.Count });
            }
        }
        var available = ResearchMapPins.Selected(ResearchMapPins.Candidates(state,answer,now),itinerary)
            .Where(p => p.Valid && p.NextStep && p.Geometry is "Point" or "Area").ToList();
        var missing = new List<int>();
        var local = new List<ItineraryAction>();
        var actions = itinerary.Actions.Select(action =>
        {
            if (!action.RequiresDestination) return action;
            var bound = available.Where(p => action.DestinationKeys.Contains(p.Id)
                || p.ItineraryKey is {} key && action.DestinationKeys.Contains(key)).ToList();
            if (ProgressionItineraries.CompleteBindings(action,bound) && bound.All(p => Compatible(action,p))) return action;
            // Only the captured game markers supply positions. Discard proposed
            // local keys as a group, never promote model pins to research.
            if (bound.Count == 0 && action.Requirements.Count > 0 && !answer.WebResearchPerformed
                && action.DestinationKeys.Count <= action.Requirements.Count
                && LocalNavigationPlanner.ObservedDestinations(state,action) is { Count: > 0 } observed
                && observed.Count == action.Requirements.Count && observed.All(d => !d.PartialAction))
            {
                local.Add(action);
                return action with { DestinationKeys = [] };
            }
            if (action.DestinationKeys.Count == 0) return action;
            // Keep the entire action unresolved. A subset cannot stand for a compound stop.
            missing.Add(action.Number);
            return action with { DestinationKeys = [] };
        }).ToList();
        // A purely locational reply without any independently usable action is
        // still invalid. Keep the promised keys for the strict binding validator.
        if (missing.Count>0 && actions.All(a=>missing.Contains(a.Number) && a.Requirements.Count==0))
            return answer with { Advice=advice };
        if (missing.Count>0) trace("Unresolved destinations",new { steps = missing });
        if (local.Count > 0 && answer.StrategyResponse is {} strategy && SqliteKnowledgeStore.ClientKey(state) is {} client)
        {
            trace("Game map destinations",new { steps = local.Select(a => a.Number).ToArray() });
            var opportunities = strategy.Opportunities.Select(o =>
            {
                var action = local.FirstOrDefault(a => a.Number == o.AdviceStep);
                if (action is null || !action.Requirements.SequenceEqual(o.SuccessCriteria)
                    || !action.DestinationKeys.SequenceEqual(o.DestinationKeys)) return o;
                // A proposed activity based on the POI catalog is an inference.
                // Never assign an observation hash or trust a mismatched proof.
                var source = o.Source;
                if (source is { Origin:"Observation", SourceId:"pois", SearchObserved:false, Citations: null or { Count:0 } }
                    && source.ClientKey == client && source.ContentHash == new string('0',64))
                    source = source with { Origin = "Model" };
                return o with { Source = source, DestinationKeys = [] };
            }).ToList();
            answer = answer with { StrategyResponse = strategy with { Opportunities = opportunities } };
        }
        return answer with { Advice = advice with { Itinerary = itinerary with { Actions = actions } },
            UnresolvedBindings = missing.Count>0 };
    }

    private static Recommendation ResolveDependencies(Recommendation answer, ProgressionItinerary itinerary, Action<string,object> trace)
    {
        if (answer.StrategyResponse is not {} strategy) return answer;
        var ids = strategy.Opportunities.Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        var changes = 0;
        var opportunities = strategy.Opportunities.Select(o=>
        {
            var action = itinerary.Actions.FirstOrDefault(a=>a.Number==o.AdviceStep);
            if (action is null) return o;
            var dependencies = o.Dependencies.Select(id=>
            {
                if (ids.Contains(id) || !action.DependsOn.Contains(id)) return id;
                var earlier = itinerary.Actions.FirstOrDefault(a=>a.Id==id && a.Number<action.Number);
                if (earlier is null) return id;
                var candidates = strategy.Opportunities.Where(p=>p.AdviceStep==earlier.Number).ToList();
                if (candidates.Count!=1) return id;
                changes++;
                return candidates[0].Id;
            }).ToList();
            return o with {Dependencies=dependencies};
        }).ToList();
        if (changes==0) return answer;
        trace("Resolved opportunity dependencies",new { count=changes });
        return answer with { StrategyResponse=strategy with {Opportunities=opportunities} };
    }

    private static bool Compatible(ItineraryAction action, MapPoi pin) =>
        pin.QuestId is not > 0 || action.Requirements.Count == 0 ||
        action.Requirements.Any(r => r.QuestId == pin.QuestId && r.Phase == pin.QuestPhase);

    internal static Recommendation ValidateNavigation(Recommendation answer,JsonNode? network)
    {
        if (EmptyNetwork(network) && answer.WebResearchPerformed && answer.Sources.Count>0
            && string.IsNullOrWhiteSpace(answer.Advice?.Navigation) && !string.IsNullOrWhiteSpace(answer.Text))
            return answer with { NavigationNetwork=null, NoRouteEvidence=true };
        if (network is JsonObject && answer.NavigationNetwork is null)
            throw new ProtocolException("Navigation research returned no valid sourced destination network. Previous guidance is retained. Destination nodes need matching citations; questPhase and completion must use the required values.");
        return answer;
    }

    internal static bool EmptyNetwork(JsonNode? network) => network is JsonObject graph
        && new[]{"nodes","edges","stops","opportunities","nonTravelAdviceSteps"}.All(k => graph[k] is JsonArray { Count:0 });
}
