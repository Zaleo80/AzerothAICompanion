namespace AzerothAICompanion.Core;

/// <summary>Public facts from the same active generations used by the native UI/solver.</summary>
public static class GameDataReferences
{
    public static IEnumerable<GameDataRecord> Capture(CharacterState state)
    {
        if (!GameFiles.Forever || GameProduct.Retail(state) || state.CharacterId == ObservationEngine.GeneralChat) yield break;
        foreach (var record in ForeverRecords(state))
            yield return record with { Provenance = record.Provenance with { Edition = "Forever" } };
    }

    private static IEnumerable<GameDataRecord> ForeverRecords(CharacterState state)
    {
        foreach (var component in Enum.GetValues<PublicResourceComponent>())
        {
            var info = PublicComponentUpdates.Describe(component, state);
            var manifest = PublicReferenceAssets.Current(component)?.Manifest;
            var sources = manifest?.Sources ?? PublicComponentUpdates.Sources(component);
            yield return new("resources", component.ToString(), info.Name,
                new { info.InstalledVersion, info.Compatibility, info.InstalledRevision, sourceLinks = info.Sources,
                    sourceClientKey = manifest?.SourceClientKey, fetchedForClientKey = manifest?.TargetClientKey,
                    assetCount = manifest?.Files.Count },
                new("Installed public reference; availability checks are not observation evidence",
                    manifest?.SourceClientKey, info.InstalledRevision, RetrievedAt: manifest?.RetrievedAt));
            foreach (var source in sources)
                yield return new("sources", component + ":" + source.Url, component + " source", source,
                    new("Retained public source snapshot hash; fetched-for client is not publisher build",
                        manifest?.SourceClientKey, info.InstalledRevision, RetrievedAt: source.RetrievedAt));
            foreach (var asset in manifest?.Files ?? [])
                yield return new("assets", component + ":" + asset.Key, component + " · " + asset.Key,
                    new { component = component.ToString(), asset = asset.Key, sha256 = asset.Value },
                    new("Validated public asset metadata; no filesystem access", manifest?.SourceClientKey,
                        info.InstalledRevision, RetrievedAt: manifest?.RetrievedAt));
        }
        var flights = FlightReferences.Catalogue;
        var flightManifest = PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue)?.Manifest;
        var flightSource = new GameDataProvenance("Public flight facts; learned access and current game fares are separate observations",
            $"{flights.Flavor}/{flights.Version}/{flights.SourceBuild}",
            PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue)?.Revision,
            flights.ReviewedAt, flightManifest?.RetrievedAt, Sources: flightManifest?.Sources
                ?? flights.Sources.Select(source => new PublicPoiSource(source.Url, "", flights.ReviewedAt)).ToList());
        foreach (var flight in flights.Flights)
            yield return new("flights", flight.Id, flight.Name + " " + flight.FlightMaster, flight, flightSource,
                flight.MapId, Category: "Flight");
        if (PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue) is { Manifest.Fishing: { } fish } fishing)
            foreach (var spot in fish.Spots)
                yield return new("fishing", spot.Zone + "/" + spot.Name, spot.Zone + " · " + spot.Name,
                    new { fish.PublishedDate, spot.Zone, spot.Name, spot.MapId, spot.Total, spot.WaterKind, spot.Catches,
                        limitations = "Partial community catch samples, not probabilities. No coordinates, visible pools, skill thresholds or pool-type evidence. Missing records do not establish absence." },
                    new("Published community catch samples; publisher build unspecified", SourceRevision: fishing.Revision,
                        RetrievedAt: fishing.Manifest.RetrievedAt, Sources: fishing.Manifest.Sources), spot.MapId, Category: spot.WaterKind);
        var travel = LocalNavigationPlanner.Travel;
        var nav = PublicNavigationData.Current;
        var travelSource = new GameDataProvenance("Directed public transport; requirements/faction/class remain mandatory; times are estimates; reference costs are not current game quotes",
            travel.ClientKey, nav?.Receipt.SourceCommit ?? LocalTerrain.Source.Split('/').Last(),
            RetrievedAt: nav?.Receipt.RetrievedAt, Sources: nav?.Receipt.Sources
                ?? travel.Sources?.Select(source => new PublicPoiSource(source.Url, "", 0)).ToList());
        foreach (var node in travel.Nodes)
            yield return new("transport", "node:" + node.Id, node.Name, node, travelSource, node.MapId, Category: node.Mode);
        var nodes = travel.Nodes.ToDictionary(node => node.Id);
        foreach (var edge in travel.Edges)
            yield return new("transport", "edge:" + edge.Id,
                (nodes.GetValueOrDefault(edge.From)?.Name ?? edge.From) + " → " + (nodes.GetValueOrDefault(edge.To)?.Name ?? edge.To),
                edge, travelSource, nodes.GetValueOrDefault(edge.From)?.MapId, Category: edge.Mode);
        foreach (var point in travel.MapPoints ?? [])
            yield return new("pois", "transport:" + point.Id, point.Name, point, travelSource, point.MapId, Category: point.Category);
        var terrain = LocalTerrain.Current.ReferenceMetadata;
        var terrainSource = new GameDataProvenance("Native terrain coverage and transforms; binary collision tiles remain owned by the local solver",
            terrain.ClientKey, terrain.SourceCommit, RetrievedAt: nav?.Receipt.RetrievedAt,
            Sources: nav is null ? [] : [nav.Receipt.ArchiveSource]);
        yield return new("assets", "terrain:world-navigation.zip", "Native collision tile archive",
            new { terrain.SourceUrl, terrain.SourceCommit, artifactSha256 = terrain.OutputSha256 }, terrainSource, Category: "Terrain");
        foreach (var map in terrain.Maps)
            yield return new("terrain", "map:" + map.Id, "Terrain map " + map.Id, map, terrainSource, Category: "Coverage");
        foreach (var frame in terrain.Frames)
            yield return new("terrain", "frame:" + frame.Id, "Map frame " + frame.Id, frame, terrainSource, frame.Id, Category: "Transform");
    }
}
