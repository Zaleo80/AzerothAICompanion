namespace AzerothAICompanion.Core;

public static class ContextMerger
{
    public static CharacterState Apply(CharacterState? previous, ContextUpdate update)
    {
        if (previous is not null && previous.CharacterId != update.CharacterId)
            throw new ProtocolException("Character identity mismatch.");
        if (update.Type == "delta" && (previous is null || previous.SessionId != update.SessionId
            || previous.Version != update.BaseVersion))
            throw new ProtocolException("Context is out of sync. Export a full snapshot with /acc refresh.");
        if (previous?.SessionId == update.SessionId && update.SnapshotVersion <= previous.Version)
            throw new ProtocolException("This update is older than the acknowledged context.");
        var sections = update.Type == "snapshot" ? []
            : new Dictionary<string, ObservedSection>(previous!.Sections);
        foreach (var (name, value) in update.Sections)
            sections[name] = value;
        if (!sections.TryGetValue("client", out var client) || client.Status != "available"
            || !GameProduct.Valid(update.CharacterId, client.Data, sections.GetValueOrDefault("character")?.Data)
            || string.IsNullOrWhiteSpace(client.Data?["version"]?.GetValue<string>())
            || string.IsNullOrWhiteSpace(client.Data?["build"]?.ToString()))
            throw new ProtocolException("Verified client flavor, version and build are required.");
        GameProduct.ValidateSectionSources(update.CharacterId, sections.Values);
        var history = previous?.History.ToList() ?? [];
        // Sequence numbers are scoped to the addon session; history survives new sessions.
        var observed = history.Select(e => (e.SessionId, e.Event.Sequence)).ToHashSet();
        foreach (var entry in update.Events)
            if (observed.Add((update.SessionId, entry.Sequence))) history.Add(new(update.SessionId, entry));
        return (previous ?? new CharacterState()) with
        {
            CharacterId = update.CharacterId,
            SessionId = update.SessionId,
            Version = update.SnapshotVersion,
            Sections = sections,
            History = history
        };
    }
}
