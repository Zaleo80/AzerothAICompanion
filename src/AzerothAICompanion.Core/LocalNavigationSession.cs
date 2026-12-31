using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Runs immutable local searches off the UI thread; polling only publishes finished work.</summary>
public sealed class LocalNavigationSession : IDisposable
{
    private string? key;
    private Task<NavigationPresentation>? work;
    private CancellationTokenSource? cancellation;
    private NavigationPresentation? result;
    private TerrainPoint? origin;
    private bool waitingForOrigin;
    private long startedAt;
    private readonly Func<CharacterState,PlayerMapSnapshot,long,CancellationToken,NavigationPresentation>? solve;
    private bool allowPrevious;
    private string? itinerary;
    private bool disposed;
    private readonly LocalRouteProgress progress=new();
    private NavigationPresentation? published;
    private bool replacingPublished;
    private string? resultCharacter;
    private long latestLocationAt;
    public LocalNavigationSession(){}
    internal LocalNavigationSession(Func<CharacterState,PlayerMapSnapshot,long,CancellationToken,NavigationPresentation> solve)=>this.solve=solve;
    internal void Rebase()
    {
        Refresh(drawPrevious:allowPrevious);
        result = null;
        work = null;
        origin = null;
        latestLocationAt = 0;
    }
    public void Refresh(bool drawPrevious=false) {if(disposed)return;key=null; cancellation?.Cancel(); if(!drawPrevious)result=null;published=null;replacingPublished=result is not null;allowPrevious=drawPrevious;if(drawPrevious)latestLocationAt=0;}
    public NavigationPresentation Update(CharacterState state,PlayerMapSnapshot snapshot,long now,bool locationIsCurrent=true)
    {
        if(disposed)return new(NavigationRoute.Empty("Local routing closed."),[],"",[]);
        if(!state.NavigationOptions.Enabled)
        {
            Refresh();work=null;origin=null;itinerary=null;latestLocationAt=0;
            return new(NavigationRoute.Empty("Pathfinding disabled."),[],"",[],LocalDirections:true);
        }
        using var dataScope=RouteSources.Pin(state);
        // Request/assessment timestamps do not change destination intent. Keep a warm plot
        // through advice work and unchanged reassessments, but never across confirmed stops,
        // character/client changes or a changed public coordinate frame.
        var destinations=LocalNavigationPlanner.Destinations(state,now);
        var currentItinerary=JsonSerializer.Serialize(new{state.CharacterId,Client=SqliteKnowledgeStore.ClientKey(state),
            LocalSteps=state.AssessedAt > 0 && NextStepChecklist.UsesLocalPlan(state)
                ? destinations.Select(d=>new {d.QuestId,d.Phase,d.MapId,d.Position}) : null,
            Destinations=MainAdvice.DestinationKey(state),PublicMaps=RouteSources.Revision(state),
            Completed=state.NextStepChecks.Where(check=>check.CompletedAt is not null).Select(check=>check.Key).Distinct().Order(),
            Faction=state.Sections.GetValueOrDefault("character")?.Data?["faction"]?.ToString(),
            Class=state.Sections.GetValueOrDefault("character")?.Data?["classToken"]?.ToString(),
            Eligibility=new{
                Level=state.Sections.GetValueOrDefault("character")?.Data?["level"]?.ToString(),
                Quests=state.Sections.GetValueOrDefault("completedQuests")?.ObservedAt},
            Expired=state.NavigationNetwork?.ExpiresAt<=now},Protocol.Json);
        var sameItinerary=itinerary is null||itinerary==currentItinerary;
        if(itinerary is not null&&itinerary!=currentItinerary)allowPrevious=false;
        itinerary=currentItinerary;
        if(resultCharacter!=state.CharacterId){result=null;published=null;replacingPublished=false;latestLocationAt=0;}
        NavigationPresentation Show(bool transportCurrent=false)
        {
            var shown=progress.Apply(state,snapshot,now,locationIsCurrent);
            if(shown.Paths.Count==0||!LocalNavigationPlanner.WaitingForItinerary(state)
                &&(transportCurrent||!replacingPublished))return shown;
            shown=shown with{Retained=true,Complete=false,DirectionsCurrent=false,NextStop=null,CompletionKey=null,Hearthstone=null};
            return shown with{Text=TransportDirections.For(shown,state,now).Text};
        }
        var olderSnapshot=!PriorityScheduling.IsUnloadedSnapshot(state)&&snapshot.ObservedAt<latestLocationAt;
        if(locationIsCurrent&&!PriorityScheduling.IsUnloadedSnapshot(state)&&snapshot.Position is {Valid:true}
            &&now-snapshot.ObservedAt is >=0 and <=3)latestLocationAt=Math.Max(latestLocationAt,snapshot.ObservedAt);
        void HoldTransport()
        {
            // A pre-boarding movement calculation must never replace a flight already underway.
            if(work is null||work.IsCompletedSuccessfully&&ReferenceEquals(work.Result,published))return;
            cancellation?.Cancel();work=null;
        }
        var stone=TravelNavigation.HearthstoneContext(state,now);
        var position=RouteSources.Available(state)&&snapshot.MapId is { } map&&snapshot.Position is { } point?RouteSources.Terrain(state).World(map,point):null;
        var height=position==null?null:snapshot.HeightOn(position);
        var riding=RidingAccess.Current(state,now);
        var atDeparture=riding!=null && snapshot.MapId==riding.MapId && snapshot.ObservedAt>0
            && now-snapshot.ObservedAt is >=0 and <=120;
        var revision=JsonSerializer.Serialize(new{state.CharacterId,atDeparture,PublicMaps=RouteSources.Revision(state),Client=SqliteKnowledgeStore.ClientKey(state),
            RouteScope=currentItinerary,
            state.Advice.NextSteps,state.AssessedAt,state.Preferences,state.NavigationOptions,state.NextStepChecks,
            Reference=state.NavigationNetwork?.UpdatedAt??state.NavigationNetwork?.ResearchedAt,Expired=state.NavigationNetwork?.ExpiresAt<=now,
            AwaitingAssessment=LocalNavigationPlanner.WaitingForItinerary(state),Destinations=destinations,
            Entrances=destinations.Where(d=>d.Area!=null||d.Alternatives!=null).Select(d=>new{d.Area,d.Alternatives}),
            Access=NavigationPlanner.Access(state,now).Order().ToList(),
            Fares=TravelEvidence.CurrentFares(state,now).Select(fare=>new{fare.From,fare.To,fare.CostCopper}),
            Budget=TravelNavigation.PlanningContext(state).MoneyCopper,
            Faction=state.Sections.GetValueOrDefault("character")?.Data?["faction"]?.ToString(),
            Hearthstone=new{stone.BindName,stone.BindMapId,stone.Owned,stone.ReadyAt,stone.CooldownStatus,
                Ready=stone.ReadyAt<=now,AtBind=result?.ReturnHome is {} home && snapshot.MapId==home.MapId},
            HasPosition=snapshot.Position is not null,WorldHeight=height},Protocol.Json);
        if(olderSnapshot)
        {
            // Coordinate expiry must not rebase onto an older saved origin, but it also must
            // not bypass changed advice, checklist confirmations or finished local work.
            if(sameItinerary&&key==revision&&result is not null
                &&work?.IsCompletedSuccessfully==true&&ReferenceEquals(published,work.Result)
                &&(state.NavigationNetwork is null||state.NavigationNetwork.ExpiresAt>now))return Show();
            snapshot=snapshot with{MapId=null,Position=null,WorldHeight=null,HeightWorld=null};
            position=null;
        }
        if(position is not null)position=position with{Z=height};
        if(sameItinerary&&result is not null&&NavigationLocations.Carried(state,now)==true&&state.NavigationOptions.Enabled
            &&(state.NavigationNetwork is null||state.NavigationNetwork.ExpiresAt>now))
        {HoldTransport();return Show(transportCurrent:true) with{Retained=result.Retained||LocalNavigationPlanner.WaitingForItinerary(state)};}
        if(sameItinerary&&result is not null&&state.NavigationOptions.Enabled)
        {
            var travelling=progress.Apply(state,snapshot,now,locationIsCurrent);
            if(progress.TransportActive&&(state.NavigationNetwork is null||state.NavigationNetwork.ExpiresAt>now))
            {HoldTransport();return travelling with{Retained=result.Retained||LocalNavigationPlanner.WaitingForItinerary(state)};}
        }
        // Publish a finished first plot before movement can discard it and start another search.
        // A map crossing or changed plan still invalidates the old calculation immediately.
        // Take one completion snapshot. A solve finishing mid-poll must get a chance to
        // publish below before movement can replace it on the next poll.
        var calculating = work is { IsCompleted: false };
        var completed = calculating ? null : work;
        var firstPlotReady = result is null && key == revision && completed?.IsCompletedSuccessfully == true
            && completed.Result.Paths.Count > 0;
        // A short walk can clear a missing or stacked surface. Only reconsider a failed start
        // on fresh movement, keeping the normal pacing and all usable plots.
        var distance=locationIsCurrent&&now-snapshot.ObservedAt is >=0 and <=3&&!PriorityScheduling.IsUnloadedSnapshot(state)
            &&completed?.IsCompletedSuccessfully==true&&completed.Result.BlockedByOriginFloor?8:80;
        var moved=!firstPlotReady&&position is not null&&origin is not null&&position.Map==origin.Map&&now-startedAt>=10
            && !progress.TransportActive&&!calculating&&Math.Pow(position.X-origin.X,2)+Math.Pow(position.Y-origin.Y,2)>distance*distance;
        moved|=position is not null&&origin is not null&&position.Map!=origin.Map&&!progress.TransportActive&&!calculating;
        // A changed itinerary may have been cleared while only an expired fallback was available.
        moved|=position is not null&&origin is null&&(waitingForOrigin||completed is not null);
        if(key!=revision||moved)
        {
            cancellation?.Cancel();cancellation?.Dispose();cancellation=new();
            if(key!=revision)
            {
                var money=TravelNavigation.PlanningContext(state).MoneyCopper;
                var reserve=StrategicResources.TravelReserve(state,now,state.NavigationNetwork?.ReservedCopper??0);
                var access=NavigationPlanner.Access(state,now);
                var unsafeRoute=result is not null&&(!atDeparture && (result.FlightOption ||
                    result.Route.Legs.Any(l=>l.Edge.Mode=="PersonalFlight" || l.Edge.Id.StartsWith("local:ride:",StringComparison.Ordinal)
                        || l.Edge.Requirements.Any(r=>r.StartsWith("mounted-swim:",StringComparison.Ordinal))))
                    ||result.Route.KnownCostCopper>0
                    &&(money is null||result.Route.KnownCostCopper>Math.Max(0,money.Value-reserve))
                    ||result.Route.Legs.Any(leg=>!leg.Edge.Requirements.All(access.Contains)));
                // A game map correction leaves the advice identity unchanged. Never retain a
                // line and destination cross pointing elsewhere while awaiting a usable origin.
                var previous=result?.Paths.FirstOrDefault(pin=>pin.RouteDestination);
                var corrected=previous is not null&&destinations.FirstOrDefault() is {} next
                    &&(previous.MapId!=next.MapId||previous.X!=next.Position.X||previous.Y!=next.Position.Y);
                if(!sameItinerary||unsafeRoute||corrected||result?.ReturnHome is {} transfer &&
                    (snapshot.MapId==transfer.MapId || !transfer.Ready(state,now)))result=null;
                replacingPublished=result is not null;
                published=null;
            }
            key=revision;origin=position;startedAt=now;var token=cancellation.Token;var drawPrevious=allowPrevious;
            waitingForOrigin=snapshot.Position is null;
            resultCharacter=state.CharacterId;
            work=Task.Run(()=>solve is null?LocalNavigationPlanner.Build(state,snapshot,now,token,drawPrevious):solve(state,snapshot,now,token),token);
        }
        if(work?.IsCompletedSuccessfully==true&&!ReferenceEquals(published,work.Result))
        {
            published=work.Result;
            // An empty pending/failed local result is not replacement geometry. A first
            // plot and a genuinely completed empty itinerary may still publish normally.
            var markerOnly=published.Route.Legs.Count==0 && published.Paths.Any(p=>p.RouteDestination);
            if(result is null||result.Paths.Count==0||published.Paths.Count>0&&(!markerOnly||result.Route.Legs.Count==0)||published.Complete)
            {
                result=published;progress.Reset(result);
                replacingPublished=false;
                if(result.Paths.Count>0&&!result.Retained)allowPrevious=true;
            }
        }
        if(result is not null)return Show();
        var status=work?.IsFaulted==true ? "Local route unavailable: "+work.Exception!.GetBaseException().Message : "Calculating route locally…";
        return new(NavigationRoute.Empty(status),[],"",[],UpdatedAt:state.AssessedAt,LocalDirections:true);
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        var source=cancellation;cancellation=null;source?.Cancel();source?.Dispose();
    }
}
