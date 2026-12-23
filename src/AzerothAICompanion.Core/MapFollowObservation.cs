namespace AzerothAICompanion.Core;

/// <summary>Orders automatic viewport changes without retaining any decoded map ID or coordinates.</summary>
public sealed class MapFollowObservation
{
    private string? character;
    private long latestAt;
    private bool latestVisual;

    public bool Accept(string? characterId, long observedAt, bool visual)
    {
        if (character != characterId) { Reset(); character = characterId; }
        if (observedAt < latestAt || observedAt == latestAt && latestVisual && !visual) return false;
        latestAt = observedAt; latestVisual = visual;
        return true;
    }

    public void Reset() { character = null; latestAt = 0; latestVisual = false; }
}
