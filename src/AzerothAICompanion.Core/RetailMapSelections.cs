using System.IO.Compression;
using System.Text.Json;
using Row = System.Collections.Generic.Dictionary<string, string>;

namespace AzerothAICompanion.Core;

public sealed partial class RetailAtlas
{
    internal sealed record MapVersion(int MapId, string Label);
    internal sealed record ExpandedTerrainFrame(string Sha256, MapBounds MapBounds);
    internal sealed record TerrainDetail(int AreaId, int ParentMapId, int? RelatedUiMapId, string Name,
        MinimapSource Source, bool Positioned = true, int[]? AdditionalParentMapIds = null, bool PreferredFallback = false,
        ExpandedTerrainFrame? ExpandedFrame = null)
    {
        internal bool IsParentMap(int id) => ParentMapId == id || AdditionalParentMapIds?.Contains(id) == true;
    }
    private readonly List<TerrainDetail> terrainDetails = [];
    internal TerrainDetail[] TerrainDetails(int uiMapId) => terrainDetails
        .Where(detail => detail.IsParentMap(uiMapId) || detail.RelatedUiMapId == uiMapId).ToArray();

    // A separate reference illustration has no coordinate relationship to the unassigned UI map.
    private readonly Dictionary<int, int> regionalPreviews = [];
    internal int? RegionalPreview(int id) => regionalPreviews.TryGetValue(id, out var source) ? source : null;

    private void LoadUnassignedTerrainOverviews(IReadOnlyDictionary<int, Row> ui, IReadOnlyDictionary<int, Row> gameMaps,
        IReadOnlyDictionary<int, Row>? areaTable, List<Row> assignments, ILookup<int, Row> artLinks)
    {
        if (SourceClient != Client || areaTable is null) return;

        AddRegionalPreview(997, 18, 19, 39351, 0, 3, 0);
        AddRegionalPreview(1158, 14, 15, 39326, 0, 3, 0);
        AddRegionalPreview(2252, 2057, 1848, 66410, 2, 2, 5350);
        void AddRegionalPreview(int id, int sourceId, int artId, int assignment, int system, int type, int background)
        {
            if (!ui.TryGetValue(id, out var target) || !ui.TryGetValue(sourceId, out var source)
                || target["Name_lang"] != source["Name_lang"] || Int(target, "ParentUiMapID") != 0
                || artLinks.Contains(id) || assignments.Any(row => Int(row, "UiMapID") == id)
                || !new[] { target, source }.All(row => Int(row, "System") == system && Int(row, "Type") == type
                    && Int(row, "BkgAtlasID") == background)
                || !artLinks[sourceId].Any(row => Int(row, "PhaseID") == 0 && Int(row, "UiMapArtID") == artId)
                || !assignments.Any(row => Int(row, "ID") == assignment && Int(row, "UiMapID") == sourceId)) return;
            regionalPreviews.Add(id, sourceId);
        }

        LoadSourcedOverviews(ui, gameMaps, areaTable, assignments);
        AddOverview(1343, 6, 2131, 10288, 2393025, "DarkshoreOutdoorPhase", parentMapId: 62, parentAssignmentId: 46024);
        AddOverview(1523, 3, 2246, 10887, 2994815, "2246");
        AddUndergroundOverview();
        AddLightningVeinOverview();

        // The Legion artifact scenario uses a separate copy of western Tirisfal.
        const int tirisfal = 18, artifactWorld = 1539, tirisfalWdt = 1281459;
        if (ui.TryGetValue(tirisfal, out var glades) && glades["Name_lang"] == "Tirisfal Glades" &&
            gameMaps.TryGetValue(artifactWorld, out var artifact) && artifact["Directory"] == "Artifact-AcquisitionArmsHolyShadow" &&
            Int(artifact, "CosmeticParentMapID") == 0 && Int(artifact, "InstanceType") == 5 && Int(artifact, "WdtFileDataID") == tirisfalWdt &&
            assignments.Any(row => Int(row, "ID") == 39351 && Int(row, "UiMapID") == tirisfal &&
                Int(row, "MapID") == 0 && Int(row, "AreaID") == 85) &&
            areaTable.TryGetValue(8044, out var artifactArea) && Int(artifactArea, "ContinentID") == artifactWorld &&
            artifactArea["AreaName_lang"] == glades["Name_lang"] && areaTable.TryGetValue(7978, out var tomb) &&
            Int(tomb, "ParentAreaID") == 85 && tomb["AreaName_lang"] == "Keeper's Rest")
        {
            var source = new MinimapSource(null, artifactWorld, tirisfalWdt, false);
            terrainDetails.Add(new(8044, tirisfal, null, "Tyr's Fall · Artifact scenario", source, Positioned: false));
            terrainDetails.Add(new(7978, tirisfal, null, "Tomb of Tyr · Interior", source, Positioned: false));
        }

        // The outdoor Forgotten Crypt has a placed model but no UiMap of its own.
        const int deadwind = 42, crypt = 8420, deadwindAssignment = 39586, easternKingdoms = 0, easternKingdomsWdt = 775971;
        if (areaTable.TryGetValue(crypt, out var cryptArea) && cryptArea["AreaName_lang"] == "Forgotten Crypt" &&
            Int(cryptArea, "ContinentID") == easternKingdoms && Int(cryptArea, "ParentAreaID") == 41 &&
            ui.TryGetValue(deadwind, out var deadwindMap) && deadwindMap["Name_lang"] == "Deadwind Pass" &&
            Int(deadwindMap, "System") == 0 && Int(deadwindMap, "Type") == 3 &&
            gameMaps.TryGetValue(easternKingdoms, out var easternWorld) && Int(easternWorld, "WdtFileDataID") == easternKingdomsWdt &&
            assignments.Any(row => Int(row, "ID") == deadwindAssignment && Int(row, "UiMapID") == deadwind &&
                Int(row, "MapID") == easternKingdoms && Int(row, "AreaID") == 41 && Int(row, "OrderIndex") == 0))
            terrainDetails.Add(new(crypt, deadwind, null, cryptArea["AreaName_lang"],
                new(deadwindAssignment, easternKingdoms, easternKingdomsWdt, false), Positioned: false));

        const int tombOfSecrets = 6200, kunLai = 379, kunLaiAssignment = 42228, pandaria = 870, pandariaWdt = 805681;
        if (areaTable.TryGetValue(tombOfSecrets, out var moguTomb) && moguTomb["AreaName_lang"] == "Tomb of Secrets" &&
            Int(moguTomb, "ContinentID") == pandaria && Int(moguTomb, "ParentAreaID") == 5841 &&
            ui.TryGetValue(kunLai, out var summit) && Int(summit, "System") == 0 && Int(summit, "Type") == 3 &&
            gameMaps.TryGetValue(pandaria, out var pandariaWorld) && Int(pandariaWorld, "WdtFileDataID") == pandariaWdt &&
            assignments.Any(row => Int(row, "ID") == kunLaiAssignment && Int(row, "UiMapID") == kunLai &&
                Int(row, "MapID") == pandaria && Int(row, "AreaID") == 5841 && Int(row, "OrderIndex") == 0))
            terrainDetails.Add(new(tombOfSecrets, kunLai, null, $"{moguTomb["AreaName_lang"]} · Interior",
                new(kunLaiAssignment, pandaria, pandariaWdt, false, ModelPlacementId: 6731242), Positioned: false));

        // The abbreviated Dracthyr introduction has outdoor terrain on the War Creche's world.
        const int reach = 2118, creche = 2373, introduction = 2785, exterior = 15509, introductionArea = 15780, wdt = 5903065;
        if (ui.TryGetValue(reach, out var zone) && ui.TryGetValue(creche, out var interior) &&
            Int(interior, "ParentUiMapID") == reach && Int(interior, "System") == 0 && Int(interior, "Type") == 4 &&
            gameMaps.TryGetValue(introduction, out var scenario) && scenario["Directory"] == "2785" &&
            Int(scenario, "CosmeticParentMapID") == 2444 && Int(scenario, "WdtFileDataID") == wdt &&
            areaTable.TryGetValue(exterior, out var terrain) && Int(terrain, "ContinentID") == introduction &&
            terrain["AreaName_lang"] == zone["Name_lang"] && areaTable.TryGetValue(introductionArea, out var mode) &&
            Int(mode, "ContinentID") == introduction && mode["AreaName_lang"] == "Forbidden Reach - (11.0.5 Version) - Dracthyr for All" &&
            assignments.Where(row => Int(row, "UiMapID") == creche && Int(row, "MapID") == introduction &&
                Int(row, "WMODoodadPlacementID") == 50255962).Select(row => Int(row, "ID")).Order()
                .SequenceEqual(Enumerable.Range(68461, 7)))
            terrainDetails.Add(new(exterior, reach, null, "Dracthyr starting area", new(null, introduction, wdt, false), Positioned: false));

        foreach (var review in assignedVariantTerrain)
        {
            var (geographic, alternate, label) = reviewedMapVersions.Single(version => version.Alternate.Id == review.MapId);
            if (GeographicMapId(alternate.Id) != geographic.Id ||
                BaseArtId(alternate.Id) != review.ArtId || BaseArtId(geographic.Id) != review.ArtId ||
                !gameMaps.TryGetValue(alternate.World, out var world) || Int(world, "InstanceType") != review.WorldType ||
                Int(world, "CosmeticParentMapID") != geographic.World || Int(world, "WdtFileDataID") != review.WdtId ||
                !areaTable.TryGetValue(review.AreaId, out var area) || Int(area, "ContinentID") != alternate.World ||
                Int(area, "ParentAreaID") != 0 || area["AreaName_lang"] != ui[geographic.Id]["Name_lang"] ||
                !assignments.Any(row => Int(row, "ID") == alternate.Assignment &&
                    Int(row, "AreaID") == (review.AssignmentAreaId ?? review.AreaId))) continue;

            terrainDetails.Add(new(review.AreaId, geographic.Id, null, $"{label} · Terrain",
                new(null, alternate.World, review.WdtId, false), Positioned: false, AdditionalParentMapIds: [alternate.Id]));
        }

        void AddOverview(int mapId, int mapType, int gameMapId, int areaId, int wdt, string directory,
            int? parentMapId = null, int? parentAssignmentId = null)
        {
            if (!ui.TryGetValue(mapId, out var map) || Int(map, "System") != 0 || Int(map, "Type") != mapType ||
                !gameMaps.TryGetValue(gameMapId, out var world) || world["Directory"] != directory ||
                world["MapName_lang"] != map["Name_lang"] || Int(world, "InstanceType") != 0 ||
                Int(world, "WdtFileDataID") != wdt || !areaTable.TryGetValue(areaId, out var area) ||
                Int(area, "ContinentID") != gameMapId || assignments.Any(row => Int(row, "UiMapID") == mapId) ||
                artLinks.Contains(mapId)) return;

            if (parentMapId is { } parent)
            {
                if (!assignments.Any(row => Int(row, "ID") == parentAssignmentId && Int(row, "UiMapID") == parent &&
                    Int(row, "AreaID") == areaId && Int(row, "MapID") == Int(world, "ParentMapID"))) return;
            }
            else if (Int(area, "ParentAreaID") != 0 ||
                     !area["AreaName_lang"].Equals(map["Name_lang"], StringComparison.OrdinalIgnoreCase)) return;

            terrainDetails.Add(new(areaId, parentMapId ?? mapId, mapId, map["Name_lang"],
                new(null, gameMapId, wdt, false), Positioned: false));
            if (parentMapId is int parentId) AddOverviewVersion(mapId, parentId, map["Name_lang"]);
        }

        void AddUndergroundOverview()
        {
            const int khazAlgar = 2274, underground = 2275, worldId = 2601, wdt = 4914790, areaId = 14665;
            if (ReadArtworkManifest<QuestTerrainOverview>(MinimapArtworkArchive, "terrain-14665.json", MinimapArtworkEntryLimit) is not
                { MapId: khazAlgar, RelatedUiMapId: underground, GameMapId: worldId, TerrainAreaId: areaId, WdtFileId: wdt,
                  QuestPoiBlobId: 505957, TerrainTileCount: 768, Build: var build } || build != Build ||
                !ui.TryGetValue(underground, out var map) || Int(map, "System") != 0 || Int(map, "Type") != 6 ||
                map["Name_lang"] != "11.0 - Underground [Deprecated]" ||
                !ui.TryGetValue(khazAlgar, out var continent) || Int(continent, "System") != 0 || Int(continent, "Type") != 2 ||
                !gameMaps.TryGetValue(worldId, out var world) || Int(world, "InstanceType") != 0 ||
                Int(world, "WdtFileDataID") != wdt || world["MapName_lang"] != continent["Name_lang"] ||
                !areaTable.TryGetValue(areaId, out var area) || Int(area, "ContinentID") != worldId ||
                Int(area, "ParentAreaID") != 0 || area["AreaName_lang"] != continent["Name_lang"] ||
                assignments.Any(row => Int(row, "UiMapID") == underground) || artLinks.Contains(underground) ||
                !assignments.Any(row => Int(row, "ID") == 67665 && Int(row, "UiMapID") == khazAlgar &&
                    Int(row, "MapID") == worldId && Int(row, "OrderIndex") == 1)) return;

            const string label = "Underground · Client terrain";
            terrainDetails.Add(new(areaId, khazAlgar, underground, label, new(null, worldId, wdt, false), Positioned: false));
            AddOverviewVersion(underground, khazAlgar, label);

            foreach (var (caveId, name, parent, parentArea, reference, placement) in new[]
            {
                (14946, "Pillar-nest Vosh", 2255, 14752, 67562, 44247940),
                (14948, "Pillar-nest Xesh", 2216, 14753, 67404, 43938138)
            })
            {
                if (!areaTable.TryGetValue(caveId, out var cave) || cave["AreaName_lang"] != name ||
                    Int(cave, "ContinentID") != worldId || Int(cave, "ParentAreaID") != parentArea ||
                    !assignments.Any(row => Int(row, "ID") == reference && Int(row, "UiMapID") == parent &&
                        Int(row, "MapID") == worldId && Int(row, "AreaID") == parentArea)) continue;
                terrainDetails.Add(new(caveId, parent, null, $"{name} · Interior",
                    new(null, worldId, wdt, false, ModelGroupId: 70335, ModelPlacementId: placement),
                    Positioned: false, AdditionalParentMapIds: [underground]));
            }
        }

        void AddLightningVeinOverview()
        {
            const int mine = 517, island = 516, areaId = 6681, worldId = 1126, wdt = 844121, placement = 8513458;
            if (!ui.TryGetValue(mine, out var map) || Int(map, "System") != 0 || Int(map, "Type") != 5 ||
                Int(map, "ParentUiMapID") != island || !artLinks[mine].Any(row => Int(row, "UiMapArtID") == 534) ||
                !gameMaps.TryGetValue(worldId, out var world) || Int(world, "WdtFileDataID") != wdt ||
                !areaTable.TryGetValue(areaId, out var area) || Int(area, "ContinentID") != worldId ||
                Int(area, "ParentAreaID") != 6677 || area["AreaName_lang"] != map["Name_lang"]) return;

            var groups = assignments.Where(row => Int(row, "UiMapID") == mine && Int(row, "MapID") == worldId &&
                    Int(row, "WMODoodadPlacementID") == placement)
                .OrderBy(row => Int(row, "ID")).Select(row => (Int(row, "ID"), Int(row, "WMOGroupID")));
            if (!groups.SequenceEqual([(42905, 35330), (42906, 35338), (42907, 35339), (42908, 35354),
                    (42909, 35458), (42910, 35459), (42911, 35515), (42912, 35516)])) return;

            terrainDetails.Add(new(areaId, mine, null, $"{map["Name_lang"]} · Interior",
                new(null, worldId, wdt, false, ModelPlacementId: placement), Positioned: false));
        }

        void AddOverviewVersion(int mapId, int parentId, string label)
        {
            if (!GameFiles.RetailMinimapArt || !BrowseMaps.Any(choice => choice.Id == mapId)) return;
            var geographicId = GeographicMapId(parentId);
            if (Hierarchy.Find(geographicId) is not { } geographic) return;

            var family = mapVersions.GetValueOrDefault(geographicId) ?? [new(geographicId, geographic.Name)];
            MapVersion[] versions = [.. family, new(mapId, label)];
            foreach (var version in versions)
                mapVersions[version.MapId] = versions;
            geographicMapIds[mapId] = geographicId;
        }
    }

    internal const string MinimapArtworkArchive = "Retail.minimap-frames.zip";
    internal const int MinimapArtworkEntryLimit = 442;
    internal const int MinimapArtworkByteLimit = 34 * 1024 * 1024;

    private sealed record QuestTerrainOverview(int MapId, int RelatedUiMapId, int GameMapId, int TerrainAreaId, int WdtFileId,
        int QuestPoiBlobId, int TerrainTileCount, string Build);
    private sealed record OverviewParent(int MapId, int ParentReferenceAssignmentId);
    private sealed record OverviewModelReference(int WdtFileId, int ModelFileId, int PlacementId, int GroupId);
    private sealed record SourcedOverview(int GameMapId, int TerrainAreaId, int MapId, int WdtFileId,
        int ParentReferenceAssignmentId, string Name, string Build, string? DisplayName, OverviewParent?[]? AdditionalParents,
        int? WorldType, bool ParentWorldArea = false, int[]? ContinentAssignments = null,
        int? ModelGroupId = null, int? ModelPlacementId = null, OverviewModelReference? ReferenceModel = null,
        int[]? FloorAssignments = null, int[]? CampaignAssignments = null);

    // Queue, chapter and phase artwork is display-only, including art scoped to an existing floor.
    private void LoadSourcedOverviews(IReadOnlyDictionary<int, Row> ui, IReadOnlyDictionary<int, Row> gameMaps,
        IReadOnlyDictionary<int, Row> areas, List<Row> assignments)
    {
        var byId = assignments.ToDictionary(row => Int(row, "ID"));
        var assignmentsByWorld = assignments.ToLookup(row => Int(row, "MapID"));
        Load("arena-catalogue.json", 4, "PvP arena");
        Load("scenario-catalogue.json", 5, "Scenario");
        Load("seasonal-catalogue.json", 1, null);
        Load("phase-catalogue.json", null, null);

        void Load(string entry, int? worldType, string? suffix)
        {
            if (ReadArtworkManifest<SourcedOverview?[]>(MinimapArtworkArchive, entry, MinimapArtworkEntryLimit)
                is not { Length: > 0 and <= 57 } overviews) return;
            foreach (var overview in overviews)
            {
                if (overview is not { Name: { } name } || overview.Build != Build || overview.WdtFileId <= 0 ||
                    !Named(name) || !Named(overview.DisplayName ?? name) ||
                    !gameMaps.TryGetValue(overview.GameMapId, out var world) ||
                    (worldType ?? overview.WorldType) is not (0 or 1 or 2 or 4 or 5) ||
                    Int(world, "InstanceType") != (worldType ?? overview.WorldType) ||
                    Int(world, "WdtFileDataID") != overview.WdtFileId || world["MapName_lang"] != name ||
                    !areas.TryGetValue(overview.TerrainAreaId, out var area) ||
                    GeographicAssignment(overview.MapId, overview.ParentReferenceAssignmentId) is not { } assignment ||
                    !MatchesRaidVariant(world, ui[overview.MapId], assignment) ||
                    !MatchesSeasonalDungeon(world, area, ui[overview.MapId], assignment) ||
                    !MatchesTerrainArea(area, world, assignment, ui[overview.MapId], overview) ||
                    !MatchesWorldAssignments(overview, ui[overview.MapId], assignment, area) ||
                    !MatchesModelScope(overview, assignment) ||
                    overview.AdditionalParents is { } parents && (parents.Length > 4 || parents.Any(parent =>
                        parent is null || GeographicAssignment(parent.MapId, parent.ParentReferenceAssignmentId) is not { } reference ||
                        !MatchesSeasonalDungeon(world, area, ui[parent.MapId], reference))))
                    continue;

                var label = overview.DisplayName ?? name;
                if (suffix is not null) label = $"{label} · {suffix}";
                terrainDetails.Add(new(overview.TerrainAreaId, overview.MapId, null, label,
                    new(null, overview.GameMapId, overview.WdtFileId, false,
                        ModelGroupId: overview.ModelGroupId, ModelPlacementId: overview.ModelPlacementId), Positioned: false,
                    AdditionalParentMapIds: overview.AdditionalParents?.Select(parent => parent!.MapId).ToArray()));
            }
        }

        Row? GeographicAssignment(int id, int assignmentId) => ui.TryGetValue(id, out var parent) && Int(parent, "System") == 0 &&
            byId.TryGetValue(assignmentId, out var assignment) && Int(assignment, "UiMapID") == id && Int(assignment, "OrderIndex") == 0
            ? assignment : null;

        bool MatchesRaidVariant(Row world, Row parent, Row assignment) => Int(world, "InstanceType") != 2 ||
            Int(parent, "Type") == 4 && gameMaps.TryGetValue(Int(assignment, "MapID"), out var parentWorld) &&
            Int(parentWorld, "InstanceType") == 2 && parentWorld["MapName_lang"] == world["MapName_lang"];

        bool MatchesSeasonalDungeon(Row world, Row area, Row parent, Row assignment) =>
            Int(world, "InstanceType") != 1 || Int(parent, "Type") == 4 && parent["Name_lang"] == area["AreaName_lang"] &&
            gameMaps.TryGetValue(Int(assignment, "MapID"), out var parentWorld) &&
            Int(parentWorld, "InstanceType") == 1 && parentWorld["MapName_lang"] == area["AreaName_lang"];

        bool MatchesModelScope(SourcedOverview overview, Row parent) => overview.ModelGroupId is null
            ? overview.ModelPlacementId is null
            : overview is { WorldType: 5, ModelGroupId: > 0, ModelPlacementId: > 0 } &&
                assignmentsByWorld[Int(parent, "MapID")].Any(row =>
                    Int(row, "UiMapID") == overview.MapId && Int(row, "WMOGroupID") == overview.ModelGroupId);

        bool MatchesWorldAssignments(SourcedOverview overview, Row geographicMap, Row geographicAssignment, Row area)
        {
            var rows = assignmentsByWorld[overview.GameMapId];
            if (overview.CampaignAssignments is { } campaignAssignments)
                return overview is { WorldType: 5, FloorAssignments: null, ContinentAssignments: null } &&
                    campaignAssignments.Length is > 0 and <= 4 && Int(geographicMap, "Type") == 6 &&
                    geographicMap["Name_lang"] == area["AreaName_lang"] &&
                    Int(geographicAssignment, "MapID") == overview.GameMapId &&
                    Int(geographicAssignment, "AreaID") == overview.TerrainAreaId &&
                    rows.Where(row => Int(row, "UiMapID") == overview.MapId).Select(row => Int(row, "ID"))
                        .Order().SequenceEqual(campaignAssignments) &&
                    (overview.AdditionalParents is null || overview.AdditionalParents.All(MatchesCampaignParent));
            if (overview.FloorAssignments is { } floorAssignments)
                return overview is { WorldType: 5, ContinentAssignments: null, AdditionalParents: null } &&
                    floorAssignments.Length is > 0 and <= 12 && Int(geographicMap, "Type") == 4 &&
                    geographicMap["Name_lang"] == overview.Name && Int(geographicAssignment, "MapID") == overview.GameMapId &&
                    rows.Where(row => Int(row, "UiMapID") == overview.MapId).Select(row => Int(row, "ID"))
                        .Order().SequenceEqual(floorAssignments);
            if (overview.ContinentAssignments is null)
                return !rows.Any();
            if (!overview.ParentWorldArea || overview.WorldType != 5 ||
                overview.ContinentAssignments.Length is < 1 or > 4 ||
                !rows.Select(row => Int(row, "ID")).Order().SequenceEqual(overview.ContinentAssignments) ||
                !ui.TryGetValue(Int(geographicMap, "ParentUiMapID"), out var continent) ||
                !rows.Any(row => Int(row, "UiMapID") == Int(continent, "ID")))
                return false;

            return rows.All(row => Int(row, "OrderIndex") > 0 && Int(row, "AreaID") == 0 &&
                ui.TryGetValue(Int(row, "UiMapID"), out var map) && Int(map, "Type") == 2 &&
                map["Name_lang"] == continent["Name_lang"]);

            bool MatchesCampaignParent(OverviewParent? access)
            {
                if (access is null || GeographicAssignment(access.MapId, access.ParentReferenceAssignmentId) is not { } target ||
                    !ui.TryGetValue(access.MapId, out var zone) || Int(zone, "Type") != 3 ||
                    zone["Name_lang"] != geographicMap["Name_lang"] ||
                    zone["ParentUiMapID"] != geographicMap["ParentUiMapID"]) return false;
                return new[] { "Region_0", "Region_1", "Region_3", "Region_4" }
                    .All(edge => Math.Abs(Number(target, edge) - Number(geographicAssignment, edge)) <= .005);
            }
        }

        bool MatchesTerrainArea(Row area, Row world, Row parent, Row parentMap, SourcedOverview overview)
        {
            var continent = Int(area, "ContinentID");
            var parentArea = Int(area, "ParentAreaID");
            var geographicArea = Int(parent, "AreaID");
            var cosmeticParent = Int(world, "CosmeticParentMapID");
            var geographicWorld = Int(parent, "MapID");
            if (overview.ReferenceModel is { } reference)
                return overview.WorldType == 5 && Int(parentMap, "Type") is 4 or 6 &&
                    area["AreaName_lang"] == parentMap["Name_lang"] &&
                    reference is { WdtFileId: > 0, ModelFileId: > 0, PlacementId: > 0, GroupId: > 0 } &&
                    Int(parent, "WMODoodadPlacementID") == reference.PlacementId &&
                    Int(parent, "WMOGroupID") == reference.GroupId &&
                    gameMaps.TryGetValue(geographicWorld, out var referenceWorld) &&
                    Int(referenceWorld, "WdtFileDataID") == reference.WdtFileId;
            if (overview.ParentWorldArea)
                return cosmeticParent == -1 && continent == geographicWorld && geographicArea >= 0 &&
                    parentArea == geographicArea && (Int(world, "InstanceType") == 5 ||
                        Int(world, "InstanceType") == 0 && Int(world, "ParentMapID") == geographicWorld);
            return continent == Int(world, "ID") && parentArea == 0 ||
                continent == cosmeticParent && continent == geographicWorld &&
                geographicArea > 0 && (parentArea == geographicArea || Int(area, "ID") == geographicArea);
        }
    }


    private void LoadTerrainDetails(IReadOnlyDictionary<int, Row>? areaTable, Dictionary<int, MapDefinition> floors)
    {
        if (SourceClient != Client || areaTable is null) return;
        const int nazjatar = 1355, maldraxxus = 1536, vortrexxis = 1724, citadelArea = 12820;
        int? raid = floors.TryGetValue(1515, out var map) && map.Instance is
            { GameMapId: 2164, ParentMapId: nazjatar, Kind: "Raid" } ? 1515 : null;
        // The Gate of the Queen forms the exterior entrance of The Eternal Palace.
        foreach (var (parent, areaId, related, suffix) in new (int, int, int?, string)[]
                 { (nazjatar, 10546, raid, ""), (nazjatar, 11383, null, ""), (maldraxxus, 13505, null, " · Exterior"),
                   (maldraxxus, 13340, null, " · Crash site"), (maldraxxus, 12777, null, " · Terrain") })
            if (areas.TryGetValue(parent, out var zoneArea) && TerrainArtworkVersion(parent) is { } source &&
                areaTable.TryGetValue(areaId, out var area) && Int(area, "ParentAreaID") == zoneArea &&
                Int(area, "ContinentID") == source.GameMapId && Named(area["AreaName_lang"]))
                terrainDetails.Add(new(areaId, parent, related, area["AreaName_lang"] + suffix, source));

        foreach (var (parent, zoneArea, assignmentId, world, wdt, reviewed) in
                 new (int, int, int, int, int, int[])[]
                 {
                     (76, 16, 39829, 1, 782779, [1256]),
                     (108, 3519, 39880, 530, 828395, [3697, 3974, 3975, 3976, 3978]),
                     (194, 4737, 40510, 648, 787837, [4766, 4767, 4768, 4770, 4771, 4772, 4773, 4822])
                 })
        {
            if (areas.GetValueOrDefault(parent) != zoneArea || TerrainArtworkVersion(parent) is not { } native ||
                (native.AssignmentId, native.GameMapId, native.WdtFileId) != (assignmentId, world, wdt))
                continue;
            int[]? additionalParents = parent == 76 && GeographicMapId(1317) == parent &&
                TerrainArtworkVersion(1317) is { AssignmentId: 45887, GameMapId: 1, WdtFileId: 782779 }
                ? [1317] : null;
            foreach (var areaId in reviewed)
                if (areaTable.TryGetValue(areaId, out var area) && Int(area, "ParentAreaID") == zoneArea &&
                    Int(area, "ContinentID") == world && Named(area["AreaName_lang"]))
                    terrainDetails.Add(new(areaId, parent, null, area["AreaName_lang"], native,
                        AdditionalParentMapIds: additionalParents));
        }

        const int coiledIsle = 2512, coiledIsleArea = 16365;
        if (areas.GetValueOrDefault(coiledIsle) == coiledIsleArea &&
            TerrainArtworkVersion(coiledIsle) is { AssignmentId: 69193, GameMapId: 0, WdtFileId: 775971 } isleFrame)
        {
            ReadOnlySpan<int> reviewed =
            [
                16769, 16771, 16774, 16775, 16776, 16777, 16778, 16779, 16780, 16781, 16782, 16783, 16784,
                16785, 16786, 16787, 16788, 16789, 16790, 16791, 16792, 16793, 16795, 16824, 16830, 16897
            ];
            foreach (var areaId in reviewed)
                if (areaTable.TryGetValue(areaId, out var area) && Int(area, "ParentAreaID") == coiledIsleArea &&
                    Int(area, "ContinentID") == isleFrame.GameMapId && Named(area["AreaName_lang"]))
                    terrainDetails.Add(new(areaId, coiledIsle, null, area["AreaName_lang"], isleFrame));
        }

        if (areas.TryGetValue(maldraxxus, out var maldraxxusParent) && maldraxxusParent == 11462 &&
            TerrainArtworkVersion(maldraxxus) is { AssignmentId: 47601, GameMapId: 2222, WdtFileId: 2852007 } vaultFrame)
            terrainDetails.Add(new(maldraxxusParent, maldraxxus, null, "Etheric Vault · Interior",
                vaultFrame with { ModelGroupId = 62200, ModelPlacementId = 26343933 }, Positioned: false));

        if (Hierarchy.Find(vortrexxis) is { ParentMapId: maldraxxus, Name: "Vortrexxis" } &&
            areas.TryGetValue(maldraxxus, out var maldraxxusArea) &&
            areaTable.TryGetValue(citadelArea, out var citadel) && Int(citadel, "ParentAreaID") == maldraxxusArea &&
            Int(citadel, "ContinentID") == 2222 && citadel["AreaName_lang"] == "Vortrexxis" &&
            ModelMinimapDetails(vortrexxis) is
                [{ AssignmentId: 51380, GameMapId: 2277, WdtFileId: 3074450, ModelGroupId: 63572 } chamber])
        {
            terrainDetails.Add(new(citadelArea, maldraxxus, null, "Vortrexxis · Exterior model",
                new(null, chamber.GameMapId, chamber.WdtFileId, false),
                Positioned: false, AdditionalParentMapIds: [vortrexxis]));
        }

        const int entrance = 1705, testFloor = 1658, torghastArea = 10472;
        if (RelatedModelIllustration(entrance) is { } pair &&
            MinimapArtworkSource(entrance) is { GameMapId: 2162, WdtFileId: 2461919, ModelAssignmentIds.Length: 20 } entranceSource &&
            areaTable.TryGetValue(torghastArea, out var torghast) && Int(torghast, "ContinentID") == entranceSource.GameMapId)
        {
            // The producer crops (292,136,1135,895), scales to 702 by 632, and places the result at (150,18).
            // Locate the original 1002 by 668 client viewport at (200,200) in that expanded image.
            const double scaleX = 702d / 843, scaleY = 632d / 759;
            var clientFrame = new MapBounds((150 + (200 - 292) * scaleX) / 1002,
                (18 + (200 - 136) * scaleY) / 668, scaleX, scaleY);
            var expanded = new ExpandedTerrainFrame(
                "64A6F3545F36EDA3E60FB79015B6EE95C9F4C3A68F99A5D6E3985AA5205AD198", clientFrame);
            terrainDetails.Add(new(torghastArea, entrance, null, "Torghast Entrance · Expanded corridor view", entranceSource,
                Positioned: false, AdditionalParentMapIds: [pair.IllustrationMapId], ExpandedFrame: expanded));
        }

        if (Hierarchy.Find(testFloor) is { Name: "Alpha_TG_R02" } &&
            ModelMinimapDetails(testFloor).SingleOrDefault(item => item.AssignmentId == 50137) is
                { GameMapId: 2162, WdtFileId: 2461919, ModelGroupId: 61885, ModelPlacementId: 29171388 } fragment)
            terrainDetails.Add(new(torghastArea, testFloor, null, "Torghast · Legacy floor fragment", fragment,
                Positioned: false, PreferredFallback: true));
    }

    internal sealed record InteriorArtwork(int MapId, int ArtId, string Label);
    private readonly Dictionary<int, List<InteriorArtwork>> interiorArtwork = [];
    internal IReadOnlyList<InteriorArtwork> InteriorArtworkFor(int parentId) =>
        interiorArtwork.TryGetValue(parentId, out var charts) ? charts : [];

    // The exact Retail object placements identify the AreaTable title for these unnamed UiMaps.
    private static readonly Dictionary<int, (int PlacementId, int AreaId)> interiorNames = new()
    {
        [1500] = (25430962, 10506),
        [1524] = (25570929, 10338),
    };

    private string InteriorArtworkName(int id, string fallback, IEnumerable<Row> owners,
        IReadOnlyDictionary<int, Row>? areas)
    {
        if (SourceClient != Client || !interiorNames.TryGetValue(id, out var identity) ||
            areas is null || !areas.TryGetValue(identity.AreaId, out var area) ||
            !Named(area["AreaName_lang"])) return fallback;
        var assignments = owners.ToArray();
        return assignments.Length > 0 && assignments.All(row =>
            Int(row, "WMODoodadPlacementID") == identity.PlacementId && Int(row, "WMOGroupID") > 0 &&
            Int(row, "MapID") == Int(area, "ContinentID")) ? area["AreaName_lang"] : fallback;
    }

    internal sealed record TerrainIllustration(int MinimapId, int IllustrationId, int ArtId,
        string? IllustrationLabel = null);

    private sealed record MapCaption(string Title, string Kind, string? Expansion);
    private readonly Dictionary<int, string> searchMapDetails = [];
    internal string? SearchMapDetail(int id) => searchMapDetails.GetValueOrDefault(id);

    // Retail Map.ExpansionID follows Enum.ExpansionLevel. Shared base continents
    // do not establish which expansion added a zone or changed its appearance.
    private static string? ExpansionName(string? expansion) => expansion switch
    {
        "1" => "The Burning Crusade",
        "2" => "Wrath of the Lich King",
        "3" => "Cataclysm",
        "4" => "Mists of Pandaria",
        "5" => "Warlords of Draenor",
        "6" => "Legion",
        "7" => "Battle for Azeroth",
        "8" => "Shadowlands",
        "9" => "Dragonflight",
        "10" => "The War Within",
        "11" => "Midnight",
        _ => null
    };

    private MapCaption Caption(MapDefinition map, Row row, Row? game, HashSet<string> overviewNames)
    {
        var parent = Hierarchy.Find(Int(row, "ParentUiMapID"))?.Name;
        var title = game?["MapName_lang"] ?? "";
        var expansion = ExpansionName(game?.GetValueOrDefault("ExpansionID"));
        // A patch-prefixed working title can describe a later use of an older
        // physical map. Keep its description without attributing it to that expansion.
        var space = title.IndexOf(' ');
        if (space > 0 && Version.TryParse(title.AsSpan(0, space), out _))
        {
            title = title[(space + 1)..].TrimStart(' ', '-');
            expansion = null;
        }
        if (!Named(title) || title.Any(char.IsAsciiDigit) || overviewNames.Contains(title)
            || title.Equals(parent, StringComparison.OrdinalIgnoreCase))
            title = map.Name;
        var kind = Int(row, "System") switch
        {
            2 => "Adventure map",
            3 => "Minimap",
            _ when MinimapArtworkSource(map.Id) is not null => "Minimap overview",
            _ => game?.GetValueOrDefault("InstanceType") switch
            {
                "1" => "Dungeon",
                "2" => "Raid",
                "3" => "Battleground",
                "4" => "Arena",
                "5" => "Scenario",
                _ => Int(row, "Type") switch
                {
                    2 => "Continent", 3 => "Zone map", 5 => "Local map", 6 => "Alternate map", _ => "Map"
                }
            }
        };
        return new(title, kind, expansion);
    }

    private string SearchDetail(MapDefinition map, MapCaption? caption)
    {
        var parent = Hierarchy.Find(map.Id)?.ParentMapId is int id ? Hierarchy.Find(id)?.Name : null;
        var context = caption?.Expansion ?? parent;
        var kind = map.Instance?.Kind ?? caption?.Kind ?? "Map";
        return context is null || context == map.Name ? kind : $"{kind} · {context}";
    }

    private static MapVersion[] VersionLabels(int[] ids, Dictionary<int, MapCaption> mapCaptions)
    {
        var titles = ids.ToLookup(id => mapCaptions[id].Title, StringComparer.OrdinalIgnoreCase);
        var labels = ids.Select(id =>
        {
            var caption = mapCaptions[id];
            var matches = titles[caption.Title];
            var label = caption.Title;
            if (caption.Expansion is { } expansion && matches.Any(other => mapCaptions[other].Expansion != expansion))
                label += " · " + expansion;
            else if (matches.Any(other => mapCaptions[other].Kind != caption.Kind))
                label += " · " + caption.Kind;
            return new MapVersion(id, label);
        }).ToArray();
        return DistinguishViews(labels);
    }

    private static MapVersion[] DistinguishViews(MapVersion[] versions, bool hasPrimary = true)
    {
        foreach (var group in versions.Index().GroupBy(item => item.Item.Label, StringComparer.OrdinalIgnoreCase))
        {
            var count = group.Count();
            if (count < 2) continue;
            var position = 0;
            foreach (var (index, version) in group)
            {
                position++;
                var suffix = !hasPrimary || count > 2 || !group.Any(entry => entry.Index == 0) ? $"View {position} of {count}" : position == 1 ? "Main view" : "Alternate view";
                versions[index] = version with { Label = $"{version.Label} · {suffix}" };
            }
        }
        return versions;
    }

    private readonly Dictionary<int, Dictionary<int, MapBounds>> mapSelections = [];
    private readonly HashSet<int> hiddenBrowseMaps = [];
    private readonly HashSet<int> worldOverviews = [];
    private readonly Dictionary<int, IReadOnlyList<MapVersion>> mapVersions = [];
    private readonly HashSet<int> adventureMapVersions = [];
    private readonly Dictionary<int, IReadOnlyList<MapVersion>> minimapVersions = [];
    private readonly Dictionary<int, TerrainIllustration> terrainIllustrations = [];
    private readonly Dictionary<int, int> continentArtwork = [];
    private readonly Dictionary<int, int> terrainPreviewAlternates = [];
    private readonly Dictionary<int, int> geographicMapIds = [];
    private IReadOnlyList<MapLink>? locationReferenceLinks;
    internal IReadOnlyList<MapLink> LocationReferenceLinks => locationReferenceLinks ?? WorldLinks;

    internal IReadOnlyList<MapDefinition> BrowseMaps { get; }
    internal bool CanBrowseMap(int mapId) => !hiddenBrowseMaps.Contains(mapId);
    internal bool IsWorldOverview(int mapId) => worldOverviews.Contains(mapId);
    internal IReadOnlyList<MapVersion> Versions(int mapId)
    {
        var geographicId = GeographicMapId(mapId);
        var baseId = ArchivedWorldArtworkFor(mapId) is null ? mapId : geographicId;
        var current = (GameFiles.RetailMinimapArt ? minimapVersions.GetValueOrDefault(baseId) : null)
            ?? mapVersions.GetValueOrDefault(baseId) ?? [];
        var archived = ArchivedWorldArtworkManifest;
        if (archived is null) return current;

        var history = archived.Views.OfType<ArchivedWorldFrame>()
            .Where(view => ArchivedWorldArtworkFor(view.MapId) is not null &&
                GeographicMapId(view.DonorMapId) == geographicId)
            .OrderBy(view => view.MapId)
            .Select(view => new MapVersion(view.MapId, $"Archived illustration · {archived.SourceBuild}"))
            .ToArray();
        if (history.Length == 0 || Hierarchy.Find(geographicId) is not { } geographic) return current;
        if (current.Count == 0) current = [new(geographicId, geographic.Name)];
        return [.. current, .. DistinguishViews(history, hasPrimary: false)];
    }
    internal TerrainIllustration? MatchingTerrainIllustration(int mapId) => terrainIllustrations.GetValueOrDefault(mapId);
    internal int? MatchingContinentArtwork(int mapId) =>
        continentArtwork.TryGetValue(mapId, out var illustration) ? illustration : null;

    internal (int MapId, MinimapSource Source)? TerrainPreview(int mapId)
    {
        if (MatchingContinentArtwork(mapId) is not null && MinimapArtworkSource(mapId) is { } ownMinimap)
            return (mapId, ownMinimap);
        if (terrainPreviewAlternates.TryGetValue(mapId, out var alternate) && MinimapArtworkSource(alternate) is { } minimap)
            return (alternate, minimap);
        return TerrainArtworkVersion(mapId) is { } terrain ? (mapId, terrain) : null;
    }
    internal int GeographicMapId(int mapId)
    {
        if (RelatedModelIllustration(mapId) is { } model) return model.IllustrationMapId;
        if (RelatedTorghastFloor(mapId) is { } floor) return floor.MinimapMapId;
        if (GameFiles.RetailMinimapArt && MatchingTerrainIllustration(mapId) is { } terrain)
            return terrain.IllustrationId;
        // A legacy same-name entry can stay independent of a verified floor pair.
        if (geographicMapIds.TryGetValue(mapId, out var geographicId))
            return RelatedTorghastFloor(geographicId) is null ? geographicId : mapId;
        if (GameFiles.RetailMinimapArt && minimapVersions.TryGetValue(mapId, out var versions))
            return versions[0].MapId;
        return ArchivedWorldArtworkFor(mapId) is { } archived ? GeographicMapId(archived.Frame.DonorMapId) : mapId;
    }

    internal sealed record ModelIllustrationPair(int ModelMapId, int IllustrationMapId, int ArtId,
        string Entry, string ModelLabel, string IllustrationLabel);

    private static readonly ModelIllustrationPair torghastEntrance =
        new(1705, 1911, 1371, "1705", "Entrance minimap", "Illustrated entrance");
    private static readonly ModelIllustrationPair runecarverOubliette =
        new(1728, 1912, 1444, "1728-model-overview", "Runecarver model", "Oubliette illustration");

    internal ModelIllustrationPair? RelatedModelIllustration(int mapId)
    {
        if (!GameFiles.RetailMinimapArt || SourceClient != Client) return null;
        var pair = mapId switch
        {
            1705 or 1911 => torghastEntrance,
            1728 or 1912 => runecarverOubliette,
            _ => null
        };
        return pair is not null && BaseArtId(pair.IllustrationMapId) == pair.ArtId &&
            MinimapArtworkSource(pair.ModelMapId) is { ModelAssignmentIds.Length: > 0 } &&
            Hierarchy.Find(pair.IllustrationMapId)?.ParentMapId == 1543 &&
            BrowseMaps.Any(map => map.Id == pair.ModelMapId && map.Instance is null) &&
            BrowseMaps.Any(map => map.Id == pair.IllustrationMapId && map.Instance is null) ? pair : null;
    }

    internal sealed record TorghastFloorPair(int MinimapMapId, int MinimapArtId, int IllustrationMapId, int IllustrationArtId);
    private sealed record TorghastFloorManifest(string Build, TorghastFloorPair[] Pairs);
    private static readonly Lazy<(string Build, IReadOnlyDictionary<int, TorghastFloorPair> Pairs)?> torghastFloors =
        new(() => ReadPhaseManifest<TorghastFloorManifest>("torghast-pairs.json") is { Pairs.Length: > 0 and <= 128 } manifest
            ? (manifest.Build, manifest.Pairs.OfType<TorghastFloorPair>()
                .SelectMany(pair => new[] { (Id: pair.MinimapMapId, Pair: pair), (Id: pair.IllustrationMapId, Pair: pair) })
                .GroupBy(entry => entry.Id).Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.Single().Pair))
            : null);

    internal TorghastFloorPair? RelatedTorghastFloor(int mapId)
    {
        const int torghast = 1543;
        if (!GameFiles.RetailPhaseArt || SourceClient != Client || Hierarchy.Find(mapId)?.ParentMapId != torghast ||
            torghastFloors.Value is not { } archive || archive.Build != Build ||
            !archive.Pairs.TryGetValue(mapId, out var pair)) return null;

        return Hierarchy.Find(pair.MinimapMapId)?.ParentMapId == torghast &&
            Hierarchy.Find(pair.IllustrationMapId)?.ParentMapId == torghast &&
            pair.MinimapArtId > 0 && pair.IllustrationArtId > 0 &&
            BaseArtId(pair.MinimapMapId) == pair.MinimapArtId &&
            BaseArtId(pair.IllustrationMapId) == pair.IllustrationArtId ? pair : null;
    }

    internal const string PhaseArtworkArchive = "Retail.phase-art.zip";
    internal const int PhaseArtworkEntryLimit = 160;
    internal sealed record ArchivedWorldFrame(int MapId, int DonorMapId, int ArtId);
    private sealed record ArchivedWorldManifest(string Build, string SourceBuild, ArchivedWorldFrame[] Views);
    private static readonly Lazy<ArchivedWorldManifest?> archivedWorldArtwork = new(ReadArchivedWorldArtwork);

    private ArchivedWorldManifest? ArchivedWorldArtworkManifest =>
        GameFiles.RetailPhaseArt && archivedWorldArtwork.Value is { } manifest && manifest.Build == Build ? manifest : null;

    internal (ArchivedWorldFrame Frame, string SourceBuild)? ArchivedWorldArtworkFor(int mapId)
    {
        if (ArchivedWorldArtworkManifest is not { } manifest) return null;
        var entries = manifest.Views.OfType<ArchivedWorldFrame>().Where(view => view.MapId == mapId).Take(2).ToArray();
        if (entries is not [var frame] || frame.DonorMapId == mapId || frame.ArtId <= 0 ||
            Hierarchy.Find(mapId) is null || Hierarchy.Find(frame.DonorMapId) is null ||
            BaseArtId(mapId) is not null || BaseArtId(frame.DonorMapId) != frame.ArtId) return null;
        return (frame, manifest.SourceBuild);
    }

    internal int? BaseArtId(int mapId) =>
        FlightArt.TryGetValue(mapId, out var artId) || PhasedBaseArt.TryGetValue(mapId, out artId) ? artId : null;

    private static ArchivedWorldManifest? ReadArchivedWorldArtwork()
    {
        var manifest = ReadPhaseManifest<ArchivedWorldManifest>("archived-world-art.json");
        return manifest is { Views.Length: > 0 and <= 32 } && manifest.SourceBuild != manifest.Build &&
            Version.TryParse(manifest.SourceBuild, out var sourceVersion) && sourceVersion.Revision > 0 ? manifest : null;
    }

    private static T? ReadPhaseManifest<T>(string name) where T : class =>
        ReadArtworkManifest<T>(PhaseArtworkArchive, name, PhaseArtworkEntryLimit);

    private static T? ReadArtworkManifest<T>(string archiveName, string name, int maximumEntries) where T : class
    {
        try
        {
            using var file = GameFiles.Open(archiveName);
            var maximumBytes = archiveName == MinimapArtworkArchive ? MinimapArtworkByteLimit : 16 * 1024 * 1024;
            if (file is null || file.Length < 1 || file.Length > maximumBytes) return null;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Count > maximumEntries ||
                archive.GetEntry(name) is not { Length: > 0 and <= 65536 } entry) return null;
            using var input = entry.Open();
            return JsonSerializer.Deserialize<T>(input, Protocol.Json);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal IReadOnlyDictionary<int, MapBounds>? MapSelections(int parentId) =>
        mapSelections.GetValueOrDefault(parentId);

    internal MapPoint? ProjectAdviceLocation(CharacterState state, MapPoi point, int targetMap)
    {
        if (!GameProduct.Retail(state) || SourceClient != SqliteKnowledgeStore.ClientKey(state)
            || point.MapId == targetMap || !point.Valid || point.Geometry != "Point"
            || adventureMapVersions.Contains(point.MapId) || adventureMapVersions.Contains(targetMap)
            || !Versions(point.MapId).Any(version => version.MapId == targetMap)
            || !alternateAdviceFrames.TryGetValue(point.MapId, out var origin)
            || !alternateAdviceFrames.TryGetValue(targetMap, out var target) || origin.GameMap != target.GameMap)
            return null;
        var worldX = origin.North - point.Y * (origin.North - origin.South);
        var worldY = origin.West - point.X * (origin.West - origin.East);
        var projected = target.Project(worldX, worldY);
        return projected.Valid ? projected : null;
    }

    private readonly record struct ReviewedMapFrame(int Id, int World, int Assignment, int Parent,
        int? AdditionalAssignment = null, int? CosmeticParentWorld = null);

    private sealed record ReviewedModelFrame(int Id, int Art, string Label,
        (int Assignment, int Placement, int Group)[] Assignments);

    private sealed record ReviewedModelFamily(int Geographic, string Name, int Parent,
        int World, int Type, ReviewedModelFrame[] Frames);

    private static readonly ReviewedModelFamily[] reviewedModelFamilies =
    [
        // Both positions have published full UI rectangles. The model placements differ.
        new(2300, "The Sinkhole", 2215, 2687, 4,
            [new(2300, 2018, "Dry", [(67840, 47877023, 71467), (67841, 47877023, 71469), (67842, 47877023, 71470)]),
             new(2301, 1873, "Flooded illustration",
                [(67843, 48292053, 71568), (67844, 48292053, 71570), (67845, 48292053, 71571), (69189, 64281046, 71469)])]),
        new(2424, "Isle of Quel'Danas", 2432, 2858, 3,
            [new(2566, 2069, "The Sunwell", [(69414, 64673046, 73556)])]),
        new(90, "Undercity", 908, 1760, 3,
            [new(998, 95, "Battle for Lordaeron", [(45135, 17935826, 0)])])
    ];

    private const string AdventureMapLabel = "Adventure Map";

    // Native assignments identify separate versions of a reviewed geographic place.
    private static readonly (ReviewedMapFrame Geographic, ReviewedMapFrame Alternate, string? Label)[] reviewedMapVersions =
    [
        (new(84, 0, 39844, 13), new(1470, 2213, 46789, 13), null),
        (new(84, 0, 39844, 13), new(2404, 2827, 68592, 13), null),
        (new(85, 1, 39845, 12), new(1469, 2212, 46788, 12), null),
        (new(85, 1, 39845, 12), new(2403, 2828, 68591, 12), null),
        (new(646, 1220, 43536, 619), new(858, 1666, 44622, 619), null),
        (new(123, 571, 39895, 113), new(1334, 2118, 45906, 113), "Battle for Wintergrasp"),
        (new(588, 1116, 43160, 572), new(1478, 1191, 46798, 572), "Epic Battleground"),
        (new(1543, 2222, 47665, 1550), new(1960, 2456, 64460, 1550), "Shadowlands introduction"),
        (new(1525, 2222, 47572, 1550), new(1688, 2278, 50730, 1550), "The Master of Lies"),
        (new(1536, 2222, 47601, 1550), new(1689, 2362, 50731, 1550), "Assault on the House of Rituals"),
        (new(1565, 2222, 47831, 1550), new(1603, 2303, 48064, 1550), "Battle for Tirna Glayn"),
        (new(1565, 2222, 47831, 1550), new(2005, 2464, 65697, 1550), "Battle of Ardenweald"),
        (new(217, 0, 40554, 13), new(179, 654, 40432, 13), "Gilneas starting zone"),
        (new(218, 0, 40555, 217), new(202, 654, 40527, 179), "Gilneas City starting zone"),
        (new(218, 0, 40555, 217), new(1577, 2211, 47929, 13), "Gilneas City heritage scenario"),
        (new(14, 0, 39326, 13, 45494), new(943, 1876, 44842, 13), "Battle for Stromgarde · Horde"),
        (new(14, 0, 39326, 13, 45494), new(1044, 1943, 45325, 13), "Battle for Stromgarde · Alliance"),
        (new(14, 0, 39326, 13, 45494), new(2257, 2695, 67564, 0, 67616), "Void Zone"),
        (new(14, 0, 39326, 13, 45494), new(2372, 2796, 68436, 13), "Rise of the Red Dawn"),
        (new(14, 0, 39326, 13, 45494), new(2451, 2927, 68820, 13), "Catch Up Experience"),
        (new(62, 1, 39723, 12, 46024), new(1203, 2105, 45765, 12), "Battle for Darkshore · Alliance"),
        (new(62, 1, 39723, 12, 46024), new(1332, 2111, 45904, 12), "Battle for Darkshore · Horde"),
        (new(62, 1, 39723, 12, 46024), new(1333, 2129, 45905, 12), "Warfront introduction · Horde"),
        (new(62, 1, 39723, 12, 46024), new(1338, 2115, 45910, 12), "In Darkest Night"),
        (new(91, 30, 39853, 25), new(1537, 2197, 47602, 25), "Korrak's Revenge"),
        (new(91, 30, 39853, 25), new(2162, 2582, 67076, 25, CosmeticParentWorld: -1), "The Old Frostwolf"),
        (new(112, 566, 39884, 109), new(397, 968, 42321, 109), "Rated Eye of the Storm"),
        (new(1576, 2245, 47928, 376), new(519, 1105, 42921, 376), "Original battleground"),
        (new(1339, 2106, 45911, 10), new(92, 489, 39854, 10), "Original battleground"),
        (new(1366, 2107, 46027, 14), new(93, 529, 39855, 14), "Original battleground"),
        (new(1366, 2107, 46027, 14), new(837, 1681, 44438, 14), "Arathi Blizzard"),
        (new(1366, 2107, 46027, 14), new(1383, 2177, 46674, 14), "Legacy Comp Stomp"),
        (new(25, 0, 39382, 13), new(623, 1280, 43368, 25), "Southshore vs. Tarren Mill"),
        (new(18, 0, 39351, 13), new(2070, 2532, 66589, 13), "Return to Lordaeron"),
        (new(2393, 0, 68573, 2395), new(2443, 2907, 68792, 0), "Midnight campaign finale"),
        (new(2444, 2771, 68793, 2405, 69322), new(2397, 2799, 68580, 0), "Battleground"),
        (new(2351, 2736, 68214, 12), new(2402, 2736, 68590, 0), "House Finder"),
        (new(2352, 2735, 68215, 13), new(2401, 2735, 68589, 0), "House Finder"),
        // These Adventure Map records have slightly different authored extents.
        (new(110, 530, 39882, 13), new(1269, 530, 45839, 1208), AdventureMapLabel),
        (new(875, 1642, 44647, 947), new(1011, 1642, 45212, 0), AdventureMapLabel),
        (new(876, 1643, 44648, 947), new(1014, 1643, 45241, 0), AdventureMapLabel),
        (new(1978, 2444, 64626, 947), new(2057, 2444, 66410, 0), AdventureMapLabel),
        (new(2437, 0, 68757, 2537), new(2568, 0, 69416, 2481), AdventureMapLabel),
        (new(2424, 0, 68707, 2537), new(2565, 2858, 69413, 2537), "Parhelion Plaza"),
        (new(2395, 0, 68578, 2537), new(2594, 3074, 69506, 2395), "Ritual Site · Daggerspine Point"),
        (new(2437, 0, 68757, 2537), new(2585, 3014, 69494, 2437), "Ritual Site · Broken Throne"),
        (new(2393, 0, 68573, 2395), new(2605, 3071, 69553, 2395), "Aqir Attack"),
        (new(2717, 3059, 70123, 12), new(2718, 3059, 70124, 12), "Lorewalking · Ruins of Theramore"),
    ];

    private sealed record AssignedVariantTerrain(int MapId, int AreaId, int WdtId, int ArtId, int WorldType = 5,
        int? AssignmentAreaId = null);

    private static readonly AssignedVariantTerrain[] assignedVariantTerrain =
    [
        new(1334, 10176, 2334062, 128, WorldType: 3),
        new(1478, 8485, 939189, 611, WorldType: 3),
        new(1603, 12924, 3221063, 1338),
        new(1688, 13556, 3074621, 1306, AssignmentAreaId: 0),
        new(1689, 13313, 3446043, 1323),
        new(2005, 13619, 3994581, 1338),
        new(2605, 16948, 7725080, 1932)
    ];

    private Dictionary<int, (int GeographicId, string? Label)> ReviewedVersionGeography(
        Dictionary<int, Row> maps, List<Row> assignments, Dictionary<int, Row> gameMaps,
        IReadOnlyDictionary<int, MapDefinition> visibleMaps, IReadOnlyDictionary<int, Frame> fullFrames)
    {
        var result = new Dictionary<int, (int, string?)>();
        if (SourceClient != Client) return result;

        var owners = assignments.ToLookup(row => Int(row, "UiMapID"));
        bool Matches(ReviewedMapFrame frame)
        {
            if (!visibleMaps.ContainsKey(frame.Id) || !fullFrames.TryGetValue(frame.Id, out var viewport) ||
                viewport.GameMap != frame.World || BaseArtId(frame.Id) is null ||
                Int(maps[frame.Id], "ParentUiMapID") != frame.Parent) return false;

            int[] expected = frame.AdditionalAssignment is { } additional ? [frame.Assignment, additional] : [frame.Assignment];
            var rows = owners[frame.Id].OrderBy(row => Int(row, "ID")).ToArray();
            return rows.Select(row => Int(row, "ID")).SequenceEqual(expected) &&
                rows.All(row => Int(row, "MapID") == frame.World && Int(row, "WMODoodadPlacementID") == 0 &&
                    Int(row, "WMOGroupID") == 0 && Number(row, "UiMin_0") == 0 && Number(row, "UiMin_1") == 0 &&
                    Number(row, "UiMax_0") == 1 && Number(row, "UiMax_1") == 1);
        }

        foreach (var (geographic, alternate, label) in reviewedMapVersions)
        {
            if (!Matches(geographic) || !Matches(alternate) || !gameMaps.ContainsKey(geographic.World) ||
                !gameMaps.TryGetValue(alternate.World, out var world)) continue;
            if (alternate.World != geographic.World && Int(world, "InstanceType") is 5 or 6 &&
                (!int.TryParse(world.GetValueOrDefault("CosmeticParentMapID"), out var cosmeticParent) ||
                 cosmeticParent != (alternate.CosmeticParentWorld ?? geographic.World))) continue;

            result.Add(alternate.Id, (geographic.Id, label));
            if (label == AdventureMapLabel) adventureMapVersions.Add(alternate.Id);
        }

        // The Adventure Map also uses display-only records for some fully authored zones.
        var adventureFrames = from map in visibleMaps.Values
                              let row = maps[map.Id]
                              let system = Int(row, "System")
                              let type = Int(row, "Type")
                              let frame = alternateAdviceFrames.GetValueOrDefault(map.Id)
                              where (system == 0 && type is 2 or 3 ||
                                  system == 2 && type is 2 or 3 or 6 && Int(row, "AlternateUiMapGroup") == 0) &&
                                  frame is not null && gameMaps.ContainsKey(frame.GameMap) && BaseArtId(map.Id) is not null
                              let assignment = owners[map.Id].Single()
                              group (map.Id, System: system, Frame: frame) by
                                  (map.Name, Type: type == 6 ? 3 : type, frame.GameMap, Area: Int(assignment, "AreaID"),
                                  Floor: Number(assignment, "Region_2"), Ceiling: Number(assignment, "Region_5"));
        foreach (var group in adventureFrames)
        {
            var geographicFrames = group.Where(item => item.System == 0).ToArray();
            foreach (var adventure in group.Where(item => item.System == 2))
            {
                if (geographicFrames.Where(candidate => SameViewport(candidate.Frame, adventure.Frame))
                        .Take(2).ToArray() is [var geographic] &&
                    result.TryAdd(adventure.Id, (geographic.Id, AdventureMapLabel)))
                    adventureMapVersions.Add(adventure.Id);
            }
        }
        return result;
    }

    private static bool SameViewport(Frame first, Frame second)
    {
        // The client stores some copies of a rectangle rounded to two decimal places.
        const double viewportRounding = .005;
        return Math.Abs(first.South - second.South) <= viewportRounding &&
            Math.Abs(first.East - second.East) <= viewportRounding &&
            Math.Abs(first.North - second.North) <= viewportRounding &&
            Math.Abs(first.West - second.West) <= viewportRounding;
    }

    private Dictionary<int, (int GeographicId, string? Label)> ReviewedModelVersionGeography(
        Dictionary<int, Row> maps, List<Row> assignments, IReadOnlyDictionary<int, MapDefinition> displayMaps,
        IReadOnlyDictionary<int, Frame> fullFrames)
    {
        var result = new Dictionary<int, (int, string?)>();
        if (SourceClient != Client) return result;
        var owners = assignments.ToLookup(row => Int(row, "UiMapID"));
        foreach (var family in reviewedModelFamilies)
            if (displayMaps.TryGetValue(family.Geographic, out var geographic) &&
                geographic.Name == family.Name && family.Frames.All(frame => Matches(family, frame)))
                foreach (var frame in family.Frames)
                    result.Add(frame.Id, (family.Geographic, frame.Label));
        return result;

        bool Matches(ReviewedModelFamily family, ReviewedModelFrame frame)
        {
            if (!displayMaps.TryGetValue(frame.Id, out var map) || map.Name != family.Name ||
                Int(maps[frame.Id], "ParentUiMapID") != family.Parent || Int(maps[frame.Id], "System") != 0 ||
                Int(maps[frame.Id], "Type") != family.Type || BaseArtId(frame.Id) != frame.Art ||
                !fullFrames.TryGetValue(frame.Id, out var viewport) || viewport.GameMap != family.World) return false;

            var rows = owners[frame.Id].OrderBy(row => Int(row, "ID")).ToArray();
            return rows.All(row => Int(row, "MapID") == family.World &&
                       Number(row, "UiMin_0") == 0 && Number(row, "UiMin_1") == 0 &&
                       Number(row, "UiMax_0") == 1 && Number(row, "UiMax_1") == 1) &&
                rows.Select(row => (Int(row, "ID"), Int(row, "WMODoodadPlacementID"), Int(row, "WMOGroupID")))
                    .SequenceEqual(frame.Assignments);
        }
    }

    // A reviewed instance can be a phased copy of an entire zone, with its own map and artwork.
    private static readonly (int Zone, int Dungeon, int Adventure)[] wholeZoneInstances =
        [(2023, 2093, 2149)];

    private void LoadWholeZoneVersions(Dictionary<int, Row> gameMaps, IReadOnlyDictionary<int, MapDefinition> displayMaps)
    {
        if (SourceClient != Client) return;
        foreach (var (zone, dungeon, adventure) in wholeZoneInstances)
        {
            if (!displayMaps.TryGetValue(zone, out var geographic) || !displayMaps.ContainsKey(adventure) ||
                Floors.FirstOrDefault(map => map.Instance?.UiMapId == dungeon) is not { Instance: { } instance } floor ||
                !CanBrowseMap(floor.Id) || mapVersions.ContainsKey(floor.Id) || mapVersions.ContainsKey(adventure) ||
                !alternateAdviceFrames.TryGetValue(zone, out var outside) ||
                !alternateAdviceFrames.TryGetValue(dungeon, out var inside) ||
                !alternateAdviceFrames.TryGetValue(adventure, out var adventureFrame) || adventureFrame != inside ||
                !gameMaps.TryGetValue(inside.GameMap, out var world) || Int(world, "InstanceType") != 1 ||
                instance.GameMapId != inside.GameMap || Int(world, "CosmeticParentMapID") != outside.GameMap ||
                !SameViewport(outside, inside) ||
                BaseArtId(zone) is null || BaseArtId(dungeon) is null || BaseArtId(adventure) is null)
                continue;

            var current = mapVersions.GetValueOrDefault(zone) ?? [new MapVersion(zone, geographic.Name)];
            MapVersion[] choices = [.. current, new(floor.Id, instance.Name), new(adventure, $"{instance.Name} · Adventure Map")];
            foreach (var choice in choices)
            {
                mapVersions[choice.MapId] = choices;
                geographicMapIds[choice.MapId] = zone;
            }
            adventureMapVersions.Add(adventure);
        }
    }

    private sealed record ReviewedScenarioFloor(int Base, int BaseArt, int Scenario, int ScenarioArt,
        int[]? SharedModelGroups = null, (int Placement, int Group)[]? ScenarioModels = null,
        (string? Standard, string? Scenario)? RenamedFloor = null, (int Standard, int Scenario)? TerrainAssignments = null,
        int ScenarioMapType = 4, (int Placement, int Group)[]? StandardModels = null,
        (int AreaId, int WdtId)? TerrainPreview = null);

    private sealed record ReviewedScenarioFloors(int BaseWorld, int ScenarioWorld, int BasePlacement, int? ScenarioPlacement,
        string Label, ReviewedScenarioFloor[] Floors, (int Standard, int Scenario)? Parents = null,
        (string Standard, string Scenario)? MapNames = null, int ScenarioWorldType = 5);

    // Shared groups identify the common rooms in related layouts. A rebuilt or
    // separately placed model must match the reviewed assignments and viewport.
    private static readonly ReviewedScenarioFloors[] reviewedScenarioFloors =
    [
        new(1001, 2857, 7068593, 59944558, "Arator · The Path of Light",
            [new(432, 444, 2438, 444, RenamedFloor: ("Athenaeum", null), TerrainPreview: (16170, 6374630))],
            ScenarioWorldType: 0),
        // These quest maps publish the same art, model groups and viewport as the
        // corresponding dungeon or raid floor, with distinct physical worlds.
        new(599, 2155, 0, 0, "For Gnomeregan!",
            [new(140, 145, 1375, 145, RenamedFloor: (null, null))]),
        new(1861, 2169, 19254134, 24265741, "Necessity is the MOTHER",
            [new(1150, 1128, 1381, 1128), new(1154, 1132, 1382, 1132)]),
        // The standard Frozen Throne assignments omit placement IDs. The pinned WDT
        // places both room models in the same positions as their exact scenario placements.
        new(631, 1480, 0, null, "Legion artifact scenario",
            [new(192, 197, 701, 725, [26438, 28360],
                [(12216993, 26438), (12216993, 28154), (12217316, 28360), (12216993, 28388)])]),
        new(532, 1529, 622229, 13374162, "Hiding in the Stacks",
            [new(350, 362, 794, 819, [19619, 19622, 19648, 19651, 19686, 22149]),
             new(352, 364, 795, 820, [19649, 19650, 19652], RenamedFloor: ("The Banquet Hall", "The Grand Ballroom")),
             new(353, 365, 796, 821, [19625, 19626, 19627, 19628, 19629, 19633, 19634, 19635, 19636, 19637,
                 19640, 19650, 19652, 19747, 19748, 22148], RenamedFloor: ("The Guest Chambers", "The Opera Hall")),
             new(359, 371, 797, 822, [19675, 19677, 19678, 19681, 19685])]),
        // Ulduar's raid floors are nested under its exterior map. The scenario
        // floors use The Storm Peaks directly and the verified room placement.
        new(603, 1579, 0, 14279660, "Quest scenario",
            [new(148, 153, 744, 769, [24075, 24076, 24077, 24080, 24082, 24083, 24460, 25906, 25929]),
             new(151, 156, 745, 770, [25944, 25960, 25961, 25962, 25963, 25973]),
             new(149, 154, 746, 771, [24084, 24086, 24405, 24436, 24437, 24438, 24439, 24441, 24442,
                 24443, 24457, 24458, 24459, 24669, 24771, 25884, 25891, 25903, 25931, 25932, 25933, 25934,
                 25945, 25998, 26204, 26205], RenamedFloor: ("The Inner Sanctum of Ulduar", "The Observation Ring"))],
            Parents: (147, 120)),
        new(643, 1600, 5794644, 14076036, "Legion artifact scenario",
            [new(322, 334, 742, 767, [26302, 26429, 26440, 26507, 26509, 29371, 29372]),
             new(323, 335, 743, 768, [26299, 26300, 26341, 26429])], MapNames: ("Throne of the Tides", "Abyssal Maw")),
        new(36, 1688, 170633, 16772095, "Pet battle dungeon",
            [new(291, 303, 835, 860, [193, 194, 195, 196, 197, 198, 199, 200, 201, 202, 203, 205, 211, 212, 213, 214, 240, 246],
                 RenamedFloor: ("The Deadmines", "Floor 1")),
             new(292, 304, 836, 861, [206, 207, 209, 210, 214, 227, 233, 239, 245, 12510, 12511],
                 RenamedFloor: ("Ironclad Cove", "Floor 2"))]),
        new(90, 1694, 0, 16772184, "Pet battle dungeon",
            [new(227, 238, 840, 865, [1105, 1106, 1107, 1108, 1109, 1110, 1111, 1112, 1117, 1118, 1119, 1121, 1122, 1123, 1124, 1125,
                 1130, 1131, 1132, 1133, 1134, 1137, 1139, 1140, 1166], RenamedFloor: ("The Dormitory", "Floor 1")),
             new(228, 239, 841, 866, [1135, 1138, 1149, 1155, 1156, 1157, 1158, 1159, 1160, 1161, 1162, 7187, 7188, 7189, 7190, 7191,
                 7192, 7193, 7194, 18695, 18696, 18697, 18698], RenamedFloor: ("Launch Bay", "Floor 2")),
             new(229, 240, 842, 867, [1104, 1135, 1141, 1142, 1143, 1145, 1146, 1147, 1148, 1149, 1151, 1152, 1153, 1154, 1167, 1168, 1169, 1170],
                 RenamedFloor: ("Tinkers' Court", "Floor 3"))]),
        new(43, 1687, 0, 16705503, "Pet battle dungeon",
            [new(279, 290, 825, 850, [3332, 3333, 3334, 3335, 3336, 3337, 3342, 3343, 5692, 6384, 31294], RenamedFloor: (null, null))]),
        new(329, 2179, 476047, 24602666, "Pet battle dungeon",
            [new(318, 330, 1505, 1299, [17744, 17749, 17752, 17753, 17754, 17755, 17756, 17757, 17758, 17759, 17760, 17761, 17762, 17763, 17764, 17765, 17766, 17767, 17768, 17769, 17770, 17771, 17772, 17773, 17774, 17775, 17782, 17783, 17784, 17785, 17786, 17802, 17803, 17808, 17812, 17813, 17814, 17815, 17816], RenamedFloor: ("The Gauntlet", null))]),
        new(329, 1708, 476047, 16898584, "Stirring in the Shadows",
            [new(318, 330, 827, 852, [17749, 17752, 17753, 17754, 17755, 17756, 17757, 17758, 17759, 17760, 17761, 17762, 17763, 17764, 17765, 17766, 17767, 17768, 17769, 17770, 17771, 17772, 17773, 17774, 17775, 17782, 17783, 17784, 17785, 17786, 17802, 17803, 17808, 17812, 17813, 17814, 17815, 17816], RenamedFloor: ("The Gauntlet", null))], Parents: (23, 22)),
        // The Detention Block uses a rebuilt scenario model with its own group IDs
        // and the same authored viewport as the dungeon.
        new(230, 2282, 0, 26617473, "Pet battle dungeon",
            [new(242, 253, 1578, 1345, [13127, 13134, 13135, 13136, 13137, 13138, 13139, 13140, 13141, 13142,
                13143, 13144, 13145, 13148, 13149, 13150, 13151, 13160, 13187],
                [(26617473, 59274), (26617473, 59275), (26617473, 59276), (26617473, 59277), (26617473, 59278),
                 (26617473, 59279), (26617473, 59280), (26617473, 59281), (26617473, 59282), (26617473, 59283),
                 (26617473, 59284), (26617473, 59287), (26617473, 59288), (26617473, 59289), (26617473, 59290),
                 (26617473, 59299), (26617473, 59317), (26617473, 59319), (26617473, 59320)],
                RenamedFloor: ("Detention Block", null))]),
        new(564, 1112, 0, 0, "Pursuing the Black Harvest",
            [new(339, 351, 490, 507, TerrainAssignments: (42028, 42686))]),
        new(564, 1112, 1075600, 8181694, "Pursuing the Black Harvest",
            [new(340, 352, 491, 508), new(341, 353, 492, 509), new(342, 354, 493, 510),
             new(343, 355, 494, 511), new(344, 356, 495, 512), new(345, 357, 496, 513),
             new(346, 358, 497, 514)], Parents: (339, 490)),
        new(1477, 2644, 12082918, 43728450, "Dragon Keeping",
            [new(704, 728, 2230, 728), new(705, 729, 2231, 729)], Parents: (703, 634),
            MapNames: ("Halls of Valor", "Halls Of Valor")),
        new(564, 1621, 1075600, 14593406, "Confrontation at the Black Temple",
            [new(346, 358, 759, 784, RenamedFloor: ("Temple Summit", null))], Parents: (339, 104)),
        new(1516, 1632, 13198460, 14925004, "All In",
            [new(749, 774, 798, 823, RenamedFloor: (null, null))]),
        new(1477, 1714, 12082918, 17019533, "The Trial of Rage",
            [new(705, 729, 829, 854, RenamedFloor: ("Halls of Valor", null))], Parents: (703, 634)),
        new(754, 1734, 5973793, 17213860, "Gathering of the Storms",
            [new(328, 340, 857, 882, [29930, 29932, 29933, 29934, 30069, 30562, 30563, 30564,
                30565, 30566, 30567, 30568, 30569, 30570, 30571, 30572, 30573, 30574, 30575, 30576,
                30577, 30578, 30579, 30580, 30581, 30582, 30583, 30584, 30585],
                RenamedFloor: (null, null))]),
        new(616, 1729, 0, 17163396, "Dispersion of the Discs",
            [new(141, 146, 881, 906, [24890], RenamedFloor: (null, null))]),
        new(2515, 2590, 33554064, 37458810, "The Last Conflict",
            [new(2074, 1732, 2183, 1735, [67794], RenamedFloor: ("Upper Chamber", null), ScenarioMapType: 6)]),
        new(2651, 2699, 44107304, 46268768, "New Candle, New Hope",
            [new(2303, 1875, 2304, 1875, RenamedFloor: (null, null))],
            MapNames: ("Darkflame Cleft", "DarkFlame Cleft")),
        new(720, 2076, 0, null, "Dark Iron recruitment",
            [new(367, 379, 1958, 763, TerrainAssignments: (42177, 64451))]),
        new(720, 2076, 0, null, "Dark Iron recruitment",
            [new(369, 381, 1959, 381,
                ScenarioModels: [(21754312, 31207), (21754312, 31208), (21754333, 31250), (21754312, 31261),
                    (21754312, 31268), (21754312, 31315), (21753072, 31329), (21753085, 31342)],
                StandardModels: [(6274765, 31207), (6274765, 31208), (6274792, 31250), (6274765, 31261),
                    (6274765, 31268), (6274765, 31315), (6225885, 31329), (6316308, 31342)])], Parents: (367, 198)),
        new(409, 1932, 0, 20966479, "Dark Iron recruitment",
            [new(232, 243, 1160, 1140, [14763, 14764, 14765, 14766, 14767, 14768,
                14769, 14770, 14771, 14772, 14773, 14775], RenamedFloor: (null, "The Molten Core"))],
            Parents: (36, 32), MapNames: ("Molten Core", "Blackrock Depths")),
        new(2569, 2600, 35526620, 37657925, "A Flame, Extinguished",
            [new(2166, 1787, 2171, 1787, [68221, 68378, 68528, 68856, 68927, 69023, 69227, 69228]),
             new(2167, 1788, 2172, 1788, [68223, 68398, 68399]),
             new(2169, 1789, 2173, 1789, [68308, 68353, 68681, 68683]),
             new(2170, 1790, 2174, 1790, [68255, 68682])]),
        new(2569, 2653, 35526620, 44113852, "A Hero's Resolve",
            [new(2166, 1787, 2211, 1787, [68221, 68528, 68856, 68927, 69023, 69177, 69185, 69207, 69227, 69228, 69344],
                RenamedFloor: ("Molten Crucible", null), ScenarioMapType: 6)]),
        new(552, 1746, 0, 17494363, "Foiling the Legion's Jailbreak",
            [new(269, 280, 889, 914, [21432, 21708, 21709, 21715, 21716, 21784]),
             new(270, 281, 890, 915, [21713, 21716, 21786, 21787, 21789, 21790, 21791, 21792, 21793])], MapNames: ("The Arcatraz", "Arcatraz")),
        new(669, 2266, 4398340, 26301417, "Beginning the Descent", [new(285, 297, 1538, 1324), new(286, 298, 1539, 1325)]),
        new(534, 3061, 0, 0, "Jaina Lorewalking",
            [new(329, 341, 2716, 2241, RenamedFloor: (null, null), TerrainAssignments: (41982, 70122))],
            Parents: (75, 12), MapNames: ("Hyjal Summit", "Hyjal Summit")),
        new(644, 2187, 4173097, 24642870, "Black Empire campaign",
            [new(297, 309, 1540, 1326, [26590, 26591, 26605, 26619, 26620, 26621, 26632, 26633,
                26644, 27299, 27953, 27954, 28103, 28122, 28123]), new(299, 311, 1542, 1328)]),
        new(644, 2187, 6027483, 24642771, "Black Empire campaign",
            [new(298, 310, 1541, 1327, [30070, 30071, 30072, 30073])]),
        new(960, 1625, 7402285, 14714289, "The Trial at the Temple",
            [new(429, 441, 791, 816, [33482, 33483, 33484, 33485, 33486, 33487, 33488, 33489, 33490,
                33492, 33507, 33508, 33509, 33510, 33513, 33514, 33914, 33923, 33928, 33950, 33951, 34624]),
             new(430, 442, 792, 817, [33507, 33509])]),
        new(994, 2247, 7124583, 25851449, "The Engine of Nalak'sha",
            [new(453, 465, 1544, 1330), new(454, 466, 1545, 1331), new(455, 467, 1546, 1332, [33026, 33271, 33272, 33273])]),
        new(1008, 2247, 7113190, 25851932, "The Engine of Nalak'sha",
            [new(471, 483, 1547, 1333), new(472, 484, 1548, 1334), new(473, 485, 1549, 1335)])
    ];

    private static readonly (int Standard, int Scenario, int Art, string Name, int[] Assignments)[] gnomereganHeritageFloors =
    [
        (226, 1371, 237, "GnomereganA", [46495, 46498, 46502, 46509, .. Enumerable.Range(46513, 9)]),
        (227, 1372, 238, "GnomereganB", Enumerable.Range(46522, 25).ToArray()),
        (228, 1380, 239, "GnomereganC", [.. Enumerable.Range(46591, 22), 46614]),
        (229, 1374, 240, "GnomereganD", Enumerable.Range(46570, 18).ToArray())
    ];

    internal bool IsGnomereganHeritageArtwork(int mapId) =>
        terrainArtworkVersions.GetValueOrDefault(mapId) is { GameMapId: 2163, WdtFileId: 2458539 };

    private void LoadGnomereganHeritageArtwork(int mapId, int gameMapId, int wdt, IEnumerable<Row> assignments)
    {
        if (gameMapId != 2163 || wdt != 2458539 ||
            gnomereganHeritageFloors.FirstOrDefault(floor => floor.Scenario == mapId) is not { Assignments: { } expected } floor ||
            BaseArtId(mapId) != floor.Art) return;
        var placed = assignments.Where(row => Int(row, "WMODoodadPlacementID") == 23915816).ToArray();
        if (!placed.Select(row => Int(row, "ID")).Order().SequenceEqual(expected) ||
            placed.Any(row => Int(row, "MapID") != gameMapId || Int(row, "WMOGroupID") <= 0 ||
                Number(row, "UiMin_0") != 0 || Number(row, "UiMin_1") != 0 ||
                Number(row, "UiMax_0") != 1 || Number(row, "UiMax_1") != 1)) return;
        terrainArtworkVersions.Add(mapId, new(null, gameMapId, wdt, false, expected));
    }

    private HashSet<int> LoadScenarioFloorVersions(IReadOnlyDictionary<int, Row> maps, List<Row> assignments,
        IReadOnlyDictionary<int, Row> gameMaps, IReadOnlyDictionary<int, Frame> frames,
        IReadOnlyDictionary<int, Row> groups, IReadOnlyDictionary<int, MapDefinition> displayMaps)
    {
        var scenarioFrames = new HashSet<int>();
        if (SourceClient != Client) return scenarioFrames;

        var byMap = assignments.ToLookup(row => Int(row, "UiMapID"));
        var floors = Floors.ToDictionary(map => map.Instance!.UiMapId!.Value);
        var floorChoices = new Dictionary<int, List<MapVersion>>();
        foreach (var review in reviewedScenarioFloors)
        foreach (var version in review.Floors)
        {
            var standard = version.Base;
            var scenario = version.Scenario;
            if (!floors.TryGetValue(standard, out var floor) || floor.Instance!.GameMapId != review.BaseWorld ||
                !displayMaps.ContainsKey(scenario) || mapVersions.ContainsKey(floor.Id) || mapVersions.ContainsKey(scenario) ||
                scenarioFrames.Contains(scenario) ||
                !gameMaps.TryGetValue(review.ScenarioWorld, out var world) || Int(world, "InstanceType") != review.ScenarioWorldType ||
                !MatchesFloorNames(standard, scenario, version.RenamedFloor) ||
                (review.MapNames is { } mapNames
                    ? maps[standard]["Name_lang"] != mapNames.Standard || maps[scenario]["Name_lang"] != mapNames.Scenario
                    : maps[standard]["Name_lang"] != maps[scenario]["Name_lang"]) ||
                !MatchesFloorParents(maps[standard], maps[scenario], review.Parents) ||
                Int(maps[scenario], "System") != 0 || Int(maps[scenario], "Type") != version.ScenarioMapType ||
                BaseArtId(standard) != version.BaseArt || BaseArtId(scenario) != version.ScenarioArt ||
                !MatchesModelAssignments(review, version))
                continue;

            var label = version.RenamedFloor?.Scenario is { } scenarioName ? $"{review.Label} · {scenarioName}" : review.Label;
            if (!floorChoices.TryGetValue(floor.Id, out var choices))
                floorChoices.Add(floor.Id, choices = [new(floor.Id, floor.Instance.Kind)]);
            choices.Add(new(scenario, label));
            geographicMapIds[scenario] = floor.Id;
            scenarioFrames.Add(scenario);
            if (version.TerrainPreview is { } preview && Int(world, "WdtFileDataID") == preview.WdtId)
                terrainDetails.Add(new(preview.AreaId, scenario, null, $"{review.Label} · Terrain",
                    new(null, review.ScenarioWorld, preview.WdtId, false), Positioned: false));
        }
        foreach (var heritage in gnomereganHeritageFloors)
        {
            if (!IsGnomereganHeritageArtwork(heritage.Scenario) ||
                !floors.TryGetValue(heritage.Standard, out var floor) || floor.Instance!.GameMapId != 90 ||
                !displayMaps.ContainsKey(heritage.Scenario) || BaseArtId(heritage.Standard) != heritage.Art ||
                maps[heritage.Standard]["Name_lang"] != "Gnomeregan" || maps[heritage.Scenario]["Name_lang"] != heritage.Name ||
                !MatchesFloorParents(maps[heritage.Standard], maps[heritage.Scenario], null) ||
                Int(maps[heritage.Scenario], "System") != 0 || Int(maps[heritage.Scenario], "Type") != 4 ||
                !scenarioFrames.Add(heritage.Scenario)) continue;

            if (!floorChoices.TryGetValue(floor.Id, out var choices))
                floorChoices.Add(floor.Id, choices = [new(floor.Id, floor.Instance.Kind)]);
            choices.Add(new(heritage.Scenario, "Gnome Heritage Armor"));
            geographicMapIds[heritage.Scenario] = floor.Id;
        }
        foreach (var choices in floorChoices.Values)
        foreach (var version in choices)
            mapVersions.Add(version.MapId, choices);
        return scenarioFrames;

        bool MatchesFloorNames(int standard, int scenario, (string? Standard, string? Scenario)? reviewed)
        {
            var names = (groups.GetValueOrDefault(standard)?.GetValueOrDefault("Name_lang"),
                groups.GetValueOrDefault(scenario)?.GetValueOrDefault("Name_lang"));
            return reviewed is { } expected ? names == expected : Named(names.Item1 ?? "") && names.Item1 == names.Item2;
        }

        bool MatchesFloorParents(Row standard, Row scenario, (int Standard, int Scenario)? expected)
        {
            var parents = (Int(standard, "ParentUiMapID"), Int(scenario, "ParentUiMapID"));
            if (expected is not { } reviewed) return parents.Item1 == parents.Item2;
            if (parents != reviewed || !maps.TryGetValue(reviewed.Standard, out var owner)) return false;
            var ownerParent = Int(owner, "ParentUiMapID");
            return ownerParent == reviewed.Scenario || ownerParent > 0 &&
                (maps.TryGetValue(reviewed.Scenario, out var scenarioOwner) && ownerParent == Int(scenarioOwner, "ParentUiMapID") ||
                 maps.TryGetValue(ownerParent, out var outer) && Int(outer, "ParentUiMapID") == reviewed.Scenario);
        }

        bool MatchesModelAssignments(ReviewedScenarioFloors review, ReviewedScenarioFloor version)
        {
            var standardRows = byMap[version.Base];
            var scenarioRows = byMap[version.Scenario];
            if (standardRows.Any(row => Int(row, "MapID") != review.BaseWorld) ||
                scenarioRows.Any(row => Int(row, "MapID") != review.ScenarioWorld)) return false;

            var standardGroups = ModelGroups(standardRows, review.BasePlacement);
            bool SameFloorViewport() =>
                frames.TryGetValue(version.Base, out var standardFrame) &&
                frames.TryGetValue(version.Scenario, out var scenarioFrame) && SameViewport(standardFrame, scenarioFrame);

            if (version.TerrainAssignments is { } terrain)
                return HasTerrainAssignment(standardRows, terrain.Standard) &&
                    HasTerrainAssignment(scenarioRows, terrain.Scenario) && SameFloorViewport();

            if (version.ScenarioModels is { } reviewedModels)
            {
                if (!MatchesFullModelAssignments(scenarioRows, reviewedModels) || !SameFloorViewport()) return false;
                return version.StandardModels is { } reviewedBase
                    ? MatchesFullModelAssignments(standardRows, reviewedBase)
                    : standardGroups.Length == standardRows.Count() &&
                      version.SharedModelGroups is { } baseModels && standardGroups.SequenceEqual(baseModels);
            }

            var scenarioGroups = ModelGroups(scenarioRows, review.ScenarioPlacement);
            if (version.SharedModelGroups is { } reviewedGroups)
                return standardGroups.Intersect(scenarioGroups).Order().SequenceEqual(reviewedGroups);

            return standardGroups.Length > 0 && standardGroups.Length == standardRows.Count() &&
                scenarioGroups.Length == scenarioRows.Count() && standardGroups.SequenceEqual(scenarioGroups) &&
                SameFloorViewport();
        }

        static (int Placement, int Group) ModelAssignment(Row row) =>
            (Int(row, "WMODoodadPlacementID"), Int(row, "WMOGroupID"));

        static bool MatchesFullModelAssignments(IEnumerable<Row> rows, (int Placement, int Group)[] expected) =>
            rows.All(IsFullModelAssignment) && rows.Select(ModelAssignment).Order().SequenceEqual(expected.Order());

        static bool HasTerrainAssignment(IEnumerable<Row> rows, int assignment) =>
            rows.Take(2).ToArray() is [var row] && Int(row, "ID") == assignment &&
            ModelAssignment(row) == (0, 0) && UsesFullFrame(row);

        static bool IsFullModelAssignment(Row row) => Int(row, "WMOGroupID") > 0 && UsesFullFrame(row);

        static bool UsesFullFrame(Row row) =>
            Number(row, "UiMin_0") == 0 && Number(row, "UiMin_1") == 0 &&
            Number(row, "UiMax_0") == 1 && Number(row, "UiMax_1") == 1;

        static int[] ModelGroups(IEnumerable<Row> rows, int? placement) =>
            rows.Where(row => IsFullModelAssignment(row) && Int(row, "WMODoodadPlacementID") == placement)
                .Select(row => Int(row, "WMOGroupID")).Order().ToArray();
    }

    private void LoadMapVersions(Dictionary<int, Row> maps, List<Row> assignments, Dictionary<int, Row> gameMaps,
        IReadOnlyDictionary<int, Frame> fullFrames, IReadOnlyDictionary<int, Row> floorGroups)
    {
        var frames = assignments.ToLookup(r => Int(r, "UiMapID"), r => Int(r, "MapID"));
        var overviewNames = maps.Values.Where(row => Int(row, "Type") <= 2)
            .Select(row => row["Name_lang"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var captions = new Dictionary<int, MapCaption>();
        foreach (var map in BrowseMaps)
        {
            var id = map.Instance?.UiMapId ?? map.Id;
            if (!maps.TryGetValue(id, out var row)) continue;
            var game = frames[id].Distinct().Take(2).ToArray() is [var gameId] ? gameMaps.GetValueOrDefault(gameId) : null;
            captions[map.Id] = Caption(map, row, game, overviewNames);
        }
        bool HasArt(int mapId) => FlightArt.ContainsKey(mapId) || PhasedBaseArt.ContainsKey(mapId);
        var displayMaps = BrowseMaps.Where(map => map.Instance is null && maps.ContainsKey(map.Id)).ToArray();
        var geography = displayMaps.Where(map => Int(maps[map.Id], "System") == 0).ToArray();
        var byId = displayMaps.ToDictionary(map => map.Id);
        var reviewedGeography = ReviewedVersionGeography(maps, assignments, gameMaps, byId, fullFrames);
        var reviewedModels = ReviewedModelVersionGeography(maps, assignments, byId, fullFrames);
        foreach (var (id, version) in reviewedModels)
            reviewedGeography.Add(id, version);
        var reviewedPrimaryIds = reviewedGeography.Values.Select(version => version.GeographicId).ToHashSet();
        var candidates = displayMaps.Where(map =>
            Int(maps[map.Id], "AlternateUiMapGroup") > 0 || reviewedGeography.ContainsKey(map.Id) ||
            Int(maps[map.Id], "System") == 0 && HasArt(map.Id))
            .Select(map => (Map: map, Row: maps[map.Id], GameMaps: frames[map.Id].Distinct()
                .Where(gameMaps.ContainsKey).Select(id => gameMaps[id]).ToArray()))
            .Where(item => item.GameMaps.Length > 0);

        static (int Parent, string Name) PlaceKey(MapDefinition map, Row row) =>
            (Int(row, "ParentUiMapID"), map.Name.Trim().ToUpperInvariant());

        var officialByPlace = geography.Where(map => Int(maps[map.Id], "AlternateUiMapGroup") > 0)
            .GroupBy(map => PlaceKey(map, maps[map.Id]))
            .Where(group => group.Key.Parent > 0)
            .Select(group => (group.Key, Groups: group.Select(map => Int(maps[map.Id], "AlternateUiMapGroup"))
                .Distinct().Take(2).ToArray()))
            .Where(group => group.Groups.Length == 1)
            .ToDictionary(group => group.Key, group => group.Groups[0]);

        // A sourced same-name sibling can sit outside the client's alternate group.
        // Keep its own frame available alongside the explicit versions.
        var groups = candidates.GroupBy(item =>
        {
            var group = Int(item.Row, "AlternateUiMapGroup");
            var geographicId = reviewedGeography.TryGetValue(item.Map.Id, out var reviewed)
                ? reviewed.GeographicId : item.Map.Id;
            var geographicRow = maps[geographicId];
            var place = PlaceKey(byId[geographicId], geographicRow);
            if (group == 0) group = Int(geographicRow, "AlternateUiMapGroup");
            if (group == 0) group = officialByPlace.GetValueOrDefault(place);
            return group > 0 ? (Official: group, Parent: 0, Name: "") :
                (Official: 0, place.Parent, place.Name);
        });
        foreach (var group in groups)
        {
            if (group.Key.Official == 0)
            {
                if (group.Key.Parent == 0) continue;
                if (!group.Any(item => Int(item.Row, "Type") <= 3))
                {
                    // Display-only siblings need their own physical maps and authored frames
                    // before a shared name and parent can link them for browsing.
                    var siblings = group.ToArray();
                    var authoredFamily = siblings.Length > 1 && siblings.All(item =>
                        (reviewedPrimaryIds.Contains(item.Map.Id) || reviewedGeography.ContainsKey(item.Map.Id)) && HasArt(item.Map.Id));
                    if (!authoredFamily && !siblings.All(item => reviewedModels.ContainsKey(item.Map.Id)) &&
                        (siblings.Length < 2 || siblings.Any(item => Int(item.Row, "Type") != 6 ||
                        !FlightArt.ContainsKey(item.Map.Id) || item.GameMaps.Length != 1 ||
                        frames[item.Map.Id].Distinct().Take(2).Count() != 1) ||
                        siblings.Select(item => FlightArt[item.Map.Id]).Distinct().Count() != siblings.Length ||
                        siblings.Select(item => Int(item.GameMaps[0], "ID")).Distinct().Count() != siblings.Length))
                        continue;
                }
            }

            var ids = group.OrderByDescending(item => reviewedPrimaryIds.Contains(item.Map.Id))
                .ThenBy(item => Int(item.Row, "System") != 0)
                .ThenBy(item => Int(item.Row, "Type") > 3)
                .ThenByDescending(item => HasArt(item.Map.Id))
                .ThenBy(item => Int(item.Row, "VisibilityPlayerConditionID") != 0)
                .ThenBy(item => item.Map.Id).Select(item => item.Map.Id).ToArray();
            if (ids.Length < 2) continue;
            foreach (var id in ids)
            {
                if (reviewedGeography.TryGetValue(id, out var reviewed) && reviewed.Label is { } label)
                    captions[id] = captions[id] with { Title = label };
                else if (reviewedPrimaryIds.Contains(id))
                    captions[id] = captions[id] with { Title = byId[id].Name };
            }
            var choices = VersionLabels(ids, captions);
            foreach (var choice in choices)
            {
                mapVersions.Add(choice.MapId, choices);
                geographicMapIds.Add(choice.MapId, choices[0].MapId);
            }
        }

        LoadWholeZoneVersions(gameMaps, byId);
        var scenarioFrames = LoadScenarioFloorVersions(maps, assignments, gameMaps, fullFrames, floorGroups, byId);

        // A sourced location can use the variant's own full frame for display.
        var worldIds = WorldLinks.Select(link => link.MapId).ToHashSet();
        locationReferenceLinks = [.. WorldLinks, .. mapVersions.Keys
            .Where(id => !worldIds.Contains(id) && HasArt(id) &&
                (alternateAdviceFrames.ContainsKey(id) || reviewedModels.ContainsKey(id) || scenarioFrames.Contains(id)))
            .Select(Hierarchy.Find).OfType<MapLink>()];

        LoadMinimapOverviewVersions(maps, assignments, geography);
        LoadTerrainIllustrations(maps, assignments, geography);
        LoadContinentArtwork(maps, assignments, geography);
        LoadTerrainPreviewAlternates(maps, assignments, displayMaps);

        // Legacy rows can share a geographic name without qualifying as a version.
        // Keep them out of the geographic menus while retaining their atlas identity.
        foreach (var group in geography.Where(m => Int(maps[m.Id], "ParentUiMapID") > 0)
            .GroupBy(m => (Parent: Int(maps[m.Id], "ParentUiMapID"), Name: m.Name.Trim().ToUpperInvariant()))
            .Where(g => g.Count() > 1))
        {
            var primary = group.OrderBy(m => Int(maps[m.Id], "Type") > 3)
                .ThenByDescending(m => HasArt(m.Id))
                .ThenBy(m => Int(maps[m.Id], "VisibilityPlayerConditionID") != 0)
                .ThenBy(m => m.Id).First();
            var geographicId = geographicMapIds.GetValueOrDefault(primary.Id, primary.Id);
            foreach (var map in group)
                geographicMapIds.TryAdd(map.Id, geographicId);
        }

        foreach (var group in BrowseMaps.Where(map => map.Instance is not null || GeographicMapId(map.Id) == map.Id)
            .GroupBy(map => map.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            var details = group.Select(map => new MapVersion(map.Id, SearchDetail(map, captions.GetValueOrDefault(map.Id)))).ToArray();
            foreach (var detail in DistinguishViews(details, hasPrimary: false))
                searchMapDetails.Add(detail.MapId, detail.Label);
        }
    }

    private void LoadContinentArtwork(Dictionary<int, Row> maps, List<Row> assignments, MapDefinition[] geography)
    {
        if (SourceClient != Client || !GameFiles.RetailMinimapArt) return;

        var primary = assignments.Where(frame => Int(frame, "OrderIndex") == 0).ToLookup(frame => Int(frame, "UiMapID"));
        var continents = geography.Where(map => Int(maps[map.Id], "Type") == 2 && FlightArt.ContainsKey(map.Id)).ToArray();
        foreach (var map in geography)
        {
            if (Int(maps[map.Id], "Type") != 3 || BaseArtId(map.Id) is not null ||
                MinimapArtworkSource(map.Id) is not { ExtendsPastTileGrid: true, AssignmentId: int assignmentId,
                    ModelAssignmentIds: null } ||
                primary[map.Id].Take(2).ToArray() is not [var frame] ||
                Int(frame, "ID") != assignmentId || Int(frame, "AreaID") <= 0) continue;

            var matches = continents.Where(continent =>
                primary[continent.Id].Take(2).ToArray() is [var candidate] &&
                Int(candidate, "AreaID") == 0 && CoversOverview(candidate, frame) && CoversOverview(frame, candidate))
                .Take(2).ToArray();
            if (matches is [var illustration])
                continentArtwork.Add(map.Id, illustration.Id);
        }
    }

    private void LoadTerrainIllustrations(Dictionary<int, Row> maps, List<Row> assignments, MapDefinition[] geography)
    {
        var frames = assignments.ToLookup(row => Int(row, "UiMapID"));
        var standalone = geography.Where(map => Int(maps[map.Id], "Type") == 6 &&
            Int(maps[map.Id], "ParentUiMapID") > 0 && Int(maps[map.Id], "AlternateUiMapGroup") == 0 &&
            frames[map.Id].Take(2).ToArray() is [var frame] &&
            Int(frame, "WMODoodadPlacementID") == 0 && Int(frame, "WMOGroupID") == 0 && Int(frame, "MapID") > 0 &&
            Number(frame, "UiMin_0") == 0 && Number(frame, "UiMin_1") == 0 &&
            Number(frame, "UiMax_0") == 1 && Number(frame, "UiMax_1") == 1 &&
            Number(frame, "Region_2") == -1000000 && Number(frame, "Region_5") == 1000000)
            .Select(map => (map.Id, Parent: Int(maps[map.Id], "ParentUiMapID"), Frame: frames[map.Id].Single()));
        foreach (var group in standalone.GroupBy(item => (item.Parent, Int(item.Frame, "MapID"),
                     Number(item.Frame, "Region_0"), Number(item.Frame, "Region_1"),
                     Number(item.Frame, "Region_3"), Number(item.Frame, "Region_4"))))
        {
            var minimaps = group.Where(item => Int(item.Frame, "AreaID") == 0 &&
                MinimapArtworkSource(item.Id) is { ModelAssignmentIds: null, ExtendsPastTileGrid: false }).Take(2).ToArray();
            var illustrations = group.Where(item => Int(item.Frame, "AreaID") > 0 && FlightArt.ContainsKey(item.Id))
                .Take(2).ToArray();
            if (minimaps is not [var minimap] || illustrations is not [var illustration]) continue;
            // These are independent display frames. The unscoped assignment does not establish an area identity.
            var pair = new TerrainIllustration(minimap.Id, illustration.Id, FlightArt[illustration.Id]);
            terrainIllustrations.Add(minimap.Id, pair);
            terrainIllustrations.Add(illustration.Id, pair);
        }

        // The Torghast overview and illustrated Mort'regar floor have separate
        // area identities. Their matched silhouettes support a display link.
        const int torghastOverview = 1762, mortregar = 1987, artId = 1687, torghastWorld = 2162;
        if (SourceClient != Client || BaseArtId(mortregar) != artId ||
            terrainIllustrations.ContainsKey(torghastOverview) || terrainIllustrations.ContainsKey(mortregar) ||
            MinimapArtworkSource(torghastOverview) is not { AssignmentId: 52474, GameMapId: torghastWorld,
                ModelAssignmentIds: null, ExtendsPastTileGrid: false } ||
            !geography.Any(map => map.Id == torghastOverview) || !geography.Any(map => map.Id == mortregar) ||
            frames[torghastOverview].Take(2).ToArray() is not [var overview] ||
            Int(overview, "ID") != 52474 || Int(overview, "MapID") != torghastWorld ||
            Int(overview, "AreaID") != 10472 || Int(overview, "WMODoodadPlacementID") != 0 ||
            Int(overview, "WMOGroupID") != 0 ||
            frames[mortregar].Where(frame => Int(frame, "ID") == 65998).Take(2).ToArray() is not [var floor] ||
            Int(floor, "MapID") != torghastWorld || Int(floor, "AreaID") != 13412 ||
            Int(floor, "WMODoodadPlacementID") != 0 || Int(floor, "WMOGroupID") != 0 ||
            new[] { "UiMin_0", "UiMin_1", "UiMax_0", "UiMax_1", "Region_2", "Region_5" }
                .Any(key => Number(overview, key) != Number(floor, key)) ||
            new[] { "Region_0", "Region_1", "Region_3", "Region_4" }
                .Any(key => Math.Abs(Number(overview, key) - Number(floor, key)) > .52))
            return;

        var torghastPair = new TerrainIllustration(torghastOverview, mortregar, artId, "Mort'regar illustration");
        terrainIllustrations.Add(torghastOverview, torghastPair);
        terrainIllustrations.Add(mortregar, torghastPair);
    }

    private void LoadMinimapOverviewVersions(Dictionary<int, Row> maps, List<Row> assignments, MapDefinition[] geography)
    {
        var frames = assignments.ToLookup(row => Int(row, "UiMapID"));
        var overviews = geography.Where(map => Int(maps[map.Id], "Type") == 2 &&
            Int(maps[map.Id], "ParentUiMapID") > 0 && FlightArt.ContainsKey(map.Id) &&
            (!mapVersions.TryGetValue(map.Id, out var choices) || choices[0].MapId == map.Id &&
                choices.Skip(1).All(choice => adventureMapVersions.Contains(choice.MapId)))).ToArray();
        var pairs = new List<(MapDefinition Main, MapDefinition Alternate)>();
        foreach (var map in geography)
        {
            var row = maps[map.Id];
            if (Int(row, "Type") != 3 || Int(row, "ParentUiMapID") != 0 ||
                Int(row, "AlternateUiMapGroup") != 0 || mapVersions.ContainsKey(map.Id) ||
                MinimapArtworkSource(map.Id) is not { ModelAssignmentIds: null }) continue;
            var alternate = frames[map.Id].Single();
            var matches = overviews.Where(overview => overview.Name.Equals(map.Name, StringComparison.OrdinalIgnoreCase) &&
                frames[overview.Id].Take(2).ToArray() is [var frame] && CoversOverview(alternate, frame)).Take(2).ToArray();
            if (matches is [var main]) pairs.Add((main, map));
        }

        foreach (var group in pairs.GroupBy(pair => pair.Main))
        {
            var current = mapVersions.GetValueOrDefault(group.Key.Id) ?? [new MapVersion(group.Key.Id, group.Key.Name)];
            var choices = DistinguishViews([.. current, .. group.OrderBy(pair => pair.Alternate.Id)
                .Select(pair => new MapVersion(pair.Alternate.Id, "Minimap overview"))]);
            // This link is only for browsing. Each map retains its own geographic frame.
            foreach (var choice in choices)
                minimapVersions.Add(choice.MapId, choices);
        }
    }

    private static bool CoversOverview(Row outer, Row inner) =>
        Int(outer, "MapID") == Int(inner, "MapID") &&
        Int(inner, "WMODoodadPlacementID") == 0 && Int(inner, "WMOGroupID") == 0 &&
        Number(inner, "UiMin_0") == 0 && Number(inner, "UiMin_1") == 0 &&
        Number(inner, "UiMax_0") == 1 && Number(inner, "UiMax_1") == 1 &&
        Number(outer, "Region_0") <= Number(inner, "Region_0") &&
        Number(outer, "Region_1") <= Number(inner, "Region_1") &&
        Number(outer, "Region_3") >= Number(inner, "Region_3") &&
        Number(outer, "Region_4") >= Number(inner, "Region_4");

    private void LoadTerrainPreviewAlternates(Dictionary<int, Row> maps, List<Row> assignments, MapDefinition[] displayMaps)
    {
        var frames = assignments.ToLookup(row => Int(row, "UiMapID"));
        var zones = displayMaps.Where(map => Int(maps[map.Id], "Type") == 3 &&
            frames[map.Id].Take(2).ToArray() is [var frame] && Int(frame, "AreaID") > 0)
            .Select(map => (map, metadata: maps[map.Id], frame: frames[map.Id].Single())).ToArray();
        var pairs = from alternate in zones
                    where Int(alternate.metadata, "System") == 2 && Int(alternate.metadata, "ParentUiMapID") == 0 &&
                        MinimapArtworkSource(alternate.map.Id) is { ModelAssignmentIds: null, ExtendsPastTileGrid: false }
                    let matches = zones.Where(zone => Int(zone.metadata, "System") == 0 &&
                        Int(zone.metadata, "VisibilityPlayerConditionID") == 0 && FlightArt.ContainsKey(zone.map.Id) &&
                        TerrainArtworkVersion(zone.map.Id) is not null &&
                        zone.map.Name.Equals(alternate.map.Name, StringComparison.OrdinalIgnoreCase) &&
                        Int(zone.frame, "AreaID") == Int(alternate.frame, "AreaID") &&
                        Int(zone.frame, "MapID") == Int(alternate.frame, "MapID") &&
                        LargelySharedTerrain(zone.frame, alternate.frame)).Take(2).ToArray()
                    where matches.Length == 1
                    select (Main: matches[0].map.Id, Alternate: alternate.map.Id);
        foreach (var group in pairs.GroupBy(pair => pair.Main))
            if (group.Take(2).ToArray() is [var pair])
                terrainPreviewAlternates.Add(pair.Main, pair.Alternate);
    }

    private static bool LargelySharedTerrain(Row first, Row second)
    {
        var height = Math.Min(Number(first, "Region_3"), Number(second, "Region_3")) -
            Math.Max(Number(first, "Region_0"), Number(second, "Region_0"));
        var width = Math.Min(Number(first, "Region_4"), Number(second, "Region_4")) -
            Math.Max(Number(first, "Region_1"), Number(second, "Region_1"));
        static double Area(Row row) => (Number(row, "Region_3") - Number(row, "Region_0")) *
            (Number(row, "Region_4") - Number(row, "Region_1"));
        return height > 0 && width > 0 && height * width >= .9 * Math.Max(Area(first), Area(second));
    }

    private void LoadMapSelections(Dictionary<int, Row> maps, List<Row> assignments,
        Dictionary<int, Frame> frames, List<Row> links)
    {
        static MapBounds? Bounds(Row row)
        {
            var start = new MapPoint(Number(row, "UiMin_0"), Number(row, "UiMin_1"));
            var end = new MapPoint(Number(row, "UiMax_0"), Number(row, "UiMax_1"));
            return start.Valid && end.Valid && start.X < end.X && start.Y < end.Y
                ? new(start.X, start.Y, end.X - start.X, end.Y - start.Y) : null;
        }

        void Add(int parent, int child, MapBounds bounds)
        {
            if (!mapSelections.TryGetValue(parent, out var targets))
                mapSelections.Add(parent, targets = []);
            targets.TryAdd(child, bounds);
        }

        // UiMapLink defines artwork links, including inset and cross-map links.
        // Identical rectangles for different destinations can represent alternate phases.
        var placements = links.Where(r => Int(r, "PlayerConditionID") == 0)
            .Select(r => (Parent: Int(r, "ParentUiMapID"), Child: Int(r, "ChildUiMapID"), Bounds: Bounds(r)))
            .Where(p => p.Bounds != null && p.Parent != p.Child && Hierarchy.Find(p.Parent) != null
                && Hierarchy.Find(p.Child) != null).Distinct()
            .GroupBy(p => (p.Parent, p.Child)).Where(g => g.Count() == 1).Select(g => g.Single())
            .GroupBy(p => (p.Parent, p.Bounds)).Where(g => g.Count() == 1).Select(g => g.Single());
        foreach (var placement in placements)
            Add(placement.Parent, placement.Child, placement.Bounds!);

        // A world overview can have multiple game-map assignments and no single world transform.
        // Match each partial rectangle to an unambiguous continent on the same game map.
        var byUiMap = assignments.ToLookup(r => Int(r, "UiMapID"));
        foreach (var world in maps.Where(p => Int(p.Value, "Type") == 1))
        {
            worldOverviews.Add(world.Key);
            var continents = Hierarchy.Children(world.Key).Where(m => m.Kind == "Continent")
                .SelectMany(m => byUiMap[m.MapId].Select(r => (GameMap: Int(r, "MapID"), m.MapId)))
                .Where(p => p.GameMap >= 0)
                .Distinct().ToLookup(p => p.GameMap, p => p.MapId);
            var parts = byUiMap[world.Key]
                .Select(r => (Bounds: Bounds(r), Children: continents[Int(r, "MapID")]))
                .Where(p => p.Bounds is { } b && b.Width < 1 && b.Height < 1 && p.Children.Count() == 1)
                .GroupBy(p => p.Children.Single(), p => p.Bounds!);
            foreach (var part in parts)
                Add(world.Key, part.Key, part.MaxBy(b => b.Width * b.Height)!);
        }

        // A continent can depict several terrain frames on one image, such as a surface
        // and its underground regions. Place a child only within one matching source frame.
        foreach (var parent in maps.Where(p => Int(p.Value, "Type") == 2 && !frames.ContainsKey(p.Key)))
        {
            foreach (var child in Hierarchy.Children(parent.Key).Where(m => m.Kind == "Region" && m.Bounds is null))
            {
                if (!maps.TryGetValue(child.MapId, out var row) || Int(row, "System") != 0 || Int(row, "Type") != 3
                    || !frames.TryGetValue(child.MapId, out var zone) || zone.GameMap < 0) continue;

                var hits = new HashSet<MapBounds>();
                foreach (var assignment in byUiMap[parent.Key].Where(r => Int(r, "MapID") == zone.GameMap))
                {
                    if (Bounds(assignment) is not { } ui) continue;
                    var frame = new Frame(zone.GameMap, Number(assignment, "Region_0"), Number(assignment, "Region_1"),
                        Number(assignment, "Region_3"), Number(assignment, "Region_4"));
                    if (frame.North <= frame.South || frame.West <= frame.East) continue;
                    var first = frame.Project(zone.North, zone.West);
                    var last = frame.Project(zone.South, zone.East);
                    if (!first.Valid || !last.Valid) continue;
                    first = ui.Apply(first);
                    last = ui.Apply(last);
                    hits.Add(new(first.X, first.Y, last.X - first.X, last.Y - first.Y));
                }
                if (hits.Count == 1) Add(parent.Key, child.MapId, hits.Single());
            }
        }
    }
}
