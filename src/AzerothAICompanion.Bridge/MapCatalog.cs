using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class MapCatalog
{
    private static readonly Lazy<List<MapDefinition>> catalog = new(() =>
    {
        using var stream = GameFiles.Open("Maps.catalog.json")
            ?? throw new InvalidOperationException("Bundled map catalog is missing.");
        var maps=JsonSerializer.Deserialize<List<MapDefinition>>(stream, Protocol.Json)
            ?? throw new InvalidOperationException("Bundled map catalog is invalid.");
        using var raidSource = GameFiles.Open("Maps.raid-entrances.json");
        var entrances = raidSource is null ? [] : JsonSerializer.Deserialize<List<MapPoi>>(raidSource, Protocol.Json) ?? [];
        var mapIds = maps.Select(map => map.Id).ToHashSet();
        if (entrances.Any(point => !point.Valid || point.Category != "Dungeon" || !mapIds.Contains(point.MapId))
            || entrances.Select(point => point.Id).Distinct().Count() != entrances.Count)
            throw new InvalidDataException("Invalid Forever raid entrances.");
        var byMap = entrances.ToLookup(point => point.MapId);
        return maps.Select(map => byMap.Contains(map.Id) ? map with { Points = [..map.Points, ..byMap[map.Id]] } : map).ToList();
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
            if (!GameFiles.Forever) return [];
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
    internal static IReadOnlyList<MapDefinition> For(CharacterState? state)
    {
        if (!GameProduct.Retail(state)) return Maps;
        var atlas = RetailAtlas.For(state);
        return state is not null && GameFiles.RetailTaleboundArt && atlas.SourceClient == SqliteKnowledgeStore.ClientKey(state)
            ? atlas.BrowseMaps
            : atlas.BrowseMaps.Where(map => atlas.StandaloneTerrain(map.Id) is null).ToArray();
    }

    internal static DestinationCatalog Destinations(CharacterState? state, bool includeStepReferences = false)
    {
        IReadOnlyList<MapDefinition>? maps = null;
        return DestinationCatalog.From(state, includeStepReferences: includeStepReferences,
            mapName: id => (maps ??= For(state)).FirstOrDefault(map => map.Id == id)?.Name);
    }

    internal static IReadOnlyList<MapDefinition> Maps => !GameFiles.Forever ? [] :
        [.. WorldMaps, .. battlegrounds.Value.Maps, .. InstanceMapCatalog.Maps];

    private sealed record BattlegroundCatalogue(List<MapDefinition> Maps, List<MapLink> Links);
    private static readonly Lazy<BattlegroundCatalogue> battlegrounds = new(() =>
    {
        using var stream = GameFiles.Open("Maps.battlegrounds.json");
        if (stream is null) return new([], []);
        var result = JsonSerializer.Deserialize<BattlegroundCatalogue>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled battleground maps are invalid.");
        if (!result.Maps.Select(map => map.Id).Order().SequenceEqual(result.Links.Select(link => link.MapId).Order())
            || result.Maps.Select(map => map.Id).Distinct().Count() != result.Maps.Count
            || result.Links.Any(link => link.Kind != "Battleground" || link.Bounds != null))
            throw new InvalidDataException("Invalid battleground map identities.");
        return result;
    });

    private static readonly Lazy<MapHierarchyReference> hierarchyReference = new(() =>
    {
        using var stream = GameFiles.Open("Maps.hierarchy.json")
            ?? throw new InvalidDataException("Bundled map hierarchy is missing.");
        var hierarchy = JsonSerializer.Deserialize<MapHierarchyReference>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled map hierarchy is invalid.");
        return hierarchy with { Maps = [.. hierarchy.Maps, .. battlegrounds.Value.Links] };
    });
    internal static string ReferenceClient=>ReferenceHierarchy.ClientKey;
    internal static MapHierarchyReference ReferenceHierarchy => GameFiles.Forever ? hierarchyReference.Value : new("", 0, []);
    internal static MapHierarchy Hierarchy(CharacterState? state) => GameProduct.Retail(state) ? RetailAtlas.For(state).Hierarchy : new(
        GameFiles.Forever && state is not null && ReviewedMapReferences.SupportsFrames(state,hierarchyReference.Value.ClientKey)
            ? [.. hierarchyReference.Value.Maps, .. InstanceMapCatalog.Links(state)] : []);
    internal static MapDefinition? ParentMap(int mapId, CharacterState? state = null)
    {
        if (GameProduct.Retail(state))
        {
            var atlas = RetailAtlas.For(state);
            if (atlas.Hierarchy.Find(atlas.GeographicMapId(mapId))?.ParentMapId is not { } rawParentId) return null;
            var parentId = atlas.GeographicMapId(rawParentId);
            return atlas.BrowseMaps.FirstOrDefault(m => m.Id == parentId);
        }
        // Browsing reference artwork needs only catalogue ancestry, never player projection evidence.
        var parent = ReferenceHierarchy.Maps.FirstOrDefault(map => map.MapId == mapId)?.ParentMapId;
        if (parent is null && Maps.FirstOrDefault(map => map.Id == mapId) is { Instance: not null } instance)
            parent = InstanceMapCatalog.ParentMapId(instance);
        return parent is { } id ? Maps.FirstOrDefault(map => map.Id == id) : null;
    }
    internal static Bitmap? Image(MapDefinition? map, CharacterState? state = null)
    {
        if (map is null) return null;
        foreach(var component in new[]{PublicResourceComponent.WorldArtwork,PublicResourceComponent.InstanceAtlas})
            if(PublicReferenceAssets.Current(component) is {} downloaded&&downloaded.Manifest.Maps.Any(item=>item.Id==map.Id&&item.ArtSha256==map.ArtSha256))
            {
                var bytes=File.ReadAllBytes(Path.Combine(downloaded.Directory,map.Id+".jpg"));
                if(PublicMapUpdates.Hash(bytes)!=map.ArtSha256)throw new InvalidDataException("Downloaded map checksum is invalid.");
                using var input=new MemoryStream(bytes);using var decoded=System.Drawing.Image.FromStream(input);
                return ApplyExplorationArtwork(map, new Bitmap(decoded), state);
            }
        return BundledImage(map.Id, map.ArtSha256) is { } bundled ? ApplyExplorationArtwork(map, bundled, state) : null;
    }

    private static Bitmap ApplyExplorationArtwork(MapDefinition map, Bitmap frame, CharacterState? state)
    {
        if (map.Instance is not null || GameProduct.Retail(state)) return frame;
        try
        {
            using var file = GameFiles.Open("Maps.exploration-art.zip");
            if (file is null || file.Length is < 1 or > 16777216) return frame;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Count > 128) return frame;
            WorldMapTerrainArtwork.Apply(archive, map.Id, map.ArtSha256, frame);
            if (state is not null && SqliteKnowledgeStore.ClientKey(state) is { } client)
                WorldMapTerrainArtwork.Apply(archive, map.Id, map.ArtSha256, frame, client);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The checked exploration layers are optional. The base map remains available.
        }
        return frame;
    }

    internal static Bitmap? BundledImage(int mapId, string sha256)
    {
        using var stream = GameFiles.Open("Maps." + mapId + ".jpg");
        if (stream is null) return null;
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Bundled map checksum is invalid.");
        stream.Position = 0;
        using var image = System.Drawing.Image.FromStream(stream);
        return new Bitmap(image);
    }
}
