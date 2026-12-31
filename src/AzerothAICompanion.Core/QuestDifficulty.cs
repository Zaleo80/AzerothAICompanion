using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record QuestAssessment(int? QuestId, int? Level, bool RequiresGroup, bool ReadyToTurnIn,
    QuestDifficulty.Band Difficulty, string Label, bool GroupKnown, bool IsCombatObjective = false);

/// <summary>Conservative solo planning bands, shared by map presentation and provider context.</summary>
public static class QuestDifficulty
{
    public enum Band { Unknown, Easy, Suitable, Challenging, TooHardSolo }
    public static Band Classify(int? playerLevel, int? questLevel, bool requiresGroup)
    {
        if (requiresGroup) return Band.TooHardSolo;
        if (playerLevel is null or <= 0 || questLevel is null or <= 0) return Band.Unknown;
        var gap = questLevel.Value - playerLevel.Value;
        return gap >= 4 ? Band.TooHardSolo : gap >= 2 ? Band.Challenging : gap <= -3 ? Band.Easy : Band.Suitable;
    }
    public static QuestAssessment Assess(MapPoi pin, CharacterState? character)
    {
        var quests = Active(character);
        var id = pin.QuestId;
        if (id is null && pin.Id.StartsWith("quest:", StringComparison.Ordinal)
            && int.TryParse(pin.Id.AsSpan(6), out var parsed)) id = parsed;
        var row = id is { } questId ? quests.FirstOrDefault(q => Number(q?["id"]) == questId) : null;
        // Older researched pins may explicitly include the quest title; never infer a quest from an NPC or acceptance level.
        if (row is null && id is null)
        {
            var matches = quests.Where(q => q?["title"] is JsonValue title && title.TryGetValue<string>(out var text)
                && (pin.Name.Equals(text, StringComparison.OrdinalIgnoreCase)
                    || new[] { " search area", " route", " objectives", " turn-in" }.Any(s => pin.Name.Equals(text + s, StringComparison.OrdinalIgnoreCase)))).Take(2).ToArray();
            if (matches.Length == 1) { row = matches[0]; id = Number(row?["id"]); }
        }
        var level = Number(row?["level"]) is > 0 and var observed ? observed : pin.QuestLevel;
        var group = RequiresGroup(row) || pin.GroupQuest == true;
        var groupKnown = group || Bool(row?["requiresGroup"]) is not null || pin.GroupQuest is not null;
        var ready = QuestActions.Ready(row);
        // A map marker can cover an entire quest. Only classify an untyped marker as combat
        // when all remaining observed objectives are kills; mixed/item objectives need sourced pin metadata.
        var remaining = (row?["objectives"] as JsonArray)?.OfType<JsonObject>().Where(objective =>
            Bool(objective["finished"]) != true && !(Number(objective["numRequired"]) is > 0 and var required
                && Number(objective["numFulfilled"]) >= required)).ToList();
        var combat = remaining is { Count: > 0 } && remaining.All(objective => objective["type"]?.ToString() == "monster");
        var player = Number(character?.Sections.GetValueOrDefault("character")?.Data?["level"]);
        var band = Classify(player, level, group);
        var label = (level is > 0 ? "Quest level " + level : "Quest level unknown")
            + (group ? " · Group/elite objective" : band switch
            { Band.Easy => " · Lower level", Band.Suitable => " · Around your level", Band.Challenging => " · Higher level; optional challenge",
                Band.TooHardSolo => " · Too high for normal solo planning", _ => "" });
        if (!groupKnown) label += " · Quest type not yet confirmed";
        return new(id, level, group, ready, band, label, groupKnown, combat);
    }
    public static object PlanningContext(CharacterState character) => new
    {
        failurePolicy = Active(character).Any(QuestActions.Failed) ? "For each failed=true quest, explain whether to retry now, defer or drop it based on goals, chain value and readiness. In the Quests briefing or relevant Chat answer, verify the exact stage and current client with sources. Give the restart NPC or interaction, location, reset conditions and how to avoid another failure. Recommend abandoning and reaccepting only when verified safe, explaining any lost progress. If uncertain, say what to check first. Do not route to the failed objective or turn-in until a fresh attempt is observed. Missing failure status is unknown." : null,
        policy = "Quest-level screening only, not encounter safety, priority or story/prerequisite/reward value. Verify actual enemies, mixed camps, pulls and gear. Review active chains and later rewards, not only new pickups. Lower-level/low-XP quests remain candidates for researched prerequisites, lore and useful rewards. Evaluate each chain stage separately: a later group stage does not defer safe solo preparation. +2/+3 optional challenge; +4 or higher and group/elite execution needs later readiness or an appropriate group. Research useful preparation and when to form a group before deferring a valuable active chain. Acceptance level is not quest difficulty. Check travel for ready turn-ins, confirm unknown group types and difficulty, prefer suitable over challenging work.",
        status = character.Sections.GetValueOrDefault("quests")?.Status,
        observedAt = character.Sections.GetValueOrDefault("quests")?.ObservedAt,
        logSpace = character.Sections.GetValueOrDefault("quests")?.Data?["logSpace"]?.DeepClone(),
        quests = Active(character).Select((row, index) =>
        {
            var id = Number(row?["id"]); var title = row?["title"] is JsonValue name && name.TryGetValue<string>(out var text) ? text : "Quest";
            var assessed = Assess(new("quest:" + id, 1, title, "Quest", 0, 0, "Observed quest log", QuestId: id), character);
            return new { id, title, failed = Bool(row?["failed"]), observationId = "quests/active/" + index, level = assessed.Level, assessed.RequiresGroup, assessed.GroupKnown, assessed.ReadyToTurnIn,
                logHeader = row?["logHeader"] is JsonValue category && category.TryGetValue<string>(out var header)
                    && header.Length is > 0 and <= 160 && !string.IsNullOrWhiteSpace(header)
                    && !header.Any(char.IsControl) ? header : null,
                // Preserve the observed type. The solo difficulty band alone cannot distinguish
                // an instance objective from a group objective in the open world.
                tag = row?["tag"] is JsonObject tag ? new
                {
                    tagID = Number(tag["tagID"]),
                    tagName = tag["tagName"] is JsonValue label && label.TryGetValue<string>(out var tagName)
                        && tagName.Length is > 0 and <= 80 ? tagName : null
                } : null,
                suggestedGroup = Number(row?["suggestedGroup"]) is > 0 and var size ? (int?)size : null,
                retail = GameProduct.Retail(character) && row?["retail"] is JsonObject facts ? new
                {
                    campaignID = Number(facts["campaignID"]), worldQuest = Bool(facts["worldQuest"]),
                    isStory = Bool(facts["isStory"]), isScaling = Bool(facts["isScaling"]),
                    frequency = Number(facts["frequency"]), accountQuest = Bool(facts["accountQuest"]),
                    accountCompletionFlag = Bool(facts["accountCompletionFlag"])
                } : null,
                // A compact index must not hide a second/third requirement behind the first item counter.
                // Include only supported objective fields; full quest/reference details remain on demand.
                objectives = (row?["objectives"] as JsonArray)?.OfType<JsonObject>().Select(objective => new
                {
                    type = objective["type"]?.DeepClone(), text = objective["text"]?.DeepClone(),
                    itemId = objective["itemId"]?.DeepClone(), finished = objective["finished"]?.DeepClone(),
                    numRequired = objective["numRequired"]?.DeepClone(), numFulfilled = objective["numFulfilled"]?.DeepClone()
                }).ToArray(),
                fullCountersUnconfirmed = QuestActions.FullCountersUnconfirmed(row),
                advancedSinceAssessment = QuestActions.AdvancedSinceAssessment(character,row),
                objectiveAction = QuestActions.ObjectiveAction(row,title), observedObjectiveProgress = QuestActions.HasObservedProgress(row),
                difficulty = assessed.Difficulty.ToString() };
        }).ToArray()
    };
    private static IEnumerable<JsonNode?> Active(CharacterState? character) =>
        character?.Sections.GetValueOrDefault("quests") is { Status: "available" or "partial", Data: { } data }
            && data["active"] is JsonArray rows ? rows : [];
    internal static HashSet<int> ObservedGroupQuestIds(CharacterState character) => Active(character)
        .Where(row => RequiresGroup(row) && !QuestActions.Failed(row))
        .Select(row => Number(row?["id"])).OfType<int>().Where(id => id > 0).ToHashSet();
    private static bool RequiresGroup(JsonNode? row) => Bool(row?["requiresGroup"]) == true
        || Bool(row?["isElite"]) == true || Bool(row?["tag"]?["isElite"]) == true || Number(row?["suggestedGroup"]) > 1;
    private static int? Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
    private static bool? Bool(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var boolean) ? boolean : null;
}
