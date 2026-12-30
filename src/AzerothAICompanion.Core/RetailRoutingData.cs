using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed partial class RetailAtlas
{
    private static readonly AsyncLocal<RetailAtlas?> routeView = new();
    private sealed class RouteScope(RetailAtlas? previous) : IDisposable
    {
        public void Dispose() => routeView.Value = previous;
    }
    internal static IDisposable PinRoutes(CharacterState state,RetailAtlas? selected=null)
    {
        var scope = new RouteScope(routeView.Value);
        routeView.Value = selected ?? For(state);
        return scope;
    }

    private readonly Dictionary<string,TerrainPoint> taxiPositions = [];
    internal TerrainPoint? PublishedTaxiPosition(string id) => taxiPositions.GetValueOrDefault(id);
    private readonly HashSet<string> restrictedTaxis = [];
    private sealed record Transfer(MapPoi A,MapPoi B,string Mode,int Seconds,string Side,int Level,int Quest);
    private readonly List<Transfer> routes = [];
    private LocalTravelData? routing;
    internal LocalTravelData RoutingData => LazyInitializer.EnsureInitialized(ref routing,CreateRoutingData);

    // Literal Modern records only. Unrecognised conditions, phases and seasonal services
    // are never converted into unconditional links. Cost here is a time weight, not a fare.
    private IEnumerable<Transfer> ReadTransfer(MapPoi a,MapPoi b,string method,string fields)
    {
        var mode = method switch { "ship"=>"Boat","zeppelin"=>"Zeppelin","tram"=>"Tram","portal"=>"Portal",_=>null };
        if (mode == null || a.Id == b.Id) yield break;
        // A faction is optional after a level or quest. A present requirements
        // block must contain a supported condition, in the published order.
        const string levelRule=@"minLevel = (?<level>[1-9]\d{0,2})";
        const string questRule=@"quest = (?<quest>[1-9]\d{0,7})";
        const string factionRule="faction = \"(?<side>Alliance|Horde)\"";
        const string progression="(?:"+levelRule+"(?:, "+questRule+")?|"+questRule+")";
        const string rules="(?:"+progression+"(?:, "+factionRule+")?|"+factionRule+")";
        var match = Regex.Match(fields,
            """^, cost = (?<cost>\d{1,5})(?:, loadingScreens = [01])?(?:, oneway = (?<one>true))?(?:, portal(?:Back)? = \{ (?:map|area) = \d+(?:, (?:zone|expansion) = \d+)* \}){0,2}(?:, requirements = \{ """+rules+@" \})? *$",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        if (!match.Success) yield break;
        int.TryParse(match.Groups["level"].Value,out int level);
        int.TryParse(match.Groups["quest"].Value,out int quest);
        var side = match.Groups["side"].Success ? match.Groups["side"].Value : "Any";
        int seconds = Math.Max(1,int.Parse(match.Groups["cost"].Value));
        yield return new(a,b,mode,seconds,side,level,quest);
        if (!match.Groups["one"].Success && SourceCommit == Commit)
            yield return new(b,a,mode,seconds,side,level,quest);
    }

    private LocalTravelData CreateRoutingData()
    {
        if (SourceClient != Client) return new(SourceClient,[],[]);
        var terrain = RetailTerrain.Instance.Value;
        var nodes = new Dictionary<string,LocalTravelNode>();
        var edges = new List<LocalTravelEdge>();
        var sources = new List<Citation> { new("Mapzeroth Modern",TravelUrl) };
        string pathSource = inputs["TaxiPath.csv"].Url;
        sources.Add(new("Retail TaxiPath",pathSource));
        foreach (var flight in Flights.Flights)
        {
            if (!FlightMapNodes.Contains(flight.Id) || !taxiPositions.TryGetValue(flight.Id,out var pos) ||
                terrain.OnMap(pos) == null || string.IsNullOrWhiteSpace(flight.Name)) continue;
            nodes.Add(flight.Id,new(flight.Id,flight.Name,pos,flight.Id,SourceUrl:flight.SourceUrl,
                MapId:flight.MapId ?? terrain.AreaMap(pos)));
        }
        foreach (var flight in Flights.Flights)
        {
            if (!nodes.TryGetValue(flight.Id,out var from)) continue;
            foreach (var target in flight.Connections.DistinctBy(c=>c.To))
            {
                if (!nodes.TryGetValue(target.To,out var to) || from.Id == to.Id) continue;
                // Straight distance is a time estimate only. Never draw a flight trajectory.
                var seconds = from.Position.Map == to.Position.Map
                    ? Math.Max(1,Math.Sqrt(Math.Pow(from.Position.X-to.Position.X,2)+Math.Pow(from.Position.Y-to.Position.Y,2))/32)
                    : 120;
                edges.Add(new("retail:ride:"+edges.Count,from.Id,to.Id,"Flight",seconds,-1,"Any",
                    [from.Id,to.Id],pathSource,"Estimated flight time. The actual fare requires a current taxi quote.")
                    {RequiresQuote=restrictedTaxis.Contains(from.Id)||restrictedTaxis.Contains(to.Id)});
            }
        }
        foreach (var transfer in routes)
        {
            if (terrain.World(transfer.A.MapId,new(transfer.A.X,transfer.A.Y)) is not {} start ||
                terrain.World(transfer.B.MapId,new(transfer.B.X,transfer.B.Y)) is not {} end) continue;
            string Add(MapPoi pin,TerrainPoint pos)
            {
                var id = "retail:station:"+NavigationNetworks.Fingerprint(transfer.Mode+pin.Id)[..20];
                var access = transfer.Mode=="Portal" ? "portal:fixed:"+id : "";
                nodes.TryAdd(id,new(id,pin.Name,pos,access,Mode:transfer.Mode,SourceUrl:TravelUrl,MapId:pin.MapId)
                    { MapPoiId = pin.Id });
                return id;
            }
            var a = Add(transfer.A,start);
            var b = Add(transfer.B,end);
            edges.Add(new("retail:ride:"+edges.Count,a,b,transfer.Mode,transfer.Seconds,0,transfer.Side,
                transfer.Mode=="Portal" ? [nodes[a].AccessToken] : [],TravelUrl,
                "Public Retail connection. Travel time is estimated. Check availability in the current phase.")
                {MinimumLevel=transfer.Level,Quest=transfer.Quest});
        }
        return new(Client,nodes.Values.ToList(),edges,Sources:sources);
    }
}
