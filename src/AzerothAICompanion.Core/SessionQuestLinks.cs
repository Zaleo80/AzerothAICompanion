using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// The model selects quest membership once, on an actual itinerary action.
// Expand to the existing validated plan format before any review or persistence.
internal static class SessionQuestLinks
{
    internal static void Bind(JsonObject schema)
    {
        if (schema["$defs"]?["quests"] is not JsonObject quest ||
            schema["properties"]?["itinerary"]?["items"] is not JsonObject action ||
            schema["properties"]?["journeyReview"]?["properties"]?["quests"]?["properties"]
                is not JsonObject { Count: > 0 } active) return;
        static void Remove(JsonObject owner, string key)
        {
            owner["properties"]!.AsObject().Remove(key);
            var required = owner["required"]!.AsArray();
            required.Remove(required.Single(item => item!.ToString() == key));
        }
        Remove(quest, "adviceSteps");
        Remove(quest, "role");
        foreach (var name in new[] { "planQuestIds", "opportunisticQuestIds" })
        {
            var ids = schema["properties"]![name]!.DeepClone();
            ids["items"]!["enum"] = new JsonArray(active.Select(pair =>
                (JsonNode?)JsonValue.Create(int.Parse(pair.Key, System.Globalization.CultureInfo.InvariantCulture))).ToArray());
            ids["description"] = name == "planQuestIds"
                ? "Active quest IDs directly advanced by this action. Include its active quest requirements. Empty for unrelated actions."
                : "Only active quest IDs with a concrete optional activity in this step's opportunities. Otherwise [].";
            action["properties"]![name] = ids;
            action["required"]!.AsArray().Add(name);
            Remove(schema, name);
        }
        quest["description"] = "Review every quest independently. Unselected quests are deferred unless explicitly in abandonQuestIds.";
    }

    internal static void Expand(JsonObject answer)
    {
        if (answer["itinerary"] is not JsonArray actions || answer["journeyReview"]?["quests"] is not JsonObject quests ||
            !actions.OfType<JsonObject>().Any(a => a.ContainsKey("planQuestIds") || a.ContainsKey("opportunisticQuestIds"))
            && (actions.Count > 0 || quests.Any(q => q.Value is JsonObject row && row.ContainsKey("role")))) return;
        if (answer.ContainsKey("planQuestIds") || answer.ContainsKey("opportunisticQuestIds") ||
            answer["abandonQuestIds"] is not JsonArray abandoned)
            throw new ProtocolException("Conflicting quest selections.");
        var selected = new Dictionary<string, (string Role, List<int> Steps)>();
        foreach (var id in abandoned)
            if (id is not null) selected[id.ToString()] = ("Abandon", []);
        foreach (var (key, role) in new[] { ("planQuestIds", "Primary"), ("opportunisticQuestIds", "Opportunity") })
        {
            var ids = new JsonArray();
            foreach (var action in actions.OfType<JsonObject>())
            {
                if (!action.Remove(key, out var links) || links is not JsonArray list ||
                    action["number"] is not JsonValue value || !value.TryGetValue<int>(out var number))
                    throw new ProtocolException("Missing action quest links.");
                foreach (var id in list)
                {
                    if (id is not JsonValue item || !item.TryGetValue<int>(out var questId) || !quests.ContainsKey(item.ToString()))
                        throw new ProtocolException("Unknown action quest.");
                    if (!selected.TryGetValue(item.ToString(), out var link))
                    {
                        link = (role, []);
                        selected.Add(item.ToString(), link);
                        ids.Add(questId);
                    }
                    if (link.Role != role || link.Steps.Contains(number))
                        throw new ProtocolException("Conflicting action quest roles.");
                    link.Steps.Add(number);
                }
            }
            answer[key] = ids;
        }
        foreach (var (id, value) in quests)
        {
            if (value is not JsonObject row || row.ContainsKey("role") || row.ContainsKey("adviceSteps"))
                throw new ProtocolException("Conflicting journey decision.");
            var link = selected.TryGetValue(id, out var decision) ? decision : (Role: "Deferred", Steps: new List<int>());
            row["role"] = link.Role;
            row["adviceSteps"] = new JsonArray(link.Steps.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
        }
    }
}
