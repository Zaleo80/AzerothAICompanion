using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public static class MapRelevance
{
    public enum GatheringState { Hidden, SkillUpsPossible, NoSkillUps }
    public static GatheringState Gathering(MapPoi pin, CharacterState? character)
    {
        var skill = pin.Category == "Mining" ? 186 : pin.Category == "Herbalism" ? 182 : 0;
        if (skill == 0 || pin.GatheringRequiredSkill is null or <= 0 || pin.GatheringNoSkillUpAt is null
            || pin.GatheringNoSkillUpAt <= pin.GatheringRequiredSkill) return GatheringState.Hidden;
        var line = skill;
        if (GameProduct.Retail(character))
        {
            var atlas = RetailAtlas.For(character);
            if (atlas.SourceClient != SqliteKnowledgeStore.ClientKey(character!) || pin.RequiredSkillId is not > 0
                || !atlas.SkillLines.TryGetValue(pin.RequiredSkillId.Value,out var child) || child.Parent!=skill)
                return GatheringState.Hidden;
            line=child.Id;
        }
        else if (pin.RequiredSkillId is >0 && pin.RequiredSkillId!=skill) return GatheringState.Hidden;
        var row=ObservedSkills.Read(character).FirstOrDefault(r=>r.Id==line);
        if (row?.Cap is not {} cap || row.Rank < pin.GatheringRequiredSkill ||
            row.Parent is {} parent && line!=skill && parent!=skill) return GatheringState.Hidden;
        var rank=row.Rank;
        if (pin.FirstTrivialRank is {} first && rank>=first && rank<pin.GatheringNoSkillUpAt && rank<cap)
            return GatheringState.Hidden;
        return rank >= cap || rank >= pin.GatheringNoSkillUpAt ? GatheringState.NoSkillUps : GatheringState.SkillUpsPossible;
    }
    public static bool HasProfession(CharacterState? character, int skillId)
    {
        return ObservedSkills.Read(character).Any(row=>row.Id==skillId ||
            GameProduct.Retail(character) && row.Parent==skillId);
    }
    public static bool Includes(MapPoi pin, CharacterState? character) => Includes(pin, character, false);
    public static bool Includes(MapPoi pin, CharacterState? character, bool explicitSearch) =>
        Includes(pin, character, explicitSearch, allowPendingTurnIn: false);

    internal static bool IncludesAdviceTurnIn(MapPoi pin, CharacterState character) =>
        pin.QuestId is > 0 && pin.QuestPhase == "TurnIn" &&
        Includes(pin, character, explicitSearch: false, allowPendingTurnIn: true);

    internal static bool IncludesAdviceAfterPickup(MapPoi pin, CharacterState character) =>
        pin is { QuestId: > 0, QuestPhase: "Objective" or "TurnIn" } &&
        Includes(pin, character, explicitSearch: false, allowPendingTurnIn: false, allowUnacceptedPhase: true);

    private static bool Includes(MapPoi pin, CharacterState? character, bool explicitSearch, bool allowPendingTurnIn,
        bool allowUnacceptedPhase = false)
    {
        if (pin.MarkerExpiry is {} until && (until<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            || !GameProduct.Retail(character) || SqliteKnowledgeStore.ClientKey(character!)!=RetailAtlas.Client)) return false;
        if (pin.CharacterId is not null && pin.CharacterId != character?.CharacterId) return false;
        bool ServiceVisible() => explicitSearch || ServiceStopNeeded(pin, character) || character is not null
            && ChatMapAnnotations.Read(character, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Any(entry => entry.Location.Id == pin.Id
                && entry.Location.MapId == pin.MapId && entry.Location.Category == pin.Category && entry.Location.SourceUrl == pin.SourceUrl);
        if (pin.Category is "Mailbox" or "Trainer" or "Boat" or "Zeppelin" or "Tram" or "Portal"
            && !TransportMapReferences.IsFixedMapPoint(pin, character) && !ServiceVisible()) return false;
        if ((pin.Geometry == "Path" || pin.Category == "Flight") && pin.Source.StartsWith("AI research", StringComparison.Ordinal)
            && !ServiceVisible()) return false;
        if (pin.Category == "Trainer" && pin.RequiredSkillId is not > 0
            && (string.IsNullOrWhiteSpace(pin.ClassToken) || pin.ClassToken.Equals("Any", StringComparison.OrdinalIgnoreCase)
                || pin.ClassToken.Equals("Neutral", StringComparison.OrdinalIgnoreCase))) return false;
        var pickup = pin.QuestPhase == "Pickup" || pin.QuestStart && pin.QuestPhase != "TurnIn";
        if (pin.QuestId is { } pickupId && pickup && character is not null)
        {
            if (character.Sections.GetValueOrDefault("quests") is { Status: "available" or "partial", Data: { } log }
                && log["active"] is JsonArray accepted && accepted.Any(row => Integer(row?["id"]) == pickupId)) return false;
            if (PickupAlreadyCompleted(character, pickupId)) return false;
        }
        if (pin.QuestId is { } questId && !pickup)
        {
            var quests = character?.Sections.GetValueOrDefault("quests");
            if (quests?.Status is not ("available" or "partial") || quests.Data?["active"] is not JsonArray active) return false;
            var row = active.FirstOrDefault(entry => Integer(entry?["id"]) == questId);
            if (row is null)
            {
                if (!allowUnacceptedPhase) return false;
            }
            else
            {
                if (allowUnacceptedPhase || QuestActions.Failed(row)) return false;
                var complete = QuestActions.Ready(row);
                if (complete && pin.QuestPhase == "Objective" || !complete && pin.QuestPhase == "TurnIn" && !allowPendingTurnIn)
                    return false;
            }
        }
        // Only a locally projected taxi observation can supply missing Retail eligibility.
        if (pin.Category == "Flight" && !pin.Personal && string.IsNullOrWhiteSpace(pin.Faction)
            && !(pin.LearnedRetailFlight && GameProduct.Retail(character) && pin.CharacterId == character?.CharacterId
                && pin.FlightUndiscovered == false)) return false;
        if (pin.Category is "Mining" or "Herbalism")
        {
            if (Gathering(pin,character)==GatheringState.Hidden) return false;
        }
        else if (pin.RequiredSkillId is > 0 && !HasProfession(character,pin.RequiredSkillId.Value)) return false;
        var section = character?.Sections.GetValueOrDefault("character");
        var data = section?.Status is "available" or "partial" ? section.Data : null;
        bool Matches(string? restriction, string field) => string.IsNullOrWhiteSpace(restriction)
            || restriction.Equals("Any", StringComparison.OrdinalIgnoreCase) || restriction.Equals("Neutral", StringComparison.OrdinalIgnoreCase)
            || restriction.Equals(Text(data?[field]), StringComparison.OrdinalIgnoreCase);
        if (!Matches(pin.Faction, "faction") || !Matches(pin.ClassToken, "classToken")) return false;
        var level = Integer(data?["level"]);
        if (pin.MinimumLevel is > 0 && (level is null || level < pin.MinimumLevel)) return false;
        if (pin.MaximumLevel is > 0 && (level is null || level > pin.MaximumLevel)) return false;
        return true;
    }
    internal static bool PickupAlreadyCompleted(CharacterState character, int questId)
    {
        var completed = character.Sections.GetValueOrDefault("completedQuests");
        var at = completed is { Status: "available" or "partial", Data: { } data }
            && data["historicalCompletedIds"] is JsonArray ids && ids.Any(id => Integer(id) == questId)
            ? completed.ObservedAt : 0;
        at = Math.Max(at, character.History.Where(entry => entry.Event.Kind == "quest_turned_in"
            && entry.Event.Key == questId.ToString()).Select(entry => entry.Event.ObservedAt).DefaultIfEmpty().Max());
        if (at <= 0) return false;
        // Historical flags can suppress an obsolete offer, but cannot complete a checklist.
        // A newly observed offer can establish availability again (for example a repeatable quest).
        return !(character.MapObservation?.ObservedAt >= at && PlayerMapSnapshot.From(character).Points.Any(pin =>
            pin.Category == "Quest" && pin.QuestId == questId && pin.QuestPhase == "Pickup"));
    }
    internal static bool ServiceStopNeeded(MapPoi pin, CharacterState? character)
    {
        // Only a selected, current stop can expose a conditional service; cached locations alone cannot.
        if (!pin.NextStep || character is null || !character.AdviceMapPins.Any(p => p.Id == pin.Id && p.Category == pin.Category && p.NextStep)
            || string.IsNullOrWhiteSpace(BriefingPresentation.From(character.Advice, character).Advice.NextSteps)) return false;
        if (character.AssessedSections.Count == 0) return true;
        // Recheck need after inventory changes or a training purchase/rank/spell observation.
        string[] relevant = pin.Category switch
        {
            "Mailbox" => ["inventory"],
            "Trainer" => ["character", "professions", "spells", "recipes"],
            _ => []
        };
        return relevant.All(name =>
        {
            var assessed = character.AssessedSections.GetValueOrDefault(name);
            var current = character.Sections.GetValueOrDefault(name);
            return assessed?.Status == current?.Status && JsonNode.DeepEquals(assessed?.Data, current?.Data);
        });
    }
    private static int? Integer(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
