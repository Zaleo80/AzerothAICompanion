using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Chat can annotate the map and request an independent journey, never a replacement progression plan.</summary>
public static class ChatFormat
{

    internal static JsonObject Schema(bool pathfinding = true, bool mapSearch = false)
    {
        var original = AdviceFormat.Schema(false)["properties"]!.AsObject();
        string[] fields = mapSearch ? ["sources", "mapPins"] : ["text", "sources", "replaceMapPins", "mapPins"];
        var properties = new JsonObject();
        foreach (var field in fields) properties[field] = original[field]!.DeepClone();
        if (mapSearch)
        {
            properties["locationEvidence"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray("Located", "AmbiguousEntity", "MissingCoordinates", "UnverifiedMap", "IncompatibleBuild", "NoSource")
            };
            fields = [.. fields, "locationEvidence"];
            var item = properties["mapPins"]!["items"]!;
            var pin = item["properties"]!.AsObject();
            // A lookup cannot edit a journey. Citation titles come from the matched source.
            foreach (var key in new[] { "nextStep", "routeDestination", "key", "sourceTitle" })
                pin.Remove(key);
            item["required"] = JsonSerializer.SerializeToNode(pin.Select(pair => pair.Key));
            pin["category"]!["enum"] = JsonSerializer.SerializeToNode(AdviceFormat.SearchCategories);
            pin["geometry"]!["enum"] = new JsonArray("Point", "Area");
            pin["mapId"]!["minimum"] = 1;
            pin["radius"]!["minimum"] = 0;
            pin["radius"]!["maximum"] = .5;
            pin["shapePoints"]!["maxItems"] = 128;
            properties["mapPins"]!["maxItems"] = 100;
        }
        else
        {
            properties["stepEdits"] = RequestedSteps.Schema(); fields = [.. fields, "stepEdits"];
            properties["memory"] = PlayerMemory.Schema(); fields = [.. fields, "memory"];
            if (pathfinding) { properties["chatRoute"] = ChatJourneys.Schema(); fields = [.. fields, "chatRoute"]; }
        }
        return new() { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = properties,
            ["required"] = JsonSerializer.SerializeToNode(fields, Protocol.Json) };
    }

    internal static string LocationResult(JsonObject answer, List<Citation> sources, int valid)
    {
        var rows = answer["mapPins"] as JsonArray;
        if (valid > 0) return valid == rows?.Count ? "Validated" : "Partially validated";
        if (rows is { Count: > 0 })
            return rows.OfType<JsonObject>().Any(row => sources.Any(s => s.Url == row["sourceUrl"]?.ToString()))
                ? "Invalid marker" : "Unmatched citation";
        return answer["locationEvidence"]?.ToString() switch
        {
            "AmbiguousEntity" => "Reported ambiguous entity",
            "MissingCoordinates" => "Reported missing coordinates",
            "UnverifiedMap" => "Reported unverified map",
            "IncompatibleBuild" => "Reported incompatible build",
            "NoSource" => "Reported missing source",
            _ => "No markers returned"
        };
    }

    internal static string Parse(JsonNode? answer) => answer?["text"] is JsonValue value
        && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) && text.Length <= 24000
        ? text : throw new ProtocolException("The provider returned no valid Chat reply.");
}
