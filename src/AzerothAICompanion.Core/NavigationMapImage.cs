using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

/// <summary>Public bundled reference art, separate from pasted images and game capture.</summary>
public sealed record NavigationMapImage(int MapId, string Name, string ImageSource, string SourceUrl, string ArtSha256,
    string ClientKey, long ResearchedAt, long ExpiresAt, [property: JsonIgnore] ChatImage Image);

public static class NavigationMapImages
{
    public const int MaximumCount = 6;

    public static NavigationMapImage[] Capture(CharacterState state, ContextUpdate update, long now)
    {
        var images = update.NavigationMapImages?.ToArray() ?? [];
        if (images.Length == 0) return images;
        if (update.Purpose == RequestPurpose.Chat || !state.NavigationOptions.Enabled
            || !NavigationRequests.IsNavigationOnly(update.Question, state) || images.Length > MaximumCount)
            throw new ProtocolException("Public map reference images are restricted to navigation research.");
        var total = 0;
        foreach (var map in images)
        {
            if (map is null || map.MapId <= 0 || map.Name is not { Length: > 0 and <= 300 }
                || map.ClientKey != SqliteKnowledgeStore.ClientKey(state) || map.ResearchedAt <= 0 || map.ResearchedAt > now + 300
                || map.ExpiresAt <= now || map.ExpiresAt > map.ResearchedAt + 7 * 86400
                || map.ArtSha256 is not { Length: 64 } || !map.ArtSha256.All(Uri.IsHexDigit)
                || !PublicUrl(map.SourceUrl) || !PublicUrl(map.ImageSource))
                throw new ProtocolException("Invalid or expired public navigation map reference.");
            // Share only the PNG bounds validator. Pasted ChatImages still have their separate,
            // explicit-Chat gate; production reference images come exclusively from MapCatalog.
            ChatImages.Capture([map.Image], chat: true);
            total += Convert.FromBase64String(map.Image.PngBase64).Length;
        }
        if (total > ChatImages.MaximumTotalBytes) throw new ProtocolException("Public map reference images exceed the request limit.");
        return images;
    }

    private static bool PublicUrl(string value) => value is { Length: > 0 and <= 2048 }
        && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    public static object Describe(IReadOnlyList<NavigationMapImage>? maps) => (maps ?? []).Select((map, index) => new
    {
        ImageIndex = index + 1, map.MapId, map.Name, map.SourceUrl, map.ImageSource, map.ArtSha256,
        map.ClientKey, map.ResearchedAt, map.ExpiresAt, map.Image.Width, map.Image.Height
    }).ToList();

    public static NavigationNetwork? PreserveExpiry(NavigationNetwork? graph, IReadOnlyList<NavigationMapImage> maps)
    {
        if (graph is null) return null;
        var used = graph.Nodes.Select(node => node.SourceUrl).Concat(graph.Edges.Select(edge => edge.SourceUrl)).ToHashSet(StringComparer.Ordinal);
        var references = maps.Where(map => used.Contains(map.SourceUrl)).ToList();
        return references.Count == 0 ? graph : graph with
        {
            ResearchedAt = Math.Min(graph.ResearchedAt, references.Min(map => map.ResearchedAt)),
            ExpiresAt = Math.Min(graph.ExpiresAt, references.Min(map => map.ExpiresAt)),
            UpdatedAt = Math.Max(graph.ResearchedAt, graph.UpdatedAt)
        };
    }
}
