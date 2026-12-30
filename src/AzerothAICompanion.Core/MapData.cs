using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record MapPoint(double X, double Y)
{
    public bool Valid => double.IsFinite(X) && double.IsFinite(Y) && X is >= 0 and <= 1 && Y is >= 0 and <= 1;
}

public sealed record MapPoi(string Id, int MapId, string Name, string Category, double X, double Y,
    string Source, string? SourceUrl = null, string? Notes = null, bool Personal = false,
    int? RequiredSkillId = null, string? Faction = null, string? ClassToken = null, int? MinimumLevel = null, int? MaximumLevel = null,
    int? GatheringRequiredSkill = null, int? GatheringNoSkillUpAt = null, string? CharacterId = null, int? QuestId = null,
    string Geometry = "Point", List<MapPoint>? ShapePoints = null, double? Radius = null,
    int? QuestLevel = null, bool? GroupQuest = null, bool QuestStart = false, string QuestPhase = "Objective",
    string ObjectiveKind = "Unknown", bool NextStep = false, bool? FlightUndiscovered = null, bool RouteDestination = false,
    string? NavigationStopKey = null, List<string>? NavigationStopKeys = null)
{
    public int? JournalInstanceId { get; init; }
    public string? AreaKind {get;init;}
    public long? AreaExpiresAt {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    internal long? MarkerExpiry => AreaExpiresAt ?? WorldQuestExpiresAt;
    public long? WorldQuestExpiresAt {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceMapName { get; init; }
    public string? ItineraryKey {get;init;}
    // Keep source categories intact for filtering and routing.
    [System.Text.Json.Serialization.JsonIgnore] internal bool PortalDeparture { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal bool ShipDeparture { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal string? BoatDestination => Category == "Landmark" && Name.StartsWith("Boat to ", StringComparison.OrdinalIgnoreCase)
        && Name.Length > 8 ? Name[8..].Trim() : null;
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayCategory => ShipDeparture || BoatDestination != null ? "Boat" : Category == "Landmark" && (PortalDeparture
        || Name.Equals("Portal", StringComparison.OrdinalIgnoreCase)
        || Name.StartsWith("Portal to ", StringComparison.OrdinalIgnoreCase)
        || Name.EndsWith(" Portal", StringComparison.OrdinalIgnoreCase)) ? "Portal" : Category;
    [System.Text.Json.Serialization.JsonIgnore] internal bool LaterVisit {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public string? RouteEdgeId {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool ReviewedPublicReference {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal bool LearnedRetailFlight { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal AdviceLocationAvailability? AdviceAvailability { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] internal int? AdviceSourceMapId { get; init; }
    // Imported node families can combine variants with different upper limits.
    [System.Text.Json.Serialization.JsonIgnore] internal int? FirstTrivialRank { get; init; }
    public bool Valid => MapId > 0 && !string.IsNullOrWhiteSpace(Name) && Name.Length <= 300
        && QuestPhase is "Objective" or "TurnIn" or "Pickup"
        && ObjectiveKind is "Unknown" or "Combat"
        && !string.IsNullOrWhiteSpace(Category) && Category.Length <= 80 && new MapPoint(X, Y).Valid
        && (Radius is null || double.IsFinite(Radius.Value) && Radius is >= 0 and <= .5)
        && (ShapePoints is null || ShapePoints.Count <= 128 && ShapePoints.All(p => p is not null && p.Valid))
        && (Geometry == "Point" || Geometry == "Area" && (ShapePoints is null || ShapePoints.Count is 0 or >= 3)
            || Geometry == "Path" && ShapePoints?.Count >= 2);
    public override string ToString() => Name;
}

public sealed record MapDefinition(int Id, string Name, string ImageSource, string SourceUrl,
    string ArtSha256, List<MapPoi> Points, InstanceFloorReference? Instance = null)
{
    public override string ToString() => Name;
}

/// <summary>Private atlas identity. The display map ID and diagram coordinates are never game UiMap coordinates.</summary>
public sealed record InstanceFloorReference(string Slug, string Name, string Kind, int GameMapId,
    int ParentMapId, int Floor, string FloorName, string ClientKey, string? SourceBuild = null,
    List<string>? UnplacedBosses = null, int? UiMapId = null);

public sealed record PlayerMapSnapshot(int? MapId, string? Zone, MapPoint? Position, double? Facing,
    long ObservedAt, List<MapPoi> Points, string LayerStatus, long? MapObservedAt = null,
    int? MinimapMapId = null, long? MinimapObservedAt = null)
{
    // Local routing may receive a height with the same position observation. A public
    // landmark at these coordinates never establishes which floor the player occupies.
    internal double? WorldHeight {get;init;}
    internal int? HeightWorld {get;init;}
    internal double? HeightOn(TerrainPoint point)=> (HeightWorld==null || HeightWorld==point.Map)
        && WorldHeight is {} z && double.IsFinite(z) && Math.Abs(z)<=100000 ? z : null;
    internal long? PointsObservedAt {get;init;}
    // Same-map metadata has its own timestamp; it is not a newer coordinate observation.
    public bool CanUseVisual(VisualLocationPacket packet) => packet.Valid && packet.ObservedAt >=
        (MapId==packet.MapId ? Position is null?0:ObservedAt : MapObservedAt??ObservedAt);

    public static PlayerMapSnapshot From(CharacterState? state) => From(state,DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    internal static PlayerMapSnapshot From(CharacterState? state,long now)
    {
        var section = state?.Telemetry;
        var data = section?.Status is "available" or "partial" ? section.Data : null;
        int? MapId(JsonNode? value) => Number(value) is { } rawId && rawId > 0 && rawId <= int.MaxValue
            && rawId == Math.Truncate(rawId) ? (int?)rawId : null;
        var coordinateMap = MapId(data?["mapId"]);
        var id = coordinateMap;
        var mapAt = section?.ObservedAt ?? 0;
        var minimapId = MapId(data?["minimapMapId"]);
        if (minimapId is >= 1_000_000_000) minimapId = null;
        var minimapAt = data is not null ? section?.ObservedAt : null;
        var minimapZone = state?.Sections.GetValueOrDefault("zone");
        if (minimapZone is { Status: "available" or "partial" }
            && (minimapAt is null || minimapZone.ObservedAt >= minimapAt))
        {
            minimapId = MapId(minimapZone.Data?["minimapMapId"]);
            if (minimapId is >= 1_000_000_000) minimapId = null;
            minimapAt = minimapZone.ObservedAt;
        }
        var zone = Text(data?["zone"]);
        // Paged context can observe a new zone long after the last SavedVariables coordinate export.
        // Use the newest supported map identity without reinterpreting coordinates from another map.
        foreach (var observation in new[] { state?.Sections.GetValueOrDefault("zone"), state?.MapObservation })
        {
            if (observation is not { Status: "available" or "partial" }
                || MapId(observation.Data?["mapId"]) is not { } observedMap
                || id is not null && observation.ObservedAt <= mapAt) continue;
            zone = Text(observation.Data?["zone"]) ?? (id == observedMap ? zone : null);
            id = observedMap; mapAt = observation.ObservedAt;
        }
        // A transition can report a zone name without a usable map. Do not keep
        // plotting the previous zone or infer a destination from the travel plan.
        if (minimapZone is { Status: "available" or "partial" } && minimapZone.ObservedAt > mapAt
            && minimapZone.Data?["mapId"] is null && Text(minimapZone.Data?["zone"]) is { } name
            && !string.IsNullOrWhiteSpace(name) && !name.Equals(zone, StringComparison.OrdinalIgnoreCase))
        {
            id = null;
            zone = name;
            mapAt = minimapZone.ObservedAt;
        }
        var x = Number(data?["x"]); var y = Number(data?["y"]);
        MapPoint? position = id is not null && id == coordinateMap && x is not null && y is not null ? new(x.Value, y.Value) : null;
        if (position?.Valid != true) position = null;
        var facing = id == coordinateMap ? Number(data?["facing"]) : null;
        if (facing is not null) facing = (facing.Value % (Math.PI * 2) + Math.PI * 2) % (Math.PI * 2);
        var points = new List<MapPoi>();
        var map = state?.MapObservation;
        if (map?.Status is "available" or "partial" && Number(map.Data?["mapId"]) == id
            && map.Data?["points"] is JsonArray rows)
        {
            foreach (var row in rows.Take(5000))
            {
                try
                {
                    var point = row?.Deserialize<MapPoi>(Protocol.Json);
                    if (point!=null && (point.AreaKind!=null || point.AreaExpiresAt!=null))
                    {
                        if (!GameProduct.Retail(state) || SqliteKnowledgeStore.ClientKey(state!)!=RetailAtlas.Client
                            || point.AreaKind is not ("Event" or "Delve" or "Dragonriding race" or "Quest hub" or "Landmark")
                            || point.AreaKind=="Event" && point.AreaExpiresAt==null
                            || point.AreaExpiresAt is {} until && (until<=now || until<=map.ObservedAt)
                            || point.Id?.StartsWith("area:",StringComparison.Ordinal)!=true
                            || !int.TryParse(point.Id.AsSpan(5),out var areaId) || areaId<=0
                            || point.JournalInstanceId!=null || point.WorldQuestExpiresAt!=null || point.Category!="Landmark"
                            || point.Geometry!="Point" || point.QuestId!=null || point.NextStep || point.RouteDestination) continue;
                    }
                    if (point?.JournalInstanceId is {} journalId)
                    {
                        if (!GameProduct.Retail(state) || RetailAtlas.For(state).SourceClient!=SqliteKnowledgeStore.ClientKey(state!)
                            || RetailAtlas.For(state).Entrance(journalId) is not {} entrance
                            || point.Id?.StartsWith("retail:area:",StringComparison.Ordinal)!=true
                            || !int.TryParse(point.Id.AsSpan("retail:area:".Length),out var poiId) || poiId<=0
                            || point.Geometry!="Point" || point.QuestId!=null || point.NextStep || point.RouteDestination) continue;
                        point=point with { Category=entrance.Kind };
                    }
                    if (point?.Valid == true && point.MapId == id && !point.Personal)
                        points.Add(point with { Source = "Exported game map · " + point.Source, SourceUrl = null });
                }
                catch (JsonException) { /* A malformed pin cannot break the map view. */ }
            }
        }
        if (points.Any(p=>p.JournalInstanceId!=null))
        {
            var entrances=points.Where(p=>p.JournalInstanceId!=null).Select(p=>p.Id["retail:".Length..]).ToHashSet();
            points.RemoveAll(p=>p.AreaKind!=null && entrances.Contains(p.Id));
        }
        if (points.Any(p=>p.WorldQuestExpiresAt!=null || p.Id?.StartsWith("worldquest:")==true))
        {
            var quests=points.Where(p=>p.Category=="Quest" && p.QuestId>0).Select(p=>p.QuestId!.Value).ToHashSet();
            var retail=GameProduct.Retail(state) && SqliteKnowledgeStore.ClientKey(state!)==RetailAtlas.Client;
            points.RemoveAll(p=>{
                if (p.Id?.StartsWith("worldquest:",StringComparison.Ordinal)!=true) return p.WorldQuestExpiresAt!=null;
                return !retail || p.WorldQuestExpiresAt is not {} expiry || expiry<=now || expiry<=map!.ObservedAt
                    || p.Category!="Landmark" || p.QuestId!=null || p.NextStep || p.RouteDestination || p.Geometry!="Point"
                    || !int.TryParse(p.Id.AsSpan(11),out var quest) || quest<=0 || !quests.Add(quest);
            });
        }
        var savedZone = state?.Sections.GetValueOrDefault("zone");
        var world=Number(data?["heightWorld"]);
        int? heightWorld=position!=null && world is >=0 and <1_000_000_000 && world==Math.Truncate(world.Value)
            ? (int)world.Value : null;
        return new(id, zone ?? (id is null || MapId(savedZone?.Data?["mapId"]) == id ? Text(savedZone?.Data?["zone"]) : null),
            position, facing, id == coordinateMap ? section?.ObservedAt ?? 0 : mapAt, points,
            map is null ? "No game POI export yet" : map.Status == "available" ? "Game POI layers exported" : "Game POI layers partial/unavailable", mapAt,
            minimapId, minimapAt) { PointsObservedAt=points.Count>0 ? map?.ObservedAt : null,
                HeightWorld=heightWorld,WorldHeight=heightWorld!=null && Number(data?["worldHeight"]) is {} z
                    && Math.Abs(z)<=100000 ? z : null };
    }

    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<double>(out var number)) return double.IsFinite(number) ? number : null;
        if (value.TryGetValue<long>(out var wide)) return wide;
        return value.TryGetValue<int>(out var integer) ? integer : null;
    }
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    // WoW facing is radians counterclockwise from north; screen Y increases downwards.
    public static MapPoint Direction(double radians) => new(-Math.Sin(radians), -Math.Cos(radians));
}

/// <summary>Aspect-preserving local map projection. No inference or network operations.</summary>
public sealed class MapViewport
{
    public double Aspect { get; internal set; } = 1.5;
    internal bool ContainArtwork { get; set; }
    internal MapBounds? ArtworkMapFrame { get; set; }
    public double Zoom { get; private set; } = 1;
    private double centerX = .5, centerY = .5;
    public (double X, double Y, double Width, double Height) Rectangle(double width, double height)
    {
        var aspect = Aspect;
        var fittedWidth = ContainArtwork ? Math.Min(width, height * aspect) : Math.Max(width, height * aspect);
        var w = Math.Max(1, fittedWidth) * Zoom;
        var h = w / aspect;
        return (Offset(width, w, width / 2 - centerX * w),
            Offset(height, h, height / 2 - centerY * h), w, h);
    }

    private static double Offset(double viewport, double artwork, double desired) =>
        artwork < viewport ? (viewport - artwork) / 2 : Math.Clamp(desired, viewport - artwork, 0);

    internal (double X, double Y, double Width, double Height) MapRectangle(double width, double height)
    {
        var r = Rectangle(width, height);
        return ArtworkMapFrame is { } bounds
            ? (r.X + bounds.Left * r.Width, r.Y + bounds.Top * r.Height, r.Width * bounds.Width, r.Height * bounds.Height)
            : r;
    }

    public MapPoint Project(MapPoint point, double width, double height)
    {
        var r = MapRectangle(width, height);
        return new(r.X + point.X * r.Width, r.Y + point.Y * r.Height);
    }
    public MapPoint? Unproject(double x, double y, double width, double height)
        => Unproject(x, y, MapRectangle(width, height));

    private static MapPoint? Unproject(double x, double y, (double X, double Y, double Width, double Height) r)
    {
        var p = new MapPoint((x - r.X) / r.Width, (y - r.Y) / r.Height);
        return p.Valid ? p : null;
    }
    public void ZoomAt(double factor, double x, double y, double width, double height)
    {
        var before = Unproject(x, y, Rectangle(width, height));
        Zoom = Math.Clamp(Zoom * factor, 1, 8);
        if (before is null) return;
        var r = Rectangle(width, height);
        centerX = before.X - (x - width / 2) / r.Width;
        centerY = before.Y - (y - height / 2) / r.Height;
    }
    public void Pan(double dx, double dy, double width, double height)
    {
        var r = Rectangle(width, height);
        // Start from the displayed offset so reversing a drag at an edge responds immediately.
        centerX = (width / 2 - Offset(width, r.Width, r.X + dx)) / r.Width;
        centerY = (height / 2 - Offset(height, r.Height, r.Y + dy)) / r.Height;
    }
    public bool KeepPlayerVisible(MapPoint point, double width, double height)
    {
        if (!point.Valid || width <= 0 || height <= 0) return false;
        var before = Rectangle(width, height);
        var pixel = Project(point, width, height);
        var insetX = width * .10;
        var insetY = height * .10;
        var dx = Math.Clamp(pixel.X, insetX, width - insetX) - pixel.X;
        var dy = Math.Clamp(pixel.Y, insetY, height - insetY) - pixel.Y;
        if (dx == 0 && dy == 0) return false;
        Pan(dx, dy, width, height);
        var after = Rectangle(width, height);
        return Math.Abs(after.X - before.X) > .0001 || Math.Abs(after.Y - before.Y) > .0001;
    }
    public void Fit() { Zoom = 1; centerX = centerY = .5; }
    public void Center(MapPoint point)
    {
        if (!point.Valid) return;
        var artworkPoint = ArtworkMapFrame?.Apply(point) ?? point;
        centerX = artworkPoint.X;
        centerY = artworkPoint.Y;
    }
}
