using System.Text.Json;

namespace AzerothAICompanion.Core;

// Mapzeroth city and border points are hints only. Every segment is solved
// against the active directed terrain, including the last plotted cell.
internal static class ForeverApproaches
{
    internal const string Source="https://github.com/tr0tsky0/Mapzeroth/tree/ac3786e076f24b30cb0216fbc79935124c3a2fc2/Data/Forever";
    private sealed record Anchor(int Map,double X,double Y);
    private static readonly Lazy<Anchor[]> anchors=new(()=>
    {
        using var stream=GameFiles.Open("LocalNavigation.approaches.json");
        return stream is null ? [] : JsonSerializer.Deserialize<Anchor[]>(stream) ?? [];
    });

    internal static TerrainWalk? Find(LocalTerrain terrain,TerrainPoint from,TerrainPoint goal,CancellationToken token)
    {
        var points=anchors.Value.Select(a=>terrain.World(a.Map,new(a.X,a.Y))).OfType<TerrainPoint>();
        return terrain.FindStreetApproach(from,goal,points,token);
    }
}
