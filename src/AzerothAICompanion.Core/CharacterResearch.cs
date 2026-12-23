using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Never infer ownership from a shared build, quest, location or marker identifier.</summary>
public static class CharacterResearch
{
    public static List<ResearchKnowledge> Read(CharacterState state)
    {
        HashSet<string>? ownedLegacyPins = null;
        return state.Research.Where(entry =>
        {
            if (entry.Location.CharacterId is { } character && character != state.CharacterId) return false;
            if (entry.OwnerCharacterId is not null) return entry.OwnerCharacterId == state.CharacterId;
            // Legacy state copied the whole shared location cache. Only a matching pin in an
            // applied, cited research receipt for this character establishes its origin.
            ownedLegacyPins ??= state.Receipts.Values.Select(cached => cached.Receipt)
                .Where(receipt => receipt.CharacterId == state.CharacterId && receipt.Applied && receipt.WebResearchPerformed)
                .SelectMany(receipt => (receipt.MapPins ?? []).Where(pin =>
                    receipt.Sources.Any(source => source.Url == pin.SourceUrl)))
                .Select(pin => JsonSerializer.Serialize(pin, Protocol.Json)).ToHashSet(StringComparer.Ordinal);
            return ownedLegacyPins.Contains(JsonSerializer.Serialize(entry.Location, Protocol.Json));
        }).Select(entry => entry.OwnerCharacterId is null ? entry with { OwnerCharacterId = state.CharacterId } : entry).ToList();
    }

    public static CharacterState Separate(CharacterState state) => state with { Research = Read(state) };
}
