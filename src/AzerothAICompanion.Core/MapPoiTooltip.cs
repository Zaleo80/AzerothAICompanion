using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Player-facing hover text from the selected character's existing observations.</summary>
public static class MapPoiTooltip
{
    public static string Format(MapPoi pin, CharacterState? state)
    {
        var lines = new List<string> { pin.Name };
        if (pin.Category == "Quest")
        {
            var assessment = QuestDifficulty.Assess(pin, state);
            var section = state?.Sections.GetValueOrDefault("quests");
            var quest = assessment.QuestId is > 0 && section is { Status: "available" or "partial", Data: { } data }
                && data["active"] is JsonArray active
                ? active.OfType<JsonObject>().FirstOrDefault(row => Number(row["id"]) == assessment.QuestId) : null;
            var title = Text(quest?["title"])
                ?? state?.Plan.Steps.FirstOrDefault(step => step.QuestId == assessment.QuestId)?.Title ?? pin.Name;
            if (title != pin.Name) lines.Add("Quest: " + title);
            if (assessment.ReadyToTurnIn)
                lines.Add("Ready to turn in: " + title);
            else if (pin.QuestPhase == "Pickup" || pin.QuestStart && pin.QuestPhase != "TurnIn")
                lines.Add(quest is null ? "Accept quest: " + title : "Already in your quest log");
            else if (pin.QuestPhase == "TurnIn")
                lines.Add("Turn in: " + title + (quest is null ? "" : " when the objectives are complete"));

            if (!assessment.ReadyToTurnIn)
            {
                var objectives = Objectives(quest);
                lines.AddRange(objectives);
                if (objectives.Count == 0 && pin.QuestPhase == "Objective" && !pin.QuestStart)
                    lines.Add("Complete the quest objectives; task details are not available yet.");
                if (quest is null && !pin.Source.StartsWith("Exported game", StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(pin.Notes)) lines.Add(pin.Notes);
            }
            if (assessment.RequiresGroup)
                lines.Add(pin.QuestPhase is "Pickup" or "TurnIn" ? "Quest includes group/elite objectives" : "Group/elite objective");
        }
        else
        {
            lines.Add(pin.Category == "Flight" ? "Flight point" : pin.DisplayCategory);
            if (pin.ShipDeparture && GameProduct.Retail(state))
                lines.AddRange(TransportMapReferences.Destinations(pin, state).Select(d => "To " + d.Label));
            if (pin.Category == "Flight")lines.Add(FlightDiscoveryDisplay.Description(pin,state));
            if (!(pin.Category == "Flight" && pin.Source.StartsWith("Exported game", StringComparison.Ordinal))
                && !string.IsNullOrWhiteSpace(pin.Notes)) lines.Add(pin.Notes);
        }
        if (pin.AdviceAvailability is { } availability && availability != AdviceLocationAvailability.Current)
            lines.Add(MainAdvice.LocationLabel(availability, pin.Geometry == "Area"));
        if (pin.AdviceSourceMapId is not null)
            lines.Add("Position projected from the sourced map. Availability can vary by map version.");
        if (pin.Geometry == "Area") lines.Add("Search this area");
        lines.Add("Click for details");
        return AdviceFormat.DisplayText(string.Join("\n", lines));
    }

    private static List<string> Objectives(JsonObject? quest)
    {
        if (quest?["objectives"] is not JsonArray rows) return [];
        var result = new List<string>();
        foreach (var row in rows.OfType<JsonObject>().Take(12))
        {
            if (Text(row["text"]) is not { Length: > 0 and <= 800 } text) continue;
            var current = Number(row["numFulfilled"]);
            var required = Number(row["numRequired"]);
            var counted = current is >= 0 && required is > 0;
            if (counted)
                text = Regex.Replace(text, @"^\s*\d+\s*/\s*\d+\s*[:\-]?\s*|\s*:?\s*\d+\s*/\s*\d+\s*$", "").Trim();
            if (text.Length == 0) continue;
            // An item requirement does not establish a loot source, purchase or crafting method.
            var action = Text(row["type"]) switch { "monster" => "Kill: ", "item" => "Collect: ", _ => "" };
            var finished = row["finished"]?.ToString() == "true" || counted && current >= required;
            result.Add(action + text + (counted ? $": {current}/{required}" : "") + (finished ? " — Complete" : ""));
        }
        return result;
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
}
