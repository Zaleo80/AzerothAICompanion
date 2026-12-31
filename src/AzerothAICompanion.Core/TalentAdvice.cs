using System.Globalization;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class TalentAdvice
{
    internal static HashSet<string> Unverified(CharacterState state, List<StrategicOpportunity> opportunities)
    {
        var purchases = opportunities.Where(member => member is { AdviceStep: > 0 } &&
            (member.Domain == "Talents" || member.OutcomeCriteria?.Any(outcome => outcome?.Kind == "Talent") == true))
            .GroupBy(member => member.AdviceStep).OrderBy(step => step.Key).ToArray();
        HashSet<string> unverified = new(StringComparer.Ordinal);
        if (purchases.Length == 0) return unverified;

        var talents = state.Sections.GetValueOrDefault("talents");
        var data = talents?.Data;
        var level = Number(state.Sections.GetValueOrDefault("character")?.Data?["level"]);
        var choices = SqliteKnowledgeStore.ClientKey(state) is { } client && level is >= 10 &&
            talents is { Status: "available" or "partial", ObservedAt: > 0 } &&
            data?["hasStagedChanges"] is JsonValue staged && staged.TryGetValue<bool>(out var pending) && !pending &&
            (data["observedClient"] is null || data["observedClient"] is JsonObject origin && CraftPlanning.Client(origin) == client)
                ? (data["purchasableEntries"] as JsonArray ?? []).OfType<JsonObject>().Take(64).ToLookup(row => Number(row["nodeId"]))
                : Array.Empty<JsonObject>().ToLookup(row => Number(row["nodeId"]));
        var balances = CompactAdviceContext.PointCurrencies(talents, nested: false).OfType<JsonObject>()
            .Where(row => Number(row["quantity"]) is > 0 && row["hasStagedChanges"] is JsonValue flag
                && flag.TryGetValue<bool>(out var hasStaged) && !hasStaged)
            .ToDictionary(row => Number(row["traitCurrencyId"])!.Value,
                row => (Remaining: (long)Number(row["quantity"])!.Value,
                    Trees: row["treeIds"]!.AsArray().Select(Number).ToHashSet()));
        var allocated = new HashSet<int>();
        foreach (var step in purchases)
        {
            var nodes = new HashSet<int>();
            var costs = new Dictionary<int, long>();
            if (!step.All(Verify) || costs.Any(cost => cost.Value > balances[cost.Key].Remaining))
            {
                unverified.UnionWith(step.Select(member => member.Id));
                continue;
            }

            allocated.UnionWith(nodes);
            foreach (var cost in costs)
            {
                var balance = balances[cost.Key];
                balances[cost.Key] = (balance.Remaining - cost.Value, balance.Trees);
            }

            bool Verify(StrategicOpportunity member)
            {
                var criteria = member.OutcomeCriteria?.Where(outcome => outcome?.Kind == "Talent").Take(2).ToArray();
                if (criteria is not [var criterion] ||
                    !int.TryParse(criterion.Target, NumberStyles.None, CultureInfo.InvariantCulture, out var node) ||
                    node <= 0 || allocated.Contains(node) || !nodes.Add(node) ||
                    choices[node].Take(2).ToArray() is not [var entry] ||
                    entry["canPurchase"] is not JsonValue canPurchase || !canPurchase.TryGetValue<bool>(out var eligible) || !eligible ||
                    Number(entry["currentRank"]) is not int rank || rank < 0 ||
                    Number(entry["maximumRanks"]) is not int maximum || rank >= maximum || criterion.Amount != rank + 1L ||
                    Number(entry["treeId"]) is not int tree || tree <= 0 ||
                    entry["costs"] is not JsonArray { Count: > 0 and <= 8 } entries) return false;

                foreach (var cost in entries)
                {
                    if (cost is not JsonObject row ||
                        Number(row["ID"]) is not int currency || Number(row["amount"]) is not int amount || amount <= 0 ||
                        !balances.TryGetValue(currency, out var balance) || !balance.Trees.Contains(tree)) return false;
                    costs[currency] = costs.GetValueOrDefault(currency) + amount;
                }
                return true;
            }
        }
        return unverified;
    }

    private static int? Number(JsonNode? value) =>
        value is JsonValue number && number.TryGetValue<int>(out var integer) ? integer : null;
}

