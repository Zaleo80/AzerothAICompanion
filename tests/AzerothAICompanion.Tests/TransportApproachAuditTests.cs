using System.Globalization;
using System.Text;
using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Xunit.Abstractions;

namespace AzerothAICompanion.Tests;

public sealed class TransportApproachAuditTests(ITestOutputHelper output)
{
    private const int Radius = 100;
    private static readonly string[] Bearings =
        ["N", "NNE", "NE", "ENE", "E", "ESE", "SE", "SSE", "S", "SSW", "SW", "WSW", "W", "WNW", "NW", "NNW"];
    private static readonly string[] Modes = ["Flight", "Boat", "Portal", "Tram", "Zeppelin"];

    private sealed record Station(string Id, string Name, string Mode, int? UiMap, TerrainPoint? Position);

    private enum Approach
    {
        Complete, Swimming, Partial, MissingOriginSurface, MissingOriginFrame,
        MissingStationFrame, NoPath, NoCoordinates
    }

    private sealed record Result(Station Station, Approach[] Directions)
    {
        internal int Complete => Directions.Count(direction => direction is Approach.Complete or Approach.Swimming);
    }

    [Theory]
    [InlineData(false, "Forever")]
    [InlineData(true, "Retail")]
    public void AuditPublishedStations(bool retail, string edition)
    {
        if (Environment.GetEnvironmentVariable("AAC_TEST_TRANSPORT_APPROACH_DIR") is not { Length: > 0 } directory)
            return;

        var state = RetailTests.State(retail);
        using var scope = RouteSources.Pin(state);
        var terrain = RouteSources.Terrain(state);
        var travel = RouteSources.Travel(state);
        Assert.True(RouteSources.HasFrames(state));
        var atlas = retail ? RetailAtlas.For(state) : null;
        var stations = Stations(state, terrain, travel, atlas);
        Assert.All(Modes, mode => Assert.Contains(stations, station => station.Mode == mode && station.Position != null));

        // Reuse the same result for catalogue IDs that share an exact physical location.
        var positions = stations.Select(station => station.Position).OfType<TerrainPoint>().Distinct().ToArray();
        var directions = new Approach[positions.Length][];
        Parallel.For(0, positions.Length, new ParallelOptions { MaxDegreeOfParallelism = retail ? 6 : 1 },
            index => directions[index] = Circle(terrain, positions[index]));
        var measured = positions.Select((position, index) => (position, index))
            .ToDictionary(item => item.position, item => directions[item.index]);
        var withoutCoordinates = Enumerable.Repeat(Approach.NoCoordinates, Bearings.Length).ToArray();
        var results = stations.Select(station => new Result(station,
            station.Position is { } position ? measured[position] : withoutCoordinates)).ToArray();

        foreach (var group in results.GroupBy(result => result.Station.Mode))
            output.WriteLine($"{edition} {group.Key}: {group.Count()} endpoints, " +
                $"{group.Count(result => result.Station.Position == null)} without usable coordinates.");

        var maps = (atlas?.Maps ?? MapCatalog.Maps).GroupBy(map => map.Id)
            .ToDictionary(group => group.Key, group => group.First().Name);
        var gaps = results.Where(result => result.Station.Mode == "Flight" && result.Complete < Bearings.Length)
            .OrderBy(result => result.Complete)
            .ThenBy(result => result.Station.Name, StringComparer.Ordinal)
            .ThenBy(result => result.Station.Id, StringComparer.Ordinal);
        WriteReport(Path.Combine(directory, $"{edition}-flight-approach-gaps.csv"), gaps, terrain, maps);
    }

    private static Station[] Stations(CharacterState state, IRouteTerrain terrain, LocalTravelData travel, RetailAtlas? atlas)
    {
        var stations = travel.Nodes.Where(node => Modes.Contains(node.Mode)).Select(node =>
            new Station(node.Mode == "Flight" && node.AccessToken.Length > 0 ? node.AccessToken : node.Id,
                node.Name, node.Mode, node.MapId, node.Position)).ToDictionary(station => (station.Mode, station.Id));

        foreach (var flight in FlightReferences.For(state).Flights)
        {
            if (atlas != null && !atlas.FlightMapNodes.Contains(flight.Id)) continue;
            var map = flight.MapId;
            if (map == null && atlas != null && atlas.FlightChart.TryGetValue(flight.Id, out var chart))
                map = chart.MapId;
            if (map == null && atlas != null && atlas.FlightMapOnly.TryGetValue(flight.Id, out var mapOnly))
                map = mapOnly;
            var position = atlas?.PublishedTaxiPosition(flight.Id);
            if (position == null && flight.MapId is int uiMap && flight.X is double x && flight.Y is double y)
                position = terrain.World(uiMap, new(x, y));
            stations.TryAdd(("Flight", flight.Id), new(flight.Id, flight.Name, "Flight", map, position));
        }

        var aliases = travel.Nodes.Where(node => node.MapPoiId != null)
            .Select(node => (node.Mode, node.MapPoiId!)).ToHashSet();
        void AddPin(MapPoi pin, string mode)
        {
            if (mode == "Flight" || !Modes.Contains(mode) || aliases.Contains((mode, pin.Id))) return;
            stations.TryAdd((mode, pin.Id), new(pin.Id, pin.Name, mode, pin.MapId,
                terrain.World(pin.MapId, new(pin.X, pin.Y))));
        }

        if (atlas == null)
        {
            foreach (var pin in TransportMapReferences.CataloguePoints(state))
                AddPin(pin, pin.DisplayCategory);
            using var input = GameFiles.Open("LocalNavigation.travel.json")!;
            using var manifest = JsonDocument.Parse(input);
            if (manifest.RootElement.TryGetProperty("unmappedTransportPoints", out var points))
                foreach (var point in points.EnumerateArray())
                {
                    var name = point.GetProperty("name").GetString()!;
                    var id = $"unmapped:{point.GetProperty("physicalMap").GetInt32()}:{name}";
                    stations.Add(("Portal", id), new(id, name, "Portal", null, null));
                }
        }
        else
        {
            foreach (var pin in atlas.Maps.SelectMany(map => map.Points).DistinctBy(pin => pin.Id))
            {
                AddPin(pin, pin.DisplayCategory);
                foreach (var (arrival, method) in atlas.TransfersFrom(pin))
                {
                    var mode = method switch
                    {
                        "ship" => "Boat", "portal" => "Portal", "tram" => "Tram", "zeppelin" => "Zeppelin", _ => null
                    };
                    if (mode == null) continue;
                    AddPin(pin, mode);
                    AddPin(arrival, mode);
                }
            }
        }
        return stations.Values.ToArray();
    }

    private static Approach[] Circle(IRouteTerrain terrain, TerrainPoint station)
    {
        var hasStationFrame = terrain.OnMap(station) != null;
        var directions = new Approach[Bearings.Length];
        for (int bearing = 0; bearing < directions.Length; bearing++)
        {
            var angle = bearing * Math.Tau / directions.Length;
            // Client world X increases northward and Y increases westward.
            var start = station with
            {
                X = station.X + Radius * Math.Cos(angle),
                Y = station.Y - Radius * Math.Sin(angle),
                Z = null
            };
            var distance = Math.Sqrt(Math.Pow(start.X - station.X, 2) + Math.Pow(start.Y - station.Y, 2));
            Assert.Equal(Radius, distance, 7);
            var walk = terrain.Find(start, station, default);
            directions[bearing] = walk switch
            {
                { PartialFloorApproach: false, NearbyStart: false, NearbyEnd: false } =>
                    walk.Swimming ? Approach.Swimming : Approach.Complete,
                not null => Approach.Partial,
                _ when !hasStationFrame => Approach.MissingStationFrame,
                _ when terrain.OnMap(start) == null => Approach.MissingOriginFrame,
                _ when terrain.MissingOriginSurface(start) => Approach.MissingOriginSurface,
                _ => Approach.NoPath
            };
        }
        return directions;
    }

    private static void WriteReport(string path, IEnumerable<Result> results, IRouteTerrain terrain,
        IReadOnlyDictionary<int, string> maps)
    {
        static string Csv(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

        using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
        writer.WriteLine("Station,ID,Zone,UI map ID,World ID,Complete,Swimming,Missing directions," + string.Join(",", Bearings));
        foreach (var result in results)
        {
            var station = result.Station;
            var map = station.UiMap ?? (station.Position is { } position ? terrain.AreaMap(position) : null);
            string[] columns =
            [
                Csv(station.Name), Csv(station.Id), Csv(map is int id ? maps.GetValueOrDefault(id) : null),
                Number(map), Number(station.Position?.Map), Number(result.Complete),
                Number(result.Directions.Count(direction => direction == Approach.Swimming)),
                Number(Bearings.Length - result.Complete)
            ];
            writer.WriteLine(string.Join(",", columns.Concat(result.Directions.Select(direction => direction.ToString()))));
        }
    }
}
