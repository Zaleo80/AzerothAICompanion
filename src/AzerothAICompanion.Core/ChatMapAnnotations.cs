using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Independent dated Chat overlays. A background plan never owns or clears these markers.</summary>
public static class ChatMapAnnotations
{
    private const long Lifetime = 7 * 86400;
    private static string Subject(MapPoi pin) => JsonSerializer.Serialize(new
        { pin.MapId, Name = pin.Name.ToUpperInvariant(), pin.Category, pin.QuestId, pin.QuestPhase }, Protocol.Json);

    public static List<ResearchKnowledge> Read(CharacterState state, long now)
    {
        var key = SqliteKnowledgeStore.ClientKey(state);
        if (key is null) return [];
        var entries = state.ChatMapReferences.Count > 0 ? state.ChatMapReferences
            : Legacy(state, key);
        return entries.Where(entry => (entry.OwnerCharacterId is null || entry.OwnerCharacterId == state.CharacterId)
            && entry.ClientKey == key && entry.ResearchedAt > 0 && entry.ResearchedAt <= now
            && entry.ExpiresAt > now && entry.ExpiresAt <= entry.ResearchedAt + Lifetime && ResearchCoordinates.Accepts(state, entry.Location)
            && !entry.Location.Personal && entry.Location.CharacterId is null && !string.IsNullOrWhiteSpace(entry.Evidence)
            && Uri.TryCreate(entry.Location.SourceUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && !GameProduct.ConflictingSource(uri, GameProduct.Retail(state)))
            .OrderByDescending(entry => entry.ResearchedAt).DistinctBy(entry => entry.Location.Id).Take(128).ToList();
    }

    private static List<ResearchKnowledge> Legacy(CharacterState state, string key)
    {
        var entries = state.ChatPinsClientKey == key ? state.ChatMapPins.Select(pin =>
                new ResearchKnowledge(key, state.ChatPinsAt, state.ChatPinsAt + Lifetime, pin,
                    "Observed Chat research and matching citation; migrated independent map annotation")).ToList() : [];
        var manualAnswers = ConversationHistory.Manual(state).Select(turn => turn.Answer).ToHashSet(StringComparer.Ordinal);
        foreach (var receipt in state.Receipts.Values.Select(cached => cached.Receipt).Where(receipt => receipt.CharacterId == state.CharacterId
            && receipt.Applied && receipt.WebResearchPerformed && (receipt.Purpose == RequestPurpose.Chat
                || receipt.Purpose is null && manualAnswers.Contains(receipt.Text))))
            foreach (var pin in receipt.MapPins ?? [])
            {
                if (!receipt.Sources.Any(source => source.Url == pin.SourceUrl)) continue;
                // Recover a disappeared legacy marker only from retained exact-build, dated research for that same sourced pin.
                if (CharacterResearch.Read(state).FirstOrDefault(entry => entry.ClientKey == key && entry.Location.Id == pin.Id
                    && entry.Location.SourceUrl == pin.SourceUrl) is { } reference) entries.Add(reference with
                    { Location = reference.Location with { NextStep = false, RouteDestination = false } });
            }
        return entries;
    }

    public static List<ResearchKnowledge> Merge(CharacterState state, List<MapPoi> incoming, long now)
    {
        var existing = Read(state, now);
        if (SqliteKnowledgeStore.ClientKey(state) is not { } key || incoming.Count == 0) return existing;
        incoming = incoming.Where(pin => ResearchCoordinates.Accepts(state, pin) && Uri.TryCreate(pin.SourceUrl, UriKind.Absolute, out var source)
            && !GameProduct.ConflictingSource(source, GameProduct.Retail(state))).ToList();
        var replaced = incoming.Select(Subject).ToHashSet(StringComparer.Ordinal);
        return incoming.Select(pin => new ResearchKnowledge(key, now, now + Lifetime, pin,
            "Observed Chat web research and matching citation; independent map annotation, not an itinerary stop", state.CharacterId))
            .Concat(existing.Where(entry => !replaced.Contains(Subject(entry.Location))))
            .Take(128).ToList();
    }
}
