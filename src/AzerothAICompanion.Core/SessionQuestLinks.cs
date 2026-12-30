using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Project one decision per captured quest into the existing validated plan format.
internal static class SessionQuestLinks
{
    internal static void Bind(JsonObject schema)
    {
        if (schema["$defs"]?["quests"] is not JsonObject quest) return;
        var fields = schema["properties"]!.AsObject();
        var required = schema["required"]!.AsArray();
        foreach (var name in new[] { "planQuestIds", "opportunisticQuestIds", "abandonQuestIds" })
        {
            fields.Remove(name);
            required.Remove(required.Single(item => item!.ToString() == name));
        }
        quest["description"] = "Assign one role for the emitted itinerary. Primary requires a selected step for that quest phase. Opportunity requires a selected step with the quest as accounted supporting work or an inline opportunity. A quest you considered but did not include is Deferred, even with Shared or Separate timing. Use no steps for Deferred or Abandon. Windows derives quest selections from these links.";
    }

    internal static void ProjectSelections(JsonObject answer, ICollection<string>? restored = null,
        AdviceCoverage.GroupInstanceLead? groupCheckpoint = null, IReadOnlySet<int>? observedGroupQuests = null,
        IReadOnlyList<AdviceCoverage.GroupInstanceLead>? groupLeads = null)
    {
        if (answer["journeyReview"]?["quests"] is not JsonObject quests ||
            !quests.All(pair => pair.Value is JsonObject row && row.ContainsKey("role")) ||
            new[] { "planQuestIds", "opportunisticQuestIds", "abandonQuestIds" }.Any(answer.ContainsKey)) return;

        var selections = new Dictionary<string, JsonArray>(StringComparer.Ordinal)
        {
            ["Primary"] = [], ["Opportunity"] = [], ["Abandon"] = [], ["Deferred"] = []
        };
        var actions = answer["itinerary"] as JsonArray;
        foreach (var (key, node) in quests)
        {
            if (!int.TryParse(key, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0 ||
                node is not JsonObject decision || decision["role"] is not JsonValue value || !value.TryGetValue<string>(out var role) ||
                !selections.TryGetValue(role, out var selected))
                throw new ProtocolException("Invalid quest decision in the captured journey review.");
            if (role is "Primary" or "Opportunity" && decision["adviceSteps"] is JsonArray steps &&
                actions is not null && CanDefer(id, role, decision["timing"]?.ToString(), steps, actions,
                    groupCheckpoint?.QuestIds.Contains(id) == true || observedGroupQuests?.Contains(id) == true ||
                    groupLeads?.Any(lead => lead.QuestIds.Contains(id)) == true))
            {
                // Keep the comparative review without selecting quest work for a
                // deferred option or a step that only prepares a named group.
                decision["role"] = "Deferred";
                steps.Clear();
                restored?.Add($"journeyReview.quests[{id}].role");
                continue;
            }
            selected.Add(id);
        }
        answer["planQuestIds"] = selections["Primary"];
        answer["opportunisticQuestIds"] = selections["Opportunity"];
        answer["abandonQuestIds"] = selections["Abandon"];
    }

    internal static bool DeferOmittedFollowUp(JsonObject answer, ICollection<string> restored)
    {
        if (answer["itinerary"] is not JsonArray actions || AssessmentContract.NextUnissuedStep(actions) is not int omitted
            || answer["journeyReview"] is not JsonObject review || review["quests"] is not JsonObject quests
            || quests.Any(pair => pair.Value is not JsonObject) || review["horizon"] is not JsonArray horizon)
            return false;
        var entries = actions.OfType<JsonObject>().ToArray();
        bool RefersToOmitted(JsonNode? node) => node is JsonArray steps && steps.Any(step =>
            step is JsonValue value && value.TryGetValue<int>(out var number) && number == omitted);
        bool OnlyOmitted(JsonNode? node) => node is JsonArray { Count: 1 } && RefersToOmitted(node);

        var linkedQuests = quests.Where(pair => RefersToOmitted(pair.Value?["adviceSteps"])).ToArray();
        var stages = horizon.OfType<JsonObject>().Where(stage => RefersToOmitted(stage["adviceSteps"])).ToArray();
        if (linkedQuests.Length == 0 || stages.Length != 1
            || stages[0]["disposition"]?.ToString() != "Included" || !OnlyOmitted(stages[0]["adviceSteps"])
            || linkedQuests.Any(pair => pair.Value is not JsonObject quest || quest["role"]?.ToString() != "Opportunity"
                || quest["timing"]?.ToString() is not ("Separate" or "Tradeoff") || !OnlyOmitted(quest["adviceSteps"])
                || !int.TryParse(pair.Key, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0 || HasQuestWork(entries, id)))
            return false;

        foreach (var (key, node) in linkedQuests)
        {
            var quest = node!.AsObject();
            quest["role"] = "Deferred";
            quest["adviceSteps"] = new JsonArray();
            restored.Add($"journeyReview.quests[{key}].role");
        }
        stages[0]["disposition"] = "Deferred";
        stages[0]["adviceSteps"] = new JsonArray();
        restored.Add("journeyReview.horizon");
        return true;
    }

    private static bool CanDefer(int id, string role, string? timing, JsonArray steps, JsonArray actions,
        bool knownGroupQuest)
    {
        // A request-scoped group lead can classify a future quest reference in recruitment.
        // It cannot establish instance access, completion or a destination.
        var groupReference = role == "Opportunity" && knownGroupQuest &&
            (timing == "Shared" || timing == "Separate" && steps.Count > 0);
        // Shared timing describes when work would fit. A primary review with no issued
        // step is still only a considered option unless an action accounts for its work.
        var unresolved = steps.Count == 0 && (timing is "MissingObservation" or "PublicGap" or "Inconclusive" ||
            role == "Primary" && timing == "Shared");
        if (!groupReference && !unresolved && timing is not ("Separate" or "Tradeoff")) return false;
        var entries = actions.OfType<JsonObject>().ToArray();
        if (HasQuestWork(entries, id)) return false;
        if (groupReference) return IsGroupPreparation(steps, entries);
        if (steps.Count == 0) return true;

        // A trade-off attached to an unrelated step contributes no inline work.
        // Preserve invalid step references and any possible inline binding for validation.
        if (role != "Opportunity" || timing != "Tradeoff") return false;
        var unrelated = entries.Where(action => action["opportunities"] is JsonArray { Count: 0 })
            .Select(action => action["number"]).ToArray();
        var seen = new HashSet<int>();
        return steps.All(step => step is JsonValue value && value.TryGetValue<int>(out var number) &&
            number > 0 && seen.Add(number) && unrelated.Any(actionNumber => JsonNode.DeepEquals(step, actionNumber)));
    }

    private static bool HasQuestWork(JsonObject[] entries, int id)
    {
        bool ContainsQuest(JsonNode? list) => list is JsonArray rows && rows.OfType<JsonObject>()
            .Any(row => row["questId"] is JsonValue value && value.TryGetValue<int>(out var questId) && questId == id);
        return entries.Any(action => ContainsQuest(action["requirements"]) || ContainsQuest(action["opportunities"]) ||
            ContainsQuest((action["selectedOpportunity"] as JsonObject)?["successCriteria"]) ||
            action["supportingOpportunities"] is JsonArray members &&
            members.OfType<JsonObject>().Any(member => ContainsQuest(member["successCriteria"])));
    }

    private static bool IsGroupPreparation(JsonArray steps, JsonObject[] actions)
    {
        if (steps.Count != 1 || steps[0] is not JsonValue step || !step.TryGetValue<int>(out var number) || number <= 0)
            return false;
        // Naming quests in a manual group preparation action does not select their work.
        // Never reinterpret a physical stop or an action with accounted game work.
        var linked = actions.Where(action => JsonNode.DeepEquals(step, action["number"])).Take(2).ToArray();
        return linked is [var preparation] &&
            preparation["manualOnly"] is JsonValue manual && manual.TryGetValue<bool>(out var isManual) && isManual &&
            preparation["requiresDestination"] is JsonValue travel && travel.TryGetValue<bool>(out var needsTravel) && !needsTravel &&
            preparation["requirements"] is JsonArray { Count: 0 } &&
            preparation["destinationKeys"] is JsonArray { Count: 0 } &&
            preparation["opportunities"] is JsonArray { Count: 0 } &&
            preparation["supportingOpportunities"] is JsonArray supporting &&
            IsPreparationMember(preparation["selectedOpportunity"]) && supporting.All(IsSupportingPreparation);
    }

    private static bool IsPreparationMember(JsonNode? node) =>
        node is JsonObject activity && activity["domain"]?.ToString() is "Social" or "Dungeons" &&
        activity["successCriteria"] is JsonArray { Count: 0 } &&
        activity["destinationKeys"] is JsonArray { Count: 0 } &&
        activity["outcomeCriteria"] is null or JsonArray { Count: 0 };

    private static bool IsSupportingPreparation(JsonNode? node) => IsPreparationMember(node) ||
        node is JsonObject activity && activity["domain"]?.ToString() == "Gear" &&
        activity["successCriteria"] is JsonArray { Count: 0 } && activity["destinationKeys"] is JsonArray { Count: 0 } &&
        (activity["outcomeCriteria"] is null || activity["outcomeCriteria"] is JsonArray criteria &&
            criteria.All(criterion => criterion is JsonObject outcome && outcome["kind"]?.ToString() == "Equipment"));

    internal static void Expand(JsonObject answer)
    {
        if (answer["itinerary"] is not JsonArray actions || answer["journeyReview"]?["quests"] is not JsonObject quests ||
            !actions.OfType<JsonObject>().Any(a => a.ContainsKey("planQuestIds") || a.ContainsKey("opportunisticQuestIds"))
            && (actions.Count > 0 || !answer.ContainsKey("abandonQuestIds") ||
                quests.Any(q => q.Value is JsonObject row && row.ContainsKey("role")))) return;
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
