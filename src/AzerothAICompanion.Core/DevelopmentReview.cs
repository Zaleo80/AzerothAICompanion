using System.Text;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record SlotChange(int Slot, string Name, int? Before, int? After, int? LevelChange, bool VariantChanged, Dictionary<string, double> StatChanges);
public sealed record EquipmentCheck(string ObjectiveId, string Role, string Investment, string Status,
    List<string> Met, List<string> Missing, List<string> Unknown);

/// <summary>Exact player targets and comparable observations. The encounter assessment remains researched reasoning.</summary>
public static class DevelopmentReview
{
    public static readonly string[] Investments = ["Unspecified", "Comfortable", "Prepared", "Competitive", "Optimized", "Completionist"];

    public static (int Slot, int Id)? ParseSlot(string target) =>
        target.Split(':') is [var position, var identity] && int.TryParse(position, out var slot) && slot is >= 0 and <= 19
        && int.TryParse(identity, out var id) && id > 0 ? (slot, id) : null;

    private static int? Number(JsonNode? n) => int.TryParse(n?.ToString(), out var x) && x >= 0 ? x : null;
    private static JsonObject? Available(CharacterState state, string name) =>
        state.Sections.GetValueOrDefault(name) is { Status: "available" or "partial", Data: { } data } ? data : null;

    private static IEnumerable<JsonObject> Rows(JsonObject? data, string key) =>
        (data?[key] as JsonArray ?? []).OfType<JsonObject>();

    internal static long? Measure(ObjectiveCriterion c, JsonObject data)
    {
        if (c.Kind == "EquipmentSet")
        {
            var set = Rows(data, "sets").Where(r => r["id"]?.ToString() == c.Target).Take(2).ToList();
            return set.Count == 1 ? set[0]["isEquipped"]?.ToString() switch { "true" => 1, "false" => 0, _ => null } : null;
        }
        var target = ParseSlot(c.Target);
        var position = target?.Slot ?? (int.TryParse(c.Target, out var index) ? index : -1);
        var slots = Rows(data, "slots").Where(r => Number(r["slot"]) == position).Take(2).ToList();
        if (slots.Count != 1) return null;
        var slot = slots[0];
        var id = Number(slot["itemId"]);
        if (slot["empty"]?.ToString() == "true") return id is null ? 0 : null;
        if (id is null or 0) return null;
        if (c.Kind == "SlotItem") return id == target?.Id ? 1 : 0;
        if (c.Kind == "SlotEnchant") return Number(slot["enchantId"]) is { } enchant ? enchant == target?.Id ? 1 : 0 : null;
        return slot["informationPending"]?.ToString() == "true" ? null : Number(slot["itemLevel"]);
    }

    public static List<EquipmentCheck> Targets(CharacterState state)
    {
        var result = new List<EquipmentCheck>();
        var client = SqliteKnowledgeStore.ClientKey(state);
        foreach (var item in state.Objectives.Items.Where(item => item.Status is ObjectiveStatus.Active or ObjectiveStatus.Blocked
            && GameplayProgression.Applicable(state, item)))
        {
            List<string> met = [], missing = [], unknown = [];
            foreach (var criterion in item.Definition.Criteria ?? [])
            {
                if (criterion.Kind is not ("SlotItem" or "SlotLevel" or "SlotEnchant" or "EquipmentSet" or "EquippedItem")) continue;
                var data = Available(state, criterion.Kind == "EquipmentSet" ? "equipmentSets" : "equipment");
                long? value = null;
                if (client is not null && item.CriteriaClientKey == client && data is not null)
                {
                    if (criterion.Kind == "EquippedItem")
                    {
                        if (Rows(data, "slots").Any(r => r["itemId"]?.ToString() == criterion.Target)) value = 1;
                    }
                    else value = Measure(criterion, data);
                }
                (value is null ? unknown : value >= criterion.Minimum ? met : missing).Add(criterion.Id);
            }
            if (met.Count + missing.Count + unknown.Count == 0) continue;
            result.Add(new(item.Id, item.Definition.Role, item.Definition.Investment,
                missing.Count > 0 ? "Below target" : unknown.Count > 0 ? "Unverified" : "Gear targets met", met, missing, unknown));
        }
        return result;
    }

    public static List<SlotChange> Changes(CharacterState state)
    {
        var changes = new List<SlotChange>();
        var prior = state with { Sections = state.AssessedSections };
        if (SqliteKnowledgeStore.ClientKey(state) is not { } client || SqliteKnowledgeStore.ClientKey(prior) != client) return changes;
        var previous = Rows(Available(prior, "equipment"), "slots").ToList();
        foreach (var slot in Rows(Available(state, "equipment"), "slots").Take(20))
        {
            if (Number(slot["slot"]) is not { } position) continue;
            var matches = previous.Where(r => Number(r["slot"]) == position).Take(2).ToList();
            if (matches.Count != 1) continue;
            var old = matches[0];
            var before = Number(old["itemId"]);
            var after = Number(slot["itemId"]);
            if (before is null && old["empty"]?.ToString() != "true" || after is null && slot["empty"]?.ToString() != "true") continue;
            var variantChanged = before == after && before.HasValue && old["link"]?.ToString() is { Length: > 0 } link
                && slot["link"]?.ToString() is { Length: > 0 } current && current != link;
            if (before == after && !variantChanged) continue;
            var delta = Number(slot["itemLevel"]) - Number(old["itemLevel"]);
            var stats = new Dictionary<string, double>();
            if (slot["statsStatus"]?.ToString() == "available" && old["statsStatus"]?.ToString() == "available"
                && slot["stats"] is JsonObject currentStats && old["stats"] is JsonObject priorStats)
                foreach (var (key, value) in currentStats)
                {
                    if (key.Length <= 80 && value is JsonValue next && priorStats[key] is JsonValue priorValue
                        && next.TryGetValue<double>(out var x) && priorValue.TryGetValue<double>(out var y)
                        && x != y && double.IsFinite(x - y)) stats[key] = x - y;
                    if (stats.Count == 8) break;
                }
            changes.Add(new(position, slot["slotName"]?.ToString() ?? position.ToString(), before, after, delta, variantChanged, stats));
        }
        return changes;
    }

    public static object Summary(CharacterState state)
    {
        var checks = Targets(state);
        var visits = WorldProgress.Visits(state).ToList();
        return new
        {
            targets = checks.Take(16), targetCount = checks.Count, changesSinceAssessment = Changes(state),
            wornSets = Rows(Available(state, "equipmentSets"), "sets").Where(s => s["isEquipped"]?.ToString() == "true").Select(s => s["id"]).Take(32),
            mapsVisited = visits.Select(v => v.MapId).Distinct().Count(), recordedPlaces = visits.Count,
            policy = "In activityReadiness distinguish outlevelling from outgearing the encounter for this role. State confidence and gaps. Explain consequential risks or changed readiness in gearAdvice. Compare sourced demands with stats, sets, enchants, resistances, utility, proficiency, consumables, party, mastery and risk. Never infer safety from item levels, targets or prior entry. At cap improve capabilities or tactics instead of waiting for levels. In gearAdvice weigh useful lifetime, alternatives, sources, costs, effort and competing goals. Stop at player targets. Query observations for equipment, equipmentSets, professions (skills), spells, stablePets, mounts and visit/ history as relevant. Reconcile class quests, missing ranks, alternate builds, skill training, pets, mounts, riding, travel items, teleports and portals against intended roles. Separate gear set bonuses from saved outfits. Journal ownership does not establish usability. Visits and map artwork cannot establish discovery completeness. Keep landmarks, secrets and unobserved visits conditional."
        };
    }

    public static string Describe(CharacterState state)
    {
        var text = new StringBuilder("Equipment targets by role\r\n");
        var checks = Targets(state);
        if (checks.Count == 0) text.AppendLine("Set a slot, item, enchant or set target in Objectives.");
        foreach (var check in checks)
        {
            var definition = state.Objectives.Items.Single(o => o.Id == check.ObjectiveId).Definition;
            text.AppendLine($"{definition.Title}  {check.Role}  ·  {check.Investment}  ·  {check.Status}");
            foreach (var criterion in definition.Criteria ?? [])
            {
                var label = check.Met.Contains(criterion.Id) ? "Met" : check.Missing.Contains(criterion.Id) ? "Below target" :
                    check.Unknown.Contains(criterion.Id) ? "Unknown" : null;
                if (label is not null) text.AppendLine($"  {label} — {criterion.Description}");
            }
        }
        text.AppendLine().AppendLine("Worn equipment");
        foreach (var slot in Rows(Available(state, "equipment"), "slots"))
            text.AppendLine($"[{slot["slot"]}] {slot["slotName"]}  {slot["name"] ?? slot["itemId"]}  " +
                (slot["empty"]?.ToString() == "true" ? "Empty" : $"Item {slot["itemId"]} · level {slot["itemLevel"]} · enchant {slot["enchantId"]?.ToString() ?? "unknown"}"));
        foreach (var set in Rows(Available(state, "equipmentSets"), "sets"))
            text.AppendLine($"Set {set["id"]}  {set["name"]}" + (set["isEquipped"]?.ToString() == "true" ? " (worn)" : ""));
        foreach (var change in Changes(state))
            text.AppendLine($"Changed since assessment — {change.Name}  {change.Before} → {change.After}" + (change.VariantChanged ? " (variant changed)" : "")
                + string.Concat(change.StatChanges.Select(pair => $"  {pair.Key} {pair.Value:+0.##;-0.##;0}")));
        text.AppendLine().AppendLine("Observed skills");
        foreach (var row in Rows(Available(state, "professions"), "observedSkillLines"))
            text.AppendLine($"[{row["skillId"]}] {row["name"]}  {row["rank"]}/{row["maximumRank"]}");
        foreach (var pet in Rows(Available(state, "stablePets"), "pets"))
            text.AppendLine($"Pet {pet["id"]}  {pet["name"]} · level {pet["level"]}");
        foreach (var mount in Rows(Available(state, "mounts"), "collected"))
            text.AppendLine($"Mount {mount["id"]}  {mount["name"]}");
        var talents = Available(state, "talents");
        text.AppendLine().AppendLine("Observed talents  " + talents?["name"]);
        if (talents?["hasStagedChanges"]?.ToString() != "false")
            text.AppendLine("Committed allocation unconfirmed.");
        else foreach (var node in Rows(talents, "allocatedNodes"))
            text.AppendLine($"[{node["nodeId"]}] {node["nameOverride"] ?? node["spellId"]}  {node["ranksPurchased"]}/{node["maximumRanks"]}");
        text.AppendLine().AppendLine("Visible learned spells and ranks");
        foreach (var spell in Rows(Available(state, "spells"), "known"))
            text.AppendLine($"[{spell["spellId"]}] {spell["name"]}  {spell["rank"]}");
        text.AppendLine().AppendLine("Last gear advice").AppendLine(string.IsNullOrWhiteSpace(state.Advice.Gear) ? "No advice available." : state.Advice.Gear);
        return text.ToString();
    }
}
