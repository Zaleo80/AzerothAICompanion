using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record CompletedCycle(long CompletedAt, string Source, ObjectiveDefinition Definition, List<ObjectiveEvidence> Evidence, int? LevelCap);

/// <summary>Allowlisted, positive evidence for the selected character. No inferred catalogue completion.</summary>
public static class ProgressionEvidence
{
    public static readonly IReadOnlyList<string> Kinds = Array.AsReadOnly(new[]
    {
        "Level", "MaximumLevel", "Gold", "CarriedItem", "EquippedItem", "FreeSlots", "Profession",
        "Spell", "Talent", "Recipe", "Flight", "ReputationStanding", "LegacyChallenge",
        "FlightNetwork", "VisitMap", "VisitSubzone", "Mount", "PetLevel", "Skill",
        "SlotItem", "SlotLevel", "SlotEnchant", "EquipmentSet",
        "QuestHistory", "CollectedItem", "Title", "Companion", "LegacyPerk", "ReputationPoints", "ProfessionMastery", "CraftStock", "Durability",
        "Encounter", "DungeonReward", "Honor", "HonorLevel", "PvPMatch", "AccountLegacy"
    });

    public static bool Valid(ObjectiveCriterion c)
    {
        if (c.Target is null || c.Minimum is < 1 or > 1_000_000_000_000) return false;
        if (c.Kind is "Manual" or "QuestPhase") return c.Minimum == 1 && c.Target == "";
        if (!Kinds.Contains(c.Kind) || c.QuestId != 0 || c.Phase != "") return false;
        if (c.Kind is ("MaximumLevel" or "EquippedItem" or "Spell" or "Recipe" or "Flight" or "LegacyChallenge" or "FlightNetwork"
            or "Encounter" or "DungeonReward" or "PvPMatch" or "AccountLegacy" or "QuestHistory" or "CollectedItem" or "Title" or "Companion" or "Mount" or "VisitMap" or "VisitSubzone" or "SlotItem" or "SlotEnchant" or "EquipmentSet") && c.Minimum != 1) return false;
        return c.Kind switch
        {
            "SlotItem" or "SlotEnchant" => DevelopmentReview.ParseSlot(c.Target) is not null,
            "Encounter" or "DungeonReward" => ActivityReview.ValidTarget(c.Target),
            "Honor" or "HonorLevel" or "PvPMatch" => c.Target == "",
            "Durability" => c.Target == "" && c.Minimum <= 100,
            "ProfessionMastery" => c.Minimum > 1 && int.TryParse(c.Target, out var skill) && skill > 0 && skill.ToString() == c.Target,
            "SlotLevel" => int.TryParse(c.Target, out var slot) && slot is >= 0 and <= 19,
            "EquipmentSet" => int.TryParse(c.Target, out var set) && set >= 0,
            "VisitSubzone" => c.Target.Split(':', 2) is [var map, { Length: > 0 and <= 256 }] && int.TryParse(map, out var key) && key > 0,
            "Level" or "MaximumLevel" or "Gold" or "FreeSlots" or "FlightNetwork" => c.Target == "",
            "Flight" => c.Target.Length is > 0 and <= 100 && c.Target.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is ':' or '-' or '_'),
            _ => int.TryParse(c.Target, out var id) && id > 0 && id.ToString() == c.Target
        };
    }

    private static long? Number(JsonNode? value) => long.TryParse(value?.ToString(), out var n) && n >= 0 ? n : null;

    internal static (bool? Met, ObjectiveEvidence? Proof) Check(CharacterState state, ObjectiveCriterion criterion,
        string sourceId, long since, long now)
    {
        var client = SqliteKnowledgeStore.ClientKey(state);
        if (client is null || state.SessionId.Length == 0) return default;
        if (criterion.Kind == "FlightNetwork")
        {
            var proof = WorldProgress.ConfirmNetwork(state, criterion.Id, sourceId, since, now);
            return (proof is null ? null : true, proof);
        }
        ObservedSkill? skill = null;
        if (GameProduct.Retail(state) && criterion.Kind is "Profession" or "Skill" or "ProfessionMastery")
        {
            skill = ObservedSkills.Read(state).FirstOrDefault(s => s.Id.ToString() == criterion.Target);
            if (skill is null) return default;
        }
        var name = skill?.Section ?? criterion.Kind switch
        {
            "CarriedItem" or "CraftStock" or "CollectedItem" or "FreeSlots" => "inventory", "EquippedItem" or "Durability" => "equipment",
            "Honor" or "HonorLevel" => "activities",
            "QuestHistory" => "completedQuests", "Title" => "titles", "Companion" => "companions", "LegacyPerk" or "AccountLegacy" => "legacy",
            "ProfessionMastery" => "professions", "ReputationPoints" => "reputation",
            "VisitMap" or "VisitSubzone" => "discovery", "Mount" => "mounts", "PetLevel" => "stablePets",
            "SlotItem" or "SlotLevel" or "SlotEnchant" => "equipment", "EquipmentSet" => "equipmentSets",
            "Profession" or "Skill" => "professions", "Spell" => "spells", "Talent" => "talents",
            "Recipe" => "recipes", "Flight" => "travel", "ReputationStanding" => "reputation",
            "LegacyChallenge" => "legacy", _ => "character"
        };
        if (state.Sections.GetValueOrDefault(name) is not { Status: "available" or "partial", Data: { } data } section)
            return default;
        var at = section.ObservedAt;
        var target = criterion.Target;
        JsonObject? Row(string rows, string key) => (data[rows] as JsonArray)?.OfType<JsonObject>()
            .FirstOrDefault(row => row[key]?.ToString() == target);
        long? amount;
        switch (criterion.Kind)
        {
            case "MaximumLevel":
                amount = GameplayProgression.Context(state).Mode switch { "EndGame" => 1, "Levelling" => 0, _ => null };
                break;
            case "Level": amount = Number(data["level"]); break;
            case "Gold": amount = Number(data["moneyCopper"]); break;
            case "FreeSlots": amount = Number(data["freeSlots"]); break;
            case "Honor": amount = Number(data["honor"]); break;
            case "HonorLevel": amount = Number(data["honorLevel"]); break;
            case "QuestHistory":
                if ((data["historicalCompletedIds"] as JsonArray)?.Any(n => n?.ToString() == target) != true) return default;
                amount = 1;
                break;
            case "Companion":
            case "Title": amount = Row("known", "id") is null ? null : 1; break;
            case "LegacyPerk":
                var allocations = (data["trees"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(t => t["status"]?.ToString() is "available" or "partial" && t["data"]?["hasStagedChanges"]?.ToString() == "false")
                    .SelectMany(t => (t["data"]?["allocatedNodes"] as JsonArray ?? []).OfType<JsonObject>())
                    .Where(n => n["nodeId"]?.ToString() == target).Take(2).ToList();
                amount = allocations.Count == 1 ? Number(allocations[0]["ranksPurchased"]) : null;
                break;
            case "Durability":
                amount = CraftPlanning.MinimumDurability(section);
                break;
            case "ReputationPoints": amount = Number(Row("observedFactions", "factionId")?["reputation"]); break;
            case "CollectedItem":
            case "CraftStock":
            case "CarriedItem":
                amount = StrategicResources.CarriedItems(state).GetValueOrDefault(int.Parse(target));
                if (amount < criterion.Minimum && (section.Status != "available" || data["contents"] is not JsonArray)) return default;
                break;
            case "VisitMap":
            case "VisitSubzone":
                if (data["onTaxi"]?.ToString() != "false") return default;
                var place = target.Split(':', 2);
                if (data["mapId"]?.ToString() != place[0] || place.Length > 1 && data["subzone"]?.ToString() != place[1]) return default;
                amount = 1;
                break;
            case "Mount": amount = Row("collected", "id") is null ? null : 1; break;
            case "PetLevel": amount = Number(Row("pets", "id")?["level"]); break;
            case "SlotItem":
            case "SlotLevel":
            case "SlotEnchant":
            case "EquipmentSet":
                amount = DevelopmentReview.Measure(criterion, data);
                break;
            case "ProfessionMastery":
            case "Skill":
            case "Profession": amount = skill?.Rank ?? Number(Row("observedSkillLines", "skillId")?["rank"]); break;
            case "ReputationStanding": amount = Number(Row("observedFactions", "factionId")?["standing"]); break;
            case "Spell": amount = Row("known", "spellId") is null ? null : 1; break;
            case "EquippedItem": amount = Row("slots", "itemId") is null ? null : 1; break;
            case "AccountLegacy":
                amount = Row("challenges", "id")?["completed"]?.ToString() == "true" ? 1 : null;
                break;
            case "LegacyChallenge":
                amount = Row("challenges", "id")?["earnedByMe"]?.ToString() == "true" ? 1 : null;
                break;
            case "Talent":
                if (data["hasStagedChanges"]?.ToString() != "false") return default;
                var node = Row("allocatedNodes", "nodeId");
                amount = Number(node?["ranksPurchased"] ?? node?["currentRank"]);
                break;
            case "Recipe":
                if (data["observedClient"] is JsonObject origin && CraftPlanning.Client(origin) != client) return default;
                var recipe = (data["professions"] as JsonObject)?.Select(pair => pair.Value as JsonObject)
                    .Select(p => (p?["knownById"] as JsonObject)?[target] as JsonObject)
                    .FirstOrDefault(row => row?["recipeId"]?.ToString() == target);
                at = Number(recipe?["observedAt"]) ?? 0;
                amount = 1;
                break;
            case "Flight":
                var flight = TravelEvidence.Merge(state).Flights.FirstOrDefault(row => row.Id == target
                    && row.Undiscovered == false && row.Evidence is "TaxiWindow" or "TaxiQuote"
                    && row.SourceClientKey == client);
                if (flight is null) return default;
                at = flight.ObservedAt;
                amount = 1;
                break;
            default: return default;
        }
        if (at <= 0 || at < since || at > now + 300 || at > section.ObservedAt || amount is null) return default;
        if (amount < criterion.Minimum) return (false, null);
        return (true, new(criterion.Id, client, state.SessionId, at, sourceId, RecommendationLifecycle.SectionHash(state, name)));
    }

    internal static PlayerObjective Reopen(PlayerObjective item, string client, long now) => item with
    {
        Cycles = [.. item.Cycles, new(item.CompletedAt, item.CompletionSource, item.Definition, item.Evidence, item.CompletedLevelCap)],
        CompletedLevelCap = null, ResetAt = null,
        Status = ObjectiveStatus.Active, CompletedAt = 0, CompletionSource = "", Evidence = [],
        AcceptedAt = now, CriteriaClientKey = client, UpdatedAt = Math.Max(now, item.UpdatedAt), Revision = item.Revision + 1
    };

    internal static bool Due(CharacterState state, PlayerObjective item, string sourceId, long now)
    {
        if (item.Status != ObjectiveStatus.Completed || !PlayerObjectives.InScope(item, state, now)
            || SqliteKnowledgeStore.ClientKey(state) is null) return false;
        if (WorldProgress.Expanded(state, item)) return true;
        if (item.ResetAt is { } reset && item.CriteriaClientKey == SqliteKnowledgeStore.ClientKey(state) && now >= reset) return true;
        if (item.Definition.Maintain && item.CriteriaClientKey != SqliteKnowledgeStore.ClientKey(state)) return false;
        if (item.Definition.RepeatHours > 0)
            return now - item.CompletedAt >= item.Definition.RepeatHours * 3600L;
        return (item.Definition.Criteria ?? []).Any(c => (item.Definition.Maintain || c.Kind == "MaximumLevel"
                && item.CompletedLevelCap is { } past && GameplayProgression.Context(state).MaximumLevel > past)
            && Check(state, c, sourceId, item.CompletedAt + 1, now).Met == false);
    }
}
