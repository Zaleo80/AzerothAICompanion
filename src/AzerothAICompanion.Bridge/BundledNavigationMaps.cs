using System.Drawing.Imaging;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Attaches only checksum-verified public art. It never uses capture or player pixels.</summary>
internal static class BundledNavigationMaps
{
    internal static NavigationMapImage[] For(CharacterState state, long now)
    {
        if (NavigationReferences.For(state, now) is not { } reference) return [];
        var scope = NavigationRequestContext.For(state, now);
        var graph = scope.Graph;
        var ids = new List<int>();
        void Add(int? id) { if (id is > 0 && !ids.Contains(id.Value)) ids.Add(id.Value); }
        Add(PlayerMapSnapshot.From(state).MapId);
        foreach (var pin in scope.Destinations) Add(pin.MapId);
        foreach (var id in scope.MapIds.Order()) Add(id);
        if (graph is not null)
        {
            var nodes = graph.Nodes.ToDictionary(node => node.Id);
            var selected = ids.ToHashSet();
            foreach (var edge in graph.Edges.Where(edge => edge.Mode == "Transition"))
            {
                if (selected.Contains(nodes[edge.From].MapId)) Add(nodes[edge.To].MapId);
                if (selected.Contains(nodes[edge.To].MapId)) Add(nodes[edge.From].MapId);
            }
        }
        var images = new List<NavigationMapImage>(); var total = 0L;
        // Missing road coverage is precisely why a map image is needed. The dated,
        // exact-client reference validates the channel; its existing road nodes must
        // not restrict which checksum-verified catalogue maps can repair that coverage.
        foreach (var id in ids)
        {
            if (images.Count == NavigationMapImages.MaximumCount) break;
            var map = MapCatalog.WorldMaps.FirstOrDefault(map => map.Id == id);
            using var image = MapCatalog.Image(map);
            if (image is null || map is null) continue;
            using var stream = new MemoryStream(); image.Save(stream, ImageFormat.Png);
            if (stream.Length > ChatImages.MaximumImageBytes || total + stream.Length > ChatImages.MaximumTotalBytes) continue;
            total += stream.Length;
            images.Add(new(id, map.Name, map.ImageSource, map.SourceUrl, map.ArtSha256, reference.ClientKey,
                reference.ResearchedAt, reference.ExpiresAt, new(Convert.ToBase64String(stream.ToArray()), image.Width, image.Height)));
        }
        return images.ToArray();
    }
}
