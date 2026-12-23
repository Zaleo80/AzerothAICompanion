using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Compares facts without treating quest-log display order as gameplay.</summary>
public static class ObservationComparison
{
    public static bool AdviceQuestsEquivalent(ObservedSection? before,ObservedSection? after)
    {
        ObservedSection? WithoutSpace(ObservedSection? section)
        {
            if(section?.Data is not {} data)return section;
            var copy=(JsonObject)data.DeepClone();copy.Remove("logSpace");
            return section with {Data=copy};
        }
        return Equivalent("quests",WithoutSpace(before),WithoutSpace(after));
    }

    // Partial counters are local progress, not an advice trigger. Identity and readiness still
    // require the assessment boundary; completed/reopened objective events are gated separately.
    public static bool NavigationQuestsEquivalent(ObservedSection? before, ObservedSection? after)
    {
        JsonObject? Material(JsonObject? data)
        {
            if (data is null) return null;
            var copy = (JsonObject)data.DeepClone();
            copy.Remove("logSpace"); // Capacity bookkeeping alone does not invalidate the accepted journey.
            if (copy["active"] is JsonArray active)
                foreach (var quest in active.OfType<JsonObject>()) quest.Remove("objectives");
            return copy;
        }
        return before?.Status == after?.Status && JsonNode.DeepEquals(
            Canonical("quests", Material(before?.Data)), Canonical("quests", Material(after?.Data)));
    }

    public static bool Equivalent(string section, ObservedSection? before, ObservedSection? after) =>
        before?.Status == after?.Status && JsonNode.DeepEquals(Canonical(section, before?.Data), Canonical(section, after?.Data));

    private static JsonNode? Canonical(string section, JsonObject? data)
    {
        if (data is null || section is not ("quests" or "completedQuests")) return data;
        var copy = (JsonObject)data.DeepClone();
        if (section == "quests" && copy["active"] is JsonArray active)
        {
            var rows = active.Select(row => (Row: row, Id: row is JsonObject quest ? Id(quest["id"]) : null)).ToList();
            if (rows.All(row => row.Id is > 0) && rows.Select(row => row.Id).Distinct().Count() == rows.Count)
                copy["active"] = new JsonArray(rows.OrderBy(row => row.Id).Select(row => row.Row?.DeepClone()).ToArray());
        }
        if (section == "completedQuests" && copy["historicalCompletedIds"] is JsonArray completed)
        {
            var ids = completed.Select(Id).ToList();
            if (ids.All(id => id is > 0) && ids.Distinct().Count() == ids.Count)
                copy["historicalCompletedIds"] = new JsonArray(ids.Order().Select(id => (JsonNode?)JsonValue.Create(id!.Value)).ToArray());
        }
        return copy;
    }

    private static int? Id(JsonNode? value) => value is JsonValue number && number.TryGetValue<int>(out var id) ? id : null;
}
