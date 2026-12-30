using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Review findings are model reasoning, never observations, completion or research provenance.
public sealed record QuestJourneyReview(int QuestId, string Role, string Reason, List<int> AdviceSteps);
public sealed record JourneyHorizonStage(string Stage,string Disposition,List<int> AdviceSteps,string Condition,string Reason,List<string> SourceUrls);
public sealed record JourneyReview(string Priorities, List<QuestJourneyReview> Quests, string LookAhead, string StopReason)
{
    public List<JourneyHorizonStage> Horizon {get;init;}=[];
}

/// <summary>Requires an explicit whole-journey review within an already authorized assessment.</summary>
public static class JourneyPlanning
{
    public static readonly string[] HorizonDispositions=["Included","Deferred","Unresolved","Complete"];

    internal static JsonNode Schema() => JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"properties":{
          "priorities":{"type":"string"},"lookAhead":{"type":"string"},"stopReason":{"type":"string"},
          "horizon":{"type":"array","minItems":1,"maxItems":12,"items":{"type":"object","additionalProperties":false,
            "properties":{"stage":{"type":"string"},"disposition":{"type":"string","enum":__HORIZON_DISPOSITIONS__},
              "adviceSteps":{"type":"array","maxItems":10,"items":{"type":"integer"}},"condition":{"type":"string"},
              "reason":{"type":"string"},"sourceUrls":{"type":"array","maxItems":5,"items":{"type":"string"}}},
            "required":["stage","disposition","adviceSteps","condition","reason","sourceUrls"]}},
          "quests":{"type":"array","maxItems":128,"description":"Cover each captured active quest ID exactly once. Primary and Opportunity require actual itinerary numbers. Deferred and Abandon require empty adviceSteps.","items":{"type":"object","additionalProperties":false,
            "properties":{"questId":{"type":"integer"},"role":{"type":"string","enum":["Primary","Opportunity","Deferred","Abandon"]},
              "reason":{"type":"string"},"adviceSteps":{"type":"array","maxItems":10,"items":{"type":"integer"}}},
            "required":["questId","role","reason","adviceSteps"]}}},
          "required":["priorities","quests","horizon","lookAhead","stopReason"]}
        """.Replace("__HORIZON_DISPOSITIONS__",JsonSerializer.Serialize(HorizonDispositions)))!;

    internal static JourneyReview? Read(JsonNode? value, string nextSteps)
    {
        if (value is null) return null; // Legacy saved advice and older responses remain readable.
        JourneyReview? review;
        try { review = value.Deserialize<JourneyReview>(Protocol.Json); }
        catch (JsonException) { throw new ProtocolException("Invalid journey review."); }
        bool Text(string? text, int limit) => !string.IsNullOrWhiteSpace(text) && text.Length <= limit;
        var actions = MainAdvice.Actions(nextSteps).Select(action => action.Number).ToHashSet();
        if (review is null || !Text(review.Priorities, 2000) || !Text(review.LookAhead, 4000)
            || !Text(review.StopReason, 2000) || review.Quests is null || review.Quests.Count > 128
            || review.Quests.Any(quest => quest is null || quest.QuestId <= 0
                || quest.Role is not ("Primary" or "Opportunity" or "Deferred" or "Abandon")
                || !Text(quest.Reason, 1200) || quest.AdviceSteps is null
                || quest.AdviceSteps.Count > MainAdvice.Capacity || quest.AdviceSteps.Distinct().Count() != quest.AdviceSteps.Count
                || quest.AdviceSteps.Any(step => !actions.Contains(step))
                || (quest.Role is "Primary" or "Opportunity") != (quest.AdviceSteps.Count > 0))
            || review.Quests.Select(quest => quest.QuestId).Distinct().Count() != review.Quests.Count)
            throw new ProtocolException("Incomplete journey review or invalid action references.");
        if(review.Horizon is null||review.Horizon.Count>12||review.Horizon.Any(stage=>stage is null
            ||!Text(stage.Stage,500)||!Text(stage.Reason,2000)||stage.Condition is null||stage.Condition.Length>2000
            ||!HorizonDispositions.Contains(stage.Disposition)||stage.AdviceSteps is null
            ||stage.AdviceSteps.Count>MainAdvice.Capacity||stage.AdviceSteps.Distinct().Count()!=stage.AdviceSteps.Count
            ||stage.AdviceSteps.Any(step=>!actions.Contains(step))
            ||(stage.Disposition=="Included")!=(stage.AdviceSteps.Count>0)||stage.SourceUrls is null
            ||stage.SourceUrls.Count>5||stage.SourceUrls.Any(url=>!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http"))))
            throw new ProtocolException("Invalid journey horizon or action references.");
        return review;
    }

    internal static HashSet<int> ActiveQuestIds(CharacterState captured)
    {
        var section = captured.Sections.GetValueOrDefault("quests");
        return section is { Status: "available" or "partial" }
            ? (section.Data?["active"] as JsonArray)?.OfType<JsonObject>()
                .Select(row => row["id"] is JsonValue value && value.TryGetValue<int>(out var id) ? id : 0)
                .Where(id => id > 0).ToHashSet() ?? [] : [];
    }

    public static void Validate(CharacterState captured, Recommendation answer)
    {
        if (ValidateDraft(captured, answer).Length > 0)
            throw new ProtocolException("An opportunistic quest needs an inline opportunity at its selected journey step.");
    }

    internal static string[] ValidateDraft(CharacterState captured, Recommendation answer)
    {
        if (answer.Advice?.JourneyReview is not { } review) return [];
        // Validate intent against this request's captured log, never a later import or another character.
        Read(JsonSerializer.SerializeToNode(review, Protocol.Json), answer.Advice.NextSteps);
        var cited=answer.Sources.Select(source=>source.Url).ToHashSet(StringComparer.Ordinal);
        if(review.Horizon.SelectMany(stage=>stage.SourceUrls).Any(url=>!cited.Contains(url)))
            throw new ProtocolException("Journey horizon references an uncited source.");
        var active = ActiveQuestIds(captured);
        if (!active.SetEquals(review.Quests.Select(quest => quest.QuestId)))
            throw new ProtocolException("Journey review must cover exactly the captured known active quests.");
        foreach (var (role, selection) in new[] { ("Primary", answer.PlannedQuestIds),
            ("Opportunity", answer.OpportunisticQuestIds), ("Abandon", answer.AbandonQuestIds) })
            if (selection is not null && !selection.Where(active.Contains).ToHashSet()
                .SetEquals(review.Quests.Where(quest => quest.Role == role).Select(quest => quest.QuestId)))
                throw new ProtocolException("Journey review disagrees with the selected quest roles.");
        return review.Quests.Where(quest => quest.Role == "Opportunity")
            .SelectMany(quest => quest.AdviceSteps.Where(step => !SupportsOpportunity(quest.QuestId, step))
                .Select(step => $"Quest {quest.QuestId} has no accounted quest work in draft step {step}. "
                    + "If this step only checks readiness, retain it as preparation and review the quest as Deferred "
                    + "with empty adviceSteps. Otherwise bind the actual supported objective or turn-in."))
            .ToArray();

        bool SupportsOpportunity(int questId, int step)
        {
            var action = answer.Advice.Itinerary?.Actions.FirstOrDefault(action => action.Number == step);
            if (action is null) return false;
            if (action.Opportunities.Count > 0) return true;
            // A compact activity can itself bundle multiple quest objectives at a shared stop.
            // The exact quest phase must be explicit in the action and its accounted activity.
            return answer.StrategyResponse?.Opportunities.Where(member => member.AdviceStep == step)
                .Any(member => member.SuccessCriteria.Any(requirement =>
                    requirement.QuestId == questId && action.Requirements.Contains(requirement))) == true;
        }
    }
}
