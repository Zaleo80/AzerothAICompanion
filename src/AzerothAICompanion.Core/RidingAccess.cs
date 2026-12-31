using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Observed capabilities on the active mount, scoped to this departure only.
internal sealed record RidingAccess(int MapId, double GroundSpeed, double AirSpeed, int SkyridingMount, double SwimSpeed=0)
{
    internal string SwimToken => FormattableString.Invariant($"mounted-swim:{MapId}:{SwimSpeed:R}");
    internal string GroundToken => FormattableString.Invariant($"ground-mount:{MapId}:{GroundSpeed:R}");
    internal string FlightToken => FormattableString.Invariant($"personal-flight:{MapId}:{SkyridingMount}:{AirSpeed:R}");

    internal static RidingAccess? Current(CharacterState state, long now)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not {} key || PriorityScheduling.IsUnloadedSnapshot(state)
            || state.Sections.GetValueOrDefault("travel") is not {Status:"available" or "partial", Data:{} data} section
            || data["clientKey"]?.ToString()!=key || now-section.ObservedAt is <0 or >120
            || data["riding"] is not JsonObject row
            || !long.TryParse(row["observedAt"]?.ToString(),out var at) || now-at is <0 or >120
            || !int.TryParse(row["mapId"]?.ToString(),out var map) || map<=0
            || !Yes(row["outdoors"]) || !Yes(row["mounted"])
            || data["transport"] is not JsonObject transport || !No(transport["onTaxi"]) || !No(transport["inVehicle"]))
            return null;
        if (Yes(row["swimming"]))
            return Speed(row["swimSpeed"],100,0) is >0 and var swim ? new(map,0,0,0,swim) : null;
        double ground=Yes(row["onDryLand"]) ? Speed(row["runSpeed"],21) : 0;
        if (key==RetailAtlas.Client && row["flight"] is JsonObject flight)
        {
            if (Yes(flight["advanced"]) && Yes(flight["unlocked"]) && Yes(flight["canGlide"])
                && Yes(flight["usable"]) && Yes(flight["active"])
                && int.TryParse(flight["mountId"]?.ToString(),out var mount) && mount>0)
                return new(map,ground,20,mount);
            if (Yes(flight["steady"]) && Yes(flight["airborne"]) && No(flight["gliding"])
                && Speed(flight["flightSpeed"],100) is >0 and var air)
                return new(map,0,air,0);
        }
        return ground>0 ? new(map,ground,0,0) : null;
    }

    private static double Speed(JsonNode? n,double limit,double minimum=7)
    {
        if (n is not JsonValue v) return 0;
        if (!v.TryGetValue<double>(out var d))
        {
            if (!v.TryGetValue<int>(out var i)) return 0;
            d=i;
        }
        return d>minimum && d<=limit ? d : 0;
    }
    private static bool Yes(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static bool No(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && !b;
}
