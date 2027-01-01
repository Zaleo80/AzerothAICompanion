using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record FlightObservation(string Id, string Name, int MapId, bool? Undiscovered, long ObservedAt, string Evidence="",
    string? SourceClientKey=null)
{
    public string? Faction {get;init;}
    internal static string? KnownFaction(JsonNode? value) =>
        value?.ToString() is "Alliance" or "Horde" or "Neutral" ? value.ToString() : null;
}
public sealed record TravelPlanningContext(long? MoneyCopper, string MoneyStatus,
    long? MoneyObservedAt, string FlightCoverage, List<FlightObservation> Flights,List<FlightFareObservation>? Fares=null,
    HearthstonePlanningContext? Hearthstone=null);
public sealed record HearthstonePlanningContext(string? BindName,int? BindMapId,bool? Owned,int? ItemId,long ObservedAt,
    long CurrentTime,long? ReadyAt,long? RemainingSeconds,string CooldownStatus);

/// <summary>Bounded travel evidence for the existing advisor. No player coordinates or inference calls.</summary>
public static class TravelNavigation
{
    public static Dictionary<string,ObservedSection> ProviderSections(CharacterState state, IReadOnlyDictionary<string,ObservedSection>? sections=null)
    {
        var result=(sections ?? state.Sections).ToDictionary(p=>p.Key,p=>p.Value);
        // The optional gameplay object is exported only through the typed GameplayProbes projection.
        if (result.GetValueOrDefault("activities") is { Data: { } activities } section && activities.ContainsKey("gameplay"))
        {
            var filtered = (JsonObject)activities.DeepClone();
            filtered.Remove("gameplay");
            result["activities"] = section with { Data = filtered };
        }
        if(result.GetValueOrDefault("travel") is {Status:"available" or "partial",Data:{ } data} travel)
        {
            var projected=(JsonObject)data.DeepClone();
            var observations = TravelEvidence.Merge(state);
            projected["flights"]=System.Text.Json.JsonSerializer.SerializeToNode(observations.Flights,Protocol.Json);
            if (projected.ContainsKey("fares"))
                projected["fares"]=System.Text.Json.JsonSerializer.SerializeToNode(observations.Fares,Protocol.Json);
            projected["flightEvidencePolicy"]="Only TaxiWindow/TaxiQuote evidence establishes learned access. Null discovery is unknown; passive map markers and legacy flags do not grant access.";
            result["travel"]=travel with{Data=projected};
        }
        return result;
    }

    public static TravelPlanningContext PlanningContext(CharacterState state) =>
        PlanningContextAt(state,DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    internal static TravelPlanningContext PlanningContextAt(CharacterState state,long now)
    {
        var character = state.Sections.GetValueOrDefault("character");
        var money = ObservedMoney(character);
        return new(money, money is null ? character?.Status == "stale" ? "stale" : "unknown" : "observed",
            character?.ObservedAt, "Learned access requires retained character-specific flight-window Current/Reachable evidence or an actual flight quote. Passive map markers and legacy false flags do not prove learning. Missing nodes remain unknown; current game fare quotes override reference fares.",
            TravelEvidence.Merge(state).Flights,TravelEvidence.CurrentFares(state,now),HearthstoneContext(state,now));
    }

    public static HearthstonePlanningContext HearthstoneContext(CharacterState state,long now)
    {
        var section=state.Sections.GetValueOrDefault("travel");
        var data=section is {Status:"available" or "partial", Data: JsonObject travel}
            && (travel["clientKey"] is null || travel["clientKey"]?.ToString()==SqliteKnowledgeStore.ClientKey(state))
            ? travel["hearthstone"] as JsonObject : null;
        var name=data is null ? state.Sections.GetValueOrDefault("zone")?.Data?["hearthstone"]?.ToString() : data["bindName"]?.ToString();
        if(string.IsNullOrWhiteSpace(name) || name.Length>300) name=null;
        int? Positive(string field)=>int.TryParse(data?[field]?.ToString(),out var value) && value>0 ? value : null;
        var observed=long.TryParse(data?["observedAt"]?.ToString(),out var at) ? at
            : data is null ? state.Sections.GetValueOrDefault("zone")?.ObservedAt ?? 0 : section?.ObservedAt ?? 0;
        if(observed<0 || observed>now+300) observed=0;
        var owned=data?["owned"] is JsonValue flag && flag.TryGetValue<bool>(out var exists) ? exists : (bool?)null;
        var ready=long.TryParse(data?["readyAt"]?.ToString(),out var end) && end>=0 && (end==0 || end<=observed+604800) ? end : (long?)null;
        var known=data?["cooldownKnown"]?.ToString()=="true" && ready is not null;
        return new(name,Positive("bindMapId"),owned,Positive("itemId"),observed,now,ready,
            known ? Math.Max(0,ready!.Value-now) : null,!known ? "unknown" : now-observed is >=0 and <=120 ? "observed"
                : PriorityScheduling.IsUnloadedSnapshot(state) ? "retained" : "stale");
    }

    internal static List<FlightObservation> MapFlights(ObservedSection? observation)
    {
        var flights=new List<FlightObservation>();
        if (observation is { Status: "available" or "partial", Data: { } map } observed
            && map["layers"] is JsonObject layers && layers["flights"]?.ToString() == "available"
            && map["mapId"] is JsonValue mapValue && mapValue.TryGetValue<int>(out var mapId) && mapId > 0
            && map["points"] is JsonArray points)
        {
            foreach (var entry in points.Take(5000))
            {
                if (flights.Count == TravelEvidence.FlightLimit) break;
                if (entry is not JsonObject point) continue;
                if (point?["category"]?.ToString() != "Flight" || point["mapId"]?.ToString() != mapId.ToString()
                    || point["name"] is not JsonValue nameValue || !nameValue.TryGetValue<string>(out var name)
                    || string.IsNullOrWhiteSpace(name) || name.Length > 300
                    || point["id"] is not JsonValue idValue || !idValue.TryGetValue<string>(out var id)
                    || !id.StartsWith("flight:", StringComparison.Ordinal) || id.Length > 80) continue;
                bool? undiscovered = point["flightUndiscovered"] is JsonValue flag && flag.TryGetValue<bool>(out var value) && value ? true : null;
                flights.Add(new(id, name, mapId, undiscovered, observed.ObservedAt,"MapHint"){Faction=FlightObservation.KnownFaction(point["faction"])});
            }
        }
        return flights;
    }

    private static long? ObservedMoney(ObservedSection? section) => section?.Status is "available" or "partial"
        ? Money(section.Data?["moneyCopper"]) : null;

    private static long? Money(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<long>(out var wide) && wide >= 0) return wide;
        return value.TryGetValue<int>(out var narrow) && narrow >= 0 ? narrow : null;
    }

    public static bool NeedsReassessment(CharacterState state)
    {
        if (state.AssessedSections.Count == 0) return false;
        var previousMoney = ObservedMoney(state.AssessedSections.GetValueOrDefault("character"));
        var currentMoney = ObservedMoney(state.Sections.GetValueOrDefault("character"));
        var fundsReducedOrUnknown = previousMoney is { } previous && (currentMoney is null || currentMoney < previous);
        // XP, timestamps, zone/map handoffs and coordinates cannot invalidate a journey on every sample.
        // Extra funds do not make an already affordable journey unaffordable.
        return fundsReducedOrUnknown || Changed("character", ["level", "faction", "classToken"])
            || Changed("zone", ["hearthstone"]);

        bool Changed(string name, string[] fields)
        {
            var before = state.AssessedSections.GetValueOrDefault(name);
            var after = state.Sections.GetValueOrDefault(name);
            return before?.Status != after?.Status || fields.Any(field =>
                !JsonNode.DeepEquals(before?.Data?[field], after?.Data?[field]));
        }
    }

}
