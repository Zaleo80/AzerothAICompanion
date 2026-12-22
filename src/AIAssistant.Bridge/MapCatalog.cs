using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AIAssistant.Core;

namespace AIAssistant.Bridge;

internal static class MapCatalog
{
    private static Assembly Assembly => typeof(MapCatalog).Assembly;
    private static readonly Lazy<List<MapDefinition>> catalog = new(() =>
    {
        using var stream = Assembly.GetManifestResourceStream("Maps.catalog.json")
            ?? throw new InvalidOperationException("Bundled map catalog is missing.");
        var maps=JsonSerializer.Deserialize<List<MapDefinition>>(stream, Protocol.Json)
            ?? throw new InvalidOperationException("Bundled map catalog is invalid.");
        return maps;
    });
    // Raw client TaxiNodes can include inactive or special-purpose routes. Only the reviewed
    // flight catalogue supplies public flight markers, including when a map has no reviewed rows.
    internal static MapDefinition WithFlightReferences(MapDefinition map) => map with
        { Points = [..map.Points.Where(p => p.Category != "Flight"), ..FlightReferences.MapPoints(map.Id)] };

    // Keep the catalogue and search results in their native frames. Only the displayed
    // region gets copies of flight points inside its overlap with neighboring regions.
    internal static MapDefinition DisplayMap(MapDefinition map, MapHierarchy hierarchy)
    {
        var display = WithFlightReferences(map);
        if (hierarchy.Find(map.Id) is not { Kind: "Region", ParentMapId: int parent, Bounds: { Valid: true } target }
            || hierarchy.Find(parent)?.Kind != "Continent") return display;

        var ids = display.Points.Where(p => p.Category == "Flight").Select(p => p.Id).ToHashSet();
        foreach (var region in hierarchy.Children(parent))
        {
            if (region.MapId == map.Id || region.Kind != "Region" || region.Bounds is not { Valid: true } bounds
                || bounds.Left > target.Left + target.Width || bounds.Left + bounds.Width < target.Left
                || bounds.Top > target.Top + target.Height || bounds.Top + bounds.Height < target.Top) continue;
            foreach (var pin in FlightReferences.MapPoints(region.MapId))
                if (pin.Valid && hierarchy.VisiblePosition(new(pin.X, pin.Y), region.MapId, map.Id) is { } position
                    && ids.Add(pin.Id))
                    display.Points.Add(pin with { MapId = map.Id, X = position.X, Y = position.Y });
        }
        return display;
    }
    private static string? catalogueRevision;
    private static IReadOnlyList<MapDefinition> worldMaps=[];
    private static readonly object catalogueGate=new();
    internal static IReadOnlyList<MapDefinition> WorldMaps
    {
        get
        {
            var revision=PublicReferenceAssets.Revision+PublicNavigationData.Revision;
            lock(catalogueGate)
            {
                if(catalogueRevision==revision)return worldMaps;
                var maps=catalog.Value.ToDictionary(map=>map.Id);
                foreach(var map in PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)?.Manifest.Maps??[])
                    maps[map.Id]=map with{Points=maps.GetValueOrDefault(map.Id)?.Points??[]};
                worldMaps=maps.Values.OrderBy(map=>map.Name).Select(WithFlightReferences).ToList();catalogueRevision=revision;return worldMaps;
            }
        }
    }
    internal static IReadOnlyList<MapDefinition> For(CharacterState? state) =>
        GameProduct.Retail(state) ? RetailAtlas.For(state).Maps : Maps;
    internal static IReadOnlyList<MapDefinition> Maps => [..WorldMaps,..InstanceMapCatalog.Maps];
    private static readonly Lazy<MapHierarchyReference> hierarchyReference = new(() =>
    {
        using var stream = Assembly.GetManifestResourceStream("Maps.hierarchy.json")
            ?? throw new InvalidDataException("Bundled map hierarchy is missing.");
        return JsonSerializer.Deserialize<MapHierarchyReference>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled map hierarchy is invalid.");
    });
    internal static string ReferenceClient=>hierarchyReference.Value.ClientKey;
    internal static MapHierarchyReference ReferenceHierarchy => hierarchyReference.Value;
    internal static MapHierarchy Hierarchy(CharacterState? state) => GameProduct.Retail(state) ? RetailAtlas.For(state).Hierarchy : new(
        state is not null && ReviewedMapReferences.SupportsFrames(state,hierarchyReference.Value.ClientKey)
            ? [.. hierarchyReference.Value.Maps, .. InstanceMapCatalog.Links(state)] : []);
    internal static MapDefinition? ParentMap(int mapId, CharacterState? state = null)
    {
        if (GameProduct.Retail(state))
        {
            var atlas = RetailAtlas.For(state);
            return atlas.Maps.FirstOrDefault(m => m.Id == atlas.Hierarchy.Find(mapId)?.ParentMapId);
        }
        // Browsing reference artwork needs only catalogue ancestry, never player projection evidence.
        var parent = hierarchyReference.Value.Maps.FirstOrDefault(map => map.MapId == mapId)?.ParentMapId;
        if (parent is null && Maps.FirstOrDefault(map => map.Id == mapId) is { Instance: not null } instance)
            parent = InstanceMapCatalog.ParentMapId(instance);
        return parent is { } id ? Maps.FirstOrDefault(map => map.Id == id) : null;
    }
    internal static Bitmap? Image(MapDefinition? map)
    {
        if (map is null) return null;
        foreach(var component in new[]{PublicResourceComponent.WorldArtwork,PublicResourceComponent.InstanceAtlas})
            if(PublicReferenceAssets.Current(component) is {} downloaded&&downloaded.Manifest.Maps.Any(item=>item.Id==map.Id&&item.ArtSha256==map.ArtSha256))
            {
                var bytes=File.ReadAllBytes(Path.Combine(downloaded.Directory,map.Id+".jpg"));
                if(PublicMapUpdates.Hash(bytes)!=map.ArtSha256)throw new InvalidDataException("Downloaded map checksum is invalid.");
                using var input=new MemoryStream(bytes);using var decoded=System.Drawing.Image.FromStream(input);return new Bitmap(decoded);
            }
        using var stream = Assembly.GetManifestResourceStream("Maps." + map.Id + ".jpg");
        if (stream is null) return null;
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(map.ArtSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Bundled map checksum is invalid.");
        stream.Position = 0;
        using var image = System.Drawing.Image.FromStream(stream);
        return new Bitmap(image);
    }
}
