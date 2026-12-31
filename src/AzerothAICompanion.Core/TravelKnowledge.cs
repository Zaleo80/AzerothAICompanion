using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record FlightFareObservation(string From, string To, long CostCopper, long ObservedAt, string FareContext,
    string? SourceClientKey=null);
public sealed record TravelKnowledge(string ClientKey, List<FlightObservation> Flights, List<FlightFareObservation> Fares);

/// <summary>Retains bounded public access observations independently of the currently displayed map.</summary>
public static class TravelEvidence
{
    internal const int FlightLimit=1024;

    // Character unlocks survive compatible patches; reference facts and prices still use exact builds.
    internal static bool CompatibleClients(string source, string current)
    {
        static (string Product,int Major,int Minor)? Family(string key)
        {
            var parts=key.Split('/');
            if(parts.Length!=3 || parts[0] is not ("Forever" or "Retail") || !long.TryParse(parts[2],out var build) || build<=0
                || parts[1].Split('.').Length!=3 || !Version.TryParse(parts[1],out var version)) return null;
            return (parts[0],version.Major,version.Minor);
        }
        return Family(source) is { } family && Family(current)==family;
    }

    private static bool Learned(FlightObservation row) => row.Undiscovered==false && row.Evidence is "TaxiWindow" or "TaxiQuote";

    public static string FareContext(CharacterState state)
    {
        var data=JsonSerializer.SerializeToNode(new
        {
        client=SqliteKnowledgeStore.ClientKey(state),
        faction=state.Sections.GetValueOrDefault("character")?.Data?["faction"],
        reputation=state.Sections.GetValueOrDefault("reputation")?.Data,
        talents=state.Sections.GetValueOrDefault("talents")?.Data,
        legacy=state.Sections.GetValueOrDefault("legacy")?.Data,
        priceRevision=state.Sections.GetValueOrDefault("travel")?.Data?["priceRevision"]
        },Protocol.Json)!;
        void StripTimes(JsonNode? node)
        {
            if(node is JsonObject obj)
                foreach(var key in obj.Select(p=>p.Key).ToList())
                    if(key is "observedAt" or "checkedAt" or "updatedAt" or "coverage" or "diagnostic") obj.Remove(key);
                    else StripTimes(obj[key]);
            else if(node is JsonArray rows) foreach(var row in rows) StripTimes(row);
        }
        StripTimes(data);
        return NavigationNetworks.Fingerprint(data.ToJsonString(Protocol.Json));
    }

    public static TravelKnowledge Merge(CharacterState state)
    {
        var key=SqliteKnowledgeStore.ClientKey(state) ?? "";
        var saved=state.TravelKnowledge;
        var previous=saved is not null && saved.ClientKey==key ? saved : new(key,[],[]);
        FlightObservation Verified(FlightObservation row) => row.Undiscovered==false && row.Evidence is not ("TaxiWindow" or "TaxiQuote")
            ? row with{Undiscovered=null,Evidence="LegacyMapHint"} : row;
        var flights=new Dictionary<string,FlightObservation>(StringComparer.Ordinal);
        void Add(FlightObservation row,string sourceClient)
        {
            row=Verified(row with{SourceClientKey=row.SourceClientKey ?? sourceClient});
            if(row.SourceClientKey!=key && (!Learned(row) || !CompatibleClients(row.SourceClientKey!,key))) return;
            if(!row.Id.StartsWith("flight:",StringComparison.Ordinal) || row.Id.Length>80 || row.Name.Length is 0 or >300
                || row.MapId<=0 || row.ObservedAt<=0) return;
            // Flight learning is permanent: later missing or contradictory flags cannot revoke confirmed access.
            // Keep the proof's original timestamp; fare freshness remains independently bounded below.
            if(flights.TryGetValue(row.Id,out var learned) && Learned(learned) && !Learned(row)) return;
            if(flights.TryGetValue(row.Id,out var established) && Learned(row) && !Learned(established))
            { flights[row.Id]=row; return; }
            if(!flights.TryGetValue(row.Id,out var old) || !(old.Undiscovered==false && row.Evidence is not ("TaxiWindow" or "TaxiQuote"))
                && (row.Undiscovered is not null || old.Undiscovered is null) && row.ObservedAt>=old.ObservedAt)
                flights[row.Id]=row;
        }
        if(saved is not null)
        {
            foreach(var row in saved.Flights) Add(row,saved.ClientKey);
            // Migrate old persisted quote-only proof before dropping build-specific prices.
            foreach(var fare in saved.Fares) AddQuoteAccess(fare,fare.SourceClientKey ?? saved.ClientKey);
        }
        foreach(var row in TravelNavigation.MapFlights(state.MapObservation)) Add(row,key);
        var fares=previous.Fares.Where(f=>(f.SourceClientKey ?? previous.ClientKey)==key)
            .Select(f=>f with{SourceClientKey=f.SourceClientKey ?? previous.ClientKey}).ToDictionary(f=>(f.From,f.To));
        if(state.Sections.GetValueOrDefault("travel") is {Status:"available" or "partial",Data:{ } data})
        {
            var sourceClient=data["clientKey"]?.ToString() ?? key;
            if(data["flights"] is JsonArray rows)
                foreach(var row in rows.Take(FlightLimit).OfType<JsonObject>())
                {
                    var id=row["id"]?.ToString() ?? "";var name=row["name"]?.ToString() ?? "";
                    if(int.TryParse(row["mapId"]?.ToString(),out var map) && long.TryParse(row["observedAt"]?.ToString(),out var at))
                        Add(new(id,name,map,row["undiscovered"] is JsonValue flag && flag.TryGetValue<bool>(out var b) ? b : null,at,
                            row["evidence"]?.ToString() ?? "",row["sourceClientKey"]?.ToString())
                            {Faction=FlightObservation.KnownFaction(row["faction"])},sourceClient);
                }
            if(data["fares"] is JsonArray quotes)
                foreach(var row in quotes.Take(512).OfType<JsonObject>())
                {
                    var from=row["from"]?.ToString() ?? "";var to=row["to"]?.ToString() ?? "";
                    var quoteClient=row["sourceClientKey"]?.ToString() ?? sourceClient;
                    if(quoteClient!=key) continue;
                    if(!from.StartsWith("flight:",StringComparison.Ordinal) || !to.StartsWith("flight:",StringComparison.Ordinal)
                        || from.Length>80 || to.Length>80 || from==to
                        || !long.TryParse(row["costCopper"]?.ToString(),out var cost) || cost is <0 or >10_000_000_000
                        || !long.TryParse(row["observedAt"]?.ToString(),out var at) || at<=0) continue;
                    if(!fares.TryGetValue((from,to),out var old) || at>old.ObservedAt)
                        fares[(from,to)]=new(from,to,cost,at,FareContext(state),quoteClient);
                }
        }
        // These quotes can only be collected from reachable rows in a manually opened flight window.
        // Their pricing may expire independently; the observed character unlock remains retained.
        foreach(var fare in fares.Values) AddQuoteAccess(fare,fare.SourceClientKey ?? key);
        // Preserve permanent unlocks before newer passive hints, then present
        // the retained evidence in chronological order across both sources.
        IEnumerable<FlightObservation> retained=flights.Values;
        if (flights.Count>FlightLimit)
            retained=retained.OrderByDescending(Learned).ThenByDescending(f=>f.ObservedAt)
                .ThenBy(f=>f.Id,StringComparer.Ordinal).Take(FlightLimit);
        return new(key,retained.OrderByDescending(f=>f.ObservedAt).ThenBy(f=>f.Id,StringComparer.Ordinal).ToList(),
            fares.Values.OrderByDescending(f=>f.ObservedAt).ThenBy(f=>f.From).ThenBy(f=>f.To).Take(512).ToList());

        void AddQuoteAccess(FlightFareObservation fare,string sourceClient)
        {
            foreach(var id in new[]{fare.From,fare.To})
            {
                flights.TryGetValue(id,out var observed);
                var node=state.NavigationNetwork is { } network && network.ClientKey == key
                    ? network.Nodes.FirstOrDefault(n=>n.AccessToken==id) : null;
                var reference=FlightReferences.For(state).Flights.FirstOrDefault(f=>f.Id==id);
                Add(new(id,observed?.Name ?? node?.Name ?? reference?.Name ?? id,observed?.MapId ?? node?.MapId ?? reference?.MapId ?? 947,
                    false,fare.ObservedAt,"TaxiQuote",sourceClient),sourceClient);
            }
        }
    }

    public static List<FlightFareObservation> CurrentFares(CharacterState state,long now) => Merge(state).Fares
        .Where(f=>now-f.ObservedAt is >=0 and <=86400 && f.FareContext==FareContext(state)).ToList();

    public static NavigationNetwork ApplyFares(NavigationNetwork graph,CharacterState state,long now)
    {
        var quotes=CurrentFares(state,now).ToDictionary(f=>(f.From,f.To));
        var nodes=graph.Nodes.ToDictionary(n=>n.Id);
        var directed=graph.Edges.SelectMany(edge=>edge.Mode=="Flight" && edge.Bidirectional
            ? new[]{edge with{Bidirectional=false},edge with{Id="fare-reverse:"+NavigationNetworks.Fingerprint(edge.Id)[..32],From=edge.To,To=edge.From,Bidirectional=false}}
            : [edge]);
        return graph with{Edges=directed.Select(edge=>
        {
            if(edge.Mode!="Flight") return edge;
            var from=nodes[edge.From].AccessToken;var to=nodes[edge.To].AccessToken;
            if(!quotes.TryGetValue((from,to),out var quote)) return edge;
            return edge with{CostCopper=quote.CostCopper,Bidirectional=false,
                Notes=edge.Notes+" Fare from the observed game flight window at "+quote.ObservedAt+"."};
        }).ToList()};
    }

    public static NavigationNetwork ApplyHearthstone(NavigationNetwork graph,CharacterState state,long now)
    {
        var stone=TravelNavigation.HearthstoneContext(state,now);
        var nodes=graph.Nodes.ToDictionary(n=>n.Id);
        return graph with{Edges=graph.Edges.Where(edge=>edge.Mode!="Hearthstone" ||
            stone is {Owned:true,ItemId:not null,CooldownStatus:"observed" or "retained",BindName:not null,ReadyAt:not null}
            && edge.BindName.Trim().Equals(stone.BindName.Trim(),StringComparison.OrdinalIgnoreCase)
            && (stone.BindMapId is null || (nodes[edge.To].OriginMapId??nodes[edge.To].MapId)==stone.BindMapId)
            && edge.Requirements.Contains("item:"+stone.ItemId) && stone.ReadyAt<graph.ExpiresAt)
            .Select(edge=>edge.Mode!="Hearthstone" ? edge : edge with{FromAnywhere=true,Bidirectional=false,
                NotBefore=stone.ReadyAt!.Value,CooldownResource="ready:item:"+stone.ItemId,
                Requirements=edge.Requirements.Where(r=>!r.StartsWith("ready:",StringComparison.Ordinal)).ToList()}).ToList()};
    }
}
