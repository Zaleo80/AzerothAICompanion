namespace AzerothAICompanion.Core;

public sealed record NavigationTravelProgress(bool InTransit=false,bool AtAction=false,string? LocationName=null,NavigationNode? ActionNode=null);

/// <summary>In-memory travel progress only. Arrival never completes a quest or checklist action.</summary>
internal sealed class LocalRouteProgress
{
    private NavigationPresentation? plan;
    private int cursor,segment;
    private bool armed,departed,outsideArrival,carrierSeen,atAction;
    private string? actionLocation;
    private NavigationNode? actionNode;
    private long latestAt,armedAt;
    private const double ArrivalYards=16;
    internal bool TransportActive=>armed&&departed;
    internal void Reset(NavigationPresentation value)
    {plan=value;cursor=segment=0;armed=departed=outsideArrival=carrierSeen=atAction=false;actionLocation=null;actionNode=null;latestAt=armedAt=0;}
    internal static bool IsTransport(NavigationLeg leg)=>leg.Edge.Mode is not ("Walk" or "Mount")&&!leg.Edge.LocalJoin;
    internal NavigationPresentation Apply(CharacterState state,PlayerMapSnapshot snapshot,long now,bool locationIsCurrent)
    {
        if(plan is null)throw new InvalidOperationException("No local route has been published.");
        if(plan.Paths.Count==0)return plan;
        var fresh=locationIsCurrent&&!PriorityScheduling.IsUnloadedSnapshot(state)&&snapshot.Position is {Valid:true}
            &&snapshot.MapId is not null&&now-snapshot.ObservedAt is >=0 and <=3&&snapshot.ObservedAt>=latestAt;
        var carried=NavigationLocations.Carried(state,now);
        double? Distance(NavigationNode node)=>snapshot.MapId is {} map&&snapshot.Position is {} point
            ?NavigationLocations.Distance(state,map,point,node.MapId,node.Position):null;
        if(fresh&&!atAction)
        {
            latestAt=snapshot.ObservedAt;
            if(carried==true&&NavigationLocations.Carried(state,now,taxiOnly:true)==true&&cursor<plan.Route.Legs.Count)
            {
                var taxi=plan.Route.Legs.Select((leg,index)=>(leg,index)).Skip(cursor)
                    .TakeWhile(item=>item.leg.AdviceStep==plan.Route.Legs[cursor].AdviceStep)
                    .FirstOrDefault(item=>IsTransport(item.leg));
                if(taxi.leg?.Edge.Mode=="Flight")
                {cursor=taxi.index;segment=0;armed=departed=carrierSeen=true;if(armedAt==0)armedAt=snapshot.ObservedAt;}
            }
            while(cursor<plan.Route.Legs.Count)
            {
                var leg=plan.Route.Legs[cursor];var end=TransportDirections.RideEnd(plan.Route.Legs,cursor);
                var to=Distance(plan.Route.Legs[end].To);var reached=false;
                if(IsTransport(leg) && leg.Edge.Mode!="PersonalFlight")
                {
                    var from=Distance(leg.From);
                    if(!armed&&(leg.Edge.FromAnywhere||from is <=24))
                    {armed=true;armedAt=snapshot.ObservedAt;outsideArrival=to is >ArrivalYards;}
                    if(armed)
                    {
                        outsideArrival|=to is >ArrivalYards;
                        carrierSeen|=carried==true;departed|=carried==true||from is >48;
                        reached=snapshot.ObservedAt>armedAt&&to is <=ArrivalYards&&carried!=true
                            &&(outsideArrival||carrierSeen&&carried==false);
                        var duration=leg.Edge.Seconds;
                        for(var i=cursor+1;i<=end;i++)duration+=plan.Route.Legs[i].Edge.Seconds;
                        if(!reached&&carried!=true&&now-armedAt>Math.Clamp(duration*3+120,120,3600))
                            armed=departed=false;
                        if(carrierSeen&&carried==false&&to is >ArrivalYards)armed=departed=false;
                    }
                }
                else
                {
                    reached=to is <=ArrivalYards;
                    if(!reached&&leg.Edge.HasGroundGeometry)AdvanceSegment(state,snapshot,leg);
                }
                if(!reached)break;
                var previous=plan.Route.Legs[end];cursor=end+1;segment=0;armed=departed=outsideArrival=carrierSeen=false;
                // Stops are interaction boundaries. Merely walking here cannot confirm their action.
                if(cursor==plan.Route.Legs.Count||plan.Route.Legs[cursor].AdviceStep!=previous.AdviceStep)
                {atAction=!(plan.UnresolvedApproach&&cursor==plan.Route.Legs.Count);
                    actionLocation=atAction?previous.To.Name:null;actionNode=atAction?previous.To:null;break;}
            }
        }
        var remaining=plan.Route.Legs.Skip(cursor).ToList();
        if(segment>0&&remaining.FirstOrDefault() is {Edge.HasGroundGeometry:true} first)
        {
            var shape=first.Edge.ShapePoints.Skip(segment).ToList();
            remaining[0]=first with{From=first.From with{X=shape[0].X,Y=shape[0].Y},Edge=first.Edge with{ShapePoints=shape}};
        }
        var route=plan.Route with{Legs=remaining};
        // A walk can finish calculating after the player has already reached its
        // destination without passing the proposed start. Hide only that drawing.
        var nearDestination=fresh&&carried!=true&&!TransportActive
            &&plan.Paths.FirstOrDefault(p=>p.RouteDestination) is {} goal
            &&NavigationArrivalDisplay.IsNear(state,snapshot,goal.MapId,new(goal.X,goal.Y),now,locationIsCurrent)
            &&!remaining.TakeWhile(leg=>leg.AdviceStep==remaining[0].AdviceStep).Any(IsTransport);
        var paths=atAction||nearDestination?[]:LocalNavigationPlanner.GroundPaths(route,state.CharacterId);
        paths.AddRange(plan.Paths.Where(path=>path.Geometry!="Path"));
        var home=plan.ReturnHome is {} option && option.Ready(state,now) && !plan.Retained
            && snapshot.MapId!=option.MapId && !carrierSeen && !departed ? option : null;
        var shown=plan with{Route=route,Paths=paths,ReturnHome=home,
            Hearthstone=home?.Marker ?? (!atAction && remaining.Any(leg=>leg.Edge.Mode=="Hearthstone") ? plan.Hearthstone : null),
            TravelProgress=new(carried==true&&armed,atAction,actionLocation,actionNode),NextStop=null,CompletionKey=null};
        return shown with{Text=TransportDirections.For(shown,state,now).Text};
    }
    private void AdvanceSegment(CharacterState state,PlayerMapSnapshot snapshot,NavigationLeg leg)
    {
        if(snapshot.MapId is not {} map||snapshot.Position is not {} point)return;
        var shape=leg.Edge.ShapePoints;var best=double.MaxValue;var nearest=segment;
        // Only the current directed line can advance; intersections on later legs do not skip actions.
        if(!RouteSources.Available(state))return;
        var terrain=RouteSources.Terrain(state);
        var here=terrain.World(map,point);
        for(var i=segment;i<shape.Count-1;i++)
        {
            var a=terrain.World(leg.From.MapId,shape[i]);
            var b=terrain.World(leg.From.MapId,shape[i+1]);
            if(here is null||a is null||b is null||here.Map!=a.Map||a.Map!=b.Map)continue;
            var dx=b.X-a.X;var dy=b.Y-a.Y;var length=dx*dx+dy*dy;
            var t=length==0?0:Math.Clamp(((here.X-a.X)*dx+(here.Y-a.Y)*dy)/length,0,1);
            var distance=Math.Sqrt(Math.Pow(here.X-a.X-t*dx,2)+Math.Pow(here.Y-a.Y-t*dy,2));
            if(distance+0.01>=best)continue;best=distance;nearest=i;
        }
        if(best<=24)segment=Math.Max(segment,nearest);
    }
}
