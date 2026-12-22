using System.Text.Json;

namespace AIAssistant.Core;

/// <summary>Reviewed positions are preferred when present; public map use is not gated by build numbers.</summary>
public static class ReviewedMapReferences
{
    private sealed record Review(string ClientKey,string ReferenceClientKey,long ReviewedAt,bool UnchangedDisplayFrames,
        bool TerrainVerified,List<Citation> Sources,List<MapPoi> Points);
    private static readonly Lazy<List<Review>> reviews=new(()=>
    {
        using var stream=typeof(ReviewedMapReferences).Assembly.GetManifestResourceStream("Travel.reviewed-map-points.json")
            ??throw new InvalidDataException("Reviewed transport references are missing.");
        var result=JsonSerializer.Deserialize<List<Review>>(stream,Protocol.Json)??[];
        if(result.Any(review=>review.ReviewedAt<=0||!review.UnchangedDisplayFrames||review.TerrainVerified
            ||review.Points.Any(pin=>!pin.Valid||pin.Personal||pin.NextStep||pin.Category is not ("Boat" or "Zeppelin" or "Portal" or "Tram")
                ||!review.Sources.Any(source=>source.Url==pin.SourceUrl))))
            throw new InvalidDataException("Invalid reviewed transport references.");
        return result;
    });
    public static bool SupportsFrames(CharacterState? state,string referenceClientKey)
    {
        return PublicReferenceVersions.CanUse(state,referenceClientKey);
    }
    internal static IReadOnlyList<MapPoi> TransportPoints(CharacterState state)
        =>reviews.Value.FirstOrDefault(review=>review.ClientKey==SqliteKnowledgeStore.ClientKey(state))?.Points??[];
}
