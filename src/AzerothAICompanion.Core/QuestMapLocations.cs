namespace AzerothAICompanion.Core;

/// <summary>Local interaction positions from supported quest map observations; never rewrites research.</summary>
public static class QuestMapLocations
{
    public static MapPoi? Observed(CharacterState state, int questId, string phase, int mapId)
    {
        // Objective markers can be approximate hints. They cannot relocate a researched search area.
        if (questId <= 0 || phase is not ("TurnIn" or "Pickup")) return null;
        var points = PlayerMapSnapshot.From(state).Points.Where(pin => pin.Valid && pin.Category == "Quest"
            && pin.Geometry == "Point" && pin.QuestId == questId && pin.QuestPhase == phase && pin.MapId == mapId
            && MapRelevance.Includes(pin, state)).DistinctBy(pin => (pin.X, pin.Y)).ToList();
        return points.Count == 1 ? points[0] : null;
    }

    public static MapPoi Resolve(CharacterState state, MapPoi pin)
    {
        if (pin.Geometry != "Point" || pin.QuestId is not > 0
            || Observed(state, pin.QuestId.Value, pin.QuestPhase, pin.MapId) is not { } observed) return pin;
        return pin with { X = observed.X, Y = observed.Y,
            Source = pin.Source + " · position: " + observed.Source,
            Notes = pin.Notes + "\nPosition from the game quest map API, observed at " + state.MapObservation!.ObservedAt
                + ". Researched position retained in source history: "
                + FormattableString.Invariant($"{pin.X * 100:0.####}, {pin.Y * 100:0.####}.") };
    }

    public static List<MapPoi> Combine(CharacterState? state, IEnumerable<MapPoi> researched, IEnumerable<MapPoi> exported)
    {
        var pins = researched.Select(pin => state is null ? pin : Resolve(state, pin)).ToList();
        // Keep the researched identity, action number and details at the observed interaction.
        // A subsequent local map import must not add another copy of that quest/phase.
        return pins.Concat(exported.Where(game => !pins.Any(pin => pin.Geometry == "Point" && game.Geometry == "Point"
            && pin.QuestId is > 0 && pin.QuestId == game.QuestId && pin.QuestPhase == game.QuestPhase
            && pin.MapId == game.MapId && pin.X == game.X && pin.Y == game.Y))).DistinctBy(pin => pin.Id).ToList();
    }
}
