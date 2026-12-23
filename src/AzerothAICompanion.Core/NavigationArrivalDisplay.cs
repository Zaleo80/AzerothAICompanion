using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Hides reached travel geometry locally, without completing interactions or changing the plan.</summary>
public sealed class NavigationArrivalDisplay
{
    public const double RadiusYards=2;
    private string? context;
    private readonly HashSet<string> reached=[];

    public NavigationPresentation Apply(CharacterState? state,NavigationPresentation plan,PlayerMapSnapshot snapshot,long now,bool locationIsCurrent,
        string? journeyId = null)
    {
        var key=state is null?null:state.CharacterId+":"+SqliteKnowledgeStore.ClientKey(state)+":"+state.AssessedAt+":"+NavigationNetworks.Fingerprint(RequestedSteps.Text(state))+":"+journeyId;
        if(context!=key){context=key;reached.Clear();}
        if(state is null || !state.NavigationOptions.Enabled)return plan;
        foreach(var destination in plan.Paths.Where(p=>p.RouteDestination && p.NavigationStopKey is not null))
        {
            var position=destination.Geometry=="Path"?destination.ShapePoints?.LastOrDefault():new(destination.X,destination.Y);
            if(position is not null && IsNear(state,snapshot,destination.MapId,position,now,locationIsCurrent))
                reached.Add(destination.NavigationStopKey!);
        }
        if(!plan.Paths.Any(p=>p.NavigationStopKey is {} stop && reached.Contains(stop)))return plan;
        bool Hidden(MapPoi path)=>path.NavigationStopKeys is {Count:>0} uses?uses.All(reached.Contains)
            :path.NavigationStopKey is {} stop && reached.Contains(stop);
        return plan with{Paths=plan.Paths.Where(p=>!Hidden(p)).Select(p=>p.RouteDestination && p.NavigationStopKey is {} stop && reached.Contains(stop)
            ?p with{RouteDestination=false}:p).ToList(),Join=null,Hearthstone=null};
    }

    public static bool IsNear(CharacterState state,PlayerMapSnapshot snapshot,int mapId,MapPoint destination,long now,bool locationIsCurrent)
    {
        if(!locationIsCurrent || now-snapshot.ObservedAt is <0 or >3 || snapshot.MapId!=mapId || snapshot.Position is not {Valid:true} position
            || !destination.Valid || state.MapObservation is not {Status:"available" or "partial",Data:{} data}
            || Number(data["mapId"])!=mapId || data["worldSize"] is not JsonObject size
            || Number(size["width"]) is not {} width || width is <=0 or >=1000000
            || Number(size["height"]) is not {} height || height is <=0 or >=1000000)return false;
        var x=(position.X-destination.X)*width;var y=(position.Y-destination.Y)*height;
        return x*x+y*y<=RadiusYards*RadiusYards;
    }
    private static double? Number(JsonNode? node)
    {
        if(node is not JsonValue value)return null;
        if(value.TryGetValue<double>(out var number))return double.IsFinite(number)?number:null;
        if(value.TryGetValue<int>(out var integer))return integer;
        return value.TryGetValue<long>(out var wide)?wide:null;
    }
}
