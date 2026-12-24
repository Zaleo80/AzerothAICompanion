namespace AzerothAICompanion.Core;

internal static class QuestAreas
{
    // A conservative visual grouping on one normalized map, never a walking distance.
    // Require every pair to fit so a chain of points cannot span the map.
    private const double Diameter = .06;

    internal static List<List<MapPoi>> Group(IEnumerable<MapPoi> points)
    {
        var groups = new List<List<MapPoi>>();
        foreach (var pin in points.OrderBy(p => p.MapId).ThenBy(p => p.X).ThenBy(p => p.Y))
        {
            var group = groups.FirstOrDefault(area => area[0].MapId == pin.MapId &&
                area.All(p => (p.X-pin.X)*(p.X-pin.X) + (p.Y-pin.Y)*(p.Y-pin.Y) <= Diameter*Diameter));
            if (group is null) groups.Add([pin]);
            else group.Add(pin);
        }
        return groups;
    }

    internal static object Context(CharacterState state, long now)
    {
        // Use destination evidence independent of the selected itinerary and player movement.
        var strategic = state with { Telemetry = null };
        var map = PlayerMapSnapshot.From(strategic);
        var pins = ResearchMapPins.Evidence(state, now).Concat(map.Points)
            .Where(p => p.Valid && p.MapId < 1_000_000_000 && p.Category == "Quest"
                && p.QuestId > 0 && p.QuestPhase is "Objective" or "TurnIn"
                && p.Geometry is "Point" or "Area" && MapRelevance.Includes(p, state))
            .DistinctBy(p => (p.MapId, p.QuestId, p.X, p.Y))
            .GroupBy(p => p.QuestId).Take(128).SelectMany(g => g.Take(3));
        var markedHandIns = pins.Where(pin => pin.QuestPhase == "TurnIn").Select(pin => pin.QuestId).ToHashSet();
        return new
        {
            // Quest clusters alone omit the phase and cannot tell the advisor
            // whether Windows can already resolve the proposed destination.
            observedStops = state.Plan.ObservedSteps(strategic).Take(MainAdvice.Limit(state))
                .Select(step => new { step.QuestId, step.Phase, step.MapId }).ToArray(),
            handInsWithoutMarker = QuestActions.ReadyIds(state)
                .Where(id => !markedHandIns.Contains(id) && !ObjectivePlanner.IsOpportunistic(state, id)
                    && !ObjectivePlanner.IsSuggestedForAbandonment(state, id))
                .Distinct().Take(MainAdvice.Capacity).ToArray(),
            origin = state.Sections.GetValueOrDefault("zone") is {Status:"available" or "partial", Data: { } data} zone
                ? new { zone.ObservedAt, mapId = data["mapId"]?.DeepClone(), subzone = data["subzone"]?.DeepClone() } : null,
            groups = Group(pins).Select(area => new
            {
                area[0].MapId,
                questIds = area.Select(p => p.QuestId).Distinct().Order().ToArray()
            }).OrderByDescending(area => area.questIds.Length).Take(128).ToArray()
        };
    }
}
