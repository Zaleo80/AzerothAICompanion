namespace AzerothAICompanion.Core;

/// <summary>Background context for an explicit Chat request only; never persisted or used as a trigger.</summary>
public sealed record ChatLocationContext(int? MapId, string? MapName, string? Zone, string? Subzone,
    double? X, double? Y, long ObservedAt, string Source, string CoordinateUnits = "Normalized map coordinates (0 to 1)")
{
    public static ChatLocationContext From(CharacterState state, VisualLocationPacket? visual, long now)
    {
        var saved = PlayerMapSnapshot.From(state);
        var zone = state.Sections.GetValueOrDefault("zone");
        var recentZone = zone is { Status: "available" or "partial" } && zone.ObservedAt > saved.ObservedAt;
        var zoneId = int.TryParse(zone?.Data?["mapId"]?.ToString(), out var id) && id > 0 ? (int?)id : null;
        var fresh = visual is not null && visual.Fresh(now)
            && visual.CharacterHash == VisualLocationPacket.HashCharacter(state.CharacterId);
        var mapId = fresh ? visual!.MapId : recentZone ? zoneId : saved.MapId ?? zoneId;
        var sameMap = mapId == saved.MapId;
        return new(mapId, null,
            fresh && !sameMap ? null : recentZone ? zone?.Data?["zone"]?.ToString() : saved.Zone,
            fresh && !sameMap ? null : zone?.Data?["subzone"]?.ToString(),
            fresh ? visual!.X : sameMap ? saved.Position?.X : null,
            fresh ? visual!.Y : sameMap ? saved.Position?.Y : null,
            fresh ? visual!.ObservedAt : sameMap && saved.Position is not null ? saved.ObservedAt
                : recentZone ? zone!.ObservedAt : saved.ObservedAt,
            fresh ? "Visible location observation" : "Saved location observation");
    }
}
