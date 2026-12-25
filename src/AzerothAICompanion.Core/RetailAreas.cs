using Row = System.Collections.Generic.Dictionary<string,string>;

namespace AzerothAICompanion.Core;

public sealed partial class RetailAtlas
{
    internal sealed record AreaView(int MapId, string Zone, string Name, MapBounds? SearchBounds, string Source)
    {
        internal bool Conditional { get; init; }
        internal int? InteriorMap { get; init; }
        internal int TerrainArea { get; init; }
        internal int TerrainWorld { get; init; }
    }
    private AreaView[] areaViews=[];
    private readonly Dictionary<(int,string),AreaView> interiorViews=[];
    internal IEnumerable<AreaView> AreaViews => areaViews.Select(view=>
        !view.Conditional && view.SearchBounds==null && interiorViews.TryGetValue((view.MapId,view.Name),out var extent)
        && TerrainFocus(view)==null ? extent : view);
    private readonly List<AreaView> terrainCandidates = [];
    internal IEnumerable<AreaView> SearchAreas => AreaViews.Concat(terrainCandidates.Where(view=>TerrainFocus(view)!=null));
    internal HashSet<int> WorldZones { get; } = [];
    private readonly Dictionary<int,List<int>> zoneAreas = [];

    // Project individual terrain strips, never the envelope of a disjoint area.
    private IEnumerable<MapBounds> ProjectStrips(int id,RetailRoads.Frame frame,MapBounds zone)
    {
        foreach (var area in zoneAreas[id])
        {
            if (frame.AreaBounds(area,clipForBrowsing:true) is not {} region) continue;
            foreach (var part in region.Parts)
                yield return new(zone.Left+part.Left*zone.Width,zone.Top+part.Top*zone.Height,
                    part.Width*zone.Width,part.Height*zone.Height);
        }
    }

    internal IEnumerable<(MapLink Target,MapBounds Part)> ContinentStrips(int id)
    {
        if (SourceClient!=Client || !GameFiles.RetailArtwork || !FlightContinents.Contains(id)) yield break;
        foreach (var target in Hierarchy.Children(id))
        {
            if (target.Bounds is not {Valid:true} zone || !zoneAreas.ContainsKey(target.MapId)
                || !RetailRoads.Catalogue.TryGetValue(target.MapId,out var roads)
                || roads.Regions.Take(2).ToArray() is not [var frame] || frame.Bounds is not [_,_,_,_,0,0,1,1]) continue;
            foreach (var part in ProjectStrips(target.MapId,frame,zone)) yield return (target,part);
        }
    }

    internal IEnumerable<(MapLink Target,MapBounds Part)> NeighborStrips(int id,double reach)
    {
        RetailRoads.Frame? FrameFor(int map) =>
            RetailRoads.Catalogue.TryGetValue(map,out var roads) &&
            roads.Regions.Take(2).ToArray() is [var frame] && frame.Bounds is [_,_,_,_,0,0,1,1] ? frame : null;
        // A selected base map supplies a display frame only. Its neighbors
        // still need unconditional visibility and unphased area ownership.
        if (SourceClient!=Client || !GameFiles.RetailArtwork || !WorldZones.Contains(id) ||
            !(FlightArt.ContainsKey(id) || PhasedBaseArt.ContainsKey(id)) || FrameFor(id) is not {} source ||
            Hierarchy.Find(id)?.ParentMapId is not {} parent) yield break;
        var a=source.Bounds;
        foreach (var target in Hierarchy.Children(parent))
        {
            if (target.MapId==id || !zoneAreas.ContainsKey(target.MapId) ||
                FrameFor(target.MapId) is not {} other || other.World!=source.World) continue;
            var b=other.Bounds;
            var zone=new MapBounds((a[3]-b[3])/(a[3]-a[1]),(a[2]-b[2])/(a[2]-a[0]),
                (b[3]-b[1])/(a[3]-a[1]),(b[2]-b[0])/(a[2]-a[0]));
            if (!zone.Valid || zone.Left>1+reach || zone.Top>1+reach ||
                zone.Left+zone.Width < -reach || zone.Top+zone.Height < -reach) continue;
            foreach (var part in ProjectStrips(target.MapId,other,zone)) yield return (target,part);
        }
    }

    // The marker supplies its own position. Terrain can only identify its zone.
    private bool OwnsTerrainPoint(int map,Frame expected,MapPoint point)
    {
        if (SourceClient!=Client || !GameFiles.RetailArtwork || !WorldZones.Contains(map)
            || !zoneAreas.TryGetValue(map,out var ids)
            || !RetailRoads.Catalogue.TryGetValue(map,out var roads)
            || roads.Regions.Take(2).ToArray() is not [var frame] || frame.World!=expected.GameMap
            || frame.Bounds is not [var south,var east,var north,var west,0,0,1,1]
            || new Frame(frame.World,south,east,north,west)!=expected) return false;
        return ids.Any(id=>frame.AreaBounds(id) is {} region && region.View.Contains(point)
            && region.Parts.Any(part=>part.Contains(point)));
    }

    internal RetailRoads.AreaRegion? TerrainFocus(AreaView view)
        => view.SearchBounds==null ? TerrainRegion(view) : null;

    // A search hit rectangle may frame the map, but only actual terrain strips
    // can associate independently reported sites with an area.
    internal RetailRoads.AreaRegion? TerrainRegion(AreaView view)
    {
        if (view.TerrainArea<=0 || view.InteriorMap!=null || view.Conditional ||
            SourceClient!=Client || !GameFiles.RetailArtwork ||
            !RetailRoads.Catalogue.TryGetValue(view.MapId,out var roads)) return null;
        var frames=roads.Regions.Take(2).ToArray();
        return frames.Length==1 && frames[0].World==view.TerrainWorld
            ? frames[0].AreaBounds(view.TerrainArea) : null;
    }

    internal IEnumerable<GameDataRecord> Coverage(CharacterState state)
    {
        if (!GameProduct.Retail(state) || SourceClient != SqliteKnowledgeStore.ClientKey(state)) yield break;
        var db = inputs["UiMapAssignment.csv"];
        yield return new("resources","maps","Retail map references",
            new { Build, Revision, zones=WorldZones.Count, floors=Floors.Count, namedAreas=areaViews.Length,
                flightPoints=FlightMapNodes.Count, measuredCatches=Fishing?.Total },
            new("Public catalogue counts only. No observation of access or progress.",SourceClient,Revision,RetrievedAt:db.RetrievedAt));
        if (SourceClient!=Client || !GameFiles.RetailArtwork || RetailRoads.Catalogue.Count==0) yield break;
        var asset = GameFiles.Files.Single(item=>item.Name=="Retail.terrain.zip");
        var provenance = new GameDataProvenance(
            "Retail candidate terrain and transforms. Coverage does not establish a path, phase access or collision clearance. The host computes routes.",
            Client,asset.Hash,Sources:[new(db.Url,db.Sha256,db.RetrievedAt)]);
        yield return new("assets","terrain:retail","Retail terrain archive",
            new { artifactSha256=asset.Hash, asset.Length },provenance,Category:"Terrain");
        foreach (var map in World)
        {
            if (!RetailRoads.Catalogue.TryGetValue(map.Id,out var terrain)) continue;
            yield return new("terrain","map:"+map.Id,map.Name,
                new { map.Id, worlds=terrain.Regions.Select(frame=>frame.World).Distinct().ToArray() },
                provenance,map.Id,Category:"Coverage");
            foreach (var (frame,index) in terrain.Regions.Select((frame,index)=>(frame,index)))
                yield return new("terrain",$"frame:{map.Id}/{index}",map.Name,
                    new { frame.MapId, frame.World, bounds=frame.Bounds.ToArray(),
                        order="south, east, north, west in yards, then left, top, right, bottom in normalized UI coordinates" },
                    provenance,map.Id,Category:"Transform");
        }
    }

    // Stop at the first assigned ancestor. Never choose between competing maps.
    internal static int? ParentZone(int area, int gameMap, IReadOnlyDictionary<int,Row> table, ILookup<int,int> owners,
        int? unassignedRoot=null)
    {
        if (area<=0) return null;
        var visited = new HashSet<int>();
        while (area > 0 && visited.Count < 32 && visited.Add(area) && table.TryGetValue(area,out var row)
            && Int(row,"ContinentID") == gameMap)
        {
            var maps = owners[area].Distinct().Take(2).ToArray();
            if (maps.Length != 0) return maps.Length == 1 ? maps[0] : null;
            area = Int(row,"ParentAreaID");
        }
        // A missing row, foreign parent or cycle must never enable a spatial fallback.
        return area==0 ? unassignedRoot : null;
    }

    internal static HashSet<int> SharedAreas(IEnumerable<IEnumerable<int>> layers)
    {
        using var rows=layers.GetEnumerator();
        if (!rows.MoveNext()) return [];
        var shared=rows.Current.Where(id=>id>0).ToHashSet();
        while (shared.Count>0 && rows.MoveNext()) shared.IntersectWith(rows.Current);
        return shared;
    }

    // Hit rectangles focus local search. They do not establish physical boundaries or route destinations.
    private void ReadAreaViews(Func<string,List<Row>> table, Dictionary<int,Row> areasById,
        Dictionary<int,MapDefinition> world, Dictionary<int,Frame> frames, GameDataProvenance db,
        ILookup<int,int> owners, Dictionary<int,Row> ui, Row[] zoneRows)
    {
        var sizes = table("UiMapArtStyleLayer").Where(r=>Int(r,"LayerIndex")==0)
            .ToDictionary(r=>Int(r,"UiMapArtStyleID"));
        var styles = table("UiMapArt").ToDictionary(r=>Int(r,"ID"),r=>Int(r,"UiMapArtStyleID"));
        var overlays = table("WorldMapOverlay").Where(r=>Int(r,"PlayerConditionID")==0 && Int(r,"Flags")==0)
            .ToLookup(r=>Int(r,"UiMapArtID"));
        var views = new List<AreaView>();
        var source = inputs["WorldMapOverlay.csv"].Url;
        static IEnumerable<int> AreaIds(Row row) => Enumerable.Range(0,4)
            .Select(i=>Int(row,"AreaID_"+i)).Where(id=>id>0).Distinct();
        // The current phase is unknown. Only membership common to every artwork is usable.
        foreach (var group in table("UiMapXMapArt").GroupBy(r=>Int(r,"UiMapID")))
        {
            var map=group.Key;
            if (!WorldZones.Contains(map) || !PhasedBaseArt.ContainsKey(map)
                || Int(ui[map],"VisibilityPlayerConditionID")!=0 || !frames.TryGetValue(map,out var frame)) continue;
            var layers=group.Select(r=>Int(r,"UiMapArtID")).Distinct().ToArray();
            if (layers.Any(id=>id<=0 || !styles.ContainsKey(id))) continue;
            foreach (var id in SharedAreas(layers.Select(art=>overlays[art].SelectMany(AreaIds))))
                if (areasById.TryGetValue(id,out var area) && Int(area,"ContinentID")==frame.GameMap
                    && Named(area["AreaName_lang"]) && area["AreaName_lang"]!=world[map].Name)
                    views.Add(new(map,world[map].Name,area["AreaName_lang"],null,source));
        }
        foreach (var map in WorldZones)
        {
            if (!FlightArt.TryGetValue(map,out var art) || !styles.TryGetValue(art,out var style)
                || !sizes.TryGetValue(style,out var size) || !frames.TryGetValue(map,out var frame)) continue;
            var width = Int(size,"LayerWidth");
            var height = Int(size,"LayerHeight");
            foreach (var row in overlays[art])
            {
                var ids = AreaIds(row).ToList();
                var left = Int(row,"HitRectLeft");
                var top = Int(row,"HitRectTop");
                var right = Int(row,"HitRectRight");
                var bottom = Int(row,"HitRectBottom");
                MapBounds? bounds = ids.Count==1 && left>=0 && top>=0 && right>left && bottom>top
                    && right<=width && bottom<=height
                    ? new((double)left/width,(double)top/height,(double)(right-left)/width,(double)(bottom-top)/height)
                    : null;
                foreach (var id in ids)
                    if (areasById.TryGetValue(id,out var area) && Int(area,"ContinentID")==frame.GameMap
                        && Named(area["AreaName_lang"]) && area["AreaName_lang"]!=world[map].Name)
                        views.Add(new(map,world[map].Name,area["AreaName_lang"],bounds,source));
            }
        }
        if (views.Count==0) throw new InvalidDataException("Missing Retail map area associations.");
        var known = views.Select(v=>(v.MapId,v.Name)).ToHashSet();
        // A zone may cover several game maps. Membership needs a matching game map,
        // but opening the zone without coordinates does not require a unique projection.
        var assignments=zoneRows.Where(r=>Int(r,"AreaID")>0)
            .Select(r=>(Map:Int(r,"UiMapID"),Game:Int(r,"MapID"),Area:Int(r,"AreaID"))).ToHashSet();
        var games=assignments.Select(a=>(a.Map,a.Game)).ToHashSet();
        foreach (var (id,area) in areasById)
        {
            var name = area["AreaName_lang"];
            var game = Int(area,"ContinentID");
            if (ParentZone(id,game,areasById,owners) is not {} map
                || !WorldZones.Contains(map) || !FlightArt.ContainsKey(map)
                || (owners.Contains(id) ? !assignments.Contains((map,game,id))
                    : !games.Contains((map,game)) && (!frames.TryGetValue(map,out var frame) || frame.GameMap!=game))) continue;
            // Conditional maps can be browsed by name. Keep their areas out of
            // spatial ownership, terrain projections and unconditional lookup records.
            if (Int(ui[map],"VisibilityPlayerConditionID")!=0)
            {
                if (Named(name) && Int(area,"ParentAreaID")>0 && name!=world[map].Name && known.Add((map,name)))
                    views.Add(new(map,world[map].Name,name,null,inputs["AreaTable.csv"].Url) { Conditional=true });
                continue;
            }
            if (frames.TryGetValue(map,out var full) && full.GameMap==game)
            {
                if (!zoneAreas.TryGetValue(map,out var ids)) zoneAreas[map]=ids=[];
                ids.Add(id);
            }
            if (!Named(name) || Int(area,"ParentAreaID")<=0 || name==world[map].Name || !known.Add((map,name))) continue;
            views.Add(new(map,world[map].Name,name,null,inputs["AreaTable.csv"].Url));
        }
        // A type-5 child describes a map extent, never an entrance or a floor position.
        // Repeated WMO groups can share a frame. Distinct floors must not be merged.
        var interiors=ui.Where(pair=>Int(pair.Value,"System")==0 && Int(pair.Value,"Type")==5)
            .GroupBy(pair=>(Parent:Int(pair.Value,"ParentUiMapID"),Name:pair.Value["Name_lang"]));
        foreach (var group in interiors)
        {
            var (parent,name)=group.Key;
            if (group.Count()!=1 || !WorldZones.Contains(parent) || !FlightArt.ContainsKey(parent)
                || name==world[parent].Name
                || Int(ui[parent],"VisibilityPlayerConditionID")!=0 || !frames.TryGetValue(parent,out var outer)) continue;
            var (id,child)=group.Single();
            if (Int(child,"VisibilityPlayerConditionID")!=0 || !FlightArt.ContainsKey(id)
                || !frames.TryGetValue(id,out var inner) || inner.GameMap!=outer.GameMap) continue;
            var start=outer.Project(inner.North,inner.West);
            var end=outer.Project(inner.South,inner.East);
            if (!start.Valid || !end.Valid || inner==outer) continue;
            var bounds=new MapBounds(start.X,start.Y,end.X-start.X,end.Y-start.Y);
            if (!bounds.Valid) continue;
            var extent=new AreaView(parent,world[parent].Name,name,bounds,inputs["UiMapAssignment.csv"].Url){InteriorMap=id};
            if (known.Add((parent,name))) views.Add(extent);
            else interiorViews[(parent,name)]=extent;
        }
        var identities=areasById.ToLookup(a=>(Int(a.Value,"ContinentID"),a.Value["AreaName_lang"]),a=>a.Key);
        // Some worlds have a single zone assignment with no assigned root area.
        // Keep this evidence local to search and require a complete terrain extent
        // before showing the result, even if the name itself is unique.
        var singleZones=zoneRows.GroupBy(row=>Int(row,"MapID"))
            .Select(g=>(Game:g.Key,Maps:g.Select(row=>Int(row,"UiMapID")).Distinct().Take(2).ToArray()))
            .Where(g=>g.Maps.Length==1).ToDictionary(g=>g.Game,g=>g.Maps[0]);
        foreach (var (id,area) in areasById)
        {
            var game=Int(area,"ContinentID");
            var name=area["AreaName_lang"];
            if (!singleZones.TryGetValue(game,out var map) || !Named(name) || name==world[map].Name
                || known.Contains((map,name)) || !FlightArt.ContainsKey(map)
                || Int(ui[map],"VisibilityPlayerConditionID")!=0
                || !frames.TryGetValue(map,out var frame) || frame.GameMap!=game
                || identities[(game,name)].Count()!=1 || ParentZone(id,game,areasById,owners,0)!=0) continue;
            terrainCandidates.Add(new(map,world[map].Name,name,null,inputs["AreaTable.csv"].Url)
                {TerrainArea=id,TerrainWorld=game});
        }
        areaViews = views.GroupBy(v=>(v.MapId,v.Name)).Select(g=>
        {
            var view=g.First();
            if (g.Select(v=>v.SearchBounds).Distinct().Count()!=1) return view with {SearchBounds=null};
            if (view.InteriorMap!=null || !FlightArt.ContainsKey(view.MapId)
                || Int(ui[view.MapId],"VisibilityPlayerConditionID")!=0
                || !frames.TryGetValue(view.MapId,out var frame)) return view;
            var ids=identities[(frame.GameMap,view.Name)].Take(2).ToArray();
            return ids.Length==1 ? view with {TerrainArea=ids[0],TerrainWorld=frame.GameMap} : view;
        }).ToArray();
        foreach (var view in areaViews.Where(v=>!v.Conditional))
            records.Add(new("pois","overlay:"+view.MapId+":"+NavigationNetworks.Fingerprint(view.Name)[..20],view.Name,
                new { view.Zone, view.Source, view.InteriorMap, scope=view.InteriorMap!=null
                    ? "Interior map in this zone. Entrance, access and player floor unknown."
                    : "Zone membership only. No destination coordinates or access evidence." },
                db,view.MapId,Category:"Landmark"));
    }
}
