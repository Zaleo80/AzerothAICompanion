using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class ForeverFlightArtwork
{
    internal sealed record Chart(int WorldMapId, int MapId, int ArtId, string Sha256);
    private sealed record Catalogue(string ClientKey, Chart[] Charts);

    internal static Chart? Find(CharacterState? state, int worldMapId)
    {
        if (state is null || GameProduct.Retail(state) || !GameFiles.Forever ||
            SqliteKnowledgeStore.ClientKey(state) is not { } client) return null;
        using var manifest = GameFiles.Open("Maps.flight-artwork.json");
        if (manifest is null || JsonSerializer.Deserialize<Catalogue>(manifest, Protocol.Json) is not { } catalogue ||
            catalogue.ClientKey != client) return null;
        var matches = catalogue.Charts.Where(chart => chart.WorldMapId == worldMapId).Take(2).ToArray();
        if (matches.Length != 1) return null;
        var match = matches[0];
        using var image = GameFiles.Open($"Maps.{match.MapId}.jpg");
        return image is not null ? match : null;
    }
}
