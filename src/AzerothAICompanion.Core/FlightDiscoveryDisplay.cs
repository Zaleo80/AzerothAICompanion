namespace AzerothAICompanion.Core;

/// <summary>Local display projection of the selected character's existing flight evidence.</summary>
public static class FlightDiscoveryDisplay
{
    private static Dictionary<string,bool?> Observed(CharacterState? state)=>state is null||SqliteKnowledgeStore.ClientKey(state) is null
        ? [] : TravelEvidence.Merge(state).Flights.ToDictionary(flight=>flight.Id,flight=>flight.Undiscovered,StringComparer.Ordinal);

    private static bool? Unlearned(MapPoi pin,CharacterState? state,IReadOnlyDictionary<string,bool?> observed)=>
        pin.Category=="Flight"&&(pin.CharacterId is null||pin.CharacterId==state?.CharacterId)
            ? observed.GetValueOrDefault(pin.Id) : null;

    public static bool? Unlearned(MapPoi pin,CharacterState? state)=>Unlearned(pin,state,Observed(state));

    public static List<MapPoi> Project(IEnumerable<MapPoi> points,CharacterState? state)
    {
        var observed=Observed(state);
        return points.Select(pin=>pin.Category=="Flight"?pin with{FlightUndiscovered=Unlearned(pin,state,observed)}:pin).ToList();
    }

    public static string Description(MapPoi pin,CharacterState? state)=>Unlearned(pin,state) switch
    {
        true=>"Flight point not yet learned",
        false=>"Flight point learned",
        _=>"Flight point learning status unknown"
    };
}
