using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Group the wire review by player-facing domain. Independent work retains its own key,
// contribution scores, evidence and exclusion scope through the existing validators.
internal static class GameplayAssessment
{
    internal const int Version = 2;

    internal static bool Matches(string key, string? elementId, string? activityId)
    {
        if (elementId is null) return activityId is null;
        return GameplayCatalog.Elements.Any(e => e.Id == elementId && e.ReviewKey == key)
            && (activityId is null || GameplayCatalog.Activities.Any(a => a.Id == activityId && a.ElementId == elementId));
    }

    internal static int? Interest(CharacterState state, long now, StrategicOpportunity opportunity) =>
        opportunity.ElementId is { } id && GameplayCatalog.Elements.FirstOrDefault(e => e.Id == id) is { } element
            ? GameplayInterests.Fit(state, now, element.DomainId, id, opportunity.ActivityId)
            : GameplayInterests.LegacyFit(state, now, opportunity.Domain);

    private static JsonObject Object(JsonObject fields) => new()
    {
        ["type"] = "object", ["additionalProperties"] = false, ["properties"] = fields,
        ["required"] = JsonSerializer.SerializeToNode(fields.Select(p => p.Key))
    };

    internal static void Bind(JsonObject schema, CharacterState state, long now, JsonObject payload)
    {
        var fields = schema["properties"]!;
        var review = fields["sessionReview"]!;
        var rows = review["properties"]!.AsObject();
        var groups = new JsonObject
        {
            ["version"] = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray(Version) }
        };
        var profile = GameplayProgression.Planning(state);
        // Bind to the actual compact projection. A manual reassessment removes retained work.
        var leads = payload["strategicContext"]?["gameplayCandidates"]?["entries"] as JsonArray ?? [];
        var relevant = GameplayInterests.Current(state, now).Select(i => i.ElementId)
            .Concat(leads.OfType<JsonObject>().Select(e => e["elementId"]?.ToString() ?? ""))
            .ToHashSet(StringComparer.Ordinal);
        var client = SqliteKnowledgeStore.ClientKey(state);
        GameplayEvidence.Project(state, now, payload, relevant);
        BindWork(schema, client, now);

        // Keep gear-first ordering when a carried-item question requires it.
        foreach (var group in rows.GroupBy(pair => pair.Key is "Inventory" or "Maintenance" ? "support" :
                     GameplayCatalog.DomainFor(pair.Key) ?? throw new ProtocolException("Unknown gameplay review key.")))
        {
            var members = new JsonObject();
            foreach (var row in group) members[row.Key] = row.Value!.DeepClone();
            var elements = new JsonObject();
            foreach (var element in GameplayCatalog.Elements.Where(e => members.ContainsKey(e.ReviewKey) &&
                         relevant.Contains(e.Id) && e.Id != e.ReviewKey && !AdviceCoverage.Excluded(profile, e.ReviewKey)))
            {
                var availability = GameplayCatalog.Availability(client, element.Id, now);
                elements[element.Id] = GameplayCoverage.Restricted(client, element.Id, now)
                    ? new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(availability) }
                    : new JsonObject { ["$ref"] = "#/$defs/elementDecision" };
            }
            if (elements.Count > 0) members["elements"] = Object(elements);
            groups[group.Key] = Object(members);
            groups[group.Key]!["description"] = group.Key == "support" ? "Independent support work and costs." :
                GameplayCatalog.Domains.Single(d => d.Id == group.Key).Name;
        }
        schema["$defs"]!["elementDecision"] = new JsonObject
        {
            ["type"] = "string", ["enum"] = JsonSerializer.SerializeToNode(ElementDecisions),
            ["description"] = "Review this specific lead separately. Record the decisive evidence in the corresponding review. A lead never establishes access."
        };
        var grouped = Object(groups);
        grouped["description"] = review["description"]!.ToString() + "\n" + """
            Use the inner review keys for opportunity domains, pairs and choices. Review each
            distinct activity even within one domain. PvE covers other PvE work beyond Dungeons,
            Raids and Outdoor. Inventory and Maintenance are support work. Treat gameplayCandidates
            as leads only. Look beyond them when useful. Verify edition, access, requirements,
            time windows and sources. Planned features cannot be selected. Keep private gaps
            unknown, separate useful preparation from blocked actions, and count each reward once.
            For work and session choices select the most specific gameplay entry matching
            the action. Reuse its workId and gameplay entry for the same work. Never select unavailable or onHold work
            under a broader key. Preserve its intent. Use Research and gameplayCheck for
            researchElements. Verify the specific content ID, phase, access and any active
            regional window. Public leads are lookup hints only. Signals apply only to the
            stated target and time. Keep manual milestones, account credit and personal
            observations separate. Never infer goals or permission from play. More probe
            details are in observations, category Gameplay. Link player-defined work to
            explicit goals or scoped intent. CommunityEvents requires a linked player
            objective with a current start and end. Keep unconfirmed plans in review.
            """;
        fields["sessionReview"] = grouped;
    }

    // One catalog selection determines all three identities. Share its enum between
    // selected, supporting and alternative work. No extra inference or fuzzy matching.
    private static void BindWork(JsonObject schema, string? client, long now)
    {
        var choices = new JsonArray();
        foreach (var element in GameplayCatalog.Elements)
        {
            if (GameplayCoverage.Restricted(client, element.Id, now)) continue;
            foreach (var action in GameplayCatalog.Activities.Where(a => a.ElementId == element.Id))
                choices.Add($"{element.Id}/{action.Id}");
            choices.Add(element.Id);
        }
        schema["$defs"]!["gameplayWork"] = new JsonObject
        {
            ["type"] = "string", ["enum"] = choices,
            ["description"] = "Choose Element/Activity for the actual work. Use the bare element only if no listed activity fits. The catalog supplies the corresponding review key. A listed action still requires evidence and eligibility."
        };
        Replace(schema["$defs"]!["selected"]!);
        Replace(schema["properties"]!["strategy"]!["properties"]!["opportunities"]!["items"]!);
        Replace(schema["properties"]!["sessionChoices"]!["anyOf"]![0]!["items"]!);

        static void Replace(JsonNode item)
        {
            var fields = item["properties"]!.AsObject();
            var index = fields.IndexOf("domain");
            fields.Remove("domain");
            fields.Remove("elementId");
            fields.Remove("activityId");
            fields.Insert(index, "gameplay", new JsonObject { ["$ref"] = "#/$defs/gameplayWork" });
            item["required"] = JsonSerializer.SerializeToNode(fields.Select(p => p.Key));
        }
    }

    private static void UnpackWork(JsonObject answer, JsonObject schema)
    {
        if (schema["$defs"]?["gameplayWork"]?["enum"] is not JsonArray allowed) return;
        var choices = allowed.Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        void Expand(JsonNode? node, string path)
        {
            // Previously captured responses have separate fields and retain their original validation.
            if (node is not JsonObject row || !row.Remove("gameplay", out var value)) return;
            if (value is not JsonValue id || !id.TryGetValue<string>(out var name) || !choices.Contains(name)
                || row.ContainsKey("domain") || row.ContainsKey("elementId") || row.ContainsKey("activityId"))
                throw new ProtocolException($"Invalid or conflicting {path}.gameplay.");
            var ids = name.Split('/');
            var element = GameplayCatalog.Elements.Single(e => e.Id == ids[0]);
            row["domain"] = element.ReviewKey;
            row["elementId"] = element.Id;
            row["activityId"] = ids.Length == 2 ? ids[1] : null;
        }
        if (answer["sessionChoices"] is JsonArray menu)
            for (var i = 0; i < menu.Count; i++)
                Expand(menu[i], $"sessionChoices[{i}]");
        if (answer["strategy"]?["opportunities"] is JsonArray alternatives)
            for (var i = 0; i < alternatives.Count; i++)
                Expand(alternatives[i], $"strategy.opportunities[{i}]");
        if (answer["itinerary"] is not JsonArray steps) return;
        for (var i = 0; i < steps.Count; i++)
        {
            if (steps[i] is not JsonObject step) continue;
            Expand(step["selectedOpportunity"], $"itinerary[{i}].selectedOpportunity");
            if (step["supportingOpportunities"] is JsonArray support)
                for (var j = 0; j < support.Count; j++)
                    Expand(support[j], $"itinerary[{i}].supportingOpportunities[{j}]");
        }
    }

    private static readonly string[] ElementDecisions = ["Ready", "Preparation", "Covered", "Tradeoff",
        "Irrelevant", "MissingObservation", "PublicGap", "Inconclusive", "Excluded", "Unavailable", "Planned", "OnHold"];

    internal static void Unpack(JsonObject answer, JsonObject schema)
    {
        UnpackWork(answer, schema);
        if (answer["sessionReview"] is not JsonObject input) return;
        // Flat historical responses still pass through the original review and accounting checks.
        if (!input.ContainsKey("version") && input.All(p => p.Value is null or JsonArray)) return;
        if (input["version"] is not JsonValue v || !v.TryGetValue<int>(out var version) || version != Version)
            throw new ProtocolException("Unknown gameplay review version.");
        var expected = schema["properties"]!["sessionReview"]!["properties"]!.AsObject();
        RequireKeys(input, expected);
        var flat = new JsonObject();
        foreach (var (group, definition) in expected)
        {
            if (group == "version") continue;
            var rows = input[group] as JsonObject ?? throw new ProtocolException("Missing gameplay group.");
            var keys = definition!["properties"]!.AsObject();
            RequireKeys(rows, keys);
            foreach (var (key, value) in rows)
            {
                if (key == "elements")
                {
                    if (value is not JsonObject elements) throw new ProtocolException("Missing element review.");
                    RequireKeys(elements, keys[key]!["properties"]!.AsObject());
                    foreach (var (id, decision) in elements)
                        if (!ElementDecisions.Contains(decision?.ToString()) ||
                            keys[key]!["properties"]![id]!["enum"] is JsonArray fixedValue &&
                            fixedValue[0]!.ToString() != decision?.ToString())
                            throw new ProtocolException("Unknown or incompatible gameplay element decision.");
                    continue;
                }
                if (value is JsonObject row && row["decision"] is JsonValue choice &&
                    schema["$defs"]!["domainReview"]!["properties"]!["decision"]!["enum"]!.AsArray()
                        .Any(d => d!.ToString() == choice.ToString()) && keys[key]!["anyOf"] is not null)
                    flat.Add(key, row.DeepClone());
                else if (value is JsonValue excluded && excluded.ToString() == "Excluded") flat.Add(key, "Excluded");
                else throw new ProtocolException("Missing gameplay decision or invalid exclusion.");
            }
        }
        answer["sessionReview"] = flat;
    }

    private static void RequireKeys(JsonObject actual, JsonObject expected)
    {
        if (actual.Count != expected.Count || !expected.All(p => actual.ContainsKey(p.Key)))
            throw new ProtocolException("Incomplete captured gameplay review.");
    }
}
