using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record AdvisorMap(int Id, string Name, string? ImageUrl = null, string? SourceUrl = null,
    string? Edition = null);

public sealed record AdviceSections(string Quests = "", string Professions = "", string Gear = "", string NextSteps = "", string Navigation = "",
    List<StepCompletionDefinition>? StepCompletion = null, PreparationReview? PreparationReview = null,
    ProgressionItinerary? Itinerary = null, JourneyReview? JourneyReview = null, StrategicReview? StrategicReview = null,
    List<AdventureChoice>? SessionChoices = null, string SessionOpening = "", string SessionQuestion = "", string Inventory = "")
{
    public AdviceSections Merge(AdviceSections? update) => update is null ? this : new(
        MergeField(Quests, update.Quests), MergeField(Professions, update.Professions), MergeField(Gear, update.Gear),
        MergeField(NextSteps, update.NextSteps), MergeField(Navigation, update.Navigation),
        string.IsNullOrWhiteSpace(update.NextSteps) ? StepCompletion : update.StepCompletion
            ?? (NextSteps == update.NextSteps ? StepCompletion : null),
        update.PreparationReview ?? (new[]{update.Quests,update.Professions,update.Gear,update.Inventory,update.NextSteps}
            .All(string.IsNullOrWhiteSpace) ? PreparationReview : null),
        update.Itinerary ?? (string.IsNullOrWhiteSpace(update.NextSteps) ? Itinerary : null),
        update.JourneyReview ?? (new[]{update.Quests,update.Professions,update.Gear,update.Inventory,update.NextSteps}
            .All(string.IsNullOrWhiteSpace) ? JourneyReview : null),
        update.StrategicReview ?? (new[]{update.Quests,update.Professions,update.Gear,update.Inventory,update.NextSteps}
            .All(string.IsNullOrWhiteSpace) ? StrategicReview : null),
        update.SessionChoices ?? (string.IsNullOrWhiteSpace(update.NextSteps) ? SessionChoices : null),
        update.SessionChoices is null && string.IsNullOrWhiteSpace(update.NextSteps) ? SessionOpening : update.SessionOpening,
        update.SessionChoices is null && string.IsNullOrWhiteSpace(update.NextSteps) ? SessionQuestion : update.SessionQuestion,
        MergeField(Inventory, update.Inventory));
    private static string MergeField(string previous, string update) => update.Trim() == "[clear]" ? ""
        : string.IsNullOrWhiteSpace(update) ? previous : update.Trim();
}

public static class AdviceFormat
{

    internal static JsonObject Schema(bool pathfinding=true)
    {
        var schema = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"properties":{
          "text":{"type":"string"},"nextSteps":{"type":"string","minLength":1,"description":"Full numbered itinerary text, including retained actions. Use [clear] only when no supported action remains."},"questAdvice":{"type":"string"},
          "professionAdvice":{"type":"string"},"gearAdvice":{"type":"string"},"inventoryAdvice":{"type":"string"},"navigationAdvice":{"type":"string"},
          "replaceMapPins":{"type":"boolean"},
          "planQuestIds":{"type":"array","items":{"type":"integer"}},
          "opportunisticQuestIds":{"type":"array","items":{"type":"integer"}},
          "abandonQuestIds":{"type":"array","items":{"type":"integer"}},
          "mapPins":{"type":"array","items":{"type":"object","additionalProperties":false,
            "properties":{"mapId":{"type":"integer"},"sourceMapName":{"type":"string","description":"Canonical map name for the cited coordinates on this client. Verify the same entity, quest ID and phase where applicable. Match mapId to this coordinate frame, never default to the player zone or reuse coordinates across maps. Omit the pin if uncertain."},"name":{"type":"string"},"category":{"type":"string"},
              "x":{"type":"number","minimum":0,"maximum":1},"y":{"type":"number","minimum":0,"maximum":1},"sourceTitle":{"type":"string"},
              "sourceUrl":{"type":"string"},"notes":{"type":"string"},"requiredSkillId":{"type":"integer"},
              "faction":{"type":"string"},"classToken":{"type":"string"},"minimumLevel":{"type":"integer"},"maximumLevel":{"type":"integer"},
              "gatheringRequiredSkill":{"type":"integer"},"gatheringNoSkillUpAt":{"type":"integer"},
              "questId":{"type":"integer"},"questLevel":{"type":"integer"},"groupQuest":{"type":"boolean"},
              "questPhase":{"type":"string","enum":["Objective","TurnIn","Pickup"]},
              "objectiveKind":{"type":"string","enum":["Unknown","Combat"]},"nextStep":{"type":"boolean"},"routeDestination":{"type":"boolean"},
              "geometry":{"type":"string","enum":["Point","Area","Path"]},"radius":{"type":"number"},
              "shapePoints":{"type":"array","items":{"type":"object","additionalProperties":false,
                "properties":{"x":{"type":"number","minimum":0,"maximum":1},"y":{"type":"number","minimum":0,"maximum":1}},"required":["x","y"]}}},
            "required":["mapId","sourceMapName","name","category","x","y","sourceTitle","sourceUrl","notes","requiredSkillId","faction","classToken","minimumLevel","maximumLevel","gatheringRequiredSkill","gatheringNoSkillUpAt","geometry","shapePoints","radius","questId","questLevel","groupQuest","questPhase","objectiveKind","nextStep","routeDestination"]}},
          "sources":{"type":"array","items":{"type":"object","additionalProperties":false,
            "properties":{"title":{"type":"string"},"url":{"type":"string"}},"required":["title","url"]}}},
          "required":["text","nextSteps","questAdvice","professionAdvice","gearAdvice","inventoryAdvice","navigationAdvice","sources","replaceMapPins","mapPins","planQuestIds","opportunisticQuestIds","abandonQuestIds"]}
        """)!.AsObject();
        schema["properties"]!["mapPins"]!["items"]!["properties"]!["category"]!["enum"] =
            JsonSerializer.SerializeToNode(MapCategories, Protocol.Json);
        foreach (var field in new[] { "questAdvice", "professionAdvice", "gearAdvice", "inventoryAdvice" })
            schema["properties"]![field]!["description"] = "Add only useful guidance beyond nextSteps and other sections. Use [clear] to remove obsolete advice, empty to retain valid distinct advice.";
        schema["properties"]!["sessionOpening"] = new JsonObject
        {
            ["type"] = "string", ["maxLength"] = 200,
            ["description"] = "In the companion's voice give one distinct benefit of the plan for this player, or an empty string. Plain text, no greeting, status recap or repeated step."
        };
        schema["required"]!.AsArray().Add("sessionOpening");
        schema["properties"]!["sessionReview"] = AdventureChoice.ReviewSchema();
        schema["required"]!.AsArray().Add("sessionReview");
        schema["properties"]!["sessionChoices"] = AdventureChoice.ResponseSchema();
        schema["required"]!.AsArray().Add("sessionChoices");
        schema["properties"]!["stepCompletion"] = NextStepChecklist.Schema();
        schema["required"]!.AsArray().Add("stepCompletion");
        schema["properties"]!["preparationReview"] = CharacterPreparation.Schema();
        schema["required"]!.AsArray().Add("preparationReview");
        schema["properties"]!["journeyReview"] = JourneyPlanning.Schema();
        schema["required"]!.AsArray().Add("journeyReview");
        schema["properties"]!["strategicReview"] = StrategicPlanning.Schema();
        schema["properties"]!["strategy"] = StrategicResponseFormat.Schema();
        schema["required"]!.AsArray().Add("strategy");
        schema["required"]!.AsArray().Add("strategicReview");
        schema["properties"]!["itinerary"]=ProgressionItineraries.Schema();
        schema["required"]!.AsArray().Add("itinerary");
        schema["properties"]!["mapPins"]!["items"]!["properties"]!["key"]=new JsonObject{["type"]="string"};
        schema["properties"]!["mapPins"]!["items"]!["required"]!.AsArray().Add("key");
        if(pathfinding)
        {
            schema["properties"]!["navigationNetwork"] = NavigationNetworks.Schema();
            schema["required"]!.AsArray().Add("navigationNetwork");
        }
        // Ask for decisions and intent before prose, rather than a retrospective justification.
        var properties = schema["properties"]!.AsObject();
        var first = new[] { "strategicReview", "sessionReview", "sessionOpening", "sessionChoices",
            "journeyReview", "preparationReview", "itinerary", "nextSteps", "stepCompletion", "strategy" };
        var ordered = new JsonObject();
        foreach (var name in first.Concat(properties.Select(field => field.Key).Except(first)))
            ordered[name] = properties[name]!.DeepClone();
        schema["properties"] = ordered;
        return schema;
    }

    internal static void ConstrainAssessment(JsonObject schema, CharacterState captured, PlanningIntentSnapshot intent)
    {
        var fields = schema["properties"]!;
        StrategicPlanning.ConstrainReview(fields["strategicReview"]!, intent);
        var limit = MainAdvice.Limit(captured);
        var itinerary = fields["itinerary"]!;
        itinerary["description"] = $"Emit consecutive actions 1 through N, at most {limit}. Include every action referenced by any review. An empty itinerary is valid only with no action references, no Advancing goals, no Included stages and nextSteps [clear].";
        itinerary["maxItems"] = limit;
        var number = itinerary["items"]!["properties"]!["number"]!;
        number["minimum"] = 1;
        number["maximum"] = limit;
        var opportunities = fields["strategy"]!["properties"]!["opportunities"]!;
        opportunities["items"]!["properties"]!["adviceStep"]!["maximum"] = limit;
        foreach (var list in new[] { fields["strategicReview"]!["properties"]!["goals"]!,
            fields["journeyReview"]!["properties"]!["quests"]!, fields["journeyReview"]!["properties"]!["horizon"]! })
        {
            var references = list["items"]!["properties"]!["adviceSteps"]!;
            references["maxItems"] = limit;
            references["items"]!["minimum"] = 1;
            references["items"]!["maximum"] = limit;
        }
        var proposal = fields["strategy"]!["properties"]!["preferenceProposal"]!;
        if (GoalPreferences.Effective(captured).Adaptation == PreferenceAdaptation.Manual ||
            captured.Strategy.Evidence.Count == 0)
            fields["strategy"]!["properties"]!["preferenceProposal"] = new JsonObject { ["type"] = "null" };
        else StrategicResponseFormat.ConstrainPreferences(proposal["anyOf"]![0]!["properties"]!, captured);
        AssessmentContract.Compact(schema, intent, JourneyPlanning.ActiveQuestIds(captured));
        StrategicResponseFormat.BindObjectiveReferences(schema, captured);
        AssessmentContract.BindDomains(schema, captured);

        // Only selected activities spend the captured bag balance. A reward may
        // gate a later action, but it does not exist in this inventory yet.
        var resources = StrategicResources.Capture(captured, intent.CapturedAt);
        var available = resources.AvailableItems.Where(item => item.Value > 0).OrderBy(item => item.Key).ToArray();
        var inputs = schema["$defs"]!["selected"]!["properties"]!["requiredItems"]!;
        inputs["description"] = "Incremental costs from currently carried, unreserved items only. Share each quantity once across the plan. Future loot, purchases and rewards belong in explicit dependencies and conditions after acquisition. Never count them as current inputs or assume receipt. Defer unsupported work.";
        inputs["maxItems"] = Math.Min(64, available.Length);
        if (available.Length > 0)
            inputs["items"]!["properties"]!["itemId"]!["enum"] =
                new JsonArray(available.Select(item => (JsonNode?)JsonValue.Create(item.Key)).ToArray());
    }

    internal static (string Text, AdviceSections Sections) Parse(JsonNode? answer)
    {
        string Field(string name) => answer?[name] is JsonValue value && value.TryGetValue<string>(out var text)
            && text.Length <= 24000 ? text : throw new ProtocolException("Provider returned incomplete categorized advice; the pending assessment is retained.");
        var text = Field("text");
        if (string.IsNullOrWhiteSpace(text)) throw new ProtocolException("Provider returned no general reply.");
        // Older provider replies can omit the new opening; the UI uses the retained local plan.
        var nextSteps = answer?["nextSteps"] is null ? "" : Field("nextSteps");
        MainAdvice.Validate(nextSteps, MainAdvice.Capacity);
        var navigation = answer?["navigationAdvice"] is null ? "" : Field("navigationAdvice");
        var itinerary=ProgressionItineraries.Read(answer?["itinerary"],nextSteps);
        var definitions=NextStepChecklist.ReadDefinitions(answer?["stepCompletion"],nextSteps);
        if(itinerary is not null)
        {
            var projected=itinerary.Actions.Select(action=>new StepCompletionDefinition(action.Number,action.Requirements,action.ManualOnly)).ToList();
            if(definitions is not null&&JsonSerializer.Serialize(definitions,Protocol.Json)!=JsonSerializer.Serialize(projected,Protocol.Json))
                throw new ProtocolException("Checklist criteria disagree with the structured itinerary.");
            definitions=projected;
        }
        return (text,new(Field("questAdvice"),Field("professionAdvice"),Field("gearAdvice"),nextSteps,navigation,
            definitions,CharacterPreparation.Read(answer?["preparationReview"]),itinerary,JourneyPlanning.Read(answer?["journeyReview"],nextSteps),
            StrategicPlanning.Read(answer?["strategicReview"],nextSteps), AdventureChoice.Read(answer?["sessionChoices"]),
            AdventureChoice.Opening(answer?["sessionOpening"]), AdventureChoice.Question(answer?["sessionQuestion"]),
            answer?["inventoryAdvice"] is null ? "" : Field("inventoryAdvice")));
    }

    internal static List<MapPoi>? ReadPins(JsonNode? answer, List<Citation> sources, bool researched, bool allowAdditions = false)
    {
        if (answer?["replaceMapPins"] is not JsonValue flag || !flag.TryGetValue<bool>(out var replace) || !replace && !allowAdditions) return null;
        return ReadPinRows(answer, sources, researched);
    }

    public static readonly string[] MapCategories = ["Quest", "Enemy", "Mining", "Herbalism", "Trainer", "Vendor", "Inn", "Mailbox", "Dungeon", "Flight", "Boat", "Zeppelin", "Tram", "Portal", "Route", "Landmark", "Custom"];
    internal static readonly string[] SearchCategories =
        [.. MapCategories.Where(category => category != "Route"), "NPC", "Place", "Collectible", "Raid", "POI"];

    internal static List<MapPoi> ReadPinRows(JsonNode answer, List<Citation> sources, bool researched, bool mapSearch = false)
    {
        var result = new List<MapPoi>();
        if (!researched || answer?["mapPins"] is not JsonArray rows) return result;
        foreach (var row in rows.Take(100))
        {
            try
            {
                var url = row?["sourceUrl"]?.GetValue<string>();
                var citation = sources.FirstOrDefault(s => s.Url == url);
                if (citation is null) continue;
                var pin = new MapPoi(Guid.NewGuid().ToString("N"), row!["mapId"]!.GetValue<int>(),
                    row["name"]!.GetValue<string>(), CanonicalMapCategory(row["category"]!.GetValue<string>()),
                    row["x"]!.GetValue<double>(), row["y"]!.GetValue<double>(),
                    "AI research · " + citation.Title, url, row["notes"]?.GetValue<string>(), false,
                    row["requiredSkillId"]?.GetValue<int>(), row["faction"]?.GetValue<string>(), row["classToken"]?.GetValue<string>(),
                    row["minimumLevel"]?.GetValue<int>(), row["maximumLevel"]?.GetValue<int>(),
                    row["gatheringRequiredSkill"]?.GetValue<int>(), row["gatheringNoSkillUpAt"]?.GetValue<int>(),
                    QuestId: row["questId"]?.GetValue<int>() is > 0 and var questId ? questId : null,
                    Geometry: row["geometry"]?.GetValue<string>() ?? "Point",
                    ShapePoints: row["shapePoints"]?.Deserialize<List<MapPoint>>(Protocol.Json), Radius: row["radius"]?.GetValue<double>(),
                    QuestLevel: row["questLevel"]?.GetValue<int>() is > 0 and var questLevel ? questLevel : null,
                    GroupQuest: row["groupQuest"]?.GetValue<bool>(), QuestStart: row["questPhase"]?.GetValue<string>() == "Pickup",
                    QuestPhase: row["questPhase"]?.GetValue<string>() ?? "Objective",
                    ObjectiveKind: row["objectiveKind"]?.GetValue<string>() ?? "Unknown",
                    NextStep: row["nextStep"]?.GetValue<bool>() == true && !string.IsNullOrWhiteSpace(answer?["nextSteps"]?.GetValue<string>()),
                    RouteDestination: row["geometry"]?.GetValue<string>() == "Path" && row["routeDestination"]?.GetValue<bool>() == true)
                    {SourceMapName=row["sourceMapName"]?.GetValue<string>(), ItineraryKey=row["key"] is JsonValue key&&key.TryGetValue<string>(out var value)&&value.Length is >0 and <=200?value:null};
                if (pin.Valid && (mapSearch ? pin.Geometry != "Path" && SearchCategories.Contains(pin.Category)
                    : MapCategories.Contains(pin.Category))) result.Add(pin);
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException or NullReferenceException or System.Text.Json.JsonException) { }
        }
        return result;
    }

    internal static List<int>? ReadPlan(JsonNode? answer, string field = "planQuestIds") => answer?[field] is JsonArray ids
        ? ids.Take(32).OfType<JsonValue>().Select(v=>v.TryGetValue<int>(out var id)?id:0).Where(id=>id>0).Distinct().ToList() : null;


    // Older/non-strict provider replies may describe a trainer subtype as its category.
    // Preserve the supplied restrictions: normalization must not establish eligibility.
    private static string CanonicalMapCategory(string category) => category.Trim() switch
    {
        "Profession Trainer" or "Class Trainer" => "Trainer",
        var value => value
    };

    public static string DisplayText(string? text)
    {
        return MarkdownCode.TransformProse(text ?? "", Clean, trim: true);
        static string Clean(string value)
        {
            var plain = Regex.Replace(value, @"\|H[^|]*\|h(.*?)\|h", "$1");
            plain = Regex.Replace(plain, @"\|c(?:[0-9a-f]{8}|nIQ\d+:)|\|r", "", RegexOptions.IgnoreCase);
            plain = Regex.Replace(plain, @"\[([^\]]+)\]\(https?://[^\s)]+\)", "$1", RegexOptions.IgnoreCase);
            return Regex.Replace(plain, @"https?://[^\s<>]+", "", RegexOptions.IgnoreCase);
        }
    }
}
