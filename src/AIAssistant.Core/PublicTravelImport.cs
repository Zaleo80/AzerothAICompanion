using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace AIAssistant.Core;

internal static class PublicTravelImport
{
    internal static LocalTravelData Convert(ZipArchive source,string prefix,string client,string commit,List<TerrainFrame> frames,IReadOnlyDictionary<int,string> names)
    {
        string Text(string name)=>PublicTerrainImport.Text(source.GetEntry(prefix+"Data/"+name+".lua")??throw new InvalidDataException("Missing public transport data: "+name));
        var taxi=new PublicLuaData(Text("Taxi"));var taxiNodes=taxi.Read("ns.TaxiNodes");var taxiPaths=taxi.Read("ns.TaxiPaths");
        var zones=new PublicLuaData(Text("Zones")).Read("ns.Zones");var cells=new PublicLuaData(Text("ZoneCells")).Read("ns.ZoneCells");
        var routesText=Text("Routes");var routes=new PublicLuaData(routesText);var rawDocks=routes.Read("ns.Docks");var rawRoutes=routes.Read("ns.Routes");
        var portals=new PublicLuaData(Text("Portals")).Read("ns.Portals");
        using var displayStream=typeof(PublicTravelImport).Assembly.GetManifestResourceStream("Travel.map-hierarchy.json")!;
        var displayMaps=JsonSerializer.Deserialize<MapHierarchyReference>(displayStream,Protocol.Json)!.Maps.Select(map=>map.MapId).ToHashSet();
        var url="https://github.com/cjber/shortest-path-forever/blob/"+commit+"/Data/";
        static TerrainPoint Position(PublicLuaTable row)=>new((int)row.Number("map"),row.Number("x"),row.Number("y"),row.Fields.ContainsKey("z")?row.Number("z"):null);
        static double Distance(TerrainPoint a,TerrainPoint b)=>a.Map==b.Map?Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)):double.PositiveInfinity;
        int? Zone(TerrainPoint point)
        {
            if(cells.Fields.GetValueOrDefault(point.Map.ToString(CultureInfo.InvariantCulture)) is not PublicLuaTable grid)return null;
            var column=(int)Math.Floor(point.X/64)-grid.Number("i0");var row=(int)Math.Floor(point.Y/64)-grid.Number("j0");var columns=grid.Table("columns").Items;
            if(column<0||column>=columns.Count||row<0)return null;var runs=((string)columns[(int)column]).Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(value=>int.Parse(value,CultureInfo.InvariantCulture)).ToArray();
            if(runs.Length%2!=0)throw new InvalidDataException("Invalid public zone raster.");
            for(var i=0;i<runs.Length;i+=2){if(row<runs[i+1])return runs[i]==0?null:runs[i];row-=runs[i+1];}return null;
        }
        TerrainFrame? Frame(TerrainPoint point)
        {
            var region=Zone(point);var exact=frames.FirstOrDefault(frame=>frame.Id==region&&frame.Map==point.Map);if(exact is not null)return exact;
            var matches=frames.Where(frame=>frame.Map==point.Map&&point.X>=frame.MinX&&point.X<=frame.MaxX&&point.Y>=frame.MinY&&point.Y<=frame.MaxY).ToList();
            var visible=matches.Where(frame=>displayMaps.Contains(frame.Id)).ToList();
            return visible.Count==1?visible[0]:matches.Count==1?matches[0]:null;
        }
        string Name(int map)=>names.GetValueOrDefault(map,"Map "+map);
        string FactionOf(PublicLuaTable row,TerrainFrame frame)
        {
            var city=zones.Fields.GetValueOrDefault(frame.Id.ToString(CultureInfo.InvariantCulture)) as PublicLuaTable;var faction=row.Text("faction",city?.Text("city")??"");
            if(faction.Length>0)return faction;
            var target=zones.Fields.FirstOrDefault(zone=>row.Text("name")=="Portal to "+Name(int.Parse(zone.Key,CultureInfo.InvariantCulture))&&((PublicLuaTable)zone.Value).Text("city").Length>0);
            return (target.Value as PublicLuaTable)?.Text("city")??"";
        }
        MapPoi Pin(string id,string name,string mode,TerrainPoint point,TerrainFrame frame,string faction,string sourceUrl,string notes,string? classToken=null)=>new(id,frame.Id,name,mode,
            (frame.MaxY-point.Y)/(frame.MaxY-frame.MinY),(frame.MaxX-point.X)/(frame.MaxX-frame.MinX),"Forever reference · downloaded transport",sourceUrl,notes,Faction:faction,ClassToken:classToken);
        var nodes=new List<LocalTravelNode>();var edges=new List<LocalTravelEdge>();var points=new List<MapPoi>();
        foreach(var (id,value) in taxiNodes.Fields)
        {
            var row=(PublicLuaTable)value;var p=Position(row);if(frames.All(frame=>frame.Map!=p.Map))continue;
            nodes.Add(new("spf:flight:"+id,row.Text("name"),p,"flight:"+id,row.Text("class"),row.Text("faction","Any"),SourceUrl:url+"Taxi.lua",MapId:Frame(p)?.Id));
        }
        var byId=nodes.ToDictionary(node=>node.Id);
        for(var index=0;index<taxiPaths.Items.Count;index++)
        {
            var row=(PublicLuaTable)taxiPaths.Items[index];var a="spf:flight:"+row.Number("from").ToString(CultureInfo.InvariantCulture);var b="spf:flight:"+row.Number("to").ToString(CultureInfo.InvariantCulture);
            if(!byId.ContainsKey(a)||!byId.ContainsKey(b))continue;var path=row.Table("points").Items.Cast<double>().ToList();if(path.Count%3!=0)throw new InvalidDataException("Invalid public flight geometry.");var distance=0d;
            for(var i=3;i<path.Count;i+=3)if(path[i]==path[i-3])distance+=Math.Sqrt(Math.Pow(path[i+1]-path[i-2],2)+Math.Pow(path[i+2]-path[i-1],2));
            var factions=new[]{byId[a].Faction,byId[b].Faction}.Where(faction=>faction is not ("Any" or "Neutral")).Distinct().ToList();if(factions.Count>1)continue;
            edges.Add(new("spf:flight-link:"+index,a,b,"Flight",Math.Max(1,distance/32),-1,factions.FirstOrDefault()??"Any",[byId[a].AccessToken,byId[b].AccessToken],url+"Taxi.lua","Public flight geometry; duration estimated and fare unknown."));
        }
        var flightNodes=nodes.ToList();var docks=new Dictionary<int,LocalTravelNode>();var moorings=new Dictionary<int,TerrainPoint>();
        for(var i=0;i<rawDocks.Items.Count;i++)
        {
            var dock=(PublicLuaTable)rawDocks.Items[i];var point=Position(dock.Fields.GetValueOrDefault("walk") as PublicLuaTable??dock);var frame=Frame(point);if(frame is null)continue;
            var nearest=flightNodes.OrderBy(node=>Distance(node.Position,point)).FirstOrDefault();var name=nearest is not null&&Distance(nearest.Position,point)<=600?nearest.Name:Name(frame.Id);
            docks[i+1]=new("spf:dock:"+(i+1),name,point,SourceUrl:url+"Routes.lua",MapId:frame.Id);moorings[i+1]=Position(dock);
        }
        // Retain the existing sourced retired-service review; raw client records can outlive a service.
        using var reviewStream=typeof(PublicTravelImport).Assembly.GetManifestResourceStream("Travel.fixed-transport-review.json")!;
        using var review=JsonDocument.Parse(reviewStream);var excluded=review.RootElement.GetProperty("excludedRoutes").EnumerateArray().Select(entry=>entry.GetProperty("id").GetInt32().ToString(CultureInfo.InvariantCulture)).ToHashSet();
        foreach(var (id,value) in rawRoutes.Fields)
        {
            if(excluded.Contains(id))continue;var row=(PublicLuaTable)value;
            if(row.Fields.Keys.Except(["kind","faction","period","stops","frames"]).Any())throw new InvalidDataException("Public crossing conditions changed; previous data remains available.");
            var mode=row.Text("kind") switch{"boat"=>"Boat","zeppelin"=>"Zeppelin",_=>throw new InvalidDataException("Unknown public transport mode.")};
            var faction=row.Text("faction","Any");var stops=row.Table("stops").Items.Cast<PublicLuaTable>().Select(stop=>(int)stop.Number("dock")).ToList();
            var path=row.Table("frames").Items.Cast<PublicLuaTable>().Select(frame=>new TerrainPoint((int)(double)frame.Items[2],(double)frame.Items[3],(double)frame.Items[4])).ToList();
            if(stops.Count is <2 or >30||path.Count is <2 or >100000||stops.Any(stop=>stop<1||stop>rawDocks.Items.Count))throw new InvalidDataException("Invalid public crossing stops.");
            var indices=stops.Select(stop=>Enumerable.Range(0,path.Count).MinBy(i=>Distance(path[i],Position((PublicLuaTable)rawDocks.Items[stop-1])))).ToArray();var lengths=new List<double>();
            for(var i=0;i<indices.Length;i++){var end=indices[(i+1)%indices.Length];var j=indices[i];var yards=0d;do{var next=(j+1)%path.Count;if(path[j].Map==path[next].Map)yards+=Distance(path[j],path[next]);j=next;}while(j!=end);lengths.Add(yards);}
            for(var i=0;i<stops.Count;i++)
            {
                if(!docks.TryGetValue(stops[i],out var dock))continue;
                if(dock.Faction is not ("Any" or "Neutral")&&dock.Faction!=faction)throw new InvalidDataException("Conflicting public dock factions.");
                docks[stops[i]]=dock=dock with{Faction=faction,Mode=mode};
                for(var hops=1;hops<stops.Count;hops++)
                {
                    if(!docks.TryGetValue(stops[(i+hops)%stops.Count],out var target))continue;
                    var via=Enumerable.Range(1,hops-1).Select(h=>stops[(i+h)%stops.Count]).Where(docks.ContainsKey).Select(stop=>docks[stop].Name).ToList();
                    var seconds=Enumerable.Range(0,hops).Sum(h=>lengths[(i+h)%stops.Count])/30+60*(hops-1);
                    edges.Add(new($"spf:route:{id}:{i}:{hops}",dock.Id,target.Id,mode,Math.Max(1,seconds),0,faction,[],url+"Routes.lua","Public crossing; cruise and boarding times are estimates, not an observed schedule.",120,ViaNames:via));
                }
            }
        }
        foreach(var (id,dock) in docks)
        {
            if(!edges.Any(edge=>edge.From==dock.Id))continue;nodes.Add(dock);
            var frame=frames.Single(f=>f.Id==dock.MapId);var mooring=moorings[id];
            points.Add(Pin(dock.Id,dock.Name+(dock.Mode=="Zeppelin"?" boarding tower":" boarding dock"),dock.Mode,mooring,frame,dock.Faction,url+"Routes.lua","Published public transport stop. Boarding geometry is retained separately."));
        }
        var portalRows=portals.Items.Cast<PublicLuaTable>().ToList();var tram=new List<LocalTravelNode>();
        for(var i=0;i<portalRows.Count;i++)
        {
            var row=portalRows[i];
            if(row.Fields.Keys.Except(["name","kind","from","to","seconds","faction","class","raceID"]).Any())throw new InvalidDataException("Public portal conditions changed; previous data remains available.");
            // The local solver cannot enforce race eligibility. Omit these endpoints
            // in both directions while preserving source indices for the other rows.
            if(row.Fields.ContainsKey("raceID"))continue;
            var p=Position(row.Table("from"));var landing=Position(row.Table("to"));var frame=Frame(p);if(frame is null)continue;
            var faction=FactionOf(row,frame);
            if(row.Text("kind")=="passage"&&landing.Map==369)
            {
                // Public tram gates retain the entrance's city allegiance.
                if(faction.Length==0)continue;var node=new LocalTravelNode("spf:tram:"+(tram.Count+1),"Deeprun Tram · "+Name(frame.Id),p,Faction:faction,Mode:"Tram",SourceUrl:url+"Portals.lua",MapId:frame.Id);nodes.Add(node);tram.Add(node);continue;
            }
            if(row.Text("kind")!="portal"||faction.Length==0)continue;
            var counterpart=portalRows.FindIndex(other=>other!=row&&!other.Fields.ContainsKey("raceID")&&other.Text("kind")=="portal"&&Distance(Position(other.Table("from")),landing)<=24
                &&Math.Abs((Position(other.Table("from")).Z??0)-(landing.Z??0))<=10&&Distance(Position(other.Table("to")),p)<=24);
            var arrival=Frame(landing);if(counterpart<0||arrival is null)continue;
            var otherFaction=FactionOf(portalRows[counterpart],arrival);
            if(otherFaction.Length==0||faction is not ("Any" or "Neutral")&&otherFaction is not ("Any" or "Neutral")&&faction!=otherFaction)continue;
            if(faction is "Any" or "Neutral")faction=otherFaction;
            var classToken=row.Text("class");var otherClass=portalRows[counterpart].Text("class");
            if(classToken.Length>0&&otherClass.Length>0&&classToken!=otherClass)continue;if(classToken.Length==0)classToken=otherClass;
            var id="spf:portal:"+(i+1);var token="portal:fixed:"+(i+1);
            nodes.Add(new(id,row.Text("name"),p,token,classToken,faction,"Portal",url+"Portals.lua",frame.Id));
            nodes.Add(new(id+":landing",row.Text("name").Replace("Portal to ","",StringComparison.Ordinal),landing,ClassToken:classToken,Faction:faction,Mode:"Portal",SourceUrl:url+"Portals.lua",MapId:arrival.Id));
            points.Add(Pin(id,row.Text("name"),"Portal",p,frame,faction,url+"Portals.lua","Published paired portal; arrival remains unobserved.",classToken));
            edges.Add(new("spf:portal-link:"+(i+1),id,id+":landing","Portal",5,0,faction,[token],url+"Portals.lua","Published landing revalidated near the opposite current source threshold.",DestinationPoiId:"spf:portal:"+(counterpart+1)));
        }
        using var tramStream=typeof(PublicTravelImport).Assembly.GetManifestResourceStream("Travel.map-points.json")!;using var tramDocument=JsonDocument.Parse(tramStream);
        var originalTrams=tramDocument.RootElement.GetProperty("points").Deserialize<List<MapPoi>>(Protocol.Json)!;
        if(tram.Count==2&&tram[0].Faction==tram[1].Faction)
        {
            foreach(var a in tram)
            {
                var b=tram.Single(node=>node!=a);var frame=frames.Single(f=>f.Id==a.MapId);var id=originalTrams.FirstOrDefault(point=>point.MapId==a.MapId)?.Id??a.Id;
                points.Add(Pin(id,a.Name,"Tram",a.Position,frame,a.Faction,url+"Portals.lua","Published public tram entrance."));
                var target=originalTrams.FirstOrDefault(point=>point.MapId==b.MapId)?.Id??b.Id;
                edges.Add(new(a.Id+":crossing",a.Id,b.Id,"Tram",200,0,a.Faction,[],url+"Portals.lua","Public tram; duration estimated.",DestinationPoiId:target));
            }
        }
        return new(client,nodes,edges,points,[new("Shortest Path Forever public source",url+"Routes.lua")]);
    }
}
