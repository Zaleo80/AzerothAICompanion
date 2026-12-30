using AzerothAICompanion.Core;
using System.Text.Json;

namespace AzerothAICompanion.Bridge;

/// <summary>Metadata and factual records only; no local paths, raster bytes, source execution or fetching.</summary>
internal static class GameDataReferenceCatalog
{
    private sealed record SourceIdentity(string Url, string Sha256, string? ClientKey, string? ObservedOn);
    private sealed record AtlasSources(string ClientKey, string ObservedOn, List<SourceIdentity> Sources);
    private static readonly Lazy<AtlasSources> atlasSources = new(() =>
    {
        using var stream = GameFiles.Open("Maps.instance-sources.json")!;
        return JsonSerializer.Deserialize<AtlasSources>(stream, Protocol.Json)!;
    });
    internal static IEnumerable<GameDataRecord> Capture(CharacterState state, string directory, RetailAtlas? atlas = null)
    {
        if (!GameFiles.Ready(state) || state.CharacterId == ObservationEngine.GeneralChat) yield break;
        if (GameProduct.Retail(state))
        {
            atlas ??= RetailAtlas.For(state);
            var matches=atlas.SourceClient==SqliteKnowledgeStore.ClientKey(state);
            foreach (var record in atlas.Records())
                if (matches || record.Dataset is not ("fishing" or "zoneLevels")) yield return record;
            foreach (var record in atlas.Coverage(state)) yield return record;
            foreach (var record in RetailMaterials.Records(directory, state, atlas)) yield return record;
            yield break;
        }
        foreach (var record in ForeverRecords(state, directory))
            yield return record with { Provenance = record.Provenance with { Edition = "Forever" } };
    }

    private static IEnumerable<GameDataRecord> ForeverRecords(CharacterState state, string directory)
    {
        foreach (var map in MapCatalog.Maps)
        {
            if (map.Instance is null && ZoneLevelRange.For(map.Id) is { } range)
                yield return new("zoneLevels", map.Id.ToString(), map.Name, range,
                    new("Suggested questing levels only. Publisher build unknown. Verify current applicability.",
                        SourceRevision: "Forever guide reviewed 2026-12-17"), map.Id);
            var component = map.Instance is null ? PublicResourceComponent.WorldArtwork : PublicResourceComponent.InstanceAtlas;
            var set = PublicReferenceAssets.Current(component);
            var nativeSources = InstanceMapCatalog.NativeFloorSources(map);
            var provenance = new GameDataProvenance(map.Instance is null
                ? "Public map artwork and POIs; not a current spawn observation"
                : "Public instance floor diagram and boss names/positions; not current encounter availability, tactics or completion",
                SourceClient(map, set),
                nativeSources is null ? set?.Revision ?? "bundled" : map.ArtSha256,
                RetrievedAt: nativeSources is null ? set?.Manifest.RetrievedAt : null,
                Sources: nativeSources ?? Sources(map, set));
            var instance = map.Instance is { } floor ? floor.Slug + " " + floor.Name : null;
            yield return new("maps", map.Id.ToString(), map.Name,
                new { map.Id, map.Name, map.ImageSource, map.SourceUrl, map.ArtSha256, map.Instance, pointCount = map.Points.Count,
                    coordinateReferenceClientKey = map.Instance?.ClientKey ?? MapCatalog.ReferenceClient,
                    coordinateSystem = map.Instance is null ? "UiMap normalized 0–1" : "Private display map ID and floor-relative 0–1; never outdoor coordinates" },
                provenance, map.Id, instance, map.Instance?.Kind ?? "World");
            yield return new("assets", "map:" + map.Id, map.Name + " artwork",
                new { map.Id, artifactSha256 = map.ArtSha256, originalImageUrl = map.ImageSource,
                    sourcePageUrl = map.SourceUrl, format = "image/jpeg" }, provenance, map.Id, instance, "MapArtwork");
            if (map.Instance is { } info)
            {
                yield return new("instances", info.Slug + "/" + info.Floor, info.Name + " · " + info.FloorName,
                    new { floor = info, displayMapId = map.Id, floorKey = InstanceMapCatalog.FloorKey(map),
                        rooms = InstanceMapCatalog.QuestRooms(map), guide = InstanceGuideLinks.For(map), placedBosses = map.Points.Count },
                    provenance, map.Id, instance, info.Kind);
            }
            foreach (var point in map.Points)
            {
                if (point.Category is "Mining" or "Herbalism" && MapRelevance.Gathering(point, state) == MapRelevance.GatheringState.Hidden) continue;
                var pointSource = point.Category == "Flight" ? provenance with
                { SourceClientKey = $"{FlightReferences.Catalogue.Flavor}/{FlightReferences.Catalogue.Version}/{FlightReferences.Catalogue.SourceBuild}",
                    ObservedAt = FlightReferences.Catalogue.ReviewedAt } : provenance;
                yield return new(map.Instance is null ? "pois" : "bosses", point.Id, point.Name,
                    new { point, map.Instance, positionAvailable = true,
                        bossKey = map.Instance is null ? null : InstanceMapCatalog.BossKey(map, point) }, pointSource, map.Id, instance, point.Category);
            }
            if (map.Instance is null)
                foreach (var point in TransportMapReferences.MapPoints(state, map.Id).Where(point => point.MapId == map.Id))
                    yield return new("pois", "landmark:" + point.Id + "/" + map.Id, point.Name, point,
                        new("Public transport landmark", PublicNavigationData.SourceClient,
                            Sources: point.SourceUrl is { } url ? [new(url, "", 0)] : []), point.MapId, Category: point.Category);
        }
        if (PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas) is null)
            foreach (var source in atlasSources.Value.Sources)
                yield return new("sources", "InstanceAtlas:bundled:" + source.Url, "Bundled atlas source snapshot",
                    new { source.Url, source.Sha256, ObservedOn = source.ObservedOn ?? atlasSources.Value.ObservedOn,
                        physicalIdentityReferenceClientKey = source.ClientKey ?? atlasSources.Value.ClientKey },
                    new("Original bundled source snapshot; physical identity reference build does not establish publisher artwork build"));
        foreach (var group in InstanceMapCatalog.Maps.GroupBy(map => map.Instance!.Slug))
        {
            var map = group.First(); var info = map.Instance!;
            foreach (var name in group.SelectMany(floor => floor.Instance!.UnplacedBosses ?? []).Distinct(StringComparer.Ordinal))
                yield return new("bosses", info.Slug + "/unplaced:" + name, name,
                    new { name, instance = info.Name, info.Slug, info.GameMapId, positionAvailable = false,
                        floor = (int?)null },
                    new("Published unplaced boss name; no floor/position or encounter availability is established",
                        SourceClient(map, PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas)),
                        Sources: Sources(map, PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas))),
                    Instance: info.Slug + " " + info.Name, Category: "Boss");
        }
        var publicPois = PublicNavigationData.Current?.Pois ?? PublicPoiUpdates.Load(directory);
        if (publicPois is not null)
            foreach (var point in publicPois.Points)
            {
                if (point.Category is "Mining" or "Herbalism" && MapRelevance.Gathering(point, state) == MapRelevance.GatheringState.Hidden) continue;
                yield return new("pois", "downloaded:" + point.Id, point.Name, point,
                    new("Downloaded public POI; fetched-for client is not proof of publisher build",
                        SourceRevision: PublicComponentUpdates.Revision(PublicResourceComponent.ZonePois),
                        RetrievedAt: publicPois.UpdatedAt, Sources: publicPois.Sources.Where(source => source.Url == point.SourceUrl).ToList()), point.MapId, Category: point.Category);
            }
        var hierarchy = MapCatalog.ReferenceHierarchy;
        foreach (var link in hierarchy.Maps)
            yield return new("mapHierarchy", link.MapId.ToString(), link.Name, link,
                new("Public map ancestry and display transforms", hierarchy.ClientKey, ObservedAt: hierarchy.ObservedAt), link.MapId, Category: link.Kind);
    }

    private static string? SourceClient(MapDefinition map, ReferenceAssetSet? set)
    {
        if (map.Instance?.SourceBuild is { } build)
        {
            var parts = build.Split('.');
            return parts.Length == 4 && parts.All(part => int.TryParse(part, out _))
                ? "Forever/" + string.Join('.', parts.Take(3)) + "/" + parts[3] : null;
        }
        // A verified physical map identity/frame does not establish the artwork publisher's build.
        return set?.Manifest.SourceClientKey;
    }

    private static IReadOnlyList<PublicPoiSource> Sources(MapDefinition map, ReferenceAssetSet? set)
    {
        var known = set?.Manifest.Sources ?? (map.Instance is null ? [] : atlasSources.Value.Sources
            .Select(source => new PublicPoiSource(source.Url, source.Sha256, 0)).ToList());
        return new[] { map.SourceUrl, map.ImageSource }.Concat(map.Points.Select(point => point.SourceUrl).OfType<string>())
            .Distinct(StringComparer.Ordinal).Select(url => known.FirstOrDefault(source => source.Url == url)
                ?? new(url, "", set?.Manifest.RetrievedAt ?? 0)).ToList();
    }
}
