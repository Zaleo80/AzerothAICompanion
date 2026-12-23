namespace AzerothAICompanion.Core;

public enum NavigationMapScope { Unknown, SameMap, CrossMap }

/// <summary>Classifies grounded main destinations locally; unresolved destinations never authorize automatic route research.</summary>
public static class NavigationScope
{
    public static NavigationMapScope For(CharacterState? state, long now, int? currentMapId = null)
    {
        if (state is null || state.CharacterId == ObservationEngine.GeneralChat) return NavigationMapScope.Unknown;
        // Only map identity is used. No coordinate or viewport participates in research scheduling.
        currentMapId ??= PlayerMapSnapshot.From(state).MapId;
        var actions = ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state)).ToList();
        if (currentMapId is null || actions.Count == 0) return NavigationMapScope.Unknown;
        var pins = ResearchMapPins.ForPlan(state, now).Where(pin => pin.Valid && pin.NextStep && pin.Geometry == "Point"
            && MapRelevance.Includes(pin, state)).ToList();
        var graph = state.NavigationNetwork;
        if (!NavigationNetworks.Valid(graph) || graph!.ClientKey != SqliteKnowledgeStore.ClientKey(state)
            || graph.ResearchedAt > now || graph.ExpiresAt <= now
            || !ProgressionItineraries.MatchesNetwork(state,graph)
            || graph.GoalFingerprint.Length > 0 && graph.GoalFingerprint != NavigationNetworks.Goals(state)) graph = null;
        var unresolved = false;
        foreach (var action in actions)
        {
            if(!action.RequiresDestination)continue;
            var maps = MainAdvice.DestinationPins(state, action.Number, action.Text, pins)
                .Select(pin => pin.MapId).Distinct().ToList();
            if (maps.Count > 0)
            {
                if (!maps.Contains(currentMapId.Value)) return NavigationMapScope.CrossMap;
                // Multiple alternative maps do not establish a required trip away from a local destination.
                if (maps.Count > 1) unresolved = true;
                continue;
            }
            var stops = graph?.Stops.Where(stop => stop.AdviceStep == action.Number).ToList() ?? [];
            if (stops.Count > 0)
            {
                if (stops.Any(stop => graph!.Nodes.Single(node => node.Id == stop.NodeId).MapId != currentMapId))
                    return NavigationMapScope.CrossMap;
            }
            else if (graph?.NonTravelAdviceSteps?.Contains(action.Number) != true) unresolved = true;
        }
        return unresolved ? NavigationMapScope.Unknown : NavigationMapScope.SameMap;
    }

    public static NavigationPresentation LocalPresentation() => new(NavigationRoute.Empty("Same-map destinations need no route."), [],
        "Your next steps are on this map. Use the destination markers.", [], Complete: true, LocalOnly: true);
}
