using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Model findings retained with advice, never game observations or independent source provenance.
public sealed record OpportunityWindow(string Target, string Timing, string Preparation, string Checkpoint);
public sealed record PreparationReview(string ClassTraining,string ActivityReadiness,string TalentAllocation="",string DungeonQuests="",string FlightPoints="",string ProfessionOpportunities="")
{
    public List<TrainingOption> ConditionalTraining { get; init; } = [];
    public List<OpportunityWindow> OpportunityWindows { get; init; } = [];
}

/// <summary>Salient preparation evidence for an existing assessment, never a local gameplay strategy.</summary>
public static class CharacterPreparation
{

    public static object Context(CharacterState state)
    {
        var character=state.Sections.GetValueOrDefault("character");
        return new
        {
            Client=state.Sections.GetValueOrDefault("client"),
            Character=character is null?null:character with{Data=new JsonObject
            {
                ["classToken"]=character.Data?["classToken"]?.DeepClone(),
                ["level"]=character.Data?["level"]?.DeepClone(),
                ["experience"]=character.Data?["experience"]?.DeepClone(),
                ["requiredExperience"]=character.Data?["requiredExperience"]?.DeepClone(),
                ["moneyCopper"]=character.Data?["moneyCopper"]?.DeepClone()
            }},
            state.Preferences.SoloRole,state.Preferences.GroupRole,state.Preferences.AllowChallenging,
            KnownSpells=state.Sections.GetValueOrDefault("spells"),
            Talents=state.Sections.GetValueOrDefault("talents"),
            Legacy=state.Sections.GetValueOrDefault("legacy"),
            Trainer=state.Sections.GetValueOrDefault("trainer"),
            Equipment=state.Sections.GetValueOrDefault("equipment"),
            EquipmentSets=state.Sections.GetValueOrDefault("equipmentSets"),
            Statistics=state.Sections.GetValueOrDefault("statistics"),
            Party=state.Sections.GetValueOrDefault("party"),
            Progression=state.Sections.GetValueOrDefault("progression")
        };
    }

    internal static JsonNode Schema()=>JsonNode.Parse("""
        {"type":"object","additionalProperties":false,
         "description":"Record relevant preparation findings. Use an empty summary for a topic with no applicable finding.",
         "properties":{
          "conditionalTraining":{"type":"array","maxItems":8,"items":{"type":"object","additionalProperties":false,
            "properties":{"spellId":{"type":"integer","minimum":1,"maximum":2147483647},
              "name":{"type":"string","minLength":1,"maxLength":120},"rank":{"type":"integer","minimum":0,"maximum":100},
              "sourceUrl":{"type":"string","minLength":1,"maxLength":2048}},
            "required":["spellId","name","rank","sourceUrl"]}},
          "opportunityWindows":{"type":"array","maxItems":8,"items":{"type":"object","additionalProperties":false,
            "properties":{"target":{"type":"string","minLength":1,"maxLength":300},"timing":{"type":"string","minLength":1,"maxLength":300},
              "preparation":{"type":"string","minLength":1,"maxLength":300},"checkpoint":{"type":"string","minLength":1,"maxLength":300}},
            "required":["target","timing","preparation","checkpoint"]}},
          "classTraining":{"type":"string","maxLength":6000},"talentAllocation":{"type":"string","maxLength":6000},
          "dungeonQuests":{"type":"string","maxLength":6000},"flightPoints":{"type":"string","maxLength":6000},
          "professionOpportunities":{"type":"string","maxLength":6000},"activityReadiness":{"type":"string","maxLength":6000}},
         "required":["conditionalTraining","opportunityWindows","classTraining","talentAllocation","dungeonQuests","flightPoints","professionOpportunities","activityReadiness"]}
        """)!;

    internal static PreparationReview? Read(JsonNode? value)
    {
        if(value is null)return null; // Existing saved advice and older provider responses remain readable.
        static bool Summary(JsonNode? node) => node is JsonValue text
            && text.TryGetValue<string>(out var content) && content is { Length: <= 6000 };
        static bool WindowDetail(JsonNode? node) => node is JsonValue text
            && text.TryGetValue<string>(out var content) && !string.IsNullOrWhiteSpace(content) && content.Length <= 300;
        if(value is not JsonObject fields
            ||fields.Any(field=>field.Key is not ("conditionalTraining" or "opportunityWindows" or "classTraining" or "talentAllocation" or "dungeonQuests" or "flightPoints" or "professionOpportunities" or "activityReadiness"))
            ||fields.ContainsKey("conditionalTraining") && !ClassTraining.Valid(fields["conditionalTraining"])
            ||fields.ContainsKey("opportunityWindows") && (fields["opportunityWindows"] is not JsonArray { Count: <= 8 } windows
                || windows.Any(row => row is not JsonObject { Count: 4 } item
                    || new[]{"target","timing","preparation","checkpoint"}.Any(key => !WindowDetail(item[key]))))
            ||new[]{"classTraining","activityReadiness"}.Any(field=>!Summary(fields[field]))
            ||new[]{"talentAllocation","dungeonQuests","flightPoints","professionOpportunities"}.Any(field=>fields.ContainsKey(field)&&!Summary(fields[field])))
            throw new ProtocolException("The provider returned an incomplete preparation review; the pending assessment is retained.");
        return value.Deserialize<PreparationReview>(Protocol.Json);
    }
}
