using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class ForeverCaveArtwork
{
    private sealed record ArchiveSpec(string Name, int MaxBytes, int MaxEntries, int MaxManifestBytes);
    private static readonly ArchiveSpec Caves = new(GameFiles.ForeverCaveArchive, 23 * 1024 * 1024, 240, 666 * 1024);
    private static readonly ArchiveSpec DungeonSections = new(GameFiles.ForeverDungeonSectionsArchive, 7 * 1024 * 1024, 48, 288 * 1024);
    private static readonly ArchiveSpec Approaches = new(GameFiles.ForeverApproachArchive, 88 * 1024 * 1024, 680, 1948 * 1024);
    private static readonly ArchiveSpec RegionalTerrain = new(GameFiles.ForeverTerrainArchive, 87 * 1024 * 1024, 432, 713 * 1024);

    internal sealed record OutdoorPlacement(int AreaId, int WdtFileId, int ObjectSourceId, long PlacementId);

    internal sealed record Chart(int AreaId, int ParentMapId, string Name, string Sha256, int ArtId = 0, int SourceMapId = 0, long PlacementId = 0,
        bool Fragment = false, bool TerrainMinimap = false, int InstanceGameMapId = 0, bool ModelLocal = false, int InstanceFloor = 0,
        int InstanceMapId = 0, int SourceFloor = 0, int NativeInteriorWorldId = 0, int SecondaryParentMapId = 0,
        int PlacementSectionGroupId = 0, bool ClientFloorArtwork = false, int PlacedModelFloor = 0, OutdoorPlacement? OutdoorPlacement = null)
    {
        internal string Resource { get; init; } = GameFiles.ForeverCaveArchive;
        internal bool IsIllustration => ArtId > 0 || SourceMapId > 0;
        internal bool IsDungeonInterior => InstanceGameMapId > 0 && !TerrainMinimap;
        internal bool IsPlacedDungeonRoom => IsDungeonInterior && PlacementId > 0;
        internal string ArchiveName => SourceFloor > 0 ? $"instance-section-{InstanceMapId}-{SourceFloor}.jpg"
            : IsPlacedDungeonRoom ? $"instance-room-{InstanceGameMapId}-{PlacementId}.jpg"
            : InstanceFloor > 0 ? $"instance-floor-{InstanceGameMapId}-{InstanceFloor}.jpg"
            : IsDungeonInterior ? $"instance-interior-{InstanceGameMapId}-{AreaId}.jpg"
            : InstanceGameMapId > 0 ? $"instance-terrain-{InstanceGameMapId}.jpg"
            : NativeInteriorWorldId > 0 ? $"world-interior-{NativeInteriorWorldId}.jpg"
            : TerrainMinimap ? $"terrain-{AreaId}.jpg"
            : ArtId > 0 ? $"art-{ArtId}.jpg"
            : SourceMapId > 0 ? $"openmap-{SourceMapId}.jpg"
            : PlacedModelFloor > 0 ? $"placement-{PlacementId}-floor-{PlacedModelFloor}.jpg"
            : PlacementSectionGroupId > 0 ? $"placement-{PlacementId}-section-{PlacementSectionGroupId}.jpg"
            : PlacementId > 0 ? $"placement-{PlacementId}.jpg" : $"{AreaId}.jpg";
    }
    private sealed record Catalogue(string ClientKey, Chart[] Charts);

    internal static IReadOnlyList<Chart> Find(CharacterState? state, int parentMapId) => Find(state, parentMapId, 0);

    internal static IReadOnlyList<Chart> Find(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is null) return Find(state, map.Id);
        if (state is null || GameProduct.Retail(state) || !GameFiles.Forever ||
            map.Instance is not { Kind: "Dungeon" or "Raid", GameMapId: > 0 } instance ||
            !InstanceMapCatalog.Maps.Any(known => known.Id == map.Id && known.Instance == instance)) return [];
        return Find(state, instance.ParentMapId, instance.GameMapId, instance.Floor, map.Id)
            .Where(chart => instance.Kind == "Dungeon" || chart.Resource == GameFiles.ForeverDungeonSectionsArchive &&
                chart.InstanceMapId == map.Id && chart.InstanceFloor == instance.Floor &&
                chart.ParentMapId == instance.ParentMapId && (chart.ClientFloorArtwork || chart.Fragment))
            .Where(chart => !chart.ClientFloorArtwork || chart.Name == instance.FloorName).ToArray();
    }

    private static IReadOnlyList<Chart> Find(CharacterState? state, int parentMapId, int instanceGameMapId, int instanceFloor = 0, int instanceMapId = 0)
    {
        if (state is null || GameProduct.Retail(state) || !GameFiles.Forever ||
            SqliteKnowledgeStore.ClientKey(state) is not { } client) return [];
        var charts = ReadCharts(Caves, client).Concat(instanceMapId > 0
            ? ReadCharts(DungeonSections, client)
            : ReadCharts(Approaches, client).Concat(ReadCharts(RegionalTerrain, client)));
        return charts.Where(chart => (chart.ParentMapId == parentMapId || chart.SecondaryParentMapId > 0 &&
                chart.SecondaryParentMapId == parentMapId) && (chart.InstanceGameMapId == instanceGameMapId ||
                instanceGameMapId == 0 && chart.OutdoorPlacement is not null) &&
                (chart.InstanceFloor == 0 || chart.InstanceFloor == instanceFloor) &&
                (chart.InstanceMapId == 0 || chart.InstanceMapId == instanceMapId))
            .OrderBy(chart => chart.Name).ThenBy(chart => chart.ArtId).ThenBy(chart => chart.SourceMapId)
            .ThenBy(chart => chart.PlacementId).ThenBy(chart => chart.PlacementSectionGroupId)
            .ThenBy(chart => chart.PlacedModelFloor).ToArray();
    }

    private static IEnumerable<Chart> ReadCharts(ArchiveSpec source, string client)
    {
        try
        {
            using var file = GameFiles.Open(source.Name);
            if (file is null || file.Length < 1 || file.Length > source.MaxBytes) return [];
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Count > source.MaxEntries ||
                archive.GetEntry("manifest.json") is not { Length: > 0 } manifest || manifest.Length > source.MaxManifestBytes)
                return [];
            using var input = manifest.Open();
            if (JsonSerializer.Deserialize<Catalogue>(input, Protocol.Json) is not { } catalogue || catalogue.ClientKey != client)
                return [];
            if (catalogue.Charts.Any(chart => chart.AreaId <= 0 || chart.ParentMapId <= 0 || chart.ArtId < 0 ||
                                             chart.SourceMapId < 0 || chart.PlacementId < 0 || (chart.Fragment && chart.IsIllustration) ||
                                             (chart.TerrainMinimap && (chart.IsIllustration || chart.Fragment || chart.PlacementId > 0)) ||
                                             chart.InstanceGameMapId < 0 || (chart.IsDungeonInterior && chart.IsIllustration) ||
                                             (chart.IsPlacedDungeonRoom && (source != Caves || chart.InstanceFloor == 0 || chart.SourceFloor != 0)) ||
                                             (chart.ModelLocal && !chart.IsDungeonInterior &&
                                                 (source != Approaches || chart.PlacementId == 0 || chart.IsIllustration)) ||
                                             chart.InstanceFloor < 0 ||
                                             (chart.InstanceFloor > 0 && !chart.IsDungeonInterior) ||
                                             chart.InstanceMapId < 0 || chart.SourceFloor < 0 ||
                                             (chart.SourceFloor > 0) != (chart.InstanceMapId > 0) ||
                                             (chart.InstanceMapId > 0 && (!chart.IsDungeonInterior || chart.InstanceFloor == 0)) ||
                                             (chart.ClientFloorArtwork && (source != DungeonSections || chart.InstanceMapId == 0 ||
                                                 chart.Fragment || chart.ModelLocal)) ||
                                             chart.PlacementSectionGroupId < 0 ||
                                             (chart.PlacementSectionGroupId > 0 && (source != Approaches || chart.PlacementId == 0 ||
                                                 chart.NativeInteriorWorldId != 0 || chart.IsIllustration)) ||
                                             chart.PlacedModelFloor < 0 ||
                                             (chart.PlacedModelFloor > 0 && (source != Approaches || chart.PlacementId == 0 ||
                                                 chart.PlacementSectionGroupId != 0 || chart.NativeInteriorWorldId != 0 ||
                                                 chart.IsIllustration)) ||
                                             string.IsNullOrWhiteSpace(chart.Name)) ||
                catalogue.Charts.Select(chart => chart.ArchiveName).Distinct().Count() != catalogue.Charts.Length)
                return [];
            if (source == DungeonSections && catalogue.Charts.Any(chart => chart.SourceFloor == 0)) return [];
            if (source == RegionalTerrain && catalogue.Charts.Any(chart => !chart.TerrainMinimap ||
                chart.InstanceGameMapId != 0)) return [];
            if (catalogue.Charts.Any(chart => chart.OutdoorPlacement is { } outdoor &&
                (source != Caves || !chart.IsDungeonInterior || chart.IsIllustration || chart.InstanceFloor != 0 ||
                 outdoor is not { AreaId: > 0, WdtFileId: > 0, ObjectSourceId: > 0, PlacementId: > 0 }))) return [];
            if (catalogue.Charts.Any(chart => chart.NativeInteriorWorldId < 0 || chart.SecondaryParentMapId < 0 ||
                (chart.SecondaryParentMapId > 0 && (chart.SecondaryParentMapId == chart.ParentMapId ||
                    chart.NativeInteriorWorldId == 0 && (source != Approaches || chart.PlacementId == 0 || chart.IsIllustration))) ||
                (chart.NativeInteriorWorldId > 0 && (source != Approaches || chart.IsIllustration || chart.TerrainMinimap ||
                    chart.InstanceGameMapId != 0 || chart.PlacementId > 0)))) return [];
            if (source == Approaches && catalogue.Charts.Any(chart => chart.InstanceGameMapId != 0 ||
                (!chart.TerrainMinimap && chart.PlacementId == 0 && chart.NativeInteriorWorldId == 0))) return [];
            return catalogue.Charts.Select(chart => chart with { Resource = source.Name }).ToArray();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    internal static Bitmap? Open(CharacterState? state, int parentMapId, Chart chart) =>
        Open(Find(state, parentMapId), chart);

    internal static Bitmap? Open(CharacterState? state, MapDefinition map, Chart chart) =>
        Open(Find(state, map), chart);

    private static Bitmap? Open(IReadOnlyList<Chart> available, Chart chart)
    {
        if (!available.Contains(chart)) return null;
        var source = chart.Resource switch
        {
            GameFiles.ForeverDungeonSectionsArchive => DungeonSections,
            GameFiles.ForeverApproachArchive => Approaches,
            GameFiles.ForeverTerrainArchive => RegionalTerrain,
            _ => Caves
        };
        using var file = GameFiles.Open(source.Name);
        if (file is null || file.Length < 1 || file.Length > source.MaxBytes) return null;
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.GetEntry(chart.ArchiveName) is not { Length: > 0 and <= 1048576 } picture) return null;
        using var input = picture.Open();
        using var buffer = new MemoryStream((int)picture.Length);
        input.CopyTo(buffer);
        if (!Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))
                .Equals(chart.Sha256, StringComparison.OrdinalIgnoreCase)) return null;
        buffer.Position = 0;
        using var image = Image.FromStream(buffer);
        return image.Size == new Size(1002, 668) ? new Bitmap(image) : null;
    }
}
