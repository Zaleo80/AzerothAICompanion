using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record MarketAsk(int ItemId, bool Commodity, long Copper, long Quantity, long ObservedAt,
    string ClientKey, string Session, string Export, string? ItemLink);
public sealed record MaterialNeed(int ItemId, long Required, long Carried, long Reserved, long Used,
    long Shortfall, int? Recipe, long? Crafts, long? RecipeObservedAt, long? UnitAsk, long? AskAt);
public sealed record ProductionPlan(int ItemId, long Desired, bool FullInventory, List<MaterialNeed> Materials,
    string? Uncertainty, decimal? InputAskCopper, decimal? GrossSpreadCopper);

// A scenario for a stock target. It neither claims a craft occurred nor places an order.
public static class CraftPlanning
{
    internal static string Client(JsonObject data) => $"{data["flavor"]}/{data["version"]}/{data["build"]}";
    internal static int Positive(JsonNode? n) => int.TryParse(n?.ToString(), out var x) && x > 0 ? x : 0;
    internal static IEnumerable<JsonObject> Rows(JsonNode? n) => (n as JsonArray ?? []).OfType<JsonObject>();

    public static CharacterState Observe(CharacterState state, string export, long now)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not { } client ||
            state.Sections.GetValueOrDefault("auctions") is not { Status: "available" or "partial", Data: { } data } section
            || section.ObservedAt <= 0 || section.ObservedAt > now + 300
            || data["observedClient"] is not JsonObject origin || Client(origin) != client
            || data["query"] is not JsonObject query || query["kind"]?.ToString() is not ("commodity" or "item")) return state;
        var commodity = query["kind"]!.ToString() == "commodity";
        var id = Positive(commodity ? query["itemId"] : (query["itemKey"] as JsonObject)?["itemID"]);
        if (id == 0) return state;
        var history = state.MarketHistory.ToList();
        foreach (var row in Rows(data["results"]).Take(64))
        {
            var quantity = Positive(row["quantity"]);
            var link = commodity ? null : row["itemLink"]?.ToString();
            if (quantity == 0 || link?.Length > 1024 ||
                !long.TryParse(row[commodity ? "unitPriceCopper" : "buyoutCopper"]?.ToString(), out var copper)
                || copper is <= 0 or > 1_000_000_000_000) continue;
            if (history.Any(h => h.ClientKey == client && h.ItemId == id && h.Commodity == commodity &&
                h.ObservedAt == section.ObservedAt && h.Copper == copper && h.Quantity == quantity && h.ItemLink == link)) continue;
            history.Add(new(id, commodity, copper, quantity, section.ObservedAt, client, state.SessionId, export, link));
        }
        return state with { MarketHistory = history.OrderByDescending(row => row.ObservedAt).Take(512).ToList() };
    }

    internal static long? MinimumDurability(ObservedSection equipment)
    {
        long? lowest = null;
        if (equipment.Data?["durabilityChecked"]?.ToString() != "true") return null;
        foreach (var row in Rows(equipment.Data["slots"]))
        {
            if (row["maximumDurability"] is null && row["durability"] is null) continue;
            var max = Positive(row["maximumDurability"]);
            if (!int.TryParse(row["durability"]?.ToString(), out var value) || value < 0 || value > max || max == 0) return null;
            lowest = Math.Min(lowest ?? 100, 100L * value / max);
        }
        return lowest;
    }

    internal static IEnumerable<JsonObject> Recipes(CharacterState state) =>
        RecipeRows(state).Select(entry => entry.Recipe);

    internal static IEnumerable<(string Book, string? Name, JsonObject Recipe, long At)> RecipeRows(
        CharacterState state, ObservedSection? observation = null)
    {
        if ((observation ?? state.Sections.GetValueOrDefault("recipes")) is not { Status: "available" or "partial" or "stale", Data: { } data } section
            || data["observedClient"] is not JsonObject origin || Client(origin) != SqliteKnowledgeStore.ClientKey(state)
            || data["professions"] is not JsonObject professions) yield break;
        foreach (var (book, skill) in professions)
            if ((skill as JsonObject)?["knownById"] is JsonObject known)
                foreach (var (key, entry) in known)
                    if (entry is JsonObject row && Positive(row["recipeId"]).ToString() == key && key != "0"
                        && long.TryParse(row["observedAt"]?.ToString(), out var at) && at > 0 && at <= section.ObservedAt)
                        yield return (book, skill?["name"]?.ToString(), row, at);
    }

    private static IEnumerable<(int Item, int Quantity)> FixedInputs(JsonArray slots, int id)
    {
        var included = false;
        foreach (var value in slots)
        {
            if (value is JsonObject optional && optional["required"]?.ToString() == "false") continue;
            if (value is not JsonObject slot || slot["required"]?.ToString() != "true"
                || slot["variableQuantities"] is not (null or JsonArray { Count: 0 })
                || slot["reagents"] is not JsonArray { Count: 1 } alternatives || alternatives[0] is not JsonObject reagent
                || reagent["currencyID"] is not null || Positive(reagent["itemID"]) == 0 || Positive(slot["quantityRequired"]) == 0)
                throw new InvalidDataException($"Resolve variable or alternative ingredients for item {id}.");
            included = true;
            yield return (Positive(reagent["itemID"]), Positive(slot["quantityRequired"]));
        }
        if (!included) throw new InvalidDataException("Required ingredients unconfirmed.");
    }

    internal static Dictionary<int, long>? CarriedInputs(JsonObject recipe, IReadOnlyDictionary<int, long> available)
    {
        if (recipe["reagents"] is not JsonArray slots) return null;
        try
        {
            var amounts = FixedInputs(slots, Positive(recipe["outputItemId"]))
                .GroupBy(i => i.Item).ToDictionary(g => g.Key, g => g.Sum(i => (long)i.Quantity));
            return amounts.All(pair => available.GetValueOrDefault(pair.Key) >= pair.Value) ? amounts : null;
        }
        catch (InvalidDataException) { return null; }
    }

    public static ProductionPlan Plan(CharacterState state, int item, long desired, long now)
    {
        var resources = StrategicResources.Capture(state, now);
        var inventory = state.Sections.GetValueOrDefault("inventory") is { Status: "available", Data: { } bags } && bags["contents"] is JsonArray;
        var available = new Dictionary<int,long>(resources.AvailableItems);
        var recipes = Recipes(state).Where(r => Positive(r["outputItemId"]) > 0).ToLookup(r => Positive(r["outputItemId"]));
        var client = SqliteKnowledgeStore.ClientKey(state);
        var asks = state.MarketHistory.Where(a => a.ClientKey == client && a.Commodity && a.ObservedAt <= now)
            .GroupBy(a => a.ItemId).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.ObservedAt).ThenBy(a => a.Copper).First());
        List<MaterialNeed> needs = [];
        HashSet<int> path = [];
        decimal? inputs = 0;
        void Require(int id, long required)
        {
            if (path.Count >= 8 || needs.Count >= 64 || required is <= 0 or > 1_000_000_000_000 || !path.Add(id))
                throw new InvalidDataException("Cyclic or excessive production dependency.");
            var free = available.GetValueOrDefault(id);
            var used = Math.Min(required, free);
            available[id] = free - used;
            var shortage = required - used;
            var options = recipes[id].Take(2).ToList();
            var quote = asks.GetValueOrDefault(id);
            var line = new MaterialNeed(id, required, resources.CarriedItems.GetValueOrDefault(id),
                resources.ItemReservations.GetValueOrDefault(id), used, shortage, null, null, null, quote?.Copper, quote?.ObservedAt);
            needs.Add(line);
            if (shortage > 0 && options.Count == 1)
            {
                var recipe = options[0];
                var yield = Positive(recipe["minimumOutput"]);
                if (yield == 0 || yield > Positive(recipe["outputQuantity"]) || recipe["reagents"] is not JsonArray { Count: > 0 and <= 64 } slots)
                    throw new InvalidDataException($"Verify yield and reagents for item {id}.");
                var count = (shortage + yield - 1) / yield;
                needs[^1] = line with { Recipe = Positive(recipe["recipeId"]), Crafts = count,
                    RecipeObservedAt = long.Parse(recipe["observedAt"]!.ToString()) };
                foreach (var input in FixedInputs(slots, id))
                    Require(input.Item, checked(count * input.Quantity));
                available[id] += count * yield - shortage;
            }
            else if (shortage > 0)
            {
                if (options.Count > 1 || id == item) throw new InvalidDataException($"Select or verify a learned recipe for item {id}.");
                inputs += (decimal?)quote?.Copper * shortage;
            }
            path.Remove(id);
        }
        try { Require(item, desired); }
        catch (Exception e) when (e is InvalidDataException or OverflowException)
        {
            return new(item, desired, inventory, needs, e.Message, null, null);
        }
        var output = needs[0];
        // Spread only for fully priced new inputs. Owned stock has an unknown opportunity cost.
        if (!inventory) inputs = null;
        var spread = output.Crafts > 0 && needs.Skip(1).All(n => n.Used == 0)
            ? (decimal?)output.UnitAsk * output.Shortfall - inputs : null;
        return new(item, desired, inventory, needs, inventory ? null : "Partial inventory. Quantities use observed stock only.", inputs, spread);
    }
}
