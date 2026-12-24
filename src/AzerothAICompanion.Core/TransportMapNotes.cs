namespace AzerothAICompanion.Core;

public sealed record MapTravelNote(string Key, string Text, MapPoint? Position, string Mode,
    int? OpenMapId = null, bool Arrival = false, bool InTransit = false, bool ReturnToDeparture = false,string? PoiId=null);

/// <summary>Projects selected-route endpoints, never a guessed transport trajectory or a new destination.</summary>
public static class TransportMapNotes
{
    public static List<MapTravelNote> OnMap(TransportNotice notice,CharacterState? state,MapHierarchy hierarchy,int mapId)
    {
        if(state is null||!state.NavigationOptions.Enabled)return [];
        bool Ancestor(int source,int target)
        {
            var seen=new HashSet<int>();
            for(var i=0;i<16&&seen.Add(source);i++)
            {
                if(source==target)return true;
                if(hierarchy.Find(source)?.ParentMapId is not {} parent)break;
                source=parent;
            }
            return false;
        }
        int Region(NavigationNode node)=>NavigationLocations.MapId(state,node)??node.OriginMapId??node.MapId;
        MapPoint? Position(NavigationNode node)
        {
            var region=Region(node);
            // Artwork can overlap adjacent zones. Only the endpoint's actual region or its
            // ancestor/child map may show an endpoint; overlap never creates an arrival pin.
            if(!Ancestor(region,mapId)&&!Ancestor(mapId,region))return null;
            var projected = hierarchy.VisiblePosition(node.Position,node.MapId,mapId);
            if (projected is not null || region != mapId || !RouteSources.Available(state)) return projected;
            // Some zones have no rectangular parent transform. Use only a reversible native frame.
            var terrain = RouteSources.Terrain(state);
            return terrain.PreferZoneFrame && terrain.World(node.MapId,node.Position) is {} world
                && terrain.OnMap(world,mapId) is {} local && local.Map == mapId ? local.Point : null;
        }
        var result=new List<MapTravelNote>();
        string? PoiId(NavigationNode node)
        {
            if (!RouteSources.Available(state)) return null;
            var data=RouteSources.Travel(state);
            var id=data.MapPoints?.FirstOrDefault(pin=>pin.Id==node.Id)?.Id;
            id??=data.Nodes.FirstOrDefault(point=>point.Id==node.Id)?.MapPoiId;
            id??=data.Edges.FirstOrDefault(edge=>edge.To==node.Id&&edge.DestinationPoiId.Length>0)?.DestinationPoiId;
            id??=data.Nodes.FirstOrDefault(point=>point.Id==node.Id&&point.Mode=="Tram") is {} tram
                ?data.MapPoints?.FirstOrDefault(pin=>pin.Category=="Tram"&&pin.MapId==tram.MapId)?.Id:null;
            return id??(node.AccessToken.StartsWith("flight:",StringComparison.Ordinal)?node.AccessToken:null);
        }
        foreach(var note in notice.MapNotes??[])
        {
            var position=Position(note.Anchor);
            var title=note.Title??note.Text.Split('\n')[0].TrimEnd('\r');
            var departureMap=Region(note.Anchor);
            var arrivalMap=note.Arrival is {} destination?Region(destination):(int?)null;
            var arrivalPosition=note.Arrival is {} end?Position(end):null;
            var key=note.Anchor.Id+":"+note.Arrival?.Id;
            if(position is not null||note.InTransit)
                result.Add(new(key,title,position,note.Mode,arrivalMap is {} id&&id!=mapId?id:null,InTransit:note.InTransit,PoiId:PoiId(note.Anchor)));
            else if(arrivalPosition is null)
            {
                // Browsing another map needs only a small local return link, not a second
                // floating copy of the complete departure instructions.
                result.Add(new(key,note.Arrival is null?"Open destination map":"Open departure map",null,note.Mode,
                    departureMap!=mapId?departureMap:null,ReturnToDeparture:note.Arrival is not null));
            }
            if(note.Arrival is {} arrival&&arrivalPosition is not null)
            {
                var region=NavigationLocations.MapName(state,note.Anchor)??hierarchy.Find(departureMap)?.Name;
                var place=note.Anchor.Name.Split(',')[0].Trim();
                var location=string.IsNullOrWhiteSpace(region)?note.Anchor.Name
                    :region.Equals(place,StringComparison.OrdinalIgnoreCase)||region.StartsWith(place+" ",StringComparison.OrdinalIgnoreCase)
                        ||note.Anchor.ServiceName==note.Anchor.Name?region:place+", "+region;
                result.Add(new("arrival:"+key,(note.Retained?"Previous route · ":"")+"Departure: "+location,
                    arrivalPosition,note.Mode,departureMap!=mapId?departureMap:null,Arrival:true,ReturnToDeparture:true,PoiId:PoiId(arrival)));
            }
        }
        // On a transfer map, unrelated off-map links must not crowd the
        // clickable departure and arrival labels. Else keep one way back.
        return result.Any(n=>n.Position is not null || n.InTransit)
            ? result.Where(n=>n.Position is not null || n.InTransit).ToList()
            : result.Take(1).ToList();
    }
}
