using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Typed projection of the optional activities extension. Leave the local observation untouched.
// Omitted fields, unavailable APIs and filtered lists say nothing about access or absence.
internal static class GameplayProbes
{
    private static long? Number(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var value) && value >= 0) return value;
        return v.TryGetValue<int>(out var i) && i >= 0 ? i : null;
    }
    private static int? Id(JsonNode? n) => Number(n) is > 0 and <= int.MaxValue and var id ? (int)id : null;
    private static bool? Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var flag) ? flag : null;
    private static IEnumerable<JsonObject> Rows(JsonNode? n, int limit) =>
        n is JsonArray rows && rows.Count <= limit ? rows.OfType<JsonObject>() : [];
    private static IEnumerable<JsonObject> Unique(JsonNode? n, int limit, string key) =>
        Rows(n, limit).GroupBy(row => Id(row[key])).Where(g => g.Key.HasValue && g.Count() == 1).Select(g => g.First());

    private static JsonObject? Snapshot(CharacterState state, long now)
    {
        if (state.Preferences.IsBankAlt || state.SessionId.Length == 0 ||
            SqliteKnowledgeStore.ClientKey(state) is not { } client || GameplayCoverage.IsRetail(client) is null ||
            GameplaySignals.Observed(state, client, now, "client") is null ||
            GameplaySignals.Observed(state, client, now, "activities")?["gameplay"] is not JsonObject data ||
            data["clientKey"]?.ToString() != client || Number(data["observedAt"]) != state.Sections["activities"].ObservedAt ||
            state.Sections["activities"].ObservedAt > now) return null;
        return data;
    }

    internal static int? Region(CharacterState state, long now) =>
        Id(Snapshot(state, now)?["regionId"]) is <= 6 and var region ? region : null;

    internal static IEnumerable<GameplaySignal> Capture(CharacterState state, long now)
    {
        if (Snapshot(state, now) is not { } data) yield break;
        var at = state.Sections["activities"].ObservedAt;
        var retail = GameProduct.Retail(state);
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        GameplaySignal Fact(string element, string evidence, string? target = null) =>
            new(element, "Observation", evidence, at, target);
        if (Flag(data["inGuild"]) is { } member)
            yield return Fact("Guilds", "Membership at observation only", $"member:{member}");
        foreach (var key in new[] { "duelRequestedAt", "duelFinishedAt" })
            if (Number(data[key]) is > 0 and var time && time <= at)
                yield return new("Duels", "Observation", "Notification only. Participation and result unknown", time, key);
        if (data["zonePvpType"]?.ToString() is { Length: > 0 and <= 32 } zone && zone.All(char.IsAsciiLetter)
            && (retail ? Flag(data["warModeActive"]) : Flag(data["pvpFlagged"])) is { } enabled)
            yield return Fact("WorldPvP", "Zone state only. Verify ruleset and objective",
                $"zone:{zone}/{(retail ? "warModeActive" : "flagged")}:{enabled}");
        foreach (var row in Unique(data["appearances"], 19, "sourceId"))
            if (Id(row["visualId"]) is { } visual && Flag(row["collected"]) == true)
                yield return Fact("Appearances", "Collected source only. Verify use and scope", $"source:{row["sourceId"]}/visual:{visual}");
        foreach (var row in Unique(data["toys"], 24, "itemId"))
            if (Flag(row["owned"]) == true)
                yield return Fact("Toys", "Owned only. Verify use restrictions", $"item:{row["itemId"]}");

        if (!retail)
        {
            foreach (var row in Unique(data["currencies"], 32, "currencyId"))
                if (Number(row["quantity"]) is <= int.MaxValue and var amount)
                    yield return Fact("Currencies", "Visible balance only", $"currency:{row["currencyId"]}/quantity:{amount}");
            yield break;
        }
        if (Flag(data["petBattle"]) == true)
            yield return Fact("PetBattles", "In battle at observation only. Species and outcome unknown");
        if (data["match"] is JsonObject active && Flag(active["active"]) == true)
            foreach (var s in Match(active, at, null)) yield return s;
        // The match end payload is self-contained. Never borrow active mode from a previous snapshot.
        foreach (var h in state.History.Where(h => h.SessionId == state.SessionId && h.Event.Kind == "match_finished"
            && h.Event.Sequence > 0 && h.Event.Key == "pvp" && h.Event.ObservedAt > 0 && h.Event.ObservedAt <= now).TakeLast(4))
            if (h.Event.Current is JsonObject current && current["sourceEvent"]?.ToString() == "PVP_MATCH_COMPLETE"
                && current["client"] is JsonObject origin && CraftPlanning.Client(origin) == client && current["match"] is JsonObject end)
                foreach (var s in Match(end, h.Event.ObservedAt, h.Event.Sequence)) yield return s;

        var ratings = Unique(data["ratings"], 8, "bracket").ToList();
        if (ratings.Select(r => Id(r["seasonId"])).Distinct().Count() == 1)
            foreach (var row in ratings)
            {
                var mode = Id(row["bracket"]) switch
                {
                    1 => "2v2", 2 => "3v3", 4 => "RatedBattleground", 7 => "SoloShuffle", 9 => "BattlegroundBlitz", _ => null
                };
                if (mode is not null && mode == row["mode"]?.ToString() && Id(row["seasonId"]) is { } season
                    && Number(row["rating"]) is <= int.MaxValue and var rating)
                    yield return Fact("PvPRanks", "Personal rating only. Verify reward threshold",
                        $"season:{season}/bracket:{row["bracket"]}/mode:{mode}/rating:{rating}");
            }
        foreach (var row in Unique(data["achievements"], 6, "id"))
        {
            var target = $"achievement:{row["id"]}";
            var personal = Flag(row["earnedByMe"]);
            if (Flag(row["completed"]) is not { } done || personal == true && !done) continue;
            if (personal == true)
                yield return new("Achievements", "Completion", "Personal achievement credit", at, target);
            else if (done)
                yield return Fact("Achievements", "Account credit only", target);
            foreach (var criterion in Unique(row["criteria"], 6, "id"))
                if (Flag(criterion["completed"]) == true)
                    yield return Fact("Achievements", "Criterion met. Personal credit unknown", $"{target}/criterion:{criterion["id"]}");
        }
        foreach (var order in Rows(data["orders"], 5))
        {
            if (Number(order["expiresAt"]) is not { } expiry || expiry <= now || expiry > 253402300799 ||
                Id(order["spellId"]) is not { } spell || Number(order["orderType"]) is not (<= int.MaxValue and var type)) continue;
            var target = $"spell:{spell}/type:{type}/expires:{expiry}";
            foreach (var key in new[] { "minQuality", "orderState" })
                if (Number(order[key]) is <= int.MaxValue and var value) target += $"/{key}:{value}";
            foreach (var input in Rows(order["reagents"], 6))
                if (Id(input["itemId"]) is { } item && Id(input["quantity"]) is { } quantity)
                    target += $"/item:{item}x{quantity}" + (Number(input["source"]) is <= int.MaxValue and var source ? $"@{source}" : "");
            yield return Fact("CraftingServices", "Loaded order and partial inputs only. Verify recipe, costs and availability", target);
        }
    }

    private static IEnumerable<GameplaySignal> Match(JsonObject row, long at, long? sequence)
    {
        var shuffle = Flag(row["soloShuffle"]) == true;
        var solo = Flag(row["soloRbg"]) == true;
        var arena = shuffle || Flag(row["ratedArena"]) == true;
        var rated = solo || Flag(row["ratedBattleground"]) == true;
        var battleground = rated || Flag(row["battleground"]) == true;
        var map = Id(row["instanceId"]);
        var bracket = Id(row["bracket"]);
        var season = Id(row["seasonId"]);
        if (arena == battleground || map is null && bracket is null) yield break;
        var target = (sequence is null ? "active" : $"event:{sequence}") +
            (map.HasValue ? $"/instance:{map}" : "") + (bracket.HasValue ? $"/bracket:{bracket}" : "") +
            (season.HasValue ? $"/season:{season}" : "");
        const string evidence = "Match mode at observation only. No win or reward evidence";
        if (battleground) yield return new("Battlegrounds", "Observation", evidence, at, target);
        if (bracket is null || season is null) yield break;
        if (arena) yield return new("RatedArenas", "Observation", evidence, at, target + (shuffle ? "/soloShuffle" : "/ratedArena"));
        if (rated) yield return new("RatedBattlegrounds", "Observation", evidence, at, target + (solo ? "/soloRbg" : "/ratedBattleground"));
    }
}
