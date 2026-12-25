using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal sealed record SetupRole(string Role, string SourceQuote)
{
    internal static JsonObject Schema()
    {
        JsonObject Preference(string context) => new()
        {
            ["type"] = "object",
            ["description"] = $"Infer the preferred {context} role only when clear from the player's description. " +
                "Quote the supporting words verbatim. Do not assume a role from class, the other play mode, " +
                "or suggested goals. If unclear or conflicting, use Unspecified with an empty quote.",
            ["properties"] = new JsonObject
            {
                ["role"] = new JsonObject { ["type"] = "string", ["enum"] = JsonSerializer.SerializeToNode(CharacterPreferences.Roles) },
                ["sourceQuote"] = new JsonObject { ["type"] = "string", ["maxLength"] = 1000 }
            },
            ["required"] = new JsonArray("role", "sourceQuote"),
            ["additionalProperties"] = false
        };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["text"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 1000,
                    ["description"] = "Briefly summarize the goals staged with strategy_propose_goals in this draft." },
                ["soloRole"] = Preference("solo"),
                ["groupRole"] = Preference("group")
            },
            ["required"] = new JsonArray("text", "soloRole", "groupRole"),
            ["additionalProperties"] = false
        };
    }

    internal string Resolve(string current, string? description) =>
        current == "Unspecified" && CharacterPreferences.Roles.Contains(Role)
        && !string.IsNullOrWhiteSpace(SourceQuote) && SourceQuote.Length <= 1000
        && description?.Contains(SourceQuote, StringComparison.Ordinal) == true ? Role : current;
}
