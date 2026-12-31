using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class AdviceMaps
{
    private static string Label(AdvisorMap map) => $"{map.Name} [{map.Id}]";

    internal static void Bind(JsonObject schema, IReadOnlyList<AdvisorMap>? maps)
    {
        if (maps is not { Count: > 0 } ||
            schema["properties"]?["mapPins"]?["items"]?["properties"] is not JsonObject fields) return;
        // Keep large catalogues in the request-owned maps lookup.
        var field = new JsonObject { ["type"] = "string",
            ["description"] = "Exact destination map Name [id] from maps. Coordinates must use its frame. Never substitute the origin." };
        if (maps.Count <= 180 && maps.Sum(m => m.Name.Length + 14) <= 6000)
            field["enum"] = new JsonArray(maps.Select(m => (JsonNode?)JsonValue.Create(Label(m))).DistinctBy(n => n!.ToString()).ToArray());
        fields["mapId"] = field;
    }

    internal static void Resolve(JsonObject answer, IReadOnlyList<AdvisorMap>? maps)
    {
        if (maps is not { Count: > 0 } || answer["mapPins"] is not JsonArray pins) return;
        foreach (var pin in pins.OfType<JsonObject>())
        {
            var reference = pin["mapId"]?.ToString();
            var map = maps.FirstOrDefault(m => Label(m) == reference);
            if (map is null || Conflicts(maps, map.Id, pin["name"]?.ToString() ?? ""))
                throw new ProtocolException("Destination map does not match the edition catalogue.");
            pin["mapId"] = map.Id;
        }
    }

    // Reject a conflicting explicit zone prefix on historical markers. Never
    // relabel coordinates: their original coordinate frame cannot be inferred.
    internal static bool Conflicts(IReadOnlyList<AdvisorMap>? maps, int id, string name)
    {
        if (maps is null || id >= 1_000_000_000) return false;
        var matches = maps.Where(m => m.Name.Length > 0 &&
            (name.Equals(m.Name, StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith(m.Name + " ", StringComparison.OrdinalIgnoreCase))).ToArray();
        return matches.Length > 0 && !matches.Any(m => m.Id == id && m.Name.Length == matches.Max(x => x.Name.Length));
    }
}
