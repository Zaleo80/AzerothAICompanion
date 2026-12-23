using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Chat can annotate the map and request an independent journey, never a replacement progression plan.</summary>
public static class ChatFormat
{

    internal static JsonObject Schema(bool pathfinding = true)
    {
        var original = AdviceFormat.Schema(false)["properties"]!.AsObject();
        string[] fields = ["text", "sources", "replaceMapPins", "mapPins"];
        var properties = new JsonObject();
        foreach (var field in fields) properties[field] = original[field]!.DeepClone();
        properties["stepEdits"] = RequestedSteps.Schema(); fields = [.. fields, "stepEdits"];
        properties["memory"] = PlayerMemory.Schema(); fields = [.. fields, "memory"];
        if (pathfinding) { properties["chatRoute"] = ChatJourneys.Schema(); fields = [.. fields, "chatRoute"]; }
        return new() { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = properties,
            ["required"] = JsonSerializer.SerializeToNode(fields, Protocol.Json) };
    }

    internal static string Parse(JsonNode? answer) => answer?["text"] is JsonValue value
        && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) && text.Length <= 24000
        ? text : throw new ProtocolException("The provider returned no valid Chat reply.");
}
