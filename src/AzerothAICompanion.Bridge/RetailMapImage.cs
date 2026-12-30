using AzerothAICompanion.Core;
using System.Net;
using System.IO.Compression;
using System.Text.Json;

namespace AzerothAICompanion.Bridge;

internal static class RetailMapImage
{
    internal sealed record Receipt(int Id,string Url,string Hash,string? Tag,long At,string Revision,byte[] Bytes);
    private static string PathFor(string root,int id) => Path.Combine(root,"RetailArtwork",id+".json");
    internal static Receipt? Read(string root,int id)
    {
        var path = PathFor(root,id);
        return ReadFile(path,id) ?? ReadFile(path+".previous",id);
    }
    private static Receipt? ReadFile(string path,int id)
    {
        var file=new FileInfo(path);
        try
        {
            if(!file.Exists || file.Length>3*1024*1024 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
            var r=JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(file.FullName),Protocol.Json);
            return r is {Bytes.Length:>0 and <=2097152,At:>0} && r.Id==id && r.Revision==RetailAtlas.For(null).Build
                && r.Url==RetailAtlas.For(null).Artwork(id) && r.Hash==PublicMapUpdates.Hash(r.Bytes) ? r : null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or FormatException){return null;}
    }
    internal static List<MapLink> Targets(RetailAtlas atlas, int id, bool hasReferenceArtwork = false)
    {
        var hierarchy = atlas.Hierarchy;
        var overview = hierarchy.Find(id)?.Kind == "Continent";
        var artworkLinks = atlas.MapSelections(id);
        var children = hierarchy.Children(id)
            .Where(t => atlas.IsWorldOverview(t.MapId) || t.Kind == "Continent"
                || t.Kind == "Region" && (overview || t.Bounds is { Valid: true }));
        var linked = artworkLinks?.Keys.Select(hierarchy.Find).OfType<MapLink>() ?? [];
        return children.Concat(linked).Where(t => atlas.CanBrowseMap(t.MapId) &&
            (t.MapId >= RetailAtlas.FloorBase || atlas.GeographicMapId(t.MapId) == t.MapId))
            .DistinctBy(t => t.MapId)
            .Select(t => hasReferenceArtwork && artworkLinks?.GetValueOrDefault(t.MapId) is { } bounds
                ? t with { Bounds = bounds } : t)
            .GroupBy(t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(t => t.Bounds is { Valid: true })
                .ThenByDescending(t => atlas.FlightArt.ContainsKey(t.MapId)).ThenBy(t => t.MapId).First())
            .OrderBy(t => t.Bounds is null).ThenBy(t => t.Name).ToList();
    }

    private sealed record MapArtwork(int MapId, int? ArtId, string Build, string Sha256, int[]? OverlayIds,
        int? AssignmentId, int? GameMapId, int? WdtFileId, int[]? ModelAssignmentIds,
        int? ModelGroupId, int? ModelPlacementId, string? Label, int? PlayerConditionId, bool? Positioned,
        RelatedIllustration? RelatedIllustration, ParentTerrain? ParentTerrain, int? TerrainAreaId, int? RelatedUiMapId, int? PhaseId);
    private sealed record RelatedIllustration(int MapId, int ArtId, int[] ModelGroups);
    private sealed record ParentTerrain(int MapId, int AssignmentId, int GameMapId, int WdtFileId, int PlacementId);
    private const string MinimapArchive = RetailAtlas.MinimapArtworkArchive;
    private const string PhaseArchive = RetailAtlas.PhaseArtworkArchive;
    private const int PreviewArchiveLimit = 16 * 1024 * 1024;
    private const int MinimapArchiveLimit = RetailAtlas.MinimapArtworkByteLimit;
    private const int PreviewEntryLimit = RetailAtlas.MinimapArtworkEntryLimit;
    private const int PreviewReceiptLimit = 65536, MinimapReceiptLimit = 262144;
    private static string ModelIllustrationEntry(int id) => FormattableString.Invariant($"{id}-illustration");

    internal static IReadOnlyList<RetailAtlas.PhaseArtwork> AlternateArtwork(RetailAtlas atlas, int id) =>
        PackedChoices(atlas.AlternateArtwork(id), PhaseArchive, choice => $"{id}-{choice.ArtId}",
            (choice, receipt) => Matches(receipt, atlas, id, choice.ArtId, false));

    private static IReadOnlyList<T> PackedChoices<T>(IReadOnlyList<T> choices, string archiveName,
        Func<T, string> entryName, Func<T, MapArtwork?, bool> matches, int receiptLimit = PreviewReceiptLimit)
    {
        if (choices.Count == 0) return [];
        try
        {
            using var file = GameFiles.Open(archiveName);
            var archiveLimit = archiveName == MinimapArchive ? MinimapArchiveLimit : PreviewArchiveLimit;
            if (file is null || file.Length < 1 || file.Length > archiveLimit) return [];
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            var entryLimit = archiveName == PhaseArchive ? RetailAtlas.PhaseArtworkEntryLimit : PreviewEntryLimit;
            if (archive.Entries.Count > entryLimit) return [];
            return choices.Where(choice => matches(choice, PreviewReceipt(archive, entryName(choice), receiptLimit))).ToArray();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private static MapArtwork? PreviewReceipt(ZipArchive archive, string stem, int receiptLimit = PreviewReceiptLimit)
    {
        if (archive.GetEntry($"{stem}.jpg") is not { Length: > 0 and <= 8388608 } ||
            archive.GetEntry($"{stem}.json") is not { Length: > 0 } receipt || receipt.Length > receiptLimit) return null;
        using var input = receipt.Open();
        return JsonSerializer.Deserialize<MapArtwork>(input, Protocol.Json);
    }

    internal sealed record ConditionalVersion(int ConditionId, string Label, string Entry, int ArtId);

    internal static IReadOnlyList<ConditionalVersion> ConditionalArtwork(CharacterState? state, MapDefinition map)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas) return [];
        var id = map.Instance?.UiMapId ?? map.Id;
        var baseArt = BaseArt(atlas, id);
        var alternateArt = atlas.AlternateArtwork(id);
        var mapPrefix = FormattableString.Invariant($"{id}-");

        try
        {
            using var file = GameFiles.Open(PhaseArchive);
            if (file is null || file.Length is < 1 or > PreviewArchiveLimit) return [];
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Count > RetailAtlas.PhaseArtworkEntryLimit) return [];
            var versions = new List<ConditionalVersion>();
            foreach (var entry in archive.Entries)
            {
                if (!entry.FullName.StartsWith(mapPrefix, StringComparison.Ordinal) ||
                    !entry.FullName.Contains(".conditional.", StringComparison.Ordinal) ||
                    !entry.FullName.EndsWith(".json", StringComparison.Ordinal)) continue;
                var stem = entry.FullName[..^".json".Length];
                var receipt = PreviewReceipt(archive, stem);
                if (receipt is not { ArtId: int artId and > 0, PlayerConditionId: int condition and > 0,
                        Label: { Length: > 0 and <= 100 } label } ||
                    !Matches(receipt, atlas, id, artId, revealed: true)) continue;
                var applies = receipt.PhaseId is int phase
                    ? alternateArt.Any(version => version.ArtId == artId && version.Phases.Contains(phase))
                    : artId == baseArt;
                if (!applies) continue;
                var prefix = FormattableString.Invariant($"{mapPrefix}{artId}.conditional");
                if (stem != prefix && stem != FormattableString.Invariant($"{prefix}.{condition}")) continue;
                versions.Add(new(condition, label, stem, artId));
            }
            return versions.OrderBy(version => version.ConditionId).ThenBy(version => version.ArtId)
                .DistinctBy(version => (version.ArtId, version.ConditionId)).ToArray();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    internal static Bitmap? ConditionalBackground(CharacterState? state, MapDefinition map, ConditionalVersion version)
    {
        if (!ConditionalArtwork(state, map).Contains(version) || ExactArtworkAtlas(state, map) is not { } atlas)
            return null;
        var id = map.Instance?.UiMapId ?? map.Id;
        return ReadPacked(atlas, id, version.ArtId, PhaseArchive, version.Entry,
            PreviewArchiveLimit, PreviewReceiptLimit, RetailAtlas.PhaseArtworkEntryLimit, revealed: true);
    }

    private static RetailAtlas? ExactArtworkAtlas(CharacterState? state, MapDefinition map)
    {
        if (state is null || !GameProduct.Retail(state)) return null;
        var atlas = RetailAtlas.For(state);
        return atlas.SourceClient == SqliteKnowledgeStore.ClientKey(state) && PresentInAtlas(atlas, map) ? atlas : null;
    }

    private static string ModelDetailEntry(int id, RetailAtlas.MinimapSource detail, bool positioned) =>
        FormattableString.Invariant($"{id}-{(positioned ? "positioned" : "detail")}-{detail.AssignmentId}");

    internal static IReadOnlyList<RetailAtlas.MinimapSource> ModelDetails(CharacterState? state, MapDefinition map, bool positioned = false)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas) return [];
        var id = map.Instance?.UiMapId ?? map.Id;
        var candidates = positioned ? atlas.PositionedMinimapDetails(id) : atlas.ModelMinimapDetails(id);
        return PackedChoices(candidates, MinimapArchive, detail => ModelDetailEntry(id, detail, positioned),
            (detail, receipt) => Matches(receipt, atlas, id, null, false, detail, positioned) &&
                (!positioned || detail.ModelPlacementId != 0 || MatchesExterior(atlas, id, receipt?.ParentTerrain)));
    }

    private static bool MatchesExterior(RetailAtlas atlas, int id, ParentTerrain? terrain) =>
        terrain is { PlacementId: > 0 } && atlas.Hierarchy.Find(id)?.ParentMapId == terrain.MapId &&
        atlas.TerrainArtworkVersion(terrain.MapId) is { } source &&
        source.AssignmentId == terrain.AssignmentId && source.GameMapId == terrain.GameMapId &&
        source.WdtFileId == terrain.WdtFileId;

    internal static Bitmap? ModelDetail(CharacterState? state, MapDefinition map, RetailAtlas.MinimapSource detail,
        bool positioned = false)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas) return null;
        var id = map.Instance?.UiMapId ?? map.Id;
        var candidates = positioned ? atlas.PositionedMinimapDetails(id) : atlas.ModelMinimapDetails(id);
        return candidates.Contains(detail) && (!positioned || detail.ModelPlacementId != 0 || ModelDetails(state, map, true).Contains(detail))
            ? ReadPacked(atlas, id, null, MinimapArchive, ModelDetailEntry(id, detail, positioned),
                MinimapArchiveLimit, 65536, PreviewEntryLimit, minimap: detail, positioned: positioned)
            : null;
    }

    internal static IEnumerable<(MapDefinition Map, RetailAtlas.MinimapSource Source)> ExteriorDetails(
        CharacterState? state, MapDefinition parent)
    {
        if (parent.Instance is not null || ExactArtworkAtlas(state, parent) is not { } atlas) yield break;

        foreach (var child in atlas.Hierarchy.Children(parent.Id))
        {
            if (!atlas.PositionedMinimapDetails(child.MapId).Any(source => source.ModelPlacementId == 0) ||
                atlas.BrowseMaps.FirstOrDefault(map => map.Id == child.MapId && map.Instance is null) is not { } map)
                continue;

            foreach (var source in ModelDetails(state, map, positioned: true).Where(source => source.ModelPlacementId == 0))
                yield return (map, source);
        }
    }

    internal static IReadOnlyList<RetailAtlas.MapVersion> RelatedIllustratedVersions(CharacterState? state, MapDefinition map)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas) return [];
        if (atlas.MatchingTerrainIllustration(map.Id) is { } terrain)
            return TerrainIllustrationVersions(atlas, terrain);
        if (atlas.RelatedModelIllustration(map.Id) is not { } pair) return TorghastFloorVersions(atlas, map.Id);
        if (atlas.MinimapArtworkSource(pair.ModelMapId) is not { ModelAssignmentIds: { } assignments } native)
            return [];

        var available = PackedChoices(new[] { pair.ModelMapId }, MinimapArchive, _ => pair.Entry,
            (_, receipt) => Matches(receipt, atlas, pair.ModelMapId, null, false, native)
                && receipt?.RelatedIllustration is { ModelGroups: { } groups } art && art.MapId == pair.IllustrationMapId
                && art.ArtId == pair.ArtId && groups.Length == assignments.Length
                && groups.SequenceEqual(atlas.ModelMinimapDetails(pair.ModelMapId).Select(group => group.ModelGroupId!.Value).Distinct().Order()));
        return available.Count == 1
            ? [new(pair.ModelMapId, pair.ModelLabel), new(pair.IllustrationMapId, pair.IllustrationLabel)]
            : [];
    }

    internal static int PreferredGeographicMap(CharacterState? state, MapDefinition map)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas ||
            atlas.RelatedTorghastFloor(map.Id) is not { } pair || pair.MinimapMapId != map.Id ||
            !atlas.BrowseMaps.Any(candidate => candidate.Id == pair.IllustrationMapId && candidate.Instance is null))
            return map.Id;

        try
        {
            using var illustration = PackedBackground(atlas, pair.IllustrationMapId, revealed: true)
                ?? PackedBackground(atlas, pair.IllustrationMapId);
            return illustration is null ? map.Id : pair.IllustrationMapId;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or ArgumentException)
        {
            return map.Id;
        }
    }

    private static IReadOnlyList<RetailAtlas.MapVersion> TerrainIllustrationVersions(RetailAtlas atlas,
        RetailAtlas.TerrainIllustration terrain)
    {
        if (atlas.MinimapArtworkSource(terrain.MinimapId) is not { } source ||
            !HasOriginalArtwork(atlas, terrain.IllustrationId, terrain.ArtId)) return [];
        var available = PackedChoices(new[] { terrain.MinimapId }, MinimapArchive,
            id => FormattableString.Invariant($"{id}"),
            (id, receipt) => Matches(receipt, atlas, id, null, false, source), MinimapReceiptLimit);
        var name = terrain.IllustrationLabel ?? atlas.Hierarchy.Find(terrain.IllustrationId)?.Name;
        return available.Count == 1 && name is { Length: > 0 }
            ? [new(terrain.MinimapId, "Client minimap"), new(terrain.IllustrationId, name)]
            : [];
    }

    private static IReadOnlyList<RetailAtlas.MapVersion> TorghastFloorVersions(RetailAtlas atlas, int id)
    {
        try
        {
            return atlas.RelatedTorghastFloor(id) is { } pair &&
                HasOriginalArtwork(atlas, pair.MinimapMapId, pair.MinimapArtId) &&
                HasOriginalArtwork(atlas, pair.IllustrationMapId, pair.IllustrationArtId)
                ? [new(pair.MinimapMapId, "Client minimap"), new(pair.IllustrationMapId, "Illustrated floor")]
                : [];
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private const int BaseMapArchiveLimit = 50331648, BaseMapEntryLimit = 512, RevealedMapReceiptLimit = 196608;

    private static string MapArtArchive(int id, bool revealed) => revealed
        ? FormattableString.Invariant($"Retail.RevealedMaps.{id % 4}.zip")
        : FormattableString.Invariant($"Retail.MapArt.{id % 16}.zip");

    private static bool HasOriginalArtwork(RetailAtlas atlas, int id, int artId)
    {
        if (artId <= 0 || BaseArt(atlas, id) != artId ||
            !atlas.BrowseMaps.Any(map => map.Id == id && map.Instance is null)) return false;
        return Available(revealed: true) || Available(revealed: false);

        bool Available(bool revealed)
        {
            using var file = GameFiles.Open(MapArtArchive(id, revealed));
            if (file is null || file.Length is < 1 or > BaseMapArchiveLimit) return false;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            var stem = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return archive.Entries.Count <= BaseMapEntryLimit &&
                Matches(PreviewReceipt(archive, stem, revealed ? RevealedMapReceiptLimit : PreviewReceiptLimit),
                    atlas, id, artId, revealed);
        }
    }

    private static string TerrainDetailEntry(RetailAtlas.TerrainDetail detail) =>
        detail.Source.ModelGroupId is { } group
            ? FormattableString.Invariant($"terrain-{detail.AreaId}-group-{group}")
            : FormattableString.Invariant($"terrain-{detail.AreaId}");

    internal static IReadOnlyList<RetailAtlas.TerrainDetail> TerrainDetails(CharacterState? state, MapDefinition map)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas) return [];
        return PackedChoices(atlas.TerrainDetails(map.Instance?.UiMapId ?? map.Id), MinimapArchive, TerrainDetailEntry,
            (detail, entry) => Matches(entry, atlas, detail.ParentMapId, null, false, detail.Source,
                positioned: detail.Positioned, terrainDetail: detail));
    }

    internal static Bitmap? TerrainDetailBackground(CharacterState? state, MapDefinition map, RetailAtlas.TerrainDetail detail)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas ||
            !atlas.TerrainDetails(map.Instance?.UiMapId ?? map.Id).Contains(detail)) return null;
        return ReadPacked(atlas, detail.ParentMapId, null, MinimapArchive, TerrainDetailEntry(detail),
            MinimapArchiveLimit, PreviewReceiptLimit, PreviewEntryLimit, minimap: detail.Source, positioned: detail.Positioned, terrainDetail: detail);
    }

    internal static Bitmap? UnpositionedTerrainOverview(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is not null || ExactArtworkAtlas(state, map) is not { } atlas) return null;
        if (atlas.StandaloneTerrain(map.Id) is { } standalone)
            return ReadPacked(atlas, standalone.ParentMapId, null, GameFiles.RetailTaleboundArchive, TerrainDetailEntry(standalone),
                RetailAtlas.TaleboundArtByteLimit, PreviewReceiptLimit, RetailAtlas.TaleboundArtEntryLimit,
                minimap: standalone.Source, terrainDetail: standalone);
        var detail = atlas.TerrainDetails(map.Id)
            .SingleOrDefault(item => !item.Positioned && item.RelatedUiMapId == map.Id);
        return detail is null ? null : TerrainDetailBackground(state, map, detail);
    }

    internal static Bitmap? TerrainFallbackFragment(CharacterState? state, MapDefinition map)
    {
        var id = map.Instance?.UiMapId ?? map.Id;
        if (ExactArtworkAtlas(state, map) is not { } atlas ||
            atlas.TerrainDetails(id).SingleOrDefault(item =>
                item is { PreferredFallback: true, Positioned: false } && item.ParentMapId == id) is not { } fragment)
            return null;
        return TerrainDetailBackground(state, map, fragment);
    }

    internal static (Bitmap Image, MapBounds MapBounds)? ExpandedMinimap(CharacterState? state, MapDefinition map)
    {
        var id = map.Instance?.UiMapId ?? map.Id;
        if (ExactArtworkAtlas(state, map) is not { } atlas ||
            atlas.TerrainDetails(id).SingleOrDefault(item =>
                item.ExpandedFrame is not null && item.ParentMapId == id) is not { ExpandedFrame: { } frame } detail)
            return null;
        var image = ReadPacked(atlas, id, null, MinimapArchive, TerrainDetailEntry(detail),
            MinimapArchiveLimit, PreviewReceiptLimit, PreviewEntryLimit, minimap: detail.Source, positioned: detail.Positioned,
            terrainDetail: detail, expectedSha256: frame.Sha256);
        return image is null ? null : (image, frame.MapBounds);
    }

    internal static IReadOnlyList<RetailAtlas.InteriorArtwork> InteriorArtwork(CharacterState? state, MapDefinition parent)
    {
        if (parent.Instance is not null || ExactArtworkAtlas(state, parent) is not { } atlas) return [];
        try
        {
            return atlas.InteriorArtworkFor(parent.Id).Where(chart => HasOriginalArtwork(atlas, chart.MapId, chart.ArtId))
                .OrderBy(chart => chart.Label).ThenBy(chart => chart.MapId).ToArray();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    internal static Bitmap? InteriorBackground(CharacterState? state, MapDefinition parent, RetailAtlas.InteriorArtwork chart)
    {
        if (parent.Instance is not null || ExactArtworkAtlas(state, parent) is not { } atlas ||
            !atlas.InteriorArtworkFor(parent.Id).Contains(chart) || BaseArt(atlas, chart.MapId) != chart.ArtId) return null;
        return PackedBackground(atlas, chart.MapId, revealed: true) ?? PackedBackground(atlas, chart.MapId);
    }

    internal static Bitmap? ModelLocalOverview(CharacterState? state, MapDefinition map)
    {
        if (ExactArtworkAtlas(state, map) is not { } atlas) return null;
        var id = map.Instance?.UiMapId ?? map.Id;
        if (ModelPlacementSource(atlas.ModelMinimapDetails(id)) is not { } source) return null;
        var stem = FormattableString.Invariant($"{id}-model-overview");
        return ReadPacked(atlas, id, null, MinimapArchive, stem,
            MinimapArchiveLimit, 65536, PreviewEntryLimit, minimap: source);
    }

    private static RetailAtlas.MinimapSource? ModelPlacementSource(IReadOnlyList<RetailAtlas.MinimapSource> groups)
    {
        if (groups.Count < 2) return null;

        var first = groups[0];
        if (groups.Any(group => group.GameMapId != first.GameMapId || group.WdtFileId != first.WdtFileId
            || group.ModelPlacementId != first.ModelPlacementId || group.AssignmentId is null))
            return null;

        return new RetailAtlas.MinimapSource(null, first.GameMapId, first.WdtFileId, false,
            groups.Select(group => group.AssignmentId!.Value).ToArray());
    }

    internal static Bitmap? ModelDetailOverview(CharacterState? state, MapDefinition map)
    {
        var images = new List<Bitmap>();
        try
        {
            foreach (var detail in ModelDetails(state, map))
                if (ModelDetail(state, map, detail) is { } image) images.Add(image);
            if (images.Count == 0) return null;

            const int size = 512, gap = 24;
            var columns = Math.Min(2, images.Count);
            var rows = (images.Count + columns - 1) / columns;
            var overview = new Bitmap(columns * (size + gap) + gap, rows * (size + gap) + gap);
            using var graphics = Graphics.FromImage(overview);
            graphics.Clear(Color.FromArgb(12, 21, 30));
            for (var index = 0; index < images.Count; index++)
                graphics.DrawImageUnscaled(images[index], gap + index % columns * (size + gap),
                    gap + index / columns * (size + gap));
            return overview;
        }
        finally
        {
            foreach (var image in images) image.Dispose();
        }
    }

    internal static Bitmap? AlternateBackground(RetailAtlas atlas, int id, int artId)
    {
        if (!atlas.AlternateArtwork(id).Any(choice => choice.ArtId == artId)) return null;
        const int archiveLimit = PreviewArchiveLimit, entryLimit = RetailAtlas.PhaseArtworkEntryLimit;
        var stem = $"{id}-{artId}";
        return ReadPacked(atlas, id, artId, PhaseArchive, $"{stem}.revealed", archiveLimit, 196608, entryLimit, revealed: true)
            ?? ReadPacked(atlas, id, artId, PhaseArchive, stem, archiveLimit, 65536, entryLimit);
    }

    internal static Bitmap? FlightBackground(RetailAtlas atlas, int id) =>
        atlas.Maps.FirstOrDefault(m=>m.Id==id) is {} map ? IndexedBackground(atlas,map) : null;

    private static Bitmap? Background(RetailAtlas atlas, int id, string collection)
    {
        if (BaseArt(atlas, id) is not int artId) return null;
        using var manifest = GameFiles.Open($"Retail.{collection}.{id}.json");
        using var image = GameFiles.Open($"Retail.{collection}.{id}.jpg");
        if (manifest == null || image == null) return null;
        return Decode(atlas, id, artId, manifest, image);
    }

    private static int? BaseArt(RetailAtlas atlas, int id) => atlas.BaseArtId(id);

    private static bool Matches(MapArtwork? entry, RetailAtlas atlas, int id, int? artId, bool revealed,
        RetailAtlas.MinimapSource? minimap = null, bool positioned = false,
        RetailAtlas.TerrainDetail? terrainDetail = null) =>
        entry is not null && entry.MapId == id && entry.ArtId == artId && entry.Build == atlas.Build &&
        entry.TerrainAreaId == terrainDetail?.AreaId && entry.RelatedUiMapId == terrainDetail?.RelatedUiMapId &&
        (entry.Positioned == true) == positioned && entry.ModelGroupId == minimap?.ModelGroupId && entry.ModelPlacementId == minimap?.ModelPlacementId &&
        (minimap is null ? artId is not null : artId is null && entry.AssignmentId == minimap.AssignmentId
            && entry.GameMapId == minimap.GameMapId && entry.WdtFileId == minimap.WdtFileId
            && (minimap.ModelAssignmentIds is { } ids
                ? entry.ModelAssignmentIds?.SequenceEqual(ids) == true : entry.ModelAssignmentIds is null)) &&
        (!revealed || entry.OverlayIds is { Length: > 0 });

    private static Bitmap? Decode(RetailAtlas atlas, int id, int? artId, Stream manifest, Stream image, bool revealed = false,
        RetailAtlas.MinimapSource? minimap = null, bool positioned = false,
        RetailAtlas.TerrainDetail? terrainDetail = null, string? expectedSha256 = null, ZipArchive? terrainArchive = null,
        string? terrainClient = null)
    {
        if (image.Length is < 1 or > 8388608) return null;
        var entry = JsonSerializer.Deserialize<MapArtwork>(manifest, Protocol.Json);
        if (!Matches(entry, atlas, id, artId, revealed, minimap, positioned, terrainDetail) ||
            (expectedSha256 is not null && entry!.Sha256 != expectedSha256) ||
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image)) != entry!.Sha256) return null;
        image.Position = 0;
        using var decoded = Image.FromStream(image);
        if (positioned && (decoded.Width, decoded.Height) != (1002, 668)) return null;
        if (terrainDetail is { Positioned: false })
            return decoded.Width is >= 256 and <= 1002 && decoded.Height is >= 256 and <= 1002 ? new Bitmap(decoded) : null;
        if (!positioned && minimap?.ModelGroupId is not null && (decoded.Width, decoded.Height) != (512, 512)) return null;
        if ((decoded.Width, decoded.Height) is not ((512,512) or (3665,2440)) &&
            (decoded.Width is < 1000 or > 3840 || Math.Abs(decoded.Width*2-decoded.Height*3) > 8)) return null;
        var frame = new Bitmap(decoded);
        if (terrainArchive is not null && terrainClient is not null)
            WorldMapTerrainArtwork.Apply(terrainArchive, id, entry.Sha256, frame, terrainClient);
        return frame;
    }

    private static Bitmap? PackedBackground(RetailAtlas atlas, int id, bool revealed = false, string? terrainClient = null)
    {
        if (BaseArt(atlas, id) is not int artId) return null;
        var archiveName = MapArtArchive(id, revealed);
        return ReadPacked(atlas, id, artId, archiveName, id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            BaseMapArchiveLimit, revealed ? RevealedMapReceiptLimit : PreviewReceiptLimit, BaseMapEntryLimit, revealed, terrainClient: terrainClient);
    }

    private static Bitmap? ReadPacked(RetailAtlas atlas, int id, int? artId, string archiveName, string stem,
        long archiveLimit, int receiptLimit, int entryLimit, bool revealed = false, RetailAtlas.MinimapSource? minimap = null, bool positioned = false,
        RetailAtlas.TerrainDetail? terrainDetail = null, string? expectedSha256 = null, string? terrainClient = null)
    {
        using var file = GameFiles.Open(archiveName);
        if (file is null || file.Length < 1 || file.Length > archiveLimit) return null;
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);
        if (archive.Entries.Count > entryLimit ||
            archive.GetEntry($"{stem}.json") is not { Length: > 0 } receipt ||
            receipt.Length > receiptLimit ||
            archive.GetEntry($"{stem}.jpg") is not { Length: > 0 and <= 8388608 } jpeg) return null;
        using var manifest = receipt.Open();
        using var input = jpeg.Open();
        using var image = new MemoryStream((int)jpeg.Length);
        input.CopyTo(image);
        image.Position = 0;
        return Decode(atlas, id, artId, manifest, image, revealed, minimap, positioned, terrainDetail, expectedSha256,
            archive, terrainClient);
    }

    internal static Bitmap? InstanceBackground(RetailAtlas atlas, MapDefinition map) =>
        map.Instance?.UiMapId is int id && map.Id == RetailAtlas.FloorBase + id &&
        map.Instance.ClientKey == atlas.SourceClient && atlas.Floors.Any(f => f.Id == map.Id && f.Instance == map.Instance)
            ? Background(atlas, id, "InstanceMaps") ?? PackedBackground(atlas, id)
                ?? (PresentInAtlas(atlas, map)
                    ? ModelIllustrationBackground(atlas, id, ModelPlacementSource(atlas.ModelMinimapDetails(id)))
                    : null)
            : null;

    internal static (Bitmap Image, string SourceBuild)? ArchivedWorldArtwork(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is not null || ExactArtworkAtlas(state, map) is not { } atlas ||
            atlas.ArchivedWorldArtworkFor(map.Id) is not { } archived) return null;

        var image = PackedBackground(atlas, archived.Frame.DonorMapId, revealed: true)
            ?? PackedBackground(atlas, archived.Frame.DonorMapId);
        return image is null ? null : (image, archived.SourceBuild);
    }

    private static Bitmap? ModelIllustrationBackground(RetailAtlas atlas, int id, RetailAtlas.MinimapSource? source) =>
        source is { ModelAssignmentIds: not null }
            ? ReadPacked(atlas, id, null, MinimapArchive, ModelIllustrationEntry(id),
                MinimapArchiveLimit, 65536, PreviewEntryLimit, minimap: source)
            : null;

    internal static Bitmap? IndexedBackground(RetailAtlas atlas, MapDefinition map)
    {
        if (map.Instance != null) return InstanceBackground(atlas, map);
        if (!atlas.Maps.Any(m => m.Id == map.Id && m.Instance == null && m.SourceUrl == map.SourceUrl)) return null;
        return Background(atlas,map.Id,"FlightMaps") ?? PackedBackground(atlas, map.Id)
            ?? ModelIllustrationBackground(atlas, map.Id, atlas.MinimapArtworkSource(map.Id));
    }

    internal static bool HasIllustrationMinimapVersion(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is not null || ExactArtworkAtlas(state, map) is not { } atlas
            || atlas.MinimapArtworkSource(map.Id) is not { ModelAssignmentIds: not null } source) return false;
        var minimap = map.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return PackedChoices(new[] { ModelIllustrationEntry(map.Id), minimap }, MinimapArchive, stem => stem,
            (_, receipt) => Matches(receipt, atlas, map.Id, null, false, source), MinimapReceiptLimit).Count == 2;
    }

    internal static Bitmap? MinimapBackground(RetailAtlas atlas, MapDefinition map)
    {
        var id = map.Instance?.UiMapId ?? map.Id;
        if (atlas.MinimapArtworkSource(id) is not { } source || !PresentInAtlas(atlas, map))
            return null;
        return ReadPacked(atlas, id, null, MinimapArchive, id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            MinimapArchiveLimit, MinimapReceiptLimit, PreviewEntryLimit, minimap: source);
    }

    internal static (Bitmap Image, string Label)? RegionalPreview(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is not null || ExactArtworkAtlas(state, map) is not {} atlas
            || atlas.RegionalPreview(map.Id) is not int id || atlas.Hierarchy.Find(id) is not {} source) return null;
        var image = PackedBackground(atlas, id, revealed: true) ?? PackedBackground(atlas, id);
        return image == null ? null : (image, $"{source.Name} · Regional overview · Map {id} · No position overlay");
    }

    internal static (Bitmap Image, string Label)? ContinentArtworkBackground(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is not null || ExactArtworkAtlas(state, map) is not { } atlas ||
            atlas.MatchingContinentArtwork(map.Id) is not { } donor ||
            atlas.Hierarchy.Find(donor) is not { } continent) return null;
        var image = FlightBackground(atlas, donor);
        return image is null ? null : (image, $"{continent.Name} illustration");
    }

    internal static bool HasTerrainArtworkVersion(CharacterState? state, MapDefinition map)
    {
        if (map.Instance is not null || ExactArtworkAtlas(state, map) is not { } atlas ||
            atlas.TerrainPreview(map.Id) is not { } terrain) return false;
        return PackedChoices(new[] { terrain.MapId }, MinimapArchive, id => FormattableString.Invariant($"{id}"),
            (id, receipt) => Matches(receipt, atlas, id, null, false, terrain.Source), MinimapReceiptLimit).Count == 1;
    }

    internal static Bitmap? TerrainArtworkBackground(CharacterState? state, MapDefinition map) =>
        map.Instance is null && ExactArtworkAtlas(state, map) is { } atlas && atlas.TerrainPreview(map.Id) is { } terrain
            ? ReadPacked(atlas, terrain.MapId, null, MinimapArchive, FormattableString.Invariant($"{terrain.MapId}"),
                MinimapArchiveLimit, MinimapReceiptLimit, PreviewEntryLimit, minimap: terrain.Source)
            : null;

    private static bool PresentInAtlas(RetailAtlas atlas, MapDefinition map) =>
        atlas.Maps.Any(entry => entry.Id == map.Id && entry.Instance == map.Instance && entry.SourceUrl == map.SourceUrl);

    internal static string? MapNotice(RetailAtlas atlas, MapDefinition map, string? minimapBuild = null,
        bool hasVerifiedArtwork = false)
    {
        var id = map.Instance?.UiMapId ?? map.Id;
        if (minimapBuild is not null)
            return atlas.MinimapArtworkSource(id) is { ExtendsPastTileGrid: true } or { ModelAssignmentIds: not null }
                ? $"Partial minimap imagery · {minimapBuild}" : $"Minimap imagery · {minimapBuild}";
        if (atlas.PhasedBaseArt.ContainsKey(id)) return "Base map · Your current phase may differ.";
        return hasVerifiedArtwork || atlas.FlightArt.ContainsKey(id) ? null : "No verified artwork for this Retail map.";
    }

    internal static Bitmap? Create(MapDefinition? map,string root, bool flightChart = false) =>
        Create(map, root, out _, flightChart);

    internal static Bitmap? Create(MapDefinition? map, string root, out string? artworkBuild, bool flightChart = false) =>
        Create(map, root, out artworkBuild, out _, flightChart);

    internal static Bitmap? Create(MapDefinition? map, string root, out string? artworkBuild, out bool usesMinimap, bool flightChart = false, CharacterState? state = null)
    {
        artworkBuild = null;
        usesMinimap = false;
        if(map is null)return null;
        var atlas=RetailAtlas.For(null);
        if (!flightChart && map.Instance is null && atlas.Maps.Any(m => m.Id == map.Id && m.SourceUrl == map.SourceUrl)
            && PackedBackground(atlas, map.Id, revealed: true,
                terrainClient: state is not null && GameProduct.Retail(state) && SqliteKnowledgeStore.ClientKey(state) == atlas.SourceClient
                    ? atlas.SourceClient : null) is { } revealed)
        {
            artworkBuild = atlas.Build;
            return revealed;
        }
        if(Read(root,map.Id) is {} source && PublicMapImageCodec.RetailFrame(source.Bytes) is { } frame)
        {
            using var input=new MemoryStream(frame);
            using var decoded=Image.FromStream(input);
            var image = new Bitmap(decoded);
            artworkBuild = atlas.Build;
            return image;
        }
        if ((flightChart ? FlightBackground(atlas,map.Id) : IndexedBackground(atlas,map)) is { } background)
        {
            artworkBuild = atlas.Build;
            return background;
        }
        if (!flightChart && MinimapBackground(atlas, map) is { } minimap)
        {
            artworkBuild = atlas.Build;
            usesMinimap = true;
            return minimap;
        }
        // A neutral surface preserves the normalized frame without inventing walkable geography.
        var bitmap=new Bitmap(1002,668);
        using var g=Graphics.FromImage(bitmap);
        using var wash=new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0,0,1002,668),
            Color.FromArgb(30,46,53),Color.FromArgb(12,21,30),55f);
        g.FillRectangle(wash,0,0,1002,668);
        // Zone bounds are navigation targets, never tiles of a continent image.
        if (flightChart || atlas.Hierarchy.Find(map.Id)?.Kind == "Continent")
        {
            g.DrawString(map.Name + " · Artwork unavailable",SystemFonts.DefaultFont,Brushes.Ivory,12,12);
            return bitmap;
        }
        var targets = Targets(atlas,map.Id);
        int drawn = 0;
        // Paint larger frames first, matching the canvas's smallest-first hit test.
        // Missing and ambiguous placements stay off the geographic layer.
        using var outline = new Pen(Color.FromArgb(150,221,184,113));
        foreach (var target in targets.Where(t => t.Bounds is { Valid: true })
            .OrderByDescending(t => t.Bounds!.Width * t.Bounds.Height).Take(64))
        {
            var b=target.Bounds!;
            var rect=new RectangleF((float)b.Left*1002,(float)b.Top*668,(float)b.Width*1002,(float)b.Height*668);
            if (atlas.Artwork(target.MapId) != null && Read(root,target.MapId) is {} child &&
                PublicMapImageCodec.RetailFrame(child.Bytes) is {} bytes)
            {
                using var input=new MemoryStream(bytes);
                using var image=Image.FromStream(input);
                g.DrawImage(image,rect);
                drawn++;
            }
            g.DrawRectangle(outline,rect);
        }
        using var title=new Font("Georgia",17f,FontStyle.Bold);
        using var brush=new SolidBrush(Color.FromArgb(205,190,154));
        using var border=new Pen(Color.FromArgb(100,185,158,103),2);
        g.DrawRectangle(border,9,9,983,649);
        if (drawn == 0)
            g.DrawString(map.Name + " · Artwork unavailable",title,brush,new RectangleF(28,24,940,65));
        return bitmap;
    }

    // Rotate across launches, including when a slow source exhausts the launch timeout.
    // The cursor is scheduling metadata and never changes an artwork receipt.
    internal static async Task<string> CheckRevisions(HttpClient http, string root, List<int> changed,
        Func<bool> active, CancellationToken token)
    {
        var folder = new DirectoryInfo(Path.Combine(root, "RetailArtwork"));
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return "No cached Retail artwork.";
        var cursor = new FileInfo(Path.Combine(folder.FullName, "revision.cursor"));
        var last = 0;
        if (cursor.Exists && cursor.Length <= 12 && !cursor.Attributes.HasFlag(FileAttributes.ReparsePoint))
            int.TryParse(File.ReadAllText(cursor.FullName), out last);
        var atlas = RetailAtlas.For(null);
        var ids = atlas.Maps.Select(m => m.Id).Where(id => File.Exists(PathFor(root, id)))
            .OrderBy(id => id <= last).ThenBy(id => id).ToArray();
        var tags = new Dictionary<string, string?>();
        int visited = 0, unknown = 0;
        try
        {
            foreach (var id in ids.Take(70))
            {
                token.ThrowIfCancellationRequested();
                if (!active() || !ReferenceEquals(atlas, RetailAtlas.For(null))) break;
                visited++;
                if (Read(root, id) is not { Tag: not null } saved) { unknown++; continue; }
                if (!tags.TryGetValue(saved.Url, out var tag))
                {
                    using var head = new HttpRequestMessage(HttpMethod.Head, saved.Url);
                    try
                    {
                        using var response = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, token);
                        tag = response.IsSuccessStatusCode ? response.Headers.ETag?.ToString() : null;
                    }
                    catch (HttpRequestException) { tag = null; }
                    tags.Add(saved.Url, tag);
                }
                if (tag is null) unknown++;
                else if (tag != saved.Tag) changed.Add(id);
            }
        }
        finally
        {
            if (visited > 0)
            {
                var temp = cursor.FullName + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, ids[visited - 1].ToString(System.Globalization.CultureInfo.InvariantCulture));
                    File.Move(temp, cursor.FullName, true);
                }
                finally { File.Delete(temp); }
            }
        }
        return $"Retail artwork reviewed: {visited}/{ids.Length} cached maps. Changed: {changed.Count}. Unknown: {unknown}.";
    }

    internal static async Task<(int Available, int Total)> PrepareMissing(HttpClient http, string root, CancellationToken token)
    {
        var atlas = RetailAtlas.For(null);
        var groups = atlas.Maps.Select(m => (m.Id, Url: atlas.Artwork(m.Id)))
            .Where(m => m.Url != null).GroupBy(m => m.Url).Take(400).ToArray();
        int available = 0, total = groups.Sum(g => g.Count());
        long size = 0;
        foreach (var group in groups)
        {
            token.ThrowIfCancellationRequested();
            if (size >= 96 * 1024 * 1024 || !ReferenceEquals(atlas, RetailAtlas.For(null))) break;
            var first = group.First().Id;
            var receipt = group.Select(m => Read(root, m.Id)).FirstOrDefault(r => r != null);
            if (receipt == null)
            {
                try
                {
                    await Fetch(http, root, first, token);
                    receipt = Read(root, first);
                }
                catch (Exception e) when (!token.IsCancellationRequested &&
                    e is InvalidDataException or HttpRequestException or OperationCanceledException)
                { continue; }
            }
            if (receipt == null) continue;
            foreach (var map in group)
            {
                if (map.Id != receipt.Id && Read(root, map.Id) == null)
                    await Save(root, receipt with { Id = map.Id }, token);
                size += receipt.Bytes.Length;
                available++;
            }
        }
        return (available, total);
    }

    internal static async Task Fetch(HttpClient http,string root,int id,CancellationToken token)
    {
        var atlas=RetailAtlas.For(null);
        var url=atlas.Artwork(id) ?? throw new InvalidDataException("No unique Retail artwork reference.");
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
        if(response.StatusCode!=HttpStatusCode.OK || (response.RequestMessage?.RequestUri is {} actual && actual.AbsoluteUri!=url)
            || response.Content.Headers.ContentType?.MediaType!="image/jpeg"
            || response.Content.Headers.ContentLength>2097152)throw new InvalidDataException("Retail map unavailable.");
        await response.Content.LoadIntoBufferAsync(2097152,token);
        var bytes=await response.Content.ReadAsByteArrayAsync(token);
        if(await Task.Run(()=>PublicMapImageCodec.RetailFrame(bytes),token) is null)throw new InvalidDataException("Unsupported Retail map dimensions.");
        var receipt=new Receipt(id,url,PublicMapUpdates.Hash(bytes),response.Headers.ETag?.ToString(),
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),atlas.Build,bytes);
        await Save(root,receipt,token);
    }

    private static async Task Save(string root, Receipt receipt, CancellationToken token)
    {
        var id = receipt.Id;
        var file=PathFor(root,id);
        var directory=Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if(directory.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Invalid artwork folder.");
        if(Read(root,id)?.Hash==receipt.Hash)return;
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp,JsonSerializer.SerializeToUtf8Bytes(receipt,Protocol.Json),token);
            token.ThrowIfCancellationRequested();
            if(File.Exists(file))File.Replace(temp,file,file+".previous");
            else File.Move(temp,file);
        }
        finally { File.Delete(temp); }
    }
}

internal sealed partial class MapForm
{
    private string retailDiagnostic="No Retail artwork check yet.";
    private async Task RetailUpdates(bool fetch)
    {
        if(character is null || maps.SelectedItem is not MapDefinition map || !updatePublicPois.Enabled)return;
        var atlas=RetailAtlas.For(character);
        var url=atlas.Artwork(map.Id);
        if(fetch && url!=null){await FetchRetailMaps([map.Id]);return;}
        var key=SqliteKnowledgeStore.ClientKey(character);
        if(key is null)return;
        using var form=new Form { Text="Retail · External updates",ClientSize=new Size(650,410),Padding=new Padding(16) };
        var detail=new TextBox { ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill };
        var actions=new FlowLayoutPanel { Dock=DockStyle.Bottom,Height=88,AutoSize=false };
        var check=new Button { Text="Check revisions",AutoSize=true };
        var collect=new Button { Text="Fetch updates",AutoSize=true,Enabled=false };
        var picture=new Button { Text="Fetch this map",AutoSize=true,Enabled=url!=null };
        var offline=new Button { Text="Fetch missing maps",AutoSize=true };
        var fish=new Button { Text="Fetch catch samples",AutoSize=true };
        var close=new Button { Text="Close",AutoSize=true };
        actions.Controls.AddRange([check,collect,picture,offline,fish,close]);
        form.Controls.AddRange([detail,actions]);
        WowTheme.Apply(form);
        RetailAtlas.Changes? pending=null;
        static bool HasIndexedArtwork(RetailAtlas atlas, MapDefinition map)
        {
            using var image = RetailMapImage.IndexedBackground(atlas, map);
            return image != null;
        }
        void Describe(string message)
        {
            detail.Text=($"Game {key}\nReference build {atlas.Build} · {atlas.WorldZones.Count} zone maps · {atlas.Floors.Count} instance floors\n"
                +$"Local search · {atlas.SearchAreas.Count()} named areas\n"
                +$"Wago Tools · https://wago.tools/db2/UiMap\n{atlas.TravelUrl}\n"
                +$"Fishing · {atlas.Fishing?.Total.ToString()??"no verified"} catches · {RetailAtlas.FishingUrl}\n"
                +$"Everything Quests · Retail 12.1.7 · source build unknown\n{QuestChainUpdates.Publisher(key)}\n{questUpdates.Status(key)}\n"
                +"Public crossings are conditional. Retail walking previews do not verify access.\n\n"
                +map.Name+"\n"+(HasIndexedArtwork(atlas,map) ? "Downloaded Retail map artwork" : url??"No unique unphased artwork. Schematic view available.")+"\n\n"+message).ReplaceLineEndings();
        }
        Describe(retailDiagnostic);
        check.Click+=async (_,_)=>{
            check.Enabled=collect.Enabled=false;
            pending=null;
            var chains=false;
            try
            {
                chains=await questUpdates.CheckAsync(key,publicPoiCancellation.Token);
                if(form.IsDisposed)return;
                using var http=PublicRevisionChecks.CreateClient();
                pending=await atlas.CheckAsync(http,key,publicPoiCancellation.Token,manual:true);
                if(!form.IsDisposed){Describe(retailDiagnostic=pending.Status);collect.Enabled=pending.Available||chains;}
            }
            catch(Exception e) when(e is IOException or HttpRequestException or OperationCanceledException or InvalidDataException)
            { if(!form.IsDisposed){Describe(e.Message);collect.Enabled=chains;} }
            finally { if(!form.IsDisposed)check.Enabled=true; }
        };
        collect.Enabled=questUpdates.Available(key);
        close.Click+=(_,_)=>form.Close();
        var artwork=false;
        var fetchChains=false;
        var allMaps=false;
        offline.Click+=(_,_)=>{allMaps=true;form.AcceptInside();};
        picture.Click+=(_,_)=>{artwork=true;form.AcceptInside();};
        fish.Click+=(_,_)=>{pending=new(null,null,true,"");form.AcceptInside();};
        collect.Click+=(_,_)=>{fetchChains=questUpdates.Available(key);form.AcceptInside();};
        if(await form.ShowInsideAsync(this)!=DialogResult.OK || character is null || SqliteKnowledgeStore.ClientKey(character)!=key)return;
        if(allMaps)await FetchRetailMaps([],prepareMissing:true);
        else if(artwork)await FetchRetailMaps([map.Id]);
        else if(pending?.Available==true||fetchChains)await FetchRetailMaps([],pending,chains:fetchChains);
    }

    private async Task CheckRetailStartup()
    {
        if(startupPublicResources is null || IsDisposed || !updatePublicPois.Enabled || character is null ||
            !startupPublicResources.StartRetail(character))return;
        var key=SqliteKnowledgeStore.ClientKey(character)!;
        RetailAtlas.Changes? updates=null;
        updatePublicPois.Enabled=false;
        var changed=new List<int>();
        var chains=questUpdates.CheckAsync(key,publicPoiCancellation.Token);
        try
        {
            using var http=PublicRevisionChecks.CreateClient();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(publicPoiCancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            updates=await RetailAtlas.For(character).CheckAsync(http,key,timeout.Token);
            retailDiagnostic=updates.Status;
            retailDiagnostic+="\n"+await RetailMapImage.CheckRevisions(http,publicPoiDirectory,changed,
                () => !IsDisposed && character is not null && SqliteKnowledgeStore.ClientKey(character)==key,timeout.Token);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException)
        { retailDiagnostic="Retail revision check incomplete. Cached maps retained."; }
        finally { try { await chains; } catch(OperationCanceledException) { } if(!IsDisposed)updatePublicPois.Enabled=true; }
        if(IsDisposed || character is null || SqliteKnowledgeStore.ClientKey(character)!=key)return;
        if(changed.Count>0 || updates?.Available==true || questUpdates.Available(key))
            await FetchRetailMaps(changed,updates,chains:questUpdates.Available(key));
    }

    private async Task FetchRetailMaps(List<int> ids,RetailAtlas.Changes? updates=null,bool prepareMissing=false,bool chains=false)
    {
        if(character is null || !GameProduct.Retail(character) || !updatePublicPois.Enabled)return;
        var key=SqliteKnowledgeStore.ClientKey(character);
        if(key is null)return;
        bool SameClient()=>!IsDisposed && character is not null && SqliteKnowledgeStore.ClientKey(character)==key;
        updatePublicPois.Enabled=false;
        try
        {
            using var http=PublicRevisionChecks.CreateClient();
            var pending=new List<PublicComponentInfo>();
            void Add(PublicResourceComponent c,string name)=>pending.Add(new(c,name,"","",[],""));
            if(updates?.Build!=null)Add(PublicResourceComponent.MapTables,"Retail maps, encounters and flights");
            if(updates?.Commit!=null)Add(PublicResourceComponent.TerrainTransport,"Retail transport endpoints");
            if(updates?.Fishing==true)Add(PublicResourceComponent.FishingCatalogue,"Retail catch samples");
            if(prepareMissing || ids.Count>0)Add(PublicResourceComponent.WorldArtwork,"Retail world artwork");
            if(pending.Count==0&&!chains)return;
            string? coverage = null;
            using var dialog=new StartupUpdatesForm(pending,async (component,token)=>
            {
                if(component!=PublicResourceComponent.WorldArtwork)
                {
                    var selection=new RetailAtlas.Changes(component==PublicResourceComponent.MapTables?updates?.Build:null,
                        component==PublicResourceComponent.TerrainTransport?updates?.Commit:null,
                        component==PublicResourceComponent.FishingCatalogue,"");
                    try
                    {
                        var atlas=RetailAtlas.For(character);
                        await Task.Run(()=>atlas.RefreshAsync(http,publicPoiDirectory,selection,token),token);
                        if(SameClient()){RefreshAssetCatalogues();RefreshMap();}
                    }
                    catch(Exception error){retailDiagnostic=error.Message;throw;}
                    return;
                }
                if (prepareMissing)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromMinutes(10));
                    var result = await Task.Run(() => RetailMapImage.PrepareMissing(http,publicPoiDirectory,timeout.Token),token);
                    coverage = $"Retail artwork available for {result.Available} of {result.Total} candidate maps.";
                    if (SameClient()) ChangeMap();
                    return;
                }
                foreach(var id in ids)
                {
                    if(!SameClient())return;
                    await RetailMapImage.Fetch(http,publicPoiDirectory,id,token);
                    if(SameClient() && maps.SelectedItem is MapDefinition selected && selected.Id==id)ChangeMap();
                }
            },SameClient,QuestChainUpdates.Name(key),chains ? token=>questUpdates.FetchAsync(key,SameClient,token) : null);
            await dialog.ShowInsideAsync(this,modal:false);
            await dialog.Work;
            retailDiagnostic=dialog.Failed?"Previous valid data retained. "+retailDiagnostic:
                dialog.Skipped?"Update skipped.":coverage ?? "Retail references checked and updated.";
            if(SameClient())publicResourceStatus.Text=retailDiagnostic;
        }
        finally { if(!IsDisposed)updatePublicPois.Enabled=true; }
    }
}
