using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record TransportIdentity(string ClientKey,string AccessToken,string Name,string MapName,
    string SourceUrl,long ReviewedAt,long ExpiresAt,string Evidence);
public sealed record TransportMapNote(string Text, NavigationNode Anchor, NavigationNode? Arrival = null,
    string Mode = "Walk", bool InTransit = false, string? ArrivalName = null, string? Title = null, bool Retained = false);
public sealed record TransportNotice(string Text,List<Citation> Sources,List<TransportMapNote>? MapNotes = null);

/// <summary>Visible transport instructions from the selected local route, never an independent itinerary.</summary>
public static class TransportDirections
{
    private static readonly Lazy<List<TransportIdentity>> identities=new(()=>
    {
        using var stream=GameFiles.Open("Travel.transport-identities.json")
            ?? throw new InvalidDataException("Transport display identities are missing.");
        return JsonSerializer.Deserialize<List<TransportIdentity>>(stream,Protocol.Json)!;
    });
    public static TransportNotice For(NavigationPresentation plan,CharacterState? state,long now)
        =>For(plan,state,now,GameFiles.Forever && !GameProduct.Retail(state) ? identities.Value : []);
    internal static int RideEnd(List<NavigationLeg> legs,int start)
    {
        var end=start;
        while(end+1<legs.Count&&legs[end].Edge.Mode=="Flight"&&legs[end+1] is {Edge.Mode:"Flight"} next
            &&next.AdviceStep==legs[start].AdviceStep&&legs[end].To.Id==next.From.Id
            &&next.WaitSeconds==0&&next.Edge.NotBefore==0&&next.Edge.BoardingWaitSeconds==0)
            end++;
        return end;
    }

    // Keep individual priced, access-checked hops in the solver. Only the player's
    // instructions and reciprocal map links use the endpoints of the whole ride.
    internal static IEnumerable<NavigationLeg> Rides(List<NavigationLeg> legs)
    {
        for(var i=0;i<legs.Count;i++)
        {
            var first=legs[i];var end=RideEnd(legs,i);
            if(end==i){yield return first;continue;}
            var estimate = FlightFareEstimate.ForLegs(legs.GetRange(i, end - i + 1));
            var fare=first.Edge.CostCopper;var seconds=first.Edge.Seconds;
            while(i<end)
            {
                var hop=legs[++i].Edge;
                seconds+=hop.Seconds;
                fare=fare<0||hop.CostCopper<0||fare>long.MaxValue-hop.CostCopper?-1:fare+hop.CostCopper;
            }
            yield return first with{To=legs[end].To,Edge=first.Edge with{To=legs[end].To.Id,Seconds=seconds,CostCopper=fare},
                EstimatedFare=estimate};
        }
    }

    internal static TransportNotice For(NavigationPresentation plan,CharacterState? state,long now,IReadOnlyList<TransportIdentity> references)
    {
        var original=plan.Route.Legs;
        var rides=Rides(original).ToList();
        if(rides.Count!=original.Count)plan=plan with{Route=plan.Route with{Legs=rides}};
        var current=Current(plan,state,now,references);
        if (state is null || !state.NavigationOptions.Enabled) return current;
        var home=plan.ReturnHome;
        if(!plan.Retained && home!=null && home.Ready(state,now))
        {
            bool currentReturn=home.Stop==1 && plan.TravelProgress?.AtAction!=true;
            var title=(currentReturn?"":"Later · ")+home.Title;
            var hint=home.Instruction+(plan.Route.Legs.Any(l=>l.AdviceStep==home.Stop)
                ?" The plotted route is an alternative.":"");
            var departure=new TransportMapNote(hint,home.Departure,Mode:"Hearthstone",Title:title);
            current=currentReturn ? new(hint,plan.Sources,[departure])
                :current with{MapNotes=[..current.MapNotes??[],departure]};
        }
        if (plan.FloorChange is {} door && plan.Paths.Count>0)
        {
            var title=$"Check the entrance and floor at {door.Name}";
            var note=new TransportMapNote(plan.LocalRouteNotice,door,Title:title,Retained:plan.Retained);
            current=current with{MapNotes=[..current.MapNotes??[],note]};
        }
        if(plan.TransferNotice is {} missing && current.MapNotes is [var first,..])
        {
            var items=current.MapNotes.ToList();
            items[0]=first with{Text=first.Text+"\n"+missing,Title=(first.Title??first.Text.Split('\n')[0])+" · check approach"};
            current=current with{Text=current.Text+"\n"+missing,MapNotes=items};
        }
        if(current.MapNotes is not {Count:>0} notes) return current;

        // The current instruction stays on the current action. Each remaining
        // connection gets its own map anchors, including transfers after a walk.
        var sources=current.Sources.ToList();
        if(rides.Count!=original.Count)
        {
            var flightSources=original.Where(l=>l.Edge.Mode=="Flight").Select(l=>l.Edge.SourceUrl).ToHashSet();
            sources.AddRange(plan.Sources.Where(s=>flightSources.Contains(s.Url)));
        }
        var seen=notes.Select(n=>(n.Anchor.Id,n.Arrival?.Id,n.Mode)).ToHashSet();
        foreach (var leg in plan.Route.Legs.Where(LocalRouteProgress.IsTransport))
        {
            if (!plan.Retained && home?.Stop==leg.AdviceStep && home.Ready(state,now)) continue;
            if (!seen.Add((leg.From.Id,leg.To.Id,leg.Edge.Mode))) continue;
            var transfer=DescribeTransport(plan with {TravelProgress=null},leg,state,now,references,false,later:true);
            notes.Add(transfer.MapNotes![0]);
            sources.AddRange(transfer.Sources);
        }
        return current with {Sources=sources.DistinctBy(source=>source.Url).ToList()};
    }

    private static TransportNotice Current(NavigationPresentation plan,CharacterState? state,long now,IReadOnlyList<TransportIdentity> references)
    {
        // Never show travel from an unpublished/replaced journey while the map is empty.
        if(state is null||!state.NavigationOptions.Enabled||plan.Paths.Count==0&&plan.TravelProgress is null)return new("",[]);
        var prefix=plan.Retained?"Previous route · ":"";
        TransportNotice WithUpcomingTransport(string text,IEnumerable<Citation> sources,NavigationNode? anchor = null)
        {
            var notes=anchor is null?new List<TransportMapNote>():[new(text,anchor,Retained:plan.Retained)];
            // An onward departure at this stop is useful. A later flight beyond
            // another walk or quest stop is not the player's next instruction.
            var remaining=plan.Route.Legs.Where(l=>!l.Edge.LocalJoin);
            if (plan.TravelProgress?.AtAction!=true && remaining.FirstOrDefault() is {} current)
                remaining=remaining.SkipWhile(l=>l.AdviceStep==current.AdviceStep);
            var upcoming=remaining.FirstOrDefault();
            if(upcoming is null || upcoming.AdviceStep==plan.ReturnHome?.Stop || !LocalRouteProgress.IsTransport(upcoming))
                return new(text,sources.ToList(),notes);
            var preview=DescribeTransport(plan,upcoming,state,now,references,false);
            var previewNote=preview.MapNotes![0] with{Text="After this action: "+preview.Text,Title="After this action: "+preview.MapNotes[0].Title};
            if(anchor is not null&&anchor.MapId==previewNote.Anchor.MapId&&anchor.Position==previewNote.Anchor.Position)
                notes=[previewNote with{Text=text+"\n"+previewNote.Text}];
            else notes.Add(previewNote);
            return new(text+"\nAfter this action: "+preview.Text,
                sources.Concat(preview.Sources).DistinctBy(source=>source.Url).ToList(),notes);
        }
        if(plan.TravelProgress is {AtAction:true,LocationName:{} location})
            return WithUpcomingTransport(prefix+"At "+location+"\nFollow the current next-step action here.",plan.Sources,plan.TravelProgress.ActionNode);
        var next=plan.Route.Legs.FirstOrDefault(leg=>!leg.Edge.LocalJoin);
        if(plan.FlightOption && !plan.Retained && RidingAccess.Current(state,now) is {AirSpeed:>0} flight
            && plan.Paths.FirstOrDefault(p=>p.RouteDestination) is {} pin && pin.MapId==flight.MapId
            && (next is null || next.Edge.HasGroundGeometry))
        {
            var target=new NavigationNode("flight:option",pin.Name,pin.MapId,pin.X,pin.Y,pin.SourceUrl??"");
            var alternative=next==null ? "" : " The plotted path is the ground alternative.";
            return WithUpcomingTransport($"Fly toward {pin.Name} on your mount if the way is clear. Check the landing.{alternative}",
                plan.Sources,target);
        }
        if(next is null)return new("",[]);
        // A retained local connector can still carry the previous action number.
        // Start grouping at the same non-connector leg used to select the next action.
        var group=plan.Route.Legs.SkipWhile(leg=>leg.Edge.LocalJoin).TakeWhile(leg=>leg.AdviceStep==next.AdviceStep).ToList();
        var leg=group.FirstOrDefault(LocalRouteProgress.IsTransport);
        var endpoint=leg?.To??group.Last().To;
        var identity=Identity(endpoint,state,now,references);
        var map=identity?.MapName??NavigationLocations.MapName(state,endpoint);
        string Located(string name)=>!string.IsNullOrWhiteSpace(map)&&!name.Contains(map,StringComparison.OrdinalIgnoreCase)?name+" — "+map:name;
        if(leg is null)
        {
            var target=identity?.Name??endpoint.Name;
            return WithUpcomingTransport(prefix+(next.Edge.Mode=="Mount"?"Ride to ":"Walk to ")+Located(target)
                +(next.Edge.Id.StartsWith("local:ride:",StringComparison.Ordinal)?"\nDismount where required.":"\nFollow the plotted path."),
                plan.Sources.Concat(identity is null?[]:new[]{new Citation("Destination identity — "+identity.Name,identity.SourceUrl)}).DistinctBy(source=>source.Url).ToList(),endpoint);
        }
        return DescribeTransport(plan,leg,state,now,references,next.Edge.HasGroundGeometry);
    }
    private static TransportNotice DescribeTransport(NavigationPresentation plan,NavigationLeg leg,CharacterState state,long now,
        IReadOnlyList<TransportIdentity> references,bool approach,bool later=false)
    {
        var identity=Identity(leg.To,state,now,references);
        var map=identity?.MapName??NavigationLocations.MapName(state,leg.To);
        string Located(string name)=>!string.IsNullOrWhiteSpace(map)&&!name.Contains(map,StringComparison.OrdinalIgnoreCase)?name+" — "+map:name;
        var verb=leg.Edge.Mode switch{"PersonalFlight"=>"Fly on your mount to","Flight"=>"Fly to","Boat"=>"Sail to","Zeppelin"=>"Take the zeppelin to",
            "Tram"=>"Take the tram to","Portal"=>"Take the portal to","Hearthstone"=>"Hearthstone to",_=>"Continue to"};
        var departure=Identity(leg.From,state,now,references);
        var details=new List<string>{"From "+(departure?.Name??leg.From.Name)};
        details.Add("Arrival: "+Located(identity?.Name??leg.To.Name));
        if(approach)details.Add("Follow the plotted path to the departure point");
        if(plan.TravelProgress?.InTransit==true)details.Add("On transport");
        if(leg.Edge.Mode=="PersonalFlight")details.Add("Choose a clear landing, then follow the local path");
        else if(leg.Edge.CostCopper>=0)details.Add("Fare: "+Money(leg.Edge.CostCopper));
        else if (leg.EstimatedFare is { } estimate) details.Add("Estimated fare " + estimate);
        var wait=leg.Edge.NotBefore>0?Math.Max(0,leg.Edge.NotBefore-now):leg.WaitSeconds;
        if(wait>0)details.Add((leg.Edge.BoardingWaitSeconds>0?"Estimated boarding wait: about ":"Wait about ")+DurationFormat.FromMinutes((long)Math.Ceiling(wait/60)));
        var sources=plan.Sources.Where(source=>source.Url==leg.Edge.SourceUrl).ToList();
        foreach(var reference in new[]{identity,departure}.OfType<TransportIdentity>())sources.Add(new("Transport identity — "+reference.Name,reference.SourceUrl));
        var action=later ? "Later · "+leg.Edge.Mode+" to" : verb;
        var title=(plan.Retained?"Previous route · ":"")+action+" "+Located(leg.To.Name);
        var text=title+"\n"+string.Join(" · ",details);
        return new(text,sources.DistinctBy(source=>source.Url).ToList(),[new(text,leg.From,leg.To,leg.Edge.Mode,
            plan.TravelProgress?.InTransit==true,identity?.Name??leg.To.Name,title,plan.Retained)]);
    }
    private static TransportIdentity? Identity(NavigationNode node,CharacterState state,long now,IReadOnlyList<TransportIdentity> references)
    {
        var client=SqliteKnowledgeStore.ClientKey(state);if(client is null)return null;
        bool Match(MapPoi pin)=>pin.Valid&&(pin.CharacterId is null||pin.CharacterId==state.CharacterId)
            && pin.Category is "Flight" or "Boat" or "Zeppelin" or "Tram" or "Portal" or "Inn"
            && (pin.Faction is null or "Any" or "Neutral"||pin.Faction==state.Sections.GetValueOrDefault("character")?.Data?["faction"]?.ToString())
            && (node.AccessToken.Length>0&&pin.Id==node.AccessToken||NavigationLocations.Distance(state,pin.MapId,new(pin.X,pin.Y),node.MapId,node.Position) is <=24);
        var observed=PlayerMapSnapshot.From(state);
        var mapAt=state.MapObservation?.ObservedAt??0;
        if(now-mapAt is >=0 and <=120&&observed.Points.FirstOrDefault(pin=>Match(pin)&&!node.Name.Contains(pin.Name,StringComparison.OrdinalIgnoreCase)) is {} seen)
            return new(client,node.AccessToken,seen.Name,NavigationLocations.MapName(state,node)??"",node.SourceUrl,mapAt,mapAt+120,"Supported game map observation");
        var research=CharacterResearch.Read(state).Where(entry=>entry.ClientKey==client&&entry.ResearchedAt<=now&&entry.ExpiresAt>now
            &&Uri.TryCreate(entry.Location.SourceUrl,UriKind.Absolute,out var uri)&&uri.Scheme is "https" or "http")
            .OrderByDescending(entry=>entry.ResearchedAt).FirstOrDefault(entry=>Match(entry.Location));
        if(research is not null)return new(client,node.AccessToken,research.Location.Name,NavigationLocations.MapName(state,node)??"",
            research.Location.SourceUrl!,research.ResearchedAt,research.ExpiresAt,research.Evidence);
        var verified=references.FirstOrDefault(item=>node.AccessToken.Length>0&&item.ClientKey==client&&item.AccessToken==node.AccessToken&&item.ReviewedAt<=now&&item.ExpiresAt>now);
        if(verified is not null)return verified;
        var network=NavigationReferences.PlanningContext(state,now);
        if(node.ServiceName is {} service&&node.ServiceSourceUrl is {} source&&network is not null&&network.Sources.Any(citation=>citation.Url==source))
            return new(client,node.AccessToken,service,NavigationLocations.MapName(state,node)??"",source,network.ResearchedAt,network.ExpiresAt,"Current selected sourced transport node");
        if(GameProduct.Retail(state))return null;
        var catalogue=FlightReferences.Catalogue;
        var flight=PublicReferenceVersions.CanUse(state,$"{catalogue.Flavor}/{catalogue.Version}/{catalogue.SourceBuild}")&&now-catalogue.ReviewedAt is >=0 and <604800
            ?catalogue.Flights.FirstOrDefault(flight=>flight.Id==node.AccessToken):null;
        return flight is null?null:new(client,node.AccessToken,flight.FlightMaster,NavigationLocations.MapName(state,node)??"",flight.SourceUrl,
            catalogue.ReviewedAt,catalogue.ReviewedAt+604800,"Build-matched reviewed flight reference");
    }
    private static string Money(long copper)
    {
        if(copper==0)return "free";
        var parts=new List<string>();if(copper>=10000)parts.Add(copper/10000+"g");
        if(copper%10000>=100)parts.Add(copper%10000/100+"s");if(copper%100>0)parts.Add(copper%100+"c");
        return string.Join(" ",parts);
    }
}
