using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public static class BankAdvice
{
    // Keep detail addressable in the existing request snapshot, including stale bank and recipe scans.
    internal static object Input(CharacterState state, ContextUpdate update, Plan plan, object gameContext, object gameData)
    {
        var chat = update.Purpose == RequestPurpose.Chat;
        var profile = GoalPreferences.Effective(state);
        var observations = state.Sections.Where(pair => pair.Key is "client" or "character" or "inventory"
            or "bank" or "auctions" or "merchant" or "professions" or "recipes" or "spells" or "equipment")
            .ToDictionary();
        return new
        {
            gameContext, state.CharacterId, gameData,
            sections = CompactAdviceContext.Sections(state, observations, Math.Min(plan.SectionLimit, 256), plan.ScalarLimit),
            carriedBags = CompactAdviceContext.ChatBags(state),
            carriedMoney = StrategicResources.CarriedMoney(state) is long copper ? FormatMoney(copper) : null,
            observedSkills = ObservedSkills.Read(state)
                .Where(skill => skill.Name is { Length: > 0 and <= 128 } && (skill.Cap is null || skill.Cap >= skill.Rank))
                .Take(64).Select(skill => new { skill.Id, skill.Parent, skill.Name, skill.Rank, skill.Cap, skill.At, skill.Section }),
            inventorySpace = CompactAdviceContext.InventorySummary(state, new HashSet<int>()),
            constraints = profile.HardConstraints,
            description = state.Preferences.Playstyle?.Describe(),
            goals = profile.Goals.Where(goal => !goal.Rejected).Select(goal => new { goal.Title, goal.Weight }),
            recentConversation = chat ? ConversationHistory.ManualProviderContext(state).TakeLast(2)
                .Select(turn => new { turn.Question, turn.Answer }) : null,
            currentLocation = chat ? update.ChatLocation : null,
            question = chat ? update.Question : "Review storage and profitable uses of stock with my available professions."
        };
    }

    // Only the local display consumes this proximity hint. Never schedule work from it.
    public static string Nearby(CharacterState? state, VisualLocationPacket? position, long now)
    {
        if (state?.Preferences.BankAlt is not { HasBankAlt:true } recipient || state.Preferences.IsBankAlt
            || position is null || position.Dead == true || !position.Fresh(now)
            || position.CharacterHash != VisualLocationPacket.HashCharacter(state.CharacterId)
            || PriorityScheduling.IsUnloadedSnapshot(state) || PriorityScheduling.ContextPending(state)) return "";
        var line = state.Advice.Inventory.Split('\n').Select(AdviceFormat.DisplayText)
            .FirstOrDefault(s => s.TrimStart(' ', '-', '*').StartsWith("At the mailbox:", StringComparison.OrdinalIgnoreCase)
                && s.Contains(recipient.Name, StringComparison.OrdinalIgnoreCase));
        if (line is null || !RouteSources.HasFrames(state)) return "";
        var terrain = RouteSources.Terrain(state);
        if (terrain.World(position.MapId, new(position.X,position.Y)) is not {} player) return "";
        foreach (var pin in ResearchMapPins.ForPlan(state, now))
            if (pin is { Category:"Mailbox", NextStep:true } && pin.MapId==position.MapId
                && MapRelevance.ServiceStopNeeded(pin,state)
                && terrain.World(pin.MapId,new(pin.X,pin.Y)) is {} box
                && player.Map == box.Map && Math.Pow(player.X-box.X,2)+Math.Pow(player.Y-box.Y,2)<=30*30)
                return line.Trim();
        return "";
    }

    private static readonly (string Key, string Label)[] Topics = [
        ("profit","Making gold"), ("auction","Auction House"), ("scrap","Scrap"),
        ("vendor","Vendor"), ("disenchant","Disenchant")];

    private const string CarriedMoneyReference = "{{carriedMoney}}";
    private const string EvidenceGuidance = "For the observed carried balance use " + CarriedMoneyReference
        + ". Windows renders the actual amount. Never use this reference for a budget target, reserve, or bank balance. "
        + "For a carried item's vendor resale value write {{vendorPrice:ITEM_ID}} instead of a number. Windows replaces the reference with the observed sell price per item. Merchant purchase prices and auction asks cannot supply it.";

    private static string FormatMoney(long copper) => copper switch
    {
        >= 10000 => FormattableString.Invariant($"{copper / 10000}g {copper / 100 % 100}s {copper % 100}c"),
        >= 100 => FormattableString.Invariant($"{copper / 100}s {copper % 100}c"),
        _ => FormattableString.Invariant($"{copper}c")
    };

    private static string ResolveObservedAmounts(string text, CharacterState state) =>
        ResolveVendorPrices(text.Replace(CarriedMoneyReference,
            StrategicResources.CarriedMoney(state) is long copper ? FormatMoney(copper) : "an unknown carried balance",
            StringComparison.Ordinal), state);

    private static string ResolveVendorPrices(string text, CharacterState state) =>
        Regex.Replace(text, @"\{\{vendorPrice:([0-9]{1,10})\}\}", match =>
        {
            var prices = StrategicResources.CarriedItemRows(state).Where(row => row["itemId"]?.ToString() == match.Groups[1].Value)
                .Select(row => row["vendorPriceCopper"] is JsonValue value && value.TryGetValue<long>(out var price)
                    && price >= 0 ? (long?)price : null).Distinct().Take(2).ToList();
            return prices is [long confirmed] ? FormattableString.Invariant($"{confirmed} copper each") : "an unknown vendor price";
        });

    internal static JsonObject Schema(bool chat)
    {
        var fields = new JsonObject();
        if (chat)
            fields["text"] = new JsonObject { ["type"]="string", ["maxLength"]=2400,
                ["description"]="Direct answer to the player's stock or money question, including observed quantities and unknown capabilities. Put disenchant recommendations only in the gated disenchant field. " + EvidenceGuidance };
        foreach (var (key, _) in Topics)
            fields[key] = new JsonObject { ["type"]="string", ["maxLength"]=1200, ["description"]=EvidenceGuidance };
        fields["disenchantSpellId"] = new JsonObject { ["type"]="integer", ["minimum"]=0 };
        fields["sources"] = AdviceFormat.Schema(false)["properties"]!["sources"]!.DeepClone();
        return new JsonObject { ["type"]="object", ["properties"]=fields,
            ["required"]=new JsonArray(fields.Select(p => (JsonNode)JsonValue.Create(p.Key)!).ToArray()),
            ["additionalProperties"]=false };
    }

    internal static string Read(JsonObject? answer, CharacterState state, bool chat)
    {
        if (answer is null || answer["sources"] is not JsonArray sources
            || sources.Any(source => source is not JsonObject row
                || row["url"] is not JsonValue url || !url.TryGetValue<string>(out _)
                || row["title"] is not JsonValue title || !title.TryGetValue<string>(out _))
            || answer["disenchantSpellId"] is not JsonValue spell || !spell.TryGetValue<int>(out var id) || id < 0
            || answer.Any(p => p.Key is not ("sources" or "disenchantSpellId") && !(chat && p.Key=="text") && !Topics.Any(t=>t.Key==p.Key)))
            throw new ProtocolException("Expected a bank alt review.");
        var lines = new List<string>();
        if (chat && answer.ContainsKey("text"))
        {
            if (answer["text"] is not JsonValue reply || !reply.TryGetValue<string>(out var text) || text.Length > 2400)
                throw new ProtocolException("Invalid bank Chat reply.");
            if (!string.IsNullOrWhiteSpace(text)) lines.Add(ResolveObservedAmounts(text.Trim(), state));
        }
        foreach (var (key, label) in Topics)
        {
            if (answer[key] is not JsonValue field || !field.TryGetValue<string>(out var raw) || raw.Length > 1200)
                throw new ProtocolException("Incomplete bank alt review.");
            var value = raw.Trim();
            if (key=="disenchant" && value.Length>0)
            {
                if (id is not >0 || state.Sections.GetValueOrDefault("spells") is not
                    { Status:"available" or "partial", Data: {} spells } || spells["known"] is not JsonArray known
                    || !known.OfType<JsonObject>().Any(row => row["spellId"]?.ToString()==id.ToString()
                        && row["passive"]?.ToString()!="true")) continue;
            }
            if (value.Length>0) lines.Add($"**{label}**  {ResolveObservedAmounts(value, state)}");
        }
        if (lines.Count == 0) throw new ProtocolException("No usable bank advice was returned. Previous guidance is unchanged.");
        return string.Join("\n\n",lines);
    }
}
