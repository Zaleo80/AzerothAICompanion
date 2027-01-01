using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public static class StrategicResponseFormat
{

    public static JsonNode Schema() => TypeSchema(typeof(StrategicResponse));

    internal static void ConstrainPreferences(JsonNode fields, CharacterState? captured = null)
    {
        fields["id"]!["minLength"] = 1;
        fields["reason"]!["minLength"] = 1;
        fields["evidenceIds"]!["minItems"] = 1;
        fields["evidenceIds"]!["maxItems"] = 64;
        fields["evidenceIds"]!["items"]!["maxLength"] = 100;
        var weights = fields["weights"]!;
        weights["description"] = $"Include every non-rejected goal once. Total {GoalPreferences.Total}. Preserve exact locks, relative balance and inactive weights. Propose only with current evidence.";
        // Tool definitions can outlive a snapshot. Bind only the per-turn response to current IDs.
        if (captured is null) return;
        var profile = GoalPreferences.Effective(captured);
        fields["profileVersion"]!["enum"] = new JsonArray(profile.Version);
        var ids = profile.Goals.Where(g => !g.Rejected).Select(g => g.Id).ToArray();
        weights["minItems"] = ids.Length;
        weights["maxItems"] = ids.Length;
        if (ids.Length > 0) weights["items"]!["properties"]!["goalId"]!["enum"] = JsonSerializer.SerializeToNode(ids);
    }

    private static JsonNode TypeSchema(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } nullable)
            return new JsonObject { ["anyOf"] = new JsonArray(TypeSchema(nullable), new JsonObject { ["type"] = "null" }) };
        if (type == typeof(string)) return new JsonObject { ["type"] = "string", ["maxLength"] = 4000 };
        if (type == typeof(bool)) return new JsonObject { ["type"] = "boolean" };
        if (type == typeof(int) || type == typeof(long)) return new JsonObject { ["type"] = "integer" };
        if (type == typeof(double)) return new JsonObject { ["type"] = "number" };
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            return new JsonObject { ["type"] = "array", ["maxItems"] = 128, ["items"] = TypeSchema(type.GetGenericArguments()[0]) };
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            var numeric = type.GetGenericArguments()[0] == typeof(int);
            var key = numeric ? "itemId" : "goalId"; var value = numeric ? "amount" : "weight";
            var keySchema = TypeSchema(type.GetGenericArguments()[0]);
            if (numeric) keySchema["minimum"] = 1;
            else { keySchema["minLength"] = 1; keySchema["maxLength"] = 100; }
            var valueSchema = TypeSchema(type.GetGenericArguments()[1]);
            valueSchema["minimum"] = numeric ? 1 : 0; valueSchema["maximum"] = numeric ? 1_000_000_000 : 10000;
            return new JsonObject { ["type"] = "array", ["maxItems"] = 64, ["items"] = new JsonObject { ["type"] = "object",
                ["additionalProperties"] = false, ["properties"] = new JsonObject { [key] = keySchema,
                    [value] = valueSchema }, ["required"] = new JsonArray(key, value) } };
        }
        var properties = new JsonObject(); var required = new JsonArray();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name); var schema = TypeSchema(property.PropertyType);
            Constrain(type, name, schema);
            if (type == typeof(StrategicOpportunity) && name is "elementId" or "activityId")
                schema = new JsonObject
                {
                    ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 100 },
                        new JsonObject { ["type"] = "null" }),
                    ["description"] = "Use an exact matching catalog ID supplied with the lead or interest. Keep unknown IDs null. An activityId requires its elementId."
                };
            if (type == typeof(StrategicOpportunity) && name == "gameplayCheck")
                schema = new JsonObject
                {
                    ["anyOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }),
                    ["description"] = "Required for gameplayEvidence.researchElements. Use Research provenance. Give the sourced content ID and phase, the private requirement verified, its observation section and exact observedAt, relative field path (level or active/0/id), and matching integer or boolean as text. For events and seasons include regionId and UTC start/end Unix seconds. Otherwise null. Defer work with unknown prerequisites."
                };
            if (property.Name == nameof(StrategicResponse.PreferenceProposal))
                schema = new JsonObject { ["anyOf"] = new JsonArray(schema, new JsonObject { ["type"] = "null" }) };
            properties[name] = schema; required.Add(name);
        }
        var row = new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = properties, ["required"] = required };
        if (type != typeof(ExpectedOutcomeCriterion)) return row;

        JsonObject For(string[] kinds, string? exactTarget = null, string? pattern = null)
        {
            var variant = row.DeepClone().AsObject();
            var fields = variant["properties"]!;
            fields["kind"]!["enum"] = JsonSerializer.SerializeToNode(kinds);
            var target = fields["target"]!;
            if (exactTarget is not null) target["enum"] = new JsonArray(exactTarget);
            if (pattern is not null) target["pattern"] = pattern;
            return variant;
        }

        return new JsonObject
        {
            ["description"] = "Optional observable results only. Omit a criterion when its exact target is unknown.",
            ["anyOf"] = new JsonArray(
                For(ExpectedOutcomeCriterion.NumericTargetKinds, pattern: "^[1-9][0-9]{0,9}$"),
                For(["Bags"], ExpectedOutcomeCriterion.FreeBagSlots),
                For(["Gold"], ExpectedOutcomeCriterion.CarriedGold),
                For(ExpectedOutcomeCriterion.IdentityTargetKinds))
        };
    }

    private static void Constrain(Type owner, string name, JsonNode schema)
    {
        string[]? values = (owner.Name, name) switch
        {
            (nameof(StrategicOpportunity), "domain") => StrategicOpportunities.Domains,
            (nameof(StrategyProvenance), "origin") => ["Observation", "Research", "Model"],
            (nameof(DevelopmentMilestone), "status") => ["Proposed"],
            (nameof(StrategyProposal), "status") => ["Proposed"],
            (nameof(ResourceReservation), "kind") => ["Gold", "Item", "Gear"],
            (nameof(GearRetention), "classification") => ["EquipNow", "KeepSecondaryRole", "KeepUpcomingContent", "TemporaryUpgrade", "SellDisenchant", "NeedsEvaluation"],
            (nameof(StrategicHorizon), "horizon") => ["Immediate", "Session", "Upcoming", "LongTerm"],
            (nameof(StepQuestRequirement), "phase") => ["Pickup", "Objective", "TurnIn"],
            (nameof(DevelopmentRequirement), "kind") => ["Level", "Quest", "Equipment", "Item", "Gold", "Talent", "Recipe", "Flight", "Profession", "Spell"],
            _ => null
        };
        if (values is not null) schema["enum"] = new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        var target = schema["anyOf"]?[0] ?? schema;
        if (owner == typeof(GameplayCheck) && name is "contentId" or "phase" or "requirement" or "section" or "field" or "value")
        {
            target["minLength"] = 1;
            target["maxLength"] = name == "requirement" ? 300 : 100;
        }
        if (name == "contentHash") { target["minLength"] = 64; target["maxLength"] = 64; target["pattern"] = "^[0-9a-fA-F]{64}$"; }
        if (name is "id" or "sourceId" or "goalId" or "objectiveId" or "target" or "parentObjectiveId") target["maxLength"] = 100;
        if (name == "clientKey") target["maxLength"] = 150;
        if (name == "title") target["maxLength"] = owner == typeof(Citation) ? 300 : 200;
        if (name is "description" or "expectedOutcome" or "benefit" or "readiness" or "purpose" or "reason" or "condition") target["maxLength"] = 2000;
        if (name == "role") target["maxLength"] = 200;
        if (name == "confidence") { target["minimum"] = 0; target["maximum"] = 1; }
        if (name == "urgency") { target["minimum"] = 0; target["maximum"] = 3; }
        if (name == "adviceStep") { target["minimum"] = 0; target["maximum"] = 10; }
        if (name == "durationSeconds") { target["minimum"] = 0; target["maximum"] = 604800; }
        if (name == "costCopper") { target["minimum"] = 0; target["maximum"] = 1_000_000_000_000; }
        if (owner == typeof(OpportunityContribution) && name == "value") { target["minimum"] = 0; target["maximum"] = 10000; }
        if (owner == typeof(StrategicOpportunity) && name == "objectiveIds")
            target["description"] = "Persistent objective IDs, not weighted contribution goalIds. For adviceStep > 0, each ID must be the objectiveId of a strategicIntent intention whose strategicReview decision is Advancing and includes this exact adviceStep. Include conditional later steps in that decision too; otherwise omit the unsupported objective link. Never alter goal intent merely to satisfy a link.";
        if (owner == typeof(StrategicOpportunity) && name == "adviceStep")
            target["description"] = "Exact selected itinerary action number, or 0 for an alternative. Every selected action needs opportunity coverage. Selected objectiveIds must agree with the strategicReview decisions for this number.";
        if (owner == typeof(StrategyProvenance) && name == "origin")
            target["description"] = "Use Model for a new action proposal or inference from observations/research. Observation requires an exact supplied section hash. Research requires observed search and citations in this reply's top-level sources, or an unchanged cached fact with its original identity/hash. Reworded actions cannot reuse an old Research source.";
        if (name == "questId") target["minimum"] = 1;
        if (owner == typeof(StrategyProvenance) && name == "observedAt") target["minimum"] = 1;
        if (owner == typeof(StrategyProvenance) && name == "expiresAt") target["minimum"] = 0;
        if (name is "id" or "sourceId" or "goalId" or "title" or "description" or "expectedOutcome" or "benefit" or "purpose" or "reason") target["minLength"] = 1;
        if (name is "amount" or "minimum") { target["minimum"] = 1; target["maximum"] = 1_000_000_000_000; }
        if (name is "objectiveIds" or "dependencies" or "conflictKeys" or "destinationKeys")
        { target["maxItems"] = name == "destinationKeys" ? 32 : 64; target["items"]!["maxLength"] = 100; }
        if (name is "successCriteria" or "outcomeCriteria" or "requirementCriteria" or "citations" or "horizons" or "proposals") target["maxItems"] = 32;
        if (name is "contributions" or "constraintTags") target["maxItems"] = 64;
        if (owner == typeof(ExpectedOutcomeCriterion) && name == "target")
        {
            target["minLength"] = 1;
            target["description"] = "For Talent use only the captured node ID (development.choices.node or development.allocated.node) as a decimal string. Keep entry ID, tree ID and spell ID out of target. For Equipment use item ID and for Recipe use recipe ID. Use the exact reported flight ID for Flight or destination key for Navigation.";
        }
        if (owner == typeof(ExpectedOutcomeCriterion) && name == "amount")
            target["description"] = "Expected observed value. For Talent use the resulting rank, not the number of points spent.";
        if (name == "constraintTags")
        {
            target["items"]!["maxLength"] = 1000;
            target["description"] = "Only violated hard constraints or mandatory objectives. Use [] for compatible work. Goal benefits belong in contributions.";
        }
    }

    internal static void BindObjectiveReferences(JsonObject schema, CharacterState captured)
    {
        var objectives = captured.Objectives.Items.Select(objective => objective.Id).Order(StringComparer.Ordinal).ToArray();
        var definitions = schema["$defs"]!;
        var fields = schema["properties"]!["strategy"]!["properties"]!;
        var alternatives = fields["opportunities"]!["items"]!["properties"]!["objectiveIds"]!;
        if (objectives.Length == 0)
            alternatives["maxItems"] = 0;
        else
            alternatives["items"]!["enum"] = JsonSerializer.SerializeToNode(objectives);

        definitions["optionalObjectiveReference"] = new JsonObject
        {
            ["type"] = "string",
            ["enum"] = JsonSerializer.SerializeToNode(objectives.Prepend("")),
            ["description"] = "Use an exact objective ID from this character. Use an empty string when the record has no associated objective."
        };
        foreach (var name in new[] { "milestones", "reservations", "gear", "horizons" })
            fields[name]!["items"]!["properties"]!["objectiveId"] = new JsonObject { ["$ref"] = "#/$defs/optionalObjectiveReference" };
        fields["proposals"]!["items"]!["properties"]!["parentObjectiveId"] = new JsonObject { ["$ref"] = "#/$defs/optionalObjectiveReference" };
    }

    internal static void ShareAdviceEvidenceSchemas(JsonObject schema, CharacterState captured)
    {
        var sectionIds = captured.Sections.Where(pair => pair.Value.Status is "available" or "partial")
            .Select(pair => (JsonNode?)JsonValue.Create(pair.Key)).ToArray();
        var definitions = schema["$defs"]!.AsObject();
        var fullSource = TypeSchema(typeof(StrategyProvenance));
        JsonNode source = fullSource;
        if (sectionIds.Length > 0)
        {
            definitions["observationSource"] = new JsonObject
            {
                ["type"] = "object", ["additionalProperties"] = false,
                ["description"] = "Use only for a direct observation from the named captured section. Windows supplies its provenance. Use Model for an inferred action or recommendation.",
                ["properties"] = new JsonObject
                {
                    ["origin"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Observation") },
                    ["sourceId"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(sectionIds) }
                },
                ["required"] = new JsonArray("origin", "sourceId")
            };
            fullSource["properties"]!["origin"]!["enum"] = new JsonArray("Research", "Model");
            source = new JsonObject { ["anyOf"] = new JsonArray(
                new JsonObject { ["$ref"] = "#/$defs/observationSource" }, fullSource) };
        }
        definitions["strategicSource"] = source;
        definitions["strategicOutcomeCriterion"] = TypeSchema(typeof(ExpectedOutcomeCriterion));
        Bind(schema["properties"]!["strategy"]);
        Bind(definitions["selected"]);

        static void Bind(JsonNode? node)
        {
            if (node is JsonArray array)
            {
                foreach (var item in array) Bind(item);
            }
            if (node is not JsonObject obj) return;
            foreach (var (key, value) in obj.ToList())
            {
                if (key == "source" && value?["properties"]?["contentHash"] is not null)
                    obj[key] = new JsonObject { ["$ref"] = "#/$defs/strategicSource" };
                else if (key == "outcomeCriteria" && value?["items"] is not null)
                    value["items"] = new JsonObject { ["$ref"] = "#/$defs/strategicOutcomeCriterion" };
                else Bind(value);
            }
        }
    }

    public static StrategicResponse? Read(JsonNode? node) => Read(node, null);

    internal static StrategicResponse? Read(JsonNode? node, CharacterState? captured)
    {
        if (node is null) return null;
        var copy = node.DeepClone(); Normalize(copy, captured);
        try { return copy.Deserialize<StrategicResponse>(new JsonSerializerOptions(Protocol.Json)
            { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow }) ?? throw new ProtocolException("Missing strategic response."); }
        catch (JsonException) { throw new ProtocolException("Invalid structured strategic response."); }
    }

    private static void Normalize(JsonNode? node, CharacterState? captured)
    {
        if (node is JsonArray array) { foreach (var item in array) Normalize(item, captured); return; }
        if (node is not JsonObject obj) return;
        foreach (var (key, value) in obj.ToList())
        {
            if (key is "requiredItems" or "weights" && value is JsonArray rows)
            {
                var result = new JsonObject(); var idName = key == "weights" ? "goalId" : "itemId"; var valueName = key == "weights" ? "weight" : "amount";
                foreach (var row in rows)
                {
                    if (row is not JsonObject record || record.Count != 2 || record.Any(pair => pair.Key != idName && pair.Key != valueName))
                        throw new ProtocolException("Invalid resource/weight record.");
                    var id = row?[idName]?.ToString() ?? throw new ProtocolException("Invalid resource/weight identity.");
                    if (result.ContainsKey(id)) throw new ProtocolException("Duplicate resource/weight identity.");
                    result[id] = row?[valueName]?.DeepClone();
                }
                obj[key] = result;
            }
            else if (key == "source" && captured is not null && value is JsonObject { Count: 2 } reference
                && reference["origin"]?.ToString() == "Observation"
                && reference["sourceId"] is JsonValue id && id.TryGetValue<string>(out var sectionId))
            {
                if (!captured.Sections.TryGetValue(sectionId, out var section) || section.Status is not ("available" or "partial"))
                    throw new ProtocolException("Strategic observation reference is not available in the captured section.");
                obj[key] = JsonSerializer.SerializeToNode(new StrategyProvenance("Observation", sectionId,
                    SqliteKnowledgeStore.ClientKey(captured) ?? "", section.ObservedAt, 0,
                    RecommendationLifecycle.SectionHash(captured, sectionId), []), Protocol.Json);
            }
            else Normalize(value, captured);
        }
    }
}
