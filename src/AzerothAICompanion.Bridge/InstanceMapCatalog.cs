using System.Text.Json;
using System.Text.Json.Nodes;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Offline floor diagrams with sourced UiMap identities; never outdoor terrain or completion evidence.</summary>
internal static class InstanceMapCatalog
{
    private static readonly Lazy<List<MapDefinition>> catalog = new(() =>
    {
        using var stream = GameFiles.Open("Maps.instance-catalog.json")
            ?? throw new InvalidDataException("Bundled instance maps are missing.");
        var maps = JsonSerializer.Deserialize<List<MapDefinition>>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled instance maps are invalid.");
        ValidateFloors(maps);
        var counts = maps.GroupBy(m => m.Instance!.Slug).ToDictionary(g => g.Key, g => g.Count());
        return maps.Select(map => counts[map.Instance!.Slug] == 1 ? map with
        {
            Name = map.Instance.Kind + " · " + map.Instance.Name,
            Points = map.Points.Select(pin => pin with { Notes = pin.Notes?.Replace(" · " + map.Instance.FloorName + ".", ".", StringComparison.Ordinal) }).ToList()
        } : map).ToList();
    });
    private sealed record RaidDiagrams(List<MapDefinition> Maps);
    private static readonly Lazy<IReadOnlyList<MapDefinition>> raidDiagrams = new(() =>
    {
        using var stream = GameFiles.Open("Maps.raid-diagrams.json");
        if (stream is null) return [];
        var source = JsonSerializer.Deserialize<RaidDiagrams>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled raid diagrams are invalid.");
        ValidateFloors(source.Maps);
        if (source.Maps.Any(map => map.Instance is not { Kind: "Raid", UiMapId: null } floor ||
            !floor.ClientKey.StartsWith("Forever/", StringComparison.Ordinal)))
            throw new InvalidDataException("Invalid Forever raid diagram identity.");
        return source.Maps;
    });
    private sealed record SharedWing(string NeighborSlug, int OverviewMapId, string OverviewArtSha256)
    {
        internal bool IsOverview(MapDefinition map) => map.Id == OverviewMapId && map.ArtSha256 == OverviewArtSha256;
    }

    private sealed record NativeFloors(List<MapDefinition> Maps, List<PublicPoiSource> Sources,
        bool Partial = true, Dictionary<int, string[]>? Rooms = null, SharedWing? SharedWing = null);
    private static readonly Lazy<NativeFloors[]> nativeFloors = new(() =>
        [ReadNativeFloors("Maps.native-instance-floors.json"), ReadNativeFloors("Maps.native-raid-floors.json"),
         ReadNativeFloors("Maps.native-spire-floors.json")]);

    private static NativeFloors ReadNativeFloors(string name)
    {
        using var stream = GameFiles.Open(name);
        if (stream is null) return new([], []);
        var source = JsonSerializer.Deserialize<NativeFloors>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled native instance floors are invalid.");
        ValidateFloors(source.Maps);
        if (source.Maps.Any(map => map.Instance is not
            { Kind: "Dungeon" or "Raid", Floor: > 1, UiMapId: null, SourceBuild: { Length: > 0 } } floor ||
            !floor.ClientKey.StartsWith("Forever/", StringComparison.Ordinal) || map.Points.Count != 0))
            throw new InvalidDataException("Invalid Forever minimap floor identity.");
        return source;
    }

    private static NativeFloors? NativeFloor(MapDefinition? map) =>
        map?.Instance is not null && GameFiles.Forever ? nativeFloors.Value.FirstOrDefault(source =>
            source.Maps.Any(item => item.Id == map.Id && item.ArtSha256 == map.ArtSha256 && item.Instance == map.Instance)) : null;

    internal static IReadOnlyList<PublicPoiSource>? NativeFloorSources(MapDefinition? map) =>
        NativeFloor(map)?.Sources;

    internal static string? NativeFloorNotice(MapDefinition? map) => NativeFloor(map) is { } source
        ? $"{(source.Partial ? "Partial minimap imagery" : "Minimap imagery")} · {map!.Instance!.SourceBuild}" : null;

    internal static bool IsBundledOverview(MapDefinition map) =>
        GameFiles.Forever && nativeFloors.Value.Any(source => source.SharedWing?.IsOverview(map) == true);

    private static void ValidateFloors(List<MapDefinition> maps)
    {
        if (maps.Select(m => m.Id).Distinct().Count() != maps.Count || maps.Any(m => m.Id < 1_000_000_000
            || m.Instance is not { GameMapId: > 0, Floor: > 0 } || m.Points.Any(p => !p.Valid || p.MapId != m.Id || p.Category != "Boss")))
            throw new InvalidDataException("Invalid instance floor identities or boss positions.");
    }

    private static IReadOnlyList<MapDefinition> IncludeBundledDiagrams(List<MapDefinition> maps)
    {
        var worlds = maps.Select(map => map.Instance!.GameMapId).ToHashSet();
        var displayIds = maps.Select(map => map.Id).ToHashSet();
        List<MapDefinition> result = [.. maps, .. raidDiagrams.Value.GroupBy(map => map.Instance!.GameMapId)
            .Where(raid => !worlds.Contains(raid.Key) && raid.All(map => !displayIds.Contains(map.Id)))
            .SelectMany(raid => raid)];
        foreach (var source in nativeFloors.Value)
        {
            foreach (var map in source.Maps)
            {
                var floor = map.Instance!;
                var siblings = result.Where(item => item.Instance!.GameMapId == floor.GameMapId).ToArray();
                if (siblings.Length == 0 || siblings.Any(item => item.Instance!.Kind != floor.Kind ||
                    item.Instance.ParentMapId != floor.ParentMapId ||
                    item.Instance.Slug != floor.Slug && item.Instance.Slug != source.SharedWing?.NeighborSlug ||
                    item.Instance.Slug == floor.Slug && (item.Instance.Floor == floor.Floor ||
                        RoomKey(item.Instance.FloorName) == RoomKey(floor.FloorName))) ||
                    result.Any(item => item.Id == map.Id)) continue;
                result.Add(map);
            }
            if (source.SharedWing is not { } wing) continue;
            var index = result.FindIndex(wing.IsOverview);
            if (index >= 0)
            {
                var overview = result[index];
                result[index] = overview with { Name = overview.Instance!.Kind + " · " + overview.Instance.Name + " — Overview",
                    Instance = overview.Instance with { FloorName = "Overview" } };
            }
        }
        return result;
    }

    private static readonly Lazy<IReadOnlyList<MapDefinition>> bundled = new(() => IncludeBundledDiagrams(catalog.Value));
    private static readonly ConditionalWeakTable<ReferenceAssetSet, IReadOnlyList<MapDefinition>> mapped = new();
    internal static IReadOnlyList<MapDefinition> Maps => !GameFiles.Forever ? [] : PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas) is { } set
        ? mapped.GetValue(set, value => IncludeBundledDiagrams(RestoreUiMapIdentities(value))) : bundled.Value;

    // Older validated generations already retain this information in their original public snapshot.
    // Derive presentation metadata once without fetching, rewriting the generation or renewing evidence.
    private static List<MapDefinition> RestoreUiMapIdentities(ReferenceAssetSet set)
    {
        var maps = set.Manifest.Maps;
        if (maps.All(map => map.Instance?.UiMapId is not null)) return maps;
        var source = set.Manifest.Sources.FirstOrDefault(source => source.Url == "https://foreverwowmap.com/data/instances.js");
        if (source is null) return maps;
        try
        {
            using var archive = ZipFile.OpenRead(Path.Combine(set.Directory, "sources.zip"));
            var entry = archive.GetEntry(source.Sha256 + ".bin");
            if (entry is null || entry.Length > 8 * 1024 * 1024) return maps;
            using var input = entry.Open(); using var buffer = new MemoryStream();
            var block = new byte[32768]; int read;
            while ((read = input.Read(block)) > 0)
            { if (buffer.Length + read > 8 * 1024 * 1024) return maps; buffer.Write(block, 0, read); }
            var bytes = buffer.ToArray(); if (PublicMapUpdates.Hash(bytes) != source.Sha256) return maps;
            var literal = System.Text.Encoding.UTF8.GetString(bytes).Trim();
            const string prefix = "window.ATLAS_INSTANCES = ";
            if (!literal.StartsWith(prefix, StringComparison.Ordinal)) return maps;
            using var document = JsonDocument.Parse(literal[prefix.Length..].TrimEnd(';'));
            var instances = document.RootElement.GetProperty("instances");
            if (instances.GetArrayLength() > 100) return maps;
            return maps.Select(map =>
            {
                var matches = new List<int>();
                foreach (var instance in instances.EnumerateArray())
                {
                    // Require the exact artwork and source page, not a similar name or floor number.
                    if (instance.GetProperty("kind").GetString() is not ("raid" or "dungeon")
                        || instance.GetProperty("mapID").GetInt32() != map.Instance!.GameMapId
                        || map.SourceUrl != "https://foreverwowmap.com/#d=" + instance.GetProperty("id").GetString()
                        || map.ImageSource != "https://foreverwowmap.com/" + instance.GetProperty("image").GetString()) continue;
                    var floors = instance.GetProperty("floors"); if (floors.GetArrayLength() > 32) continue;
                    foreach (var floor in floors.EnumerateArray())
                        if (floor.GetProperty("name").GetString() == map.Instance.FloorName
                            && floor.GetProperty("uiMapID").GetInt32() is > 0 and < 1_000_000_000 and var id) matches.Add(id);
                }
                return map.Instance!.UiMapId is null && matches.Count == 1
                    ? map with { Instance = map.Instance with { UiMapId = matches[0] } } : map;
            }).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException) { return maps; }
    }
    internal static IEnumerable<MapDefinition> Floors(MapDefinition map) => (GameProduct.RetailKey(map.Instance?.ClientKey) ? RetailAtlas.For(null).Floors : Maps).Where(m => m.Instance?.Slug == map.Instance?.Slug)
        .OrderBy(m => m.Instance!.Name).ThenBy(m => m.Instance!.Floor);
    internal static IEnumerable<MapLink> Links(CharacterState? state) => Maps
        .Where(m => PublicReferenceVersions.CanUse(state,m.Instance!.ClientKey))
        .Select(m => new MapLink(m.Id, ParentMapId(m), m.Name, null, m.Instance!.Kind));
    internal static int? ParentMapId(MapDefinition map)
    {
        var first = Floors(map).First();
        return first.Id != map.Id ? first.Id : map.Instance!.ParentMapId;
    }

    internal static MapDefinition? PlayerMap(CharacterState? state, MapDefinition? selected, PlayerMapSnapshot? location = null) =>
        PlayerMap(state, selected, location, out _);

    internal static MapDefinition? PlayerMap(CharacterState? state, MapDefinition? selected, PlayerMapSnapshot? location,
        out AreaObservation? estimatedFrom)
    {
        estimatedFrom = null;
        var snapshot = location ?? PlayerMapSnapshot.From(state);
        var section = state?.Sections.GetValueOrDefault("progression");
        var current = section?.Status is "available" or "partial" ? section.Data?["currentInstance"] as JsonObject : null;
        var mapAt = snapshot.MapObservedAt ?? snapshot.ObservedAt;
        var identities = new List<(int? Id, long At)> { (snapshot.MapId, mapAt) };
        if (snapshot.MinimapMapId is not null && snapshot.MinimapObservedAt >= mapAt)
            identities.Insert(0, (snapshot.MinimapMapId, snapshot.MinimapObservedAt.Value));
        var retail = GameProduct.Retail(state);
        var atlas = retail ? RetailAtlas.For(state) : null;
        if (atlas is not null && (string.IsNullOrEmpty(atlas.SourceClient)
            || atlas.SourceClient != SqliteKnowledgeStore.ClientKey(state!))) return null;
        var catalogue = atlas?.Floors ?? Maps;
        foreach (var identity in identities.OrderByDescending(value => value.At))
        {
            var observed = catalogue.Where(map => identity.Id is not null && map.Instance!.UiMapId == identity.Id
                && (retail || PublicReferenceVersions.CanUse(state, map.Instance.ClientKey))).ToList();
            var newerInstance = current is not null && section!.ObservedAt >= identity.At;
            if (observed.Count == 1 && (!newerInstance || current!["kind"]?.ToString() is "party" or "raid"
                && current["instanceId"]?.ToString() == observed[0].Instance!.GameMapId.ToString(System.Globalization.CultureInfo.InvariantCulture))) return observed[0];
        }
        if (section is not { Status: "available" or "partial" }
            || section.Data?["currentInstance"] is not JsonObject instance
            || instance["kind"]?.ToString() is not ("party" or "raid")
            || instance["instanceId"] is not JsonValue id || !id.TryGetValue<int>(out var gameMap)) return null;
        // A newer location outside an instance invalidates retained progression metadata. A missing
        // dungeon coordinate by itself does not invalidate its supported GetInstanceInfo identity.
        if ((snapshot.MapObservedAt ?? snapshot.ObservedAt) > section.ObservedAt)
        {
            if ((atlas?.World ?? MapCatalog.WorldMaps).Any(m => m.Id == snapshot.MapId && m.Id != 947)) return null;
        }
        var floors = catalogue.Where(m => m.Instance!.GameMapId == gameMap
            && (retail || PublicReferenceVersions.CanUse(state,m.Instance.ClientKey))).ToList();
        // A game map identifies a Retail floor only when the assignment is unique.
        if (retail)
            return floors.Count == 1 && floors[0].Instance!.Kind == (instance["kind"]!.ToString() == "raid" ? "Raid" : "Dungeon")
                && !identities.Any(i => i.At >= section.ObservedAt && i.Id is not (null or 947))
                ? floors[0] : null;
        // A later generic world-map refresh carries no room information. PlayerArea orders
        // the actual zone observations, including empty and unrelated replacements.
        if (floors.Count > 1 && PlayerArea(state, floors[0]) is { } area
            && MatchRoom(floors, area.Name, selected) is { } likely)
        {
            estimatedFrom = area;
            return likely;
        }
        return floors.FirstOrDefault(m => m.Id == selected?.Id) ?? floors.OrderBy(m => m.Instance!.SourceBuild is null ? 0 : 1)
            .ThenBy(m => m.Instance!.Floor).FirstOrDefault();
    }

    // Diagram labels are scoped to the reviewed artwork. Updated diagrams still supply their own floor titles.
    private sealed record Diagram(int GameMapId, string Floor, string ArtSha256, string? FallbackSha256,
        string[] Rooms, Dictionary<string, int[]>? Outlines);
    private static readonly Lazy<Dictionary<string, Diagram>> diagrams = new(() =>
    {
        using var stream = GameFiles.Open("Maps.instance-rooms.json")
            ?? throw new InvalidDataException("Missing instance room labels.");
        var index = new Dictionary<string, Diagram>(StringComparer.OrdinalIgnoreCase);
        foreach (var diagram in JsonSerializer.Deserialize<Diagram[]>(stream, Protocol.Json)!)
        {
            index.Add(diagram.ArtSha256, diagram);
            if (diagram.FallbackSha256 is { } hash) index.Add(hash, diagram);
        }
        return index;
    });

    private static string RoomKey(string name)
    {
        var value = name.Trim().Replace('’', '\'');
        if (value.StartsWith("The ", StringComparison.OrdinalIgnoreCase)) value = value[4..];
        return string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    }

    private static int Rank(MapDefinition map, string key)
    {
        var floor = map.Instance!;
        if (RoomKey(floor.FloorName) == key) return 2;
        if (NativeFloor(map)?.Rooms?.GetValueOrDefault(map.Id)?.Any(label => RoomKey(label) == key) == true) return 1;
        if (!GameFiles.Forever || !diagrams.Value.TryGetValue(map.ArtSha256, out var diagram) || diagram.GameMapId != floor.GameMapId) return 0;
        if (RoomKey(diagram.Floor) == key) return 2;
        return diagram.Rooms.Any(label => RoomKey(label) == key) ? 1 : 0;
    }

    private static MapDefinition? MatchRoom(List<MapDefinition> floors, string room, MapDefinition? selected)
    {
        var key = RoomKey(room);
        if (key.Length == 0) return null;
        var matches = floors.Select(map => (Map: map, Score: Rank(map, key))).Where(item => item.Score > 0).ToArray();
        if (matches.Select(item => item.Map.Instance!.Slug).Distinct().Take(2).Count() > 1) return null;
        return matches
            .OrderByDescending(item => item.Score).ThenByDescending(item => item.Map.Id == selected?.Id)
            .ThenBy(item => item.Map.Instance!.Floor).ThenBy(item => item.Map.Id)
            .Select(item => item.Map).FirstOrDefault();
    }

    // Diagram-only geometry in a 420 x 280 reference frame. Never supply it to player tracking.
    internal static int[]? RoomOutline(MapDefinition map, AreaObservation? area, PlayerMapSnapshot snapshot, long now)
    {
        if (area is null || area.ObservedAt <= 0 || area.ObservedAt > now || now - area.ObservedAt > 180
            || map.Instance is not { } floor || !GameFiles.Forever || !diagrams.Value.TryGetValue(map.ArtSha256, out var diagram)
            || floor.GameMapId != diagram.GameMapId || diagram.Outlines is null) return null;
        var key = RoomKey(area.Name);
        var label = diagram.Rooms.FirstOrDefault(name => RoomKey(name) == key);
        if (label is null || !diagram.Outlines.TryGetValue(label, out var outline)) return null;

        // A selected diagram or floor title winning a tie is insufficient evidence for a room.
        var mapAt = snapshot.MapObservedAt ?? snapshot.ObservedAt;
        var observedFloor = false;
        foreach (var (id, at) in new[] { (snapshot.MapId, mapAt), (snapshot.MinimapMapId, snapshot.MinimapObservedAt ?? 0) })
        {
            if (id is null || at < mapAt || at < area.ObservedAt) continue;
            var matches = Maps.Where(m => m.Instance!.UiMapId == id).Take(2).ToArray();
            if (matches.Length != 1) continue;
            if (matches[0].Id != map.Id || at > area.ObservedAt) return null;
            observedFloor = true;
        }
        if (!observedFloor && Maps.Any(other => other.Id != map.Id
            && other.Instance!.GameMapId == floor.GameMapId && Rank(other, key) > 0)) return null;
        return outline;
    }

    internal static MapPoint? VisiblePosition(PlayerMapSnapshot snapshot, MapDefinition map) =>
        map.Instance?.UiMapId is { } id && snapshot.MapId == id && (GameProduct.RetailKey(map.Instance.ClientKey) || Maps.Count(map => map.Instance?.UiMapId == id) == 1)
            ? snapshot.Position : null;

    internal sealed record AreaObservation(string Name, long ObservedAt);
    internal static AreaObservation? PlayerArea(CharacterState? state, MapDefinition? playerMap)
    {
        if (state is null || playerMap?.Instance is not { } target) return null;
        // A newer unavailable observation also clears the previous room.
        var observation = new[] { state.Sections.GetValueOrDefault("zone"), state.Telemetry }
            .OrderByDescending(section => section?.ObservedAt).FirstOrDefault();
        if (observation is not { Status: "available" or "partial" }
            || observation.Data?["subzone"] is not JsonValue value || !value.TryGetValue<string>(out var area)
            || string.IsNullOrWhiteSpace(area) || area.Length > 300) return null;
        var progression = state.Sections.GetValueOrDefault("progression");
        var current = progression?.Status is "available" or "partial" ? progression.Data?["currentInstance"] as JsonObject : null;
        var physical = current?["kind"]?.ToString() is "party" or "raid"
            && current["instanceId"]?.ToString() == target.GameMapId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (current is not null && progression!.ObservedAt >= observation.ObservedAt && !physical) return null;
        bool MatchesMap(string field) => int.TryParse(observation.Data[field]?.ToString(), out var id)
            && Maps.Count(map => map.Instance!.UiMapId == id) == 1
            && Maps.Any(map => map.Instance!.UiMapId == id && map.Instance.GameMapId == target.GameMapId);
        var zone = observation.Data["zone"]?.ToString();
        var sameZone = physical && (string.IsNullOrWhiteSpace(zone)
            ? progression!.ObservedAt == observation.ObservedAt
            : target.Name.Equals(zone, StringComparison.OrdinalIgnoreCase)
                || current?["name"] is JsonValue name && name.TryGetValue<string>(out var instanceName)
                    && instanceName.Equals(zone, StringComparison.OrdinalIgnoreCase)
                || Maps.Any(map => map.Instance!.GameMapId == target.GameMapId &&
                    map.Instance.Name.Equals(zone, StringComparison.OrdinalIgnoreCase)));
        if (!sameZone && !MatchesMap("minimapMapId") && !MatchesMap("mapId")) return null;
        // A room guides presentation only. It never supplies coordinates or proves progress.
        return new(string.Join(" ", area.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), observation.ObservedAt);
    }

    internal static string FloorKey(MapDefinition map) => "floor:" + map.ArtSha256[..Math.Min(16, map.ArtSha256.Length)];
    internal static string BossKey(MapDefinition map, MapPoi boss) => FloorKey(map) + ":" + boss.Id;
    internal sealed record QuestRoom(string Name, string RoomKey, double X, double Y);

    internal static IEnumerable<QuestRoom> QuestRooms(MapDefinition map)
    {
        if (!GameFiles.Forever || !diagrams.Value.TryGetValue(map.ArtSha256, out var diagram)
            || diagram.GameMapId != map.Instance?.GameMapId || diagram.Outlines is null) yield break;
        foreach (var (name, outline) in diagram.Outlines)
        {
            var xs = outline.Where((_, i) => i % 2 == 0).ToArray();
            var ys = outline.Where((_, i) => i % 2 == 1).ToArray();
            yield return new(name, FloorKey(map) + ":room:" + RoomKey(name),
                (xs.Min() + xs.Max()) / 840d, (ys.Min() + ys.Max()) / 560d);
        }
    }

    internal static IEnumerable<MapPoi> QuestPoints(CharacterState? state, MapDefinition map, long now)
    {
        if (state is null || map.Instance is not { } floor) yield break;
        if (GameProduct.Retail(state))
        {
            if (!GameProduct.RetailKey(SqliteKnowledgeStore.ClientKey(state))) yield break;
            var current = RetailAtlas.For(state).Floors.FirstOrDefault(m => m.Id == map.Id);
            if (current is null || current.Instance != floor || current.ArtSha256 != map.ArtSha256) yield break;
            map = current;
        }
        else if (!PublicReferenceVersions.CanUse(state, floor.ClientKey)) yield break;
        foreach (var pin in ResearchMapPins.FloorObjectives(state, map.Id, now))
        {
            if (pin.ItineraryKey == FloorKey(map))
            {
                if (pin.Geometry == "Point" || pin.ShapePoints?.Count >= 3 || pin.Radius > 0) yield return pin;
            }
            else if (pin.Geometry == "Point" && pin.ObjectiveKind == "Combat" && pin.QuestPhase == "Objective"
                && map.Points.Find(boss => BossKey(map, boss) == pin.ItineraryKey) is { } boss)
                yield return pin with { X = boss.X, Y = boss.Y };
            else if (!GameProduct.Retail(state) && pin.Geometry == "Area" && QuestRooms(map).FirstOrDefault(r => r.RoomKey == pin.ItineraryKey) is { } room)
            {
                var outline = diagrams.Value[map.ArtSha256].Outlines![room.Name];
                var shape = new List<MapPoint>();
                for (var i = 0; i < outline.Length; i += 2) shape.Add(new(outline[i] / 420d, outline[i + 1] / 280d));
                yield return pin with { X = room.X, Y = room.Y, ShapePoints = shape, Radius = null };
            }
        }
    }

    internal static IEnumerable<MapPoi> ChatPoints(CharacterState? state, MapDefinition map, long now) => state is null ? []
        : ChatMapAnnotations.Read(state, now).Select(entry => entry.Location)
            .Where(pin => pin.MapId == map.Id && pin.Geometry != "Path");
}
