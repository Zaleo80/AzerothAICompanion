using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public static class BankAdvice
{
    // Only the local display consumes this proximity hint. Never schedule work from it.
    public static string Nearby(CharacterState? state, VisualLocationPacket? position, long now)
    {
        if (GameProduct.Retail(state) || state?.Preferences.BankAlt is not { HasBankAlt:true } recipient || state.Preferences.IsBankAlt
            || position is null || position.Dead == true || !position.Fresh(now)
            || position.CharacterHash != VisualLocationPacket.HashCharacter(state.CharacterId)
            || PriorityScheduling.IsUnloadedSnapshot(state) || PriorityScheduling.ContextPending(state)) return "";
        var line = state.Advice.Inventory.Split('\n').Select(AdviceFormat.DisplayText)
            .FirstOrDefault(s => s.TrimStart(' ', '-', '*').StartsWith("At the mailbox:", StringComparison.OrdinalIgnoreCase)
                && s.Contains(recipient.Name, StringComparison.OrdinalIgnoreCase));
        if (line is null) return "";
        var terrain = LocalTerrain.Current;
        if (terrain.World(position.MapId, new(position.X,position.Y)) is not {} player) return "";
        foreach (var pin in ResearchMapPins.ForPlan(state, now))
            if (pin is { Category:"Mailbox", NextStep:true } && pin.MapId==position.MapId
                && MapRelevance.ServiceStopNeeded(pin,state)
                && terrain.World(pin.MapId,new(pin.X,pin.Y)) is {} box
                && Math.Pow(player.X-box.X,2)+Math.Pow(player.Y-box.Y,2)<=30*30)
                return line.Trim();
        return "";
    }

    private static readonly (string Key, string Label)[] Topics = [
        ("profit","Making gold"), ("auction","Auction House"), ("scrap","Scrap"),
        ("vendor","Vendor"), ("disenchant","Disenchant")];

    internal static JsonObject Schema()
    {
        var fields = new JsonObject();
        foreach (var (key, _) in Topics)
            fields[key] = new JsonObject { ["type"]="string", ["maxLength"]=1200 };
        fields["disenchantSpellId"] = new JsonObject { ["type"]="integer", ["minimum"]=0 };
        fields["sources"] = AdviceFormat.Schema(false)["properties"]!["sources"]!.DeepClone();
        return new JsonObject { ["type"]="object", ["properties"]=fields,
            ["required"]=new JsonArray(fields.Select(p => (JsonNode)JsonValue.Create(p.Key)!).ToArray()),
            ["additionalProperties"]=false };
    }

    internal static string Read(JsonObject? answer, CharacterState state)
    {
        if (answer is null || answer.Any(p => p.Key is not ("sources" or "disenchantSpellId") && !Topics.Any(t=>t.Key==p.Key)))
            throw new ProtocolException("Expected a bank alt review.");
        var lines = new List<string>();
        foreach (var (key, label) in Topics)
        {
            var value = answer[key]?.GetValue<string>()?.Trim();
            if (value is null || value.Length>1200) throw new ProtocolException("Incomplete bank alt review.");
            if (key=="disenchant" && value.Length>0)
            {
                var id=answer["disenchantSpellId"]?.GetValue<int>();
                if (id is not >0 || state.Sections.GetValueOrDefault("spells") is not
                    { Status:"available" or "partial", Data: {} spells } || spells["known"] is not JsonArray known
                    || !known.OfType<JsonObject>().Any(row => row["spellId"]?.ToString()==id.ToString()
                        && row["passive"]?.ToString()!="true")) continue;
            }
            if (value.Length>0) lines.Add($"**{label}**  {value}");
        }
        return lines.Count==0 ? "Bank alt advice covers making gold and sorting inventory only." : string.Join("\n\n",lines);
    }
}
