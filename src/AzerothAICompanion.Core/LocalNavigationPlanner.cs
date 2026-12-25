using System.Text.Json;

namespace AzerothAICompanion.Core;

internal sealed record LocalTravelNode(string Id,string Name,TerrainPoint Position,string AccessToken="",string ClassToken="",string Faction="Any",
    string Mode="Flight",string SourceUrl=LocalTerrain.Source,int? MapId=null)
{
    internal string? MapPoiId { get; init; }
}
internal sealed record LocalTravelEdge(string Id,string From,string To,string Mode,double Seconds,long CostCopper,string Faction,List<string> Requirements,
    string SourceUrl=LocalTerrain.Source,string Notes="Exact-build public endpoints. Duration is an estimate; schedules and character access are separate evidence.",double BoardingWaitSeconds=0,
    string DestinationPoiId="",List<string>? ViaNames=null)
{
    internal int MinimumLevel {get;init;}
    internal int Quest {get;init;}
    internal bool RequiresQuote {get;init;}
}
internal sealed record LocalTravelData(string ClientKey,List<LocalTravelNode> Nodes,List<LocalTravelEdge> Edges,List<MapPoi>? MapPoints=null,List<Citation>? Sources=null);
public sealed record LocalDestination(int AdviceStep,string Name,int MapId,MapPoint Position,int QuestId=0,string Phase="Objective",string SourceUrl="")
{
    internal double? WorldHeight {get;init;}
    internal long ObservedAt {get;init;}
    public bool PartialAction {get;init;}
}

/// <summary>Builds selected journeys locally from grounded destinations, native terrain and sourced transport.</summary>
public static class LocalNavigationPlanner
{
    internal static List<MapPoi> GroundPaths(NavigationRoute route,string characterId)
    {
        var paths=new List<MapPoi>();
        // All transfers to the next interaction belong together. A future return
        // walk must not be drawn over the outbound walk in the same colour.
        var current=route.Legs.FirstOrDefault()?.AdviceStep;
        foreach(var leg in route.Legs.TakeWhile(leg=>leg.AdviceStep==current).Where(leg=>leg.Edge.HasGroundGeometry))
            for(var i=0;i<leg.Edge.ShapePoints.Count-1;i+=127)
            {
                var part=leg.Edge.ShapePoints.Skip(i).Take(128).ToList();if(part.Count<2)continue;
                paths.Add(new("native:"+paths.Count,leg.From.MapId,leg.From.Name+" → "+leg.To.Name,"Route",part[0].X,part[0].Y,
                    "Local navigation · "+(leg.Edge.Mode=="Mount"?"Sourced ride":leg.Edge.SourceUrl==RetailTerrain.Source?"Retail terrain":"Shortest Path Forever"),leg.Edge.SourceUrl,leg.Edge.Notes,CharacterId:characterId,
                    Geometry:"Path",ShapePoints:part,NextStep:true){RouteEdgeId=leg.Edge.Id});
            }
        return paths;
    }
    private static readonly Lazy<LocalTravelData> travel = new(() =>
    {
        using var stream=GameFiles.Open("LocalNavigation.travel.json")
            ?? throw new InvalidDataException("Local travel reference is missing.");
        var data=JsonSerializer.Deserialize<LocalTravelData>(stream,Protocol.Json)!;
        return data.ClientKey==LocalTerrain.Client ? data : throw new InvalidDataException("Local travel build mismatch.");
    });
    internal static LocalTravelData BundledTravel => travel.Value;
    internal static LocalTravelData Travel=>PublicNavigationData.Current?.Travel??travel.Value;
    internal static List<LocalTravelNode> UsableTravelNodes(CharacterState state,IReadOnlySet<string> access)
    {
        if(!RouteSources.Available(state))return [];
        var character=state.Sections.GetValueOrDefault("character") is {Status:"available" or "partial",Data:{} observed}?observed:null;
        var playerClass=character?["classToken"]?.ToString();var faction=character?["faction"]?.ToString();
        return RouteSources.Travel(state).Nodes.Where(node=>(node.Mode is "Boat" or "Zeppelin" or "Tram" or "Portal"||node.AccessToken.Length>0&&access.Contains(node.AccessToken))
            &&(node.ClassToken.Length==0||node.ClassToken.Equals(playerClass,StringComparison.OrdinalIgnoreCase))
            &&(node.Faction is "Any" or "Neutral"||node.Faction==faction)).ToList();
    }
    internal static IEnumerable<string> FixedPortalAccess(CharacterState state)
    {
        if(!RouteSources.Available(state))return [];
        var portals=UsableTravelNodes(state,new HashSet<string>()).Where(node=>node.Mode=="Portal"
            &&node.AccessToken.StartsWith("portal:fixed:",StringComparison.Ordinal)).ToList();
        var departures=RouteSources.Travel(state).Edges.Where(e=>e.Mode=="Portal"&&Allowed(state,e))
            .Select(edge=>edge.From).ToHashSet();
        return portals.Where(node=>departures.Contains(node.Id)).Select(node=>node.AccessToken);
    }
    public static List<LocalDestination> Destinations(CharacterState state,long now)
    {
        var result=new List<LocalDestination>();var checks=NextStepChecklist.Current(state,now);
        if (state.AssessedAt > 0 && NextStepChecklist.UsesLocalPlan(state))
        {
            var markers = QuestMapLocations.UniqueMarkers(state);
            foreach (var check in checks.Where(check => check.CompletedAt is null))
            {
                if (check.Requirements is not [var requirement] || !markers.TryGetValue(requirement, out var marker)) break;
                result.Add(ObservedStop(state, check.Number, requirement, marker));
            }
            return result;
        }
        var graph=NavigationReferences.PlanningContext(state,now);
        // Advice is the destination authority. Preferences affect solving and budget, not the
        // location of an already grounded destination for identical numbered actions.
        var matching=ProgressionItineraries.MatchesNetwork(state,graph);
        var pins=ResearchMapPins.ForLocalPlan(state,now).Where(pin=>pin.Valid&&pin.NextStep&&pin.Geometry is "Point" or "Area").ToList();
        foreach(var action in ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state)))
        {
            if(!action.RequiresDestination)continue;
            if(checks.Any(check=>check.Number==action.Number&&check.CompletedAt is not null))continue;
            var selected=MainAdvice.DestinationPins(state,action.Number,action.Text,pins);
            if(ProgressionItineraries.For(state).Structured&&selected.Count>0&&!ProgressionItineraries.CompleteBindings(action,selected))break;
            if(matching && graph is not null && !(ProgressionItineraries.For(state).Structured&&selected.Count>0))
            {
                var stops=graph.Stops.Where(stop=>stop.AdviceStep==action.Number).ToList();
                foreach(var stop in stops)
                {
                    if(state.NavigationOptions.CompletedStops?.Contains(NavigationPlanner.CompletionKey(graph,stop))==true)continue;
                    var created=checks.FirstOrDefault(check=>check.Number==action.Number)?.CreatedAt??state.AssessedAt;
                    if(stop.QuestId>0&&NextStepChecklist.PhaseConfirmed(state,stop.QuestId,stop.QuestPhase,created))continue;
                    var node=graph.Nodes.Single(node=>node.Id==stop.NodeId);
                    var observed=QuestMapLocations.Observed(state,stop.QuestId,stop.QuestPhase,node.MapId);
                    var point=observed is null?node.Position:new MapPoint(observed.X,observed.Y);
                    var known=RouteSources.Available(state)?RouteSources.Travel(state).Nodes.FirstOrDefault(reference=>reference.Id==node.Id&&reference.SourceUrl==node.SourceUrl):null;
                    var world=known is null?null:RouteSources.Terrain(state).World(node.MapId,point);
                    var height=known?.Position is {Z:{} z} sourced&&world is not null&&world.Map==sourced.Map
                        &&Math.Pow(world.X-sourced.X,2)+Math.Pow(world.Y-sourced.Y,2)<=1?z:(double?)null;
                    result.Add(new(action.Number,node.Name,node.MapId,point,stop.QuestId,stop.QuestPhase,node.SourceUrl){WorldHeight=height});
                }
                if(stops.Count>0||graph.NonTravelAdviceSteps?.Contains(action.Number)==true)continue;
            }
            // Multiple current alternatives are preserved in research. Choose one destination per
            // quest phase, with the supplied order stable; never turn alternatives into mandatory visits.
            foreach(var pin in selected.DistinctBy(pin=>(pin.QuestId,pin.QuestPhase,
                pin.QuestId is >0&&!MainAdvice.NamesDestination(action.Text,pin)?"":pin.Name)))
                result.Add(new(action.Number,pin.Name,pin.MapId,new(pin.X,pin.Y),pin.QuestId??0,pin.QuestPhase,pin.SourceUrl??""));
            if(selected.Count==0)
            {
                // A supported quest-map hint is already a local destination, even when an
                // older research key no longer resolves. It is an area to approach, never
                // an exact spawn or confirmation that an objective has been completed.
                var observed=ObservedDestinations(state,action);
                if(observed.Count==0)break; // Never skip an earlier ungrounded action.
                result.AddRange(observed);
                if(observed.Any(destination=>destination.PartialAction))break;
            }
        }
        return result;
    }
    internal static List<LocalDestination> ObservedDestinations(CharacterState state,ItineraryAction action)
    {
        if(action.Requirements.Count==0||state.MapObservation is not {Status:"available" or "partial"})return [];
        var points=QuestMapLocations.UniqueMarkers(state);
        var result=new List<LocalDestination>();
        foreach(var requirement in action.Requirements.Distinct())
        {
            if(!points.TryGetValue(requirement,out var pin))return result.Select(destination=>destination with{PartialAction=true}).ToList();
            result.Add(ObservedStop(state, action.Number, requirement, pin));
        }
        return result;
    }
    private static LocalDestination ObservedStop(CharacterState state, int number, StepQuestRequirement requirement, MapPoi pin) =>
        new(number, pin.Name, pin.MapId, new(pin.X, pin.Y), requirement.QuestId, requirement.Phase,
            NavigationNetworks.ObservedQuestMapSource) { ObservedAt = state.MapObservation!.ObservedAt };

    // A shorter checklist with the very same unfinished stops is not a new trip.
    // Compare fresh resolved positions and phases, never action numbers or prose alone.
    internal static bool OnlyRemovedCompleted(CharacterState before, CharacterState after, long now)
    {
        if (before.NavigationRefresh is not null || !RouteSources.Available(after)
            || SqliteKnowledgeStore.ClientKey(before) != SqliteKnowledgeStore.ClientKey(after)) return false;
        var old = NextStepChecklist.Current(before,now);
        var next = NextStepChecklist.Current(after,now);
        if (old.Count <= next.Count || !old.Any(c => c.CompletedAt.HasValue)) return false;
        var remaining = old.Where(c => !c.CompletedAt.HasValue).ToArray();
        var current = next.Where(c => !c.CompletedAt.HasValue).ToArray();
        if (remaining.Length == 0 || remaining.Length != current.Length) return false;
        var prior = Destinations(before,now);
        var updated = Destinations(after,now);
        for (int i=0; i<remaining.Length; i++)
        {
            var a = prior.Where(d => d.AdviceStep == remaining[i].Number).ToArray();
            var b = updated.Where(d => d.AdviceStep == current[i].Number).ToArray();
            if (a.Length == 0 || a.Any(d=>d.PartialAction) || b.Any(d=>d.PartialAction)
                || !remaining[i].Requirements.SequenceEqual(current[i].Requirements)
                || !a.Select(Identity).SequenceEqual(b.Select(Identity))) return false;
        }
        return true;
        static object Identity(LocalDestination d) => new { d.MapId, d.Position.X, d.Position.Y, d.QuestId, d.Phase,
            Name = d.QuestId > 0 ? "" : d.Name };
    }

    public static bool NeedsFactResearch(CharacterState state,long now) => NeedsFactResearch(state,now,out _);

    private static bool NeedsFactResearch(CharacterState state,long now,out bool onlyMissingBind)
    {
        onlyMissingBind=false;
        if(!state.NavigationOptions.Enabled)return false;
        if(state.AssessedAt > 0 && NextStepChecklist.UsesLocalPlan(state))return false;
        if(!RouteSources.Available(state))return true;
        var checks=NextStepChecklist.Current(state,now);
        var actions=ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state))
            .Where(action=>action.RequiresDestination&&!checks.Any(check=>check.Number==action.Number&&check.CompletedAt is not null)).ToList();
        var destinations=Destinations(state,now);
        if(MissingSteps(state,now,actions,destinations).Length!=0 || MissingCrossing(state,now,destinations))return true;
        onlyMissingBind=MissingBind(state,now,destinations);
        return onlyMissingBind;
    }

    private static int[] MissingSteps(CharacterState state,long now,List<ItineraryAction> actions,List<LocalDestination> destinations)
    {
        var graph=NavigationReferences.PlanningContext(state,now);
        var matches=ProgressionItineraries.MatchesNetwork(state,graph);
        return actions.Where(action => destinations.Any(d=>d.AdviceStep==action.Number && d.PartialAction)
            || destinations.All(stop=>stop.AdviceStep!=action.Number)
            && !(matches&&graph?.NonTravelAdviceSteps?.Contains(action.Number)==true)).Select(a=>a.Number).ToArray();
    }

    internal static object ResearchScope(CharacterState state,long now)
    {
        var checks=NextStepChecklist.Current(state,now);
        var actions=ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state))
            .Where(a=>a.RequiresDestination && !checks.Any(c=>c.Number==a.Number && c.CompletedAt.HasValue)).ToList();
        var destinations=Destinations(state,now);
        return new {
            missingSteps=MissingSteps(state,now,actions,destinations),
            missingBind=MissingBind(state,now,destinations),
            missingCrossing=MissingCrossing(state,now,destinations),
            resolved=destinations.Where(d=>!d.PartialAction).Select(d=>new {d.AdviceStep,d.QuestId,d.Phase,d.MapId,d.Name})
        };
    }

    private static bool MissingBind(CharacterState state,long now,List<LocalDestination> destinations)
    {
        var graph=NavigationReferences.PlanningContext(state,now);
        // A connected slow crossing is not complete transport evidence when the observed
        // Hearthstone could offer a different departure. Only an existing authorized navigation
        // ticket/manual action can research the missing inn; this check never creates work.
        var stone=TravelNavigation.HearthstoneContext(state,now);
        if(destinations.Any(stop=>stop.MapId!=PlayerMapSnapshot.From(state).MapId)
            &&stone is {Owned:true,ItemId:not null,BindName:not null,ReadyAt:not null,CooldownStatus:"observed" or "retained"}
            &&(graph is null||!TravelEvidence.ApplyHearthstone(graph,state,now).Edges.Any(edge=>edge.Mode=="Hearthstone")))return true;
        return false;
    }

    private static bool Allowed(CharacterState state,LocalTravelEdge edge)
    {
        var character=state.Sections.GetValueOrDefault("character") is {Status:"available" or "partial",Data:{} info}?info:null;
        if(edge.Faction is not ("Any" or "Neutral") && edge.Faction!=character?["faction"]?.ToString())return false;
        if(edge.MinimumLevel>0 && (!int.TryParse(character?["level"]?.ToString(),out var level)||level<edge.MinimumLevel))return false;
        return edge.Quest==0||MapRelevance.PickupAlreadyCompleted(state,edge.Quest);
    }

    internal static IEnumerable<LocalTravelEdge> EligibleEdges(CharacterState state,long now,IReadOnlySet<string> access)
    {
        var data=RouteSources.Travel(state);
        var quoted=new Lazy<HashSet<(string,string)>>(()=>TravelEvidence.CurrentFares(state,now).Select(q=>(q.From,q.To)).ToHashSet());
        return data.Edges.Where(edge=>edge.Requirements.All(access.Contains)&&Allowed(state,edge)
            &&(!edge.RequiresQuote||quoted.Value.Contains((edge.From,edge.To))));
    }

    private static bool MissingCrossing(CharacterState state,long now,List<LocalDestination> destinations)
    {
        var graph=NavigationReferences.PlanningContext(state,now);
        // A missing connection between separate physical continents is a missing transport
        // fact. Missing terrain within a physical map remains entirely local.
        var terrain=RouteSources.Terrain(state);
        var maps=destinations.Select(stop=>terrain.World(stop.MapId,stop.Position)?.Map).OfType<int>().ToList();
        if(int.TryParse(state.Sections.GetValueOrDefault("zone")?.Data?["mapId"]?.ToString(),out var originMap)
            && terrain.World(originMap,new(.5,.5)) is { } origin)maps.Insert(0,origin.Map);
        if(maps.Distinct().Count()<2)return false;
        var links=new List<(int A,int B)>();
        var access=NavigationPlanner.Access(state,now);
        var available=UsableTravelNodes(state,access).ToDictionary(node=>node.Id);
        foreach(var edge in EligibleEdges(state,now,access).Where(edge=>available.ContainsKey(edge.From)&&available.ContainsKey(edge.To)))
            links.Add((available[edge.From].Position.Map,available[edge.To].Position.Map));
        if(graph is not null)foreach(var edge in graph.Edges.Where(edge=>edge.Mode is not ("Walk" or "Mount")))
        {
            var a=graph.Nodes.Single(node=>node.Id==edge.From);var b=graph.Nodes.Single(node=>node.Id==edge.To);
            if(terrain.World(a.MapId,a.Position) is not { } wa||terrain.World(b.MapId,b.Position) is not { } wb)continue;
            links.Add((wa.Map,wb.Map));if(edge.Bidirectional)links.Add((wb.Map,wa.Map));
        }
        for(var i=1;i<maps.Count;i++)
        {
            var reached=new HashSet<int>{maps[i-1]};var pending=new Queue<int>();pending.Enqueue(maps[i-1]);
            while(pending.TryDequeue(out var current))foreach(var link in links.Where(link=>link.A==current))
                if(reached.Add(link.B))pending.Enqueue(link.B);
            if(!reached.Contains(maps[i]))return true;
        }
        return false;
    }
    internal static bool WaitingForItinerary(CharacterState state)
    {
        // A fresh local checklist is independent of historical AI geometry.
        // Keep the assessment gate for retained trips and unresolved context.
        if (state.AssessedAt > 0 && NextStepChecklist.UsesLocalPlan(state)
            && state.Strategy.PendingPresentation is null && !PlayerObjectives.PlanChanged(state)
            && state.Plan.ObservedSteps(state).Any()) return false;
        return NavigationPlanner.AwaitingAssessment(state);
    }

    public static NavigationPresentation Build(CharacterState state,PlayerMapSnapshot snapshot,long now,CancellationToken token=default,bool allowPrevious=false)
    {
        using var measurement=RuntimeMeasurements.Measure("Local route solve");
        using var dataScope=RouteSources.Pin(state);
        NavigationPresentation Empty(string status,bool needs=false,bool complete=false)=>new(NavigationRoute.Empty(status),[],"",[],
            NeedsResearch:needs,Complete:complete,UpdatedAt:state.AssessedAt,LocalDirections:true,RouteDestinationKey:MainAdvice.DestinationKey(state));
        if(!state.NavigationOptions.Enabled)return Empty("Pathfinding disabled.");
        if(!RouteSources.Available(state))return Empty("Native terrain is unavailable for this client.",true);
        var retained=WaitingForItinerary(state);
        if(retained&&!allowPrevious)return Empty("Waiting for the assessed itinerary. Refresh locally to draw the previous itinerary.");
        var terrain=RouteSources.Terrain(state);
        if(snapshot.MapId is not { } originMap||snapshot.Position is not { } originPoint
            ||terrain.World(originMap,originPoint) is not { } origin)return Empty("An observed map position is needed.");
        if(snapshot.WorldHeight is {} originHeight&&double.IsFinite(originHeight)&&Math.Abs(originHeight)<=100000)origin=origin with{Z=originHeight};
        var destinations=Destinations(state,now);
        if (destinations.Count == 0)
        {
            var needsResearch = NeedsFactResearch(state, now);
            return Empty("No verified stop to route to. Use ChatGPT → Update advice to review destinations.", needsResearch, !needsResearch);
        }
        var reference=NavigationReferences.PlanningContext(state,now);
        var access=NavigationPlanner.Access(state,now);
        var nodes=new List<NavigationNode>();var world=new Dictionary<string,TerrainPoint>();var edges=new List<NavigationEdge>();
        var sources=new List<Citation>{new(terrain.SourceTitle,terrain.SourceUrl)};
        var travelData=RouteSources.Travel(state);
        sources.AddRange(travelData.Sources??[]);
        void Add(string id,string name,TerrainPoint position,string source,string accessToken="",int? originMapId=null)
        {
            if(nodes.Any(node=>node.Id==id)||terrain.OnMap(position) is not { } mapped)return;
            nodes.Add(new(id,name,mapped.Map,mapped.Point.X,mapped.Point.Y,source,accessToken)
                {OriginMapId=originMapId??terrain.AreaMap(position)});world[id]=position;
            if(source!=NavigationNetworks.ObservedQuestMapSource&&sources.All(c=>c.Url!=source))sources.Add(new("Sourced destination or travel reference",source));
        }
        Add("local:position","Current route origin",origin,terrain.SourceUrl,originMapId:terrain.PreferZoneFrame?originMap:null);
        if(!world.ContainsKey("local:position"))return Empty("The current position cannot be mapped.");
        var stops=new List<NavigationStop>();var original=new Dictionary<string,LocalDestination>();
        foreach(var destination in destinations)
        {
            if(terrain.World(destination.MapId,destination.Position) is not { } point)break;
            point=point with{Z=destination.WorldHeight};
            var id="local:stop:"+stops.Count;
            Add(id,destination.Name,point,string.IsNullOrWhiteSpace(destination.SourceUrl)?terrain.SourceUrl:destination.SourceUrl,originMapId:destination.MapId);
            if(!world.ContainsKey(id))break;
            stops.Add(new(destination.AdviceStep,id,destination.QuestId,destination.Phase));original[id]=destination;
        }
        if(stops.Count==0)return Empty("The destination map has no bundled coordinate frame.");
        // Public crossings need no learned-flight token; flights still require both learned endpoints.
        var connections=EligibleEdges(state,now,access).ToList();
        var used=connections.SelectMany(edge=>new[]{edge.From,edge.To}).ToHashSet();
        var available=UsableTravelNodes(state,access);
        available.RemoveAll(n=>!used.Contains(n.Id)&&n.Mode!="Flight");
        foreach(var node in available)Add(node.Id,node.Name,node.Position,node.SourceUrl,node.AccessToken,node.MapId);
        foreach(var edge in connections.Where(edge=>world.ContainsKey(edge.From)&&world.ContainsKey(edge.To)))
            edges.Add(new(edge.Id,edge.From,edge.To,edge.Mode,edge.Seconds,edge.CostCopper,edge.Faction,edge.Requirements,[],edge.SourceUrl,
                edge.Notes){BoardingWaitSeconds=edge.BoardingWaitSeconds});
        // Keep verified research for fares, portals, cooldowns and new transport facts, without retaining its old walking geometry.
        if(reference is not null)
        {
            var usable=TravelEvidence.ApplyHearthstone(TravelEvidence.ApplyFares(reference,state,now),state,now);
            foreach(var edge in usable.Edges.Where(edge=>edge.Mode is not ("Walk" or "Mount") && edge.Requirements.All(access.Contains)))
            {
                var a=reference.Nodes.Single(node=>node.Id==edge.From);var b=reference.Nodes.Single(node=>node.Id==edge.To);
                if(edge.Mode=="Flight"&&edge.Requirements.Any(requirement=>travelData.Nodes.Any(node=>node.AccessToken==requirement)
                    &&available.All(node=>node.AccessToken!=requirement)))continue;
                if(terrain.World(a.MapId,a.Position) is not { } wa||terrain.World(b.MapId,b.Position) is not { } wb)continue;
                string Alias(NavigationNode node)=>nodes.FirstOrDefault(n=>node.AccessToken.Length>0&&n.AccessToken==node.AccessToken)?.Id??"reference:"+node.Id;
                var from=Alias(a);var to=Alias(b);Add(from,a.Name,wa,a.SourceUrl,a.AccessToken,a.MapId);Add(to,b.Name,wb,b.SourceUrl,b.AccessToken,b.MapId);
                foreach(var (id,referenceNode) in new[]{(from,a),(to,b)})
                {
                    var index=nodes.FindIndex(node=>node.Id==id);
                    if(index>=0)nodes[index]=nodes[index] with{OriginMapId=referenceNode.MapId,
                        ServiceName=referenceNode.Name,ServiceSourceUrl=referenceNode.SourceUrl};
                }
                if(world.ContainsKey(from)&&world.ContainsKey(to))edges.Add(edge with{Id="reference:"+edge.Id,From=from,To=to});
            }
            sources.AddRange(reference.Sources.Where(source=>sources.All(old=>old.Url!=source.Url)));
        }
        // Connect every planned stop directly to its next stop and to nearby travel endpoints.
        // Every added connection is an actual directed terrain search, never a straight-line connector.
        // An existing mount leg can supply eligibility and duration only on the
        // same sourced corridor. Never use provider geometry to bridge missing cells.
        var mounts=reference?.Edges.Where(e=>e.Mode=="Mount"&&e.HasGroundGeometry
            &&e.Requirements.All(access.Contains)&&e.Requirements.Any(r=>r.StartsWith("spell:",StringComparison.Ordinal)
                ||r.StartsWith("item:",StringComparison.Ordinal))).ToList()??[];
        // At this point only eligible transport links have been added, before any walking edges.
        var arrivals=edges.Select(edge=>edge.To).Concat(edges.Where(edge=>edge.Bidirectional).Select(edge=>edge.From)).ToHashSet();
        var attempts=new HashSet<(string,string)>();
        var pendingWalks=new Dictionary<string,(string From,string To)>();var walkOrdinal=0;
        var areaApproaches=new HashSet<string>();
        var originApproaches=new HashSet<string>();
        var initialWalks=new Dictionary<string,TerrainWalk>();
        bool AllowsArea(string id)=>original.TryGetValue(id,out var destination)
            &&(!terrain.RequiresQuestForAreaApproach||destination.QuestId>0&&destination.Phase=="Objective");
        void Candidate(string a,string b)
        {
            if(a==b||!attempts.Add((a,b))||world[a].Map!=world[b].Map)return;
            var id="bound:"+pendingWalks.Count;pendingWalks[id]=(a,b);
            var lowerBound=terrain.WalkingLowerBound(world[a],world[b]);
            // A nearby start omits the initial gap from travel time. Keep that
            // option in the optimistic search until actual cells resolve the leg.
            if(a=="local:position")lowerBound=Math.Max(0,lowerBound-IRouteTerrain.OriginApproachYards/7d);
            if(AllowsArea(b))lowerBound=Math.Max(0,lowerBound-IRouteTerrain.AreaApproachYards/7d);
            if(mounts.Count!=0)lowerBound=Math.Min(lowerBound,mounts.Min(e=>e.Seconds));
            // These optimistic graph edges exist only during solving. Every selected
            // candidate must be replaced with native cells (or removed) before display.
            edges.Add(new(id,a,b,"Transition",Math.Max(.01,lowerBound),0,"Any",[],[],terrain.SourceUrl,
                "Internal walking lower bound"){LocalJoin=true});
        }
        // The origin's display frame can end before the walk does. Keep all
        // samples on one reversible frame, including on partial approaches.
        (int Map,List<MapPoint> Shape)? ProjectWalk(TerrainWalk walk,int originFrame,int? preferred)
        {
            if(walk.Points.Count==0)return null;
            foreach(var candidate in new int?[]{preferred,originFrame,walk.PathMapId}.OfType<int>().Distinct())
            {
                var points=new List<MapPoint>(walk.Points.Count);
                foreach(var sample in walk.Points)
                {
                    if(terrain.OnMap(sample,candidate) is not {} mapped)break;
                    points.Add(mapped.Point);
                }
                if(points.Count==walk.Points.Count)return (candidate,points);
            }
            return null;
        }
        void Walk(string a,string b)
        {
            token.ThrowIfCancellationRequested();
            // A transfer at the same observed endpoint needs no invented ground geometry.
            if(terrain.SupportsEndpointHandoff&&Math.Abs(world[a].X-world[b].X)<.01&&Math.Abs(world[a].Y-world[b].Y)<.01
                &&(world[a].Z is not {} az||world[b].Z is not {} bz||Math.Abs(az-bz)<=2.5))
            {
                edges.Add(new("handoff:"+walkOrdinal++,a,b,"Transition",.01,0,"Any",[],[],terrain.SourceUrl,
                    "Same mapped endpoint. Confirm the floor before boarding."){LocalJoin=true});
                return;
            }
            var originApproachUsed=false;
            var found=terrain.Find(world[a],world[b],token);
            if(found is null&&a=="local:position"&&terrain.FindOriginApproach(world[a],world[b],token) is {} originApproach)
            {found=originApproach;originApproachUsed=true;}
            var areaApproachUsed=false;
            if(found is null&&AllowsArea(b)
                &&terrain.FindQuestAreaApproach(world[a],world[b],token) is {} approach)
            {found=approach;areaApproachUsed=true;}
            if(found is null&&a=="local:position"&&AllowsArea(b)
                &&terrain.BetweenAreas(world[a],world[b],token) is {} middle)
            {found=middle;originApproachUsed=true;areaApproachUsed=true;}
            var requiresArrival=false;
            // A verified landing can also reach a nearby surface. Never move the
            // arrival point or let an approximate endpoint authorize another ride.
            if(found is null && arrivals.Contains(a) && AllowsArea(b)
                && terrain.FindDestinationApproach(world[a],world[b],token) is {NearbyStart:false} lastWalk)
            {found=lastWalk;areaApproachUsed=true;requiresArrival=true;}
            if(found is null)return;
            var startNode=nodes.Single(node=>node.Id==a);var to=nodes.Single(node=>node.Id==b);
            var preferred=terrain.PreferZoneFrame&&startNode.OriginMapId==to.OriginMapId?startNode.OriginMapId:null;
            if(ProjectWalk(found,startNode.MapId,preferred) is not {} projected)return;
            var (walkMap,shape)=projected;
            // Route nodes are actual snapped surfaces, keeping graph endpoints on their path.
            var first=shape[0];var last=shape[^1];
            var startId="access:"+a+":"+b;var endId="landing:"+a+":"+b;
            if(originApproachUsed)originApproaches.Add(startId+":join");
            if(areaApproachUsed)areaApproaches.Add(endId+":join");
            nodes.Add(startNode with{Id=startId,MapId=walkMap,X=first.X,Y=first.Y});nodes.Add(to with{Id=endId,MapId=walkMap,X=last.X,Y=last.Y,
                Name=areaApproachUsed?to.Name+" — area approach":to.Name});
            // Zero-geometry access edges represent explicitly unmapped sub-cell approaches. They
            // never draw through walls or establish arrival; the path only contains verified cells.
            edges.Add(new(startId+":join",a,startId,"Transition",.01,0,"Any",[],[],terrain.SourceUrl,"Unmapped sub-cell approach"){LocalJoin=true,RequiresTransportArrival=requiresArrival});
            if(shape.Count==1)shape.Add(shape[0]);
            if(a=="local:position")initialWalks["native:"+walkOrdinal]=found;
            var notes=found.Swimming?"Includes swimming. Estimated running-equivalent time.":
                "Native directed terrain path. Estimated walking time.";
            if(terrain.AccessNotice.Length>0)notes+=" "+terrain.AccessNotice;
            edges.Add(new("native:"+walkOrdinal++,startId,endId,"Walk",Math.Max(.01,found.Yards/7),0,"Any",[],shape,terrain.SourceUrl,
                notes,GeometryKind:"Access"){IncludesSwimming=found.Swimming});
            if(!found.Swimming&&!originApproachUsed&&!areaApproachUsed)
            foreach(var ride in mounts)
            {
                var mapped=reference!.Nodes.Single(n=>n.Id==ride.From).MapId;
                var corridor=ride.ShapePoints.Select(p=>terrain.World(mapped,p)).OfType<TerrainPoint>().ToList();
                if(corridor.Count!=ride.ShapePoints.Count||corridor.Any(p=>p.Map!=world[a].Map))continue;
                static bool Close(TerrainPoint x,TerrainPoint y)=>Math.Pow(x.X-y.X,2)+Math.Pow(x.Y-y.Y,2)<=25;
                if(ride.Bidirectional&&Close(corridor[^1],world[a]))corridor.Reverse();
                if(!Close(corridor[0],world[a])||!Close(corridor[^1],world[b]))continue;
                int at=0;
                foreach(var sample in found.Points)
                {
                    if(at+1<corridor.Count&&Close(sample,corridor[at+1]))at++;
                    if(!Close(sample,corridor[at])){at=-1;break;}
                }
                if(at!=corridor.Count-1)continue;
                edges.Add(ride with{Id="mounted:"+edges.Count,From=startId,To=endId,Bidirectional=false,
                    ShapePoints=shape,GeometryKind="Access"});
            }
            edges.Add(new(endId+":join",endId,b,"Transition",.01,0,"Any",[],[],terrain.SourceUrl,"Unmapped sub-cell approach"){LocalJoin=true});
        }
        var terminals=nodes.ToList();var itinerary=new[]{"local:position"}.Concat(stops.Select(stop=>stop.NodeId)).ToList();
        for(var i=1;i<itinerary.Count;i++)Candidate(itinerary[i-1],itinerary[i]);
        var modes=available.ToDictionary(n=>n.Id,n=>n.Mode);
        foreach(var node in terminals)
        {
            var nearby=terminals.Where(other=>other.Id!=node.Id&&world[other.Id].Map==world[node.Id].Map)
                .OrderBy(other=>Math.Pow(world[other.Id].X-world[node.Id].X,2)+Math.Pow(world[other.Id].Y-world[node.Id].Y,2)).ToList();
            var candidates=nearby.Take(4);
            // Dense portal hubs should not crowd out the nearest taxi or dock.
            if(itinerary.Contains(node.Id))
                candidates=candidates.Concat(nearby.Where(n=>modes.ContainsKey(n.Id)).DistinctBy(n=>modes[n.Id]));
            foreach(var other in candidates){Candidate(node.Id,other.Id);Candidate(other.Id,node.Id);}
        }
        var network=new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)??travelData.ClientKey,Math.Max(1,state.AssessedAt),long.MaxValue,nodes,edges,stops,sources,
            reference?.ReservedCopper??0,NavigationNetworks.Fingerprint(RequestedSteps.Text(state)),NavigationNetworks.Goals(state)){NativeRoutes=true, RequestedStepCount=state.RequestedSteps.Count};
        var ceiling=TravelNavigation.PlanningContext(state).MoneyCopper;
        var budget=ceiling is { } money?Math.Max(0,money-StrategicResources.TravelReserve(state,now,network.ReservedCopper)):(long?)null;
        var faction=state.Sections.GetValueOrDefault("character")?.Data?["faction"]?.ToString()??"Unknown";
        NavigationRoute SolveFrom(string start)
        {
            while(true)
            {
                token.ThrowIfCancellationRequested();
                var refined=TravelEvidence.ApplyHearthstone(TravelEvidence.ApplyFares(network with{Nodes=nodes,Edges=edges},state,now),state,now);
                var candidate=NavigationSolver.Find(refined,start,stops.Select(stop=>stop.NodeId).ToList(),budget,faction,access,now:now);
                var selected=candidate.Legs.Select(leg=>leg.Edge.Id).Where(pendingWalks.ContainsKey).Distinct().ToList();
                if(selected.Count==0)return candidate;
                foreach(var id in selected)
                {
                    var (a,b)=pendingWalks[id];pendingWalks.Remove(id);edges.RemoveAll(edge=>edge.Id==id);Walk(a,b);
                }
            }
        }
        var route=SolveFrom("local:position");
        var uncertainStart=false;
        // A unique learned departure may anchor an onward itinerary without
        // claiming the approach, the player's floor or boarding.
        var flightStart=false;
        if(route.Legs.Count==0&&origin.Z is null)
        {
            var nearby=available.Where(n=>n.Mode=="Flight"&&world.ContainsKey(n.Id)&&n.Position.Map==origin.Map
                &&n.Position.Z is not null&&Math.Pow(n.Position.X-origin.X,2)+Math.Pow(n.Position.Y-origin.Y,2)<=24*24).Take(2).ToList();
            if(nearby.Count==1&&terrain.MissingFlightApproach(origin,nearby[0].Position)
                &&SolveFrom(nearby[0].Id) is {} onwardRoute
                &&onwardRoute.Legs.FirstOrDefault() is {Edge.Mode:"Flight"} departure&&departure.From.Id==nearby[0].Id)
            {
                route=onwardRoute with{Conditional=true,Status="Route starts at the flight master. Approach unknown. "+onwardRoute.Status};
                flightStart=uncertainStart=true;
            }
        }
        // Keep a partial approach out of the graph. It cannot connect to a ride.
        bool CanContinueByFlight(LocalTravelNode station)
        {
            var onward=SolveFrom(station.Id);
            return onward.CompletedStops>0 && onward.Legs.FirstOrDefault() is {Edge.Mode:"Flight"} ride
                && ride.From.Id==station.Id;
        }
        var splitCandidates=new List<(TerrainPoint Target,LocalTravelNode? Station)>();
        string? partialNotice=null;
        bool ShowApproach(TerrainWalk walk,string name,string notice)
        {
            var originFrame=nodes.First(n=>n.Id=="local:position").MapId;
            if(ProjectWalk(walk,originFrame,originMap) is not {} projected)return false;
            var (map,shape)=projected;
            uncertainStart=walk.NearbyStart;
            var start=new NavigationNode("approach:start",uncertainStart?"Nearby path start":"Current route origin",map,shape[0].X,shape[0].Y,terrain.SourceUrl);
            var end=new NavigationNode("approach:end",name+" — approach",map,shape[^1].X,shape[^1].Y,terrain.SourceUrl);
            partialNotice=notice;
            var edge=new NavigationEdge("approach:walk",start.Id,end.Id,"Walk",walk.Yards/7,0,"Any",[],shape,
                terrain.SourceUrl,notice,GeometryKind:"Access"){IncludesSwimming=walk.Swimming};
            route=new([new(edge,start,end,1)],edge.Seconds,0,0,stops.Count,notice,true);
            return true;
        }
        // Compare like-for-like partial paths to the first stop. A long transfer
        // must not win merely because the direct walk also ends nearby.
        if (route.Legs.Any(leg=>leg.Edge.RequiresTransportArrival && leg.AdviceStep==1)
            && terrain.FindDestinationApproach(origin,world[stops[0].NodeId],token) is {} direct
            && direct.Yards/7 <= route.Legs.TakeWhile(leg=>leg.AdviceStep==1).Sum(leg=>leg.Edge.Seconds+leg.WaitSeconds))
        {
            var name=original[stops[0].NodeId].Name;
            ShowApproach(direct,name,"Walking option toward "+name+" · ends nearby.");
        }
        if(route.Legs.Count==0 && route.CompletedStops==0)
        {
            double Distance(TerrainPoint p)=>Math.Pow(p.X-origin.X,2)+Math.Pow(p.Y-origin.Y,2);
            var goal=world[stops[0].NodeId];
            if (AllowsArea(stops[0].NodeId)) splitCandidates.Add((goal,null));
            var departures=connections.Where(e=>e.Mode=="Flight").Select(e=>e.From).ToHashSet();
            foreach(var station in available.Where(n=>departures.Contains(n.Id)&&world.ContainsKey(n.Id)&&
                n.Position.Map==origin.Map && IRouteTerrain.StationWalkRange(Distance(n.Position)) &&
                (goal.Map!=origin.Map||Distance(n.Position)<Distance(goal)))
                .OrderBy(n=>Distance(n.Position))
                // A short, unusable approach must not displace a longer eligible one.
                .GroupBy(n=>IRouteTerrain.PartialApproachRange(Distance(n.Position)))
                .SelectMany(group=>group.Take(2)))
            {
                if(terrain.FindFlightApproach(origin,station.Position,token) is not {} walk)
                {
                    if (station.Position.Z!=null && IRouteTerrain.PartialApproachRange(Distance(station.Position)))
                        splitCandidates.Add((station.Position,station));
                    continue;
                }
                if (!CanContinueByFlight(station)) continue;
                if(ShowApproach(walk,station.Name,walk.NearbyStart
                    ? "Only the middle of the walk toward "+station.Name+" is shown. Check both the start and the approach to the flight master."
                    : "Walk toward "+station.Name+". Check the final approach to the flight master."))break;
            }
            if(partialNotice is null&&AllowsArea(stops[0].NodeId)&&terrain.FindDestinationApproach(origin,goal,token) is {} nearby)
            {
                var name=original[stops[0].NodeId].Name;
                ShowApproach(nearby,name,"Walking option toward "+name+" · ends nearby.");
            }
        }
        var gap=false;
        string? splitNotice=null;
        var unresolvedApproach=partialNotice!=null;
        // A newly available partial walk can hide two independently
        // connected sections with a much smaller missing stretch. Compare
        // only a single walk to one objective, never a ride or later stop.
        double? omitted=null;
        static double Separation(TerrainPoint a,TerrainPoint b) =>
            Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
        if (stops.Count==1 && AllowsArea(stops[0].NodeId)
            && route.Legs is [{Edge.LocalJoin:true} firstJoin, {Edge.Mode:"Walk"} legToGoal, {Edge.LocalJoin:true} lastJoin]
            && lastJoin.To.Id==stops[0].NodeId
            && (originApproaches.Contains(firstJoin.Edge.Id) || areaApproaches.Contains(lastJoin.Edge.Id))
            && initialWalks.TryGetValue(legToGoal.Edge.Id,out var partial))
        {
            var target=world[stops[0].NodeId];
            omitted=(originApproaches.Contains(firstJoin.Edge.Id)?Separation(origin,partial.Points[0]):0)
                +(areaApproaches.Contains(lastJoin.Edge.Id)?Separation(target,partial.Points[^1]):0);
            splitCandidates.Add((target,null));
        }
        // Neither section is an edge in the transport graph.
        foreach (var (target,station) in splitCandidates)
        {
            if (omitted==null && (route.Legs.Count!=0 || route.CompletedStops!=0)) break;
            if (terrain.SeparatedWalk(origin,target,token,allowNearby:omitted==null) is not {} pieces
                || omitted is {} length && Separation(pieces.Before.Points[^1],pieces.After.Points[0])>=length
                || ProjectWalk(pieces.Before,originMap,null) is not {} beforeView
                || ProjectWalk(pieces.After,beforeView.Map,null) is not {} afterView || beforeView.Map!=afterView.Map
                || station!=null && !CanContinueByFlight(station)) continue;
            NavigationLeg Part(string id,string from,string to,TerrainWalk part,List<MapPoint> shape)
            {
                var a=new NavigationNode(id+":start",from,beforeView.Map,shape[0].X,shape[0].Y,terrain.SourceUrl);
                var b=new NavigationNode(id+":end",to,beforeView.Map,shape[^1].X,shape[^1].Y,terrain.SourceUrl);
                var edge=new NavigationEdge(id,a.Id,b.Id,"Walk",part.Yards/7,0,"Any",[],shape,
                    terrain.SourceUrl,"Partial walk. Connection between sections unknown.",GeometryKind:"Access")
                    {IncludesSwimming=part.Swimming};
                return new(edge,a,b,1);
            }
            uncertainStart=pieces.Before.NearbyStart;
            var before=Part("gap:before",uncertainStart?"Nearby path start":"Current route origin","End of path",pieces.Before,beforeView.Shape);
            var after=Part("gap:after","Path resumes",station?.Name ?? "Objective area",pieces.After,afterView.Shape);
            splitNotice=station!=null
                ? (uncertainStart?"Check the start of the walk toward ":"Walk toward ")+station.Name+
                    ". Check the gap between the paths and the final approach to the flight master."
                : uncertainStart && pieces.After.NearbyEnd ? "Check both ends of the walk and the gap between the paths."
                : uncertainStart ? "Check the start of the walk and the gap between the paths."
                : pieces.After.NearbyEnd ? "Check the gap between the paths and the final approach to the objective."
                : null;
            route=new([before,after],before.Edge.Seconds+after.Edge.Seconds,0,0,stops.Count,
                "Partial walking route. Time excludes the unverified section.",true);
            gap=unresolvedApproach=true;
            break;
        }
        var approachEnd=route.Legs.FindIndex(leg=>leg.Edge.LocalJoin&&areaApproaches.Contains(leg.Edge.Id));
        if(approachEnd>=0)
        {
            var stopIndex=stops.FindIndex(stop=>stop.NodeId==route.Legs[approachEnd].To.Id);
            var prefix=route.Legs.Take(approachEnd).ToList();
            route=route with{Legs=prefix,CompletedStops=Math.Min(route.CompletedStops,stopIndex),
                Seconds=prefix.Sum(leg=>leg.Edge.Seconds+leg.WaitSeconds),CostCopper=prefix.Any(leg=>leg.Edge.CostCopper<0)?-1:prefix.Sum(leg=>leg.Edge.CostCopper),
                Status="Native path to the quest area; final floor/interaction approach remains unresolved."};
            unresolvedApproach=true;
        }
        var blockedOrigin=route.Legs.Count==0&&route.CompletedStops<stops.Count&&terrain.HasAmbiguousFloor(origin);
        var ambiguousFloor=route.CompletedStops<stops.Count
            &&(blockedOrigin
                ||terrain.HasAmbiguousFloor(world[stops[route.CompletedStops].NodeId]));
        if(ambiguousFloor&&!unresolvedApproach)
            route=route with{Status="Walking path unavailable: overlapping floors need a verified endpoint height."};
        var unresolvedOrigin=uncertainStart||route.Legs.Any(leg=>originApproaches.Contains(leg.Edge.Id));
        // Only adjust the selected walk after solving. A missing step must never
        // make a transport connection cheaper or newly eligible in the graph.
        var nearbyStart=false;
        var indexOfWalk=route.Legs.FindIndex(leg=>initialWalks.ContainsKey(leg.Edge.Id));
        if(indexOfWalk>=0)
        {
            var leg=route.Legs[indexOfWalk];
            var walk=initialWalks[leg.Edge.Id];
            if(walk.NearbyStart&&unresolvedOrigin)
            {
                nearbyStart=uncertainStart=true;
                route=route with{Conditional=true,Status="Route starts nearby. Time excludes the initial approach."};
            }
            else if(walk.PartialFloorApproach&&unresolvedOrigin)
            {
                uncertainStart=true;
                route=route with{Conditional=true,Status="Starting floor uncertain. Time excludes the initial approach."};
            }
            else if(indexOfWalk>0&&route.Legs[indexOfWalk-1] is {Edge.LocalJoin:true} join
                &&terrain.OnwardApproach(origin,walk,token) is {} onward)
            {
                var shape=onward.Points.Select(p=>terrain.OnMap(p,leg.From.MapId)?.Point).OfType<MapPoint>().ToList();
                if(shape.Count==onward.Points.Count)
                {
                    var start=leg.From with{X=shape[0].X,Y=shape[0].Y,Name="Verified approach"};
                    var edge=leg.Edge with{ShapePoints=shape,Seconds=onward.Yards/7,
                        IncludesSwimming=onward.Swimming,
                        Notes=onward.Swimming?"Verified approach includes swimming.":"Verified approach from an uncertain starting floor."};
                    var legs=route.Legs.ToList();
                    legs[indexOfWalk-1]=join with{To=start,Edge=join.Edge with{Notes="Starting floor unverified"}};
                    legs[indexOfWalk]=leg with{From=start,Edge=edge};
                    route=route with{Legs=legs,Conditional=true,Seconds=route.Seconds-leg.Edge.Seconds+edge.Seconds,
                        Status="Partial walking route. Time excludes the approach to the starting floor."};
                    unresolvedOrigin=uncertainStart=true;
                }
            }
            else if(terrain.SplitDetour(walk,token) is {} split)
            {
                List<MapPoint> Project(TerrainWalk walk)=>walk.Points.Select(p=>terrain.OnMap(p,leg.From.MapId)?.Point).OfType<MapPoint>().ToList();
                var before=Project(split.Before);var after=Project(split.After);
                if(before.Count==split.Before.Points.Count&&after.Count==split.After.Points.Count)
                {
                    var left=leg.From with{Id="gap:start",Name="End of verified path",X=before[^1].X,Y=before[^1].Y};
                    var right=leg.To with{Id="gap:end",Name="Path resumes",X=after[0].X,Y=after[0].Y};
                    var first=leg.Edge with{To=left.Id,ShapePoints=before,Seconds=split.Before.Yards/7};
                    var last=leg.Edge with{Id=leg.Edge.Id+":resume",From=right.Id,ShapePoints=after,Seconds=split.After.Yards/7};
                    var missing=new NavigationEdge("gap",left.Id,right.Id,"Transition",0,0,"Any",[],[],terrain.SourceUrl,
                        "Unverified walking connection"){LocalJoin=true};
                    var legs=route.Legs.ToList();
                    legs.RemoveAt(indexOfWalk);
                    legs.InsertRange(indexOfWalk,[new(first,leg.From,left,leg.AdviceStep),
                        new(missing,left,right,leg.AdviceStep),new(last,right,leg.To,leg.AdviceStep)]);
                    route=route with{Legs=legs,Conditional=true,Seconds=route.Seconds-leg.Edge.Seconds+first.Seconds+last.Seconds,
                        Status="Partial walking route. Time excludes the unverified section."};
                    gap=true;
                }
            }
        }
        if(unresolvedOrigin&&!uncertainStart)
        {
            uncertainStart=true;
            route=route with{Conditional=true,Status="Starting floor uncertain. Time excludes the initial approach."};
        }
        var estimated=terrain.AccessNotice.Length>0&&route.Legs.Count>0;
        var swimNotice=route.Legs.TakeWhile(leg=>leg.AdviceStep==route.Legs[0].AdviceStep)
            .Any(leg=>leg.Edge.IncludesSwimming)?"Includes swimming. ":"";
        if(estimated)route=route with{Conditional=true,Status=route.Status+" "+terrain.AccessNotice};
        var paths=GroundPaths(route,state.CharacterId);var lines=new List<string>();
        foreach(var (stop,index) in stops.Take(route.CompletedStops == 0 && unresolvedApproach && paths.Count > 0 ? 1 : route.CompletedStops).Select((stop,index)=>(stop,index)))
        {
            var legs=route.Legs.Where(leg=>leg.AdviceStep==index+1).ToList();
            var transfers=TransportDirections.Rides(legs).Where(leg=>leg.Edge.Mode is not ("Walk" or "Transition"))
                .Select(leg=>$"{leg.Edge.Mode}: {leg.From.Name} → {leg.To.Name}"+(leg.Edge.CostCopper>=0?$" ({leg.Edge.CostCopper} copper)":""));
            var suffix = route.CompletedStops == 0
                ? partialNotice ?? splitNotice ?? "Path ends near the destination. Check the final approach."
                : null;
            if (suffix != null) transfers = transfers.Append(suffix);
            lines.Add($"{stop.AdviceStep}. {nodes.Single(node=>node.Id==stop.NodeId).Name}: "+string.Join("; ",transfers.DefaultIfEmpty("follow the plotted local path")));
        }
        if(stops.FirstOrDefault() is { } next && (route.CompletedStops>0||unresolvedApproach) && original.TryGetValue(next.NodeId,out var destinationPoint))
            paths.Add(new("native:destination",destinationPoint.MapId,destinationPoint.Name,"Route",destinationPoint.Position.X,destinationPoint.Position.Y,
                destinationPoint.SourceUrl==NavigationNetworks.ObservedQuestMapSource?"Game quest map · approximate destination":"Local navigation · sourced destination",
                destinationPoint.SourceUrl==NavigationNetworks.ObservedQuestMapSource?null:destinationPoint.SourceUrl,
                Notes:destinationPoint.ObservedAt>0?$"Quest-map hint observed at {destinationPoint.ObservedAt}; approximate area, not an exact spawn.":null,
                CharacterId:state.CharacterId,NextStep:true,RouteDestination:true));
        var needsFacts=NeedsFactResearch(state,now,out var onlyMissingBind);
        var complete=!gap&&!unresolvedOrigin&&route.CompletedStops==stops.Count&&stops.Count==destinations.Count&&!needsFacts;
        if(retained)route=route with{Status="Previous itinerary. "+route.Status};
        return new(route,paths,string.Join("\n",lines),sources,
            Hearthstone:retained ? null : NavigationPlanner.HearthstoneMarker(route,originMap,originPoint),
            Complete:complete,Retained:retained,NeedsResearch:needsFacts,UpdatedAt:state.AssessedAt,
            DirectionsCurrent:!retained,LocalDirections:true,RouteDestinationKey:MainAdvice.DestinationKey(state))
            {OnlyMissingBind=onlyMissingBind,UnresolvedApproach=unresolvedApproach,UnresolvedOriginApproach=unresolvedOrigin,
                BlockedByOriginFloor=blockedOrigin||route.Legs.Count==0&&route.CompletedStops<stops.Count&&terrain.MissingOriginSurface(origin),
                WalkingGap=gap,LocalRouteNotice=(swimNotice+(gap?splitNotice ?? "Walking path has a gap · check the way ahead."
                :nearbyStart&&unresolvedApproach&&route.CompletedStops==0?"Only the middle of the walk is shown. Check both ends of the path."
                :nearbyStart?"Start at the nearby end of the plotted path."
                :partialNotice!=null?partialNotice
                :uncertainStart&&unresolvedApproach&&route.CompletedStops==0?"Both floors uncertain · only the middle of the walk is shown."
                :flightStart?"Route starts at the nearby flight master. Check the approach."
                :uncertainStart?"Starting floor uncertain · showing the onward path only."
                :unresolvedApproach?"Follow the path to the quest area, then look for your objective."
                :ambiguousFloor?"Walking route unavailable: the floor is uncertain.":estimated?terrain.AccessNotice:"")).Trim()};
    }
}
