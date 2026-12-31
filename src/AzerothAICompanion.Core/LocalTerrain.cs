using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record TerrainPoint(int Map, double X, double Y, double? Z = null);
public sealed record TerrainWalk(List<TerrainPoint> Points, double Yards, bool Swimming)
{
    internal double WaterYards { get; init; }
    internal double TravelSeconds(double swimSpeed) => swimSpeed>0 && WaterYards>0
        ? Math.Max(0,Yards-WaterYards*IRouteTerrain.SwimCost)/7 + WaterYards/swimSpeed : Yards/7;
    internal bool CityPath { get; init; }
    internal int? PathMapId { get; init; }
    internal bool PartialFloorApproach { get; init; }
    internal bool NearbyStart { get; init; }
    internal bool NearbyEnd { get; init; }
}
internal sealed record TerrainFrame(int Id, int Map, double MinX, double MinY, double MaxX, double MaxY);
internal sealed record TerrainMap(int Id, int Cx0, int Cy0, int Nx, int Ny, int Cells, int Clusters);
internal sealed record TerrainManifest(int Schema, string ClientKey, string SourceCommit, string SourceUrl,
    List<TerrainFrame> Frames, List<TerrainMap> Maps, string OutputSha256 = "");

/// <summary>Native, bounded HPA*/directed-grid reader for pinned Shortest Path Forever collision data.
/// No runtime Lua, game access, provider, inferred shortcut or old-build road preference is involved.</summary>
public sealed class LocalTerrain : IDisposable, IRouteTerrain
{
    public const string Client = "Forever/1.60.1/71139";
    public const string Source = "https://github.com/cjber/shortest-path-forever/tree/06c540a994c72d355e9caf27f7054fb67c7e37fa";
    private static readonly Lazy<LocalTerrain> bundle = new(() =>
    {
        using var manifest = GameFiles.Open("LocalNavigation.manifest.json")
            ?? throw new InvalidDataException("Local navigation manifest is missing.");
        var metadata = JsonSerializer.Deserialize<TerrainManifest>(manifest, Protocol.Json)!;
        using var frames = GameFiles.Open("LocalNavigation.frames.json")
            ?? throw new InvalidDataException("Local map frames are missing.");
        metadata = metadata with { Frames = JsonSerializer.Deserialize<List<TerrainFrame>>(frames, Protocol.Json)! };
        using var source = GameFiles.Open("LocalNavigation.world-navigation.zip")
            ?? throw new InvalidDataException("Local navigation data is missing.");
        var bytes = new MemoryStream(); source.CopyTo(bytes);
        if (!Convert.ToHexString(SHA256.HashData(bytes.ToArray())).Equals(metadata.OutputSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Local navigation checksum mismatch.");
        bytes.Position = 0;
        return new(bytes, metadata);
    });
    public static LocalTerrain Bundled => bundle.Value;
    public static LocalTerrain Current=>PublicNavigationData.Current?.Terrain??Bundled;
    public string SourceUrl=>manifest.SourceUrl;
    string IRouteTerrain.SourceTitle => "Shortest Path Forever — exact-build walking data";
    internal TerrainManifest ReferenceMetadata => manifest;
    public static bool Available(CharacterState? state) => GameFiles.Forever && state is not null && state.NavigationOptions.Enabled
        && PublicReferenceVersions.CanUse(state,PublicNavigationData.SourceClient);
    private readonly ZipArchive archive;
    private readonly TerrainManifest manifest;
    private readonly object gate = new();
    private readonly Dictionary<(int Map, int Cluster), Tile> tiles = [];
    private readonly Queue<(int Map, int Cluster)> order = [];
    // The abstract graph is much smaller than the tiles. Keep it across
    // queries so a long crossing does not continually inflate the same tiles.
    private readonly Dictionary<(int Map,int Cluster),List<Entrance>> crossings=[];
    private int crossingSize;
    private readonly Dictionary<string, TerrainWalk?> walks = [];
    private static readonly (int X, int Y)[] directions = [(1,0),(-1,0),(0,1),(0,-1),(1,1),(1,-1),(-1,1),(-1,-1)];
    private const double TileYards = 1600d / 3;
    private sealed record Entrance(long Node, List<(int Target, float Cost)> Edges);
    private sealed class Tile(byte[] values, byte[] moves, byte[] ground, float[] heights, ushort[] floorCells,
        byte[] floorValues, float[] floorHeights, Dictionary<int,List<long>> links, List<Entrance> entrances)
    {
        public readonly byte[] Values=values, Moves=moves, Ground=ground, FloorValues=floorValues;
        public readonly float[] Heights=heights, FloorHeights=floorHeights;
        public readonly ushort[] FloorCells=floorCells;
        public readonly Dictionary<int,List<long>> Links=links;
        public readonly List<Entrance> Entrances=entrances;
        public Dictionary<long,List<(long Node,double Cost)>>? Reverse;
        public int FloorIndex(int cell,int layer)
        {
            var seen=0;
            for(var i=0;i<FloorCells.Length;i++) if(FloorCells[i]==cell && ++seen==layer) return i;
            return -1;
        }
    }
    internal LocalTerrain(Stream source, TerrainManifest metadata)
    {
        manifest=metadata;
        if(metadata.Schema!=1 || !metadata.ClientKey.StartsWith("Forever/",StringComparison.Ordinal) || metadata.Maps.Count is <1 or >8
            || metadata.Maps.Any(map=>map.Cells is <1 or >128 || map.Nx is <1 or >64 || map.Ny is <1 or >64))
            throw new InvalidDataException("Unsupported local navigation build or bounds.");
        archive=new(source,ZipArchiveMode.Read);
    }
    internal void ValidateArchive()
    {
        if(manifest.Maps.Select(map=>map.Id).Distinct().Count()!=manifest.Maps.Count||manifest.Frames.Count is <1 or >1000
            ||manifest.Frames.Any(frame=>frame.Id<=0||!double.IsFinite(frame.MinX)||!double.IsFinite(frame.MinY)||!double.IsFinite(frame.MaxX)||!double.IsFinite(frame.MaxY)||frame.MinX>=frame.MaxX||frame.MinY>=frame.MaxY))throw new InvalidDataException("Invalid public terrain frames.");
        if(archive.Entries.Count!=manifest.Maps.Sum(map=>map.Clusters))throw new InvalidDataException("Incomplete native tile archive.");
        var seen=new HashSet<string>();
        foreach(var entry in archive.Entries)
        {
            if(!seen.Add(entry.FullName))throw new InvalidDataException("Duplicate native tile.");
            var split=entry.FullName.Split('/');if(split.Length!=2||!int.TryParse(split[0],out var id)||!split[1].EndsWith(".bin",StringComparison.Ordinal)
                ||!int.TryParse(split[1][..^4],out var cluster)||Map(id) is not {} map||cluster<0||cluster>=map.Nx*map.Ny)throw new InvalidDataException("Invalid native tile identity.");
            _=Load(map,cluster)??throw new InvalidDataException("Missing native tile.");
        }
    }
    public TerrainPoint? World(int uiMap, MapPoint point)
    {
        var frame=manifest.Frames.FirstOrDefault(frame=>frame.Id==uiMap);
        return frame is null || !point.Valid ? null : new(frame.Map, frame.MaxX-point.Y*(frame.MaxX-frame.MinX),
            frame.MaxY-point.X*(frame.MaxY-frame.MinY));
    }
    public (int Map,MapPoint Point)? OnMap(TerrainPoint point,int? prefer=null)
    {
        var frame=prefer is { } id ? manifest.Frames.FirstOrDefault(frame=>frame.Id==id && frame.Map==point.Map) : null;
        frame ??= manifest.Frames.Where(frame=>frame.Map==point.Map && point.X>=frame.MinX && point.X<=frame.MaxX
            && point.Y>=frame.MinY && point.Y<=frame.MaxY).OrderByDescending(frame=>(frame.MaxX-frame.MinX)*(frame.MaxY-frame.MinY)).FirstOrDefault();
        if(frame is null) return null;
        var p=new MapPoint((frame.MaxY-point.Y)/(frame.MaxY-frame.MinY),(frame.MaxX-point.X)/(frame.MaxX-frame.MinX));
        return p.Valid ? (frame.Id,p) : null;
    }
    public int? AreaMap(TerrainPoint point)=>manifest.Frames.Where(frame=>frame.Map==point.Map
        && point.X>=frame.MinX&&point.X<=frame.MaxX&&point.Y>=frame.MinY&&point.Y<=frame.MaxY)
        .OrderBy(frame=>(frame.MaxX-frame.MinX)*(frame.MaxY-frame.MinY)).FirstOrDefault()?.Id;
    private TerrainMap? Map(int id)=>manifest.Maps.FirstOrDefault(map=>map.Id==id);
    private static int Gh(TerrainMap map)=>map.Ny*map.Cells;
    private static int Cluster(TerrainMap map,long node)
    { var cell=node/64; return (int)(cell/Gh(map)/map.Cells)*map.Ny+(int)(cell%Gh(map))/map.Cells; }
    private static int Cell(TerrainMap map,long node)
    { var cell=node/64; return (int)(cell/Gh(map)%map.Cells)*map.Cells+(int)(cell%Gh(map)%map.Cells); }
    private static long Node(TerrainMap map,int cluster,int cell,int layer)=>(
        ((long)(cluster/map.Ny*map.Cells+cell/map.Cells)*Gh(map)+cluster%map.Ny*map.Cells+cell%map.Cells)*64)+layer;
    public double WalkingLowerBound(TerrainPoint a,TerrainPoint b)
    {
        if(a.Map!=b.Map||Map(a.Map) is not {} map)return 0;
        // Snap examines six cells either side of each endpoint. Subtract the entire
        // possible displacement so this bound cannot overestimate a native walk.
        var displacement=2*Math.Sqrt(2)*6.5*TileYards/map.Cells;
        return Math.Max(0,Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2))-displacement)/7;
    }
    private Tile? Load(TerrainMap map,int k)
    {
        if(k<0 || k>=map.Nx*map.Ny) return null;
        var key=(map.Id,k);
        if(tiles.TryGetValue(key,out var found)) return found;
        var entry=archive.GetEntry($"{map.Id}/{k}.bin");
        if(entry is null) return null;
        if(entry.Length>16*1024*1024) throw new InvalidDataException("Oversized local navigation tile.");
        using var stream=entry.Open(); using var read=new BinaryReader(stream);
        var version=read.ReadInt32(); var count=read.ReadInt32(); var floors=read.ReadInt32();
        if(version!=1 || count!=map.Cells*map.Cells || floors is <0 or >65535) throw new InvalidDataException("Invalid local tile bounds.");
        byte[] Bytes(int n) {var data=read.ReadBytes(n); return data.Length==n ? data : throw new InvalidDataException("Truncated local tile.");}
        var values=Bytes(count); var moves=Bytes(count); var ground=Bytes(count);
        var heights=new float[count]; for(var i=0;i<count;i++) heights[i]=read.ReadSingle();
        var floorCells=new ushort[floors]; var floorValues=new byte[floors];var floorHeights=new float[floors];
        for(var i=0;i<floors;i++) {floorCells[i]=read.ReadUInt16();floorValues[i]=read.ReadByte();floorHeights[i]=read.ReadSingle();
            if(floorCells[i]>=count) throw new InvalidDataException("Invalid floor cell.");}
        var links=new Dictionary<int,List<long>>(); var linkCount=read.ReadInt32();
        if(linkCount is <0 or >2000000) throw new InvalidDataException("Invalid local link count.");
        for(var i=0;i<linkCount;i++) {var a=read.ReadInt32();var b=read.ReadInt64();if(a<0||a>=count+floors||b<0) throw new InvalidDataException("Invalid local link.");
            if(!links.TryGetValue(a,out var list)) links[a]=list=[];list.Add(b);}
        var entranceCount=read.ReadInt32(); if(entranceCount is <0 or >4096)throw new InvalidDataException("Invalid entrance count.");
        var entrances=new List<Entrance>();
        for(var i=0;i<entranceCount;i++) {var cell=read.ReadUInt16();var layer=read.ReadByte();var edges=read.ReadInt32();
            if(cell>=count||layer>=64||edges is <0 or >65536)throw new InvalidDataException("Invalid local graph.");
            var adjacency=new List<(int,float)>();for(var j=0;j<edges;j++){var target=read.ReadInt32();var cost=read.ReadSingle();
                if(target<0 || !float.IsFinite(cost) || cost<=0)throw new InvalidDataException("Invalid graph edge.");adjacency.Add((target,cost));}
            entrances.Add(new(Node(map,k,cell,layer),adjacency));}
        found=new(values,moves,ground,heights,floorCells,floorValues,floorHeights,links,entrances);
        if(tiles.Count>=96) tiles.Remove(order.Dequeue()); tiles[key]=found;order.Enqueue(key);return found;
    }
    private (Tile Tile,int Index,byte Value,float Height)? Surface(TerrainMap map,long node)
    {
        var tile=Load(map,Cluster(map,node));if(tile is null)return null;
        var cell=Cell(map,node);var layer=(int)(node%64);
        if(layer==0)return tile.Values[cell]==0?null:(tile,cell,tile.Values[cell],tile.Heights[cell]);
        var index=tile.FloorIndex(cell,layer);
        return index<0?null:(tile,map.Cells*map.Cells+index,tile.FloorValues[index],tile.FloorHeights[index]);
    }
    private TerrainPoint Point(TerrainMap map,long node)
    { var cell=node/64;return new(map.Id,(map.Cx0*map.Cells+cell/Gh(map)+.5)*TileYards/map.Cells,
        (map.Cy0*map.Cells+cell%Gh(map)+.5)*TileYards/map.Cells,Surface(map,node)?.Height); }
    internal (long? Node,bool Ambiguous) ResolveCell(TerrainPoint point)
    {
        if(Map(point.Map) is not {} map)return default;
        lock(gate)return Snap(map,point);
    }
    public bool HasAmbiguousFloor(TerrainPoint point)=>ResolveCell(point).Ambiguous;
    public bool MissingOriginSurface(TerrainPoint point)
    {
        if(Map(point.Map) is not {} map)return false;
        lock(gate)return Snap(map,point).Node is null;
    }
    public TerrainWalk? FindQuestAreaApproach(TerrainPoint from,TerrainPoint area,CancellationToken token)
        =>FindNearbyApproach(from,area,false,token);
    public TerrainWalk? FindOriginApproach(TerrainPoint origin,TerrainPoint to,CancellationToken token)
        =>FindNearbyApproach(to,origin,true,token);
    private TerrainWalk? FindNearbyApproach(TerrainPoint other,TerrainPoint area,bool origin,CancellationToken token)
    {
        if(other.Map!=area.Map||Map(area.Map) is not {} map)return null;
        lock(gate)
        {
            if(Snap(map,other).Node is not {} otherNode)return null;
            var anchor=Snap(map,area,out var levels);
            if(anchor.Ambiguous?!NearbyLevels(map,area,levels):!origin)return null;
            // A missing or disconnected origin can use a nearby start. Never
            // relocate the other endpoint or silently switch between floors.
            var range=origin?IRouteTerrain.OriginApproachYards:IRouteTerrain.AreaApproachYards;
            var attempts=0;
            foreach(var snapped in NearbyAnchors(map,area,range,levels,token))
            {
                if(snapped==anchor.Node||origin&&snapped==otherNode)continue;
                var actual=Point(map,snapped);
                if(++attempts>IRouteTerrain.ApproachCandidates)break;
                if((origin?Find(actual,other,token):Find(other,actual,token)) is not {} path)continue;
                if(!anchor.Ambiguous)return path with{NearbyStart=true};
                // The closest unambiguous cell may be on a different level and
                // reachable only via a long loop. Check the directed approaches to
                // the area from each nearby level, leaving the last 16 yards open.
                var span=Math.Sqrt(Math.Pow(other.X-area.X,2)+Math.Pow(other.Y-area.Y,2));
                if(path.Yards<Math.Max(600,2*span)||levels.Count>8)return path;
                var fixedEndpoint=(otherNode,Surface(map,otherNode)!.Value.Height);
                var alternative=origin
                    ?AreaWalk(map,area,levels,other,[fixedEndpoint],token)
                    :AreaWalk(map,other,[fixedEndpoint],area,levels,token);
                return alternative is not null&&alternative.Yards*2<path.Yards?alternative:path;
            }
            // A whole square can have stacked surfaces. Keep the same height and
            // distance bounds, but allow a directed path to leave the square before
            // drawing it. Never assume a floor for boarding at the origin itself.
            if(!origin||!anchor.Ambiguous||levels.Count>8||HorizontalSquared(area,other)<=40*40)return null;
            return AreaWalk(map,area,levels,other,[(otherNode,Surface(map,otherNode)!.Value.Height)],token);
        }
    }

    private static double HorizontalSquared(TerrainPoint a,TerrainPoint b)=>Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2);

    private bool NearbyLevels(TerrainMap map,TerrainPoint area,List<(long Node,float Height)> levels)
        =>levels.Count>1&&levels.Max(p=>p.Height)-levels.Min(p=>p.Height)<=40
            &&HorizontalSquared(Point(map,levels[0].Node),area)<=40*40;

    // Only the middle of this path is usable. Neither end establishes a floor,
    // a transport connection or completion of the destination interaction.
    public TerrainWalk? BetweenAreas(TerrainPoint from,TerrainPoint to,CancellationToken token)
    {
        if(from.Map!=to.Map||Map(from.Map) is not {} map||HorizontalSquared(from,to)>1200*1200)return null;
        lock(gate)
        {
            if(!Snap(map,from,out var starts).Ambiguous||!Snap(map,to,out var ends).Ambiguous
                ||starts.Count*ends.Count>16||!NearbyLevels(map,from,starts)||!NearbyLevels(map,to,ends))return null;
            return AreaWalk(map,from,starts,to,ends,token);
        }
    }

    private IEnumerable<(long Node,double Distance)> NearbyCells(TerrainMap map,TerrainPoint area,int range,CancellationToken token)
    {
        var cs=TileYards/map.Cells;
        var x=(int)Math.Floor(area.X/cs)-map.Cx0*map.Cells;var y=(int)Math.Floor(area.Y/cs)-map.Cy0*map.Cells;
        var candidates=new List<(long Node,double Distance)>();var radius=(int)Math.Ceiling(range/cs);
        for(var dx=-radius;dx<=radius;dx++)for(var dy=-radius;dy<=radius;dy++)
        {
            token.ThrowIfCancellationRequested();
            var gx=x+dx;var gy=y+dy;if(gx<0||gy<0||gx>=map.Nx*map.Cells||gy>=Gh(map))continue;
            var node=((long)gx*Gh(map)+gy)*64;if(Surface(map,node) is null&&Surface(map,node+1) is null)continue;
            var point=Point(map,node);var distance=HorizontalSquared(point,area);
            if(distance<=range*range)candidates.Add((node,distance));
        }
        return candidates.OrderBy(c=>c.Distance);
    }

    private IEnumerable<long> NearbyAnchors(TerrainMap map,TerrainPoint area,int range,
        List<(long Node,float Height)> levels,CancellationToken token)
    {
        foreach(var (node,_) in NearbyCells(map,area,range,token))
        {
            token.ThrowIfCancellationRequested();
            var point=Point(map,node);
            if(Snap(map,point with{Z=null}).Node is not {} snapped||snapped/64!=node/64)continue;
            var actual=Point(map,snapped);
            if(levels.Any(level=>Math.Abs(level.Height-actual.Z!.Value)>40)
                ||area.Z is {} height&&!IRouteTerrain.MatchesHeight(actual.Z!.Value,height))continue;
            yield return snapped;
        }
    }

    // Display only. Distance on a 2D map can select a nearby walkable cell,
    // never a destination floor, an arrival or a transport connection.
    public TerrainWalk? FindDestinationApproach(TerrainPoint from,TerrainPoint to,CancellationToken token)
    {
        if(from.Map!=to.Map||Map(from.Map) is not {} map)return null;
        lock(gate)
        {
            token.ThrowIfCancellationRequested();
            var origin=Snap(map,from,out var levels);
            if(origin.Ambiguous&&!NearbyLevels(map,from,levels))return null;
            var start=origin.Node ?? NearbyAnchors(map,from,IRouteTerrain.OriginApproachYards,levels,token)
                .Select(node=>(long?)node).FirstOrDefault();
            if(start is null)return null;

            // Prefer the closest reachable point in the plane. For stacked cells at
            // the same distance prefer the shorter directed walk, never a vertical join.
            TerrainWalk? best=null;
            var attempts=0;
            var distance=HorizontalSquared(Point(map,start.Value),to);
            foreach(var (cell,squared) in NearbyCells(map,to,IRouteTerrain.AreaApproachYards,token))
            {
                if(squared>distance||attempts>=IRouteTerrain.ApproachCandidates)break;
                if(cell/64==start.Value/64)continue;
                for(var layer=0;layer<64&&attempts<IRouteTerrain.ApproachCandidates;layer++)
                {
                    token.ThrowIfCancellationRequested();
                    var id=cell+layer;
                    if(Surface(map,id) is not {} surface){if(layer==0)continue;break;}
                    if(surface.Value==0||to.Z is {} height&&!IRouteTerrain.MatchesHeight(surface.Height,height))continue;
                    attempts++;
                    if(FindNodes(map,start.Value,id,token) is not {Count:>1} cells)continue;
                    var walk=BuildWalk(map,cells);
                    if(walk.Yards<=0||best!=null&&walk.Yards>=best.Yards)continue;
                    best=walk;
                    distance=squared;
                }
            }
            return best is null?null:best with{NearbyStart=origin.Node is null,PartialFloorApproach=true};
        }
    }

    private TerrainWalk? AreaWalk(TerrainMap map,TerrainPoint from,List<(long Node,float Height)> starts,
        TerrainPoint to,List<(long Node,float Height)> ends,CancellationToken token)
    {
        int Boundary(List<long> cells,TerrainPoint area,List<(long Node,float Height)> levels,int index,int step)
        {
            if(levels.Count==1)return index;
            for(;index>=0&&index<cells.Count;index+=step)
            {
                var point=Point(map,cells[index]);var distance=HorizontalSquared(point,area);
                if(distance<16*16)continue;
                return distance<=40*40&&levels.All(l=>Math.Abs(l.Height-point.Z!.Value)<=40)?index:-1;
            }
            return -1;
        }
        TerrainWalk? best=null;
        foreach(var start in starts)
        foreach(var end in ends)
        {
            token.ThrowIfCancellationRequested();
            List<long> cells;
            if(HorizontalSquared(from,to)>1200*1200)
            {
                if(FindNodes(map,start.Node,end.Node,token) is not {} route)continue;
                cells=route;
            }
            else
            {
                var search=Search(map,start.Node,end.Node,null,token:token,limit:30000);
                if(!search.Previous.ContainsKey(end.Node))continue;
                cells=[end.Node];
                while(cells[^1]!=start.Node)cells.Add(search.Previous[cells[^1]]);
                cells.Reverse();
            }
            var first=Boundary(cells,from,starts,0,1);var last=Boundary(cells,to,ends,cells.Count-1,-1);
            if(first<0||last<=first)continue;
            var approach=BuildWalk(map,cells[first..(last+1)]);
            if(best is null||approach.Yards<best.Yards)best=approach;
        }
        return best is null?null:best with{PartialFloorApproach=true};
    }

    private (long? Node,bool Ambiguous) Snap(TerrainMap map,TerrainPoint point)=>Snap(map,point,out _);
    private (long? Node,bool Ambiguous) Snap(TerrainMap map,TerrainPoint point,out List<(long Node,float Height)> nearest)
    {
        var cs=TileYards/map.Cells;var x=(int)Math.Floor(point.X/cs)-map.Cx0*map.Cells;var y=(int)Math.Floor(point.Y/cs)-map.Cy0*map.Cells;
        long? best=null;var distance=double.MaxValue;var ambiguous=false;
        nearest=[];byte ground=255;
        for(var dx=-6;dx<=6;dx++)for(var dy=-6;dy<=6;dy++)
        {
            var gx=x+dx;var gy=y+dy;if(gx<0||gy<0||gx>=map.Nx*map.Cells||gy>=Gh(map))continue;
            var node=((long)gx*Gh(map)+gy)*64;var tile=Load(map,Cluster(map,node));if(tile is null)continue;
            var surfaces=new List<(long Node,float Height)>();
            for(var layer=0;layer<64;layer++)
            {
                var surface=Surface(map,node+layer);
                if(surface is null){if(layer>0)break;continue;}
                if(surface.Value.Value!=0)surfaces.Add((node+layer,surface.Value.Height));
            }
            if(surfaces.Count==0)continue;
            var unknownFloor=point.Z is null&&surfaces.Count>1;
            if(point.Z is { } z)
            {
                var candidate=surfaces.MinBy(surface=>Math.Abs(surface.Height-z));
                if(!IRouteTerrain.MatchesHeight(candidate.Height,z))continue;node=candidate.Node;
                unknownFloor=surfaces.Any(s=>s.Node!=candidate.Node && Math.Abs(s.Height-candidate.Height)>2.5
                    && Math.Abs(Math.Abs(s.Height-z)-Math.Abs(candidate.Height-z))<.001);
            }
            else node=surfaces[0].Node;
            var actual=Point(map,node);var d=Math.Pow(actual.X-point.X,2)+Math.Pow(actual.Y-point.Y,2);
            // The stored ground layer identifies outdoor terrain, not the player's floor.
            // Keep the nearest occupied cell even when ambiguous; searching farther must
            // not silently move an endpoint onto a neighbouring roof, mountain or floor.
            if(d<distance){best=unknownFloor?null:node;distance=d;ambiguous=unknownFloor;nearest=surfaces;ground=tile.Ground[Cell(map,node)];}
        }
        if(ambiguous&&nearest.Where(surface=>surface.Node%64==ground).Select(surface=>(long?)surface.Node).FirstOrDefault() is {} approach
            &&nearest.All(surface=>ReachesApproach(map,surface.Node,approach)&&ReachesApproach(map,approach,surface.Node)))return(approach,false);
        return(best,ambiguous);
    }
    private bool ReachesApproach(TerrainMap map,long from,long to)
    {
        // Stairs and sloping cell boundaries can store several nearby surfaces of one
        // walkable approach. Accept their common ground only when every possible floor
        // connects both ways through a few actual directed steps in the surrounding cells.
        var cell=to/64;var x=cell/Gh(map);var y=cell%Gh(map);
        var seen=new HashSet<long>{from};var queue=new Queue<(long Node,int Steps)>();queue.Enqueue((from,0));
        while(queue.TryDequeue(out var entry))
        {
            if(entry.Node==to)return true;if(entry.Steps==3)continue;
            foreach(var next in Moves(map,entry.Node))
                if(Math.Abs(next.Node/64/Gh(map)-x)<=1&&Math.Abs(next.Node/64%Gh(map)-y)<=1&&seen.Add(next.Node))
                    queue.Enqueue((next.Node,entry.Steps+1));
        }
        return false;
    }
    private IEnumerable<(long Node,double Cost)> Moves(TerrainMap map,long node,int? restrict=null)
    {
        var s=Surface(map,node);if(s is null)yield break;
        var cell=node/64;var x=cell/Gh(map);var y=cell%Gh(map);var cs=TileYards/map.Cells;
        if(node%64==0)
            for(var d=0;d<8;d++)if((s.Value.Tile.Moves[Cell(map,node)]&(1<<d))!=0)
            {
                var (dx,dy)=directions[d];var nx=x+dx;var ny=y+dy;
                if(nx<0||ny<0||nx>=map.Nx*map.Cells||ny>=Gh(map))continue;
                var next=(nx*Gh(map)+ny)*64;if(restrict is { } k&&Cluster(map,next)!=k)continue;
                if(Surface(map,next) is { } target)yield return(next,cs*(dx!=0&&dy!=0?Math.Sqrt(2):1)*(target.Value==2?IRouteTerrain.SwimCost:1));
            }
        if(s.Value.Tile.Links.TryGetValue(s.Value.Index,out var links))foreach(var next in links)
        {
            if(restrict is { } k&&Cluster(map,next)!=k)continue;
            if(Surface(map,next) is not { } target)continue;
            var nx=next/64/Gh(map);var ny=next/64%Gh(map);
            yield return(next,Math.Sqrt((nx-x)*(nx-x)+(ny-y)*(ny-y))*cs*(target.Value==2?IRouteTerrain.SwimCost:1));
        }
    }
    private Dictionary<long,List<(long Node,double Cost)>> Reverse(TerrainMap map,int k)
    {
        var tile=Load(map,k)!;if(tile.Reverse is not null)return tile.Reverse;
        var result=new Dictionary<long,List<(long,double)>>();
        for(var cell=0;cell<map.Cells*map.Cells;cell++)for(var layer=0;layer<64;layer++)
        {
            var n=Node(map,k,cell,layer);if(layer>0&&tile.FloorIndex(cell,layer)<0)break;
            foreach(var edge in Moves(map,n,k)){if(!result.TryGetValue(edge.Node,out var list))result[edge.Node]=list=[];list.Add((n,edge.Cost));}
        }
        tile.Reverse=result;return result;
    }
    private (Dictionary<long,double> Costs,Dictionary<long,long> Previous) Search(TerrainMap map,long start,long? goal,
        int? restrict,bool reverse=false,CancellationToken token=default,int limit=1500000)
    {
        var costs=new Dictionary<long,double>{{start,0}};var previous=new Dictionary<long,long>();var q=new PriorityQueue<(long,double),double>();q.Enqueue((start,0),0);
        var target=goal is { } g?Point(map,g):null;var expanded=0;
        while(q.TryDequeue(out var entry,out _))
        {
            var (node,cost)=entry;if(costs[node]!=cost)continue;if(node==goal)break;
            if(++expanded>limit)break;if(expanded%1024==0)token.ThrowIfCancellationRequested();
            var edges=reverse ? Reverse(map,restrict!.Value).GetValueOrDefault(node)??[] : Moves(map,node,restrict);
            foreach(var (next,length) in edges)
            {
                var ncost=cost+length;if(costs.TryGetValue(next,out var old)&&old<=ncost)continue;
                costs[next]=ncost;previous[next]=node;var p=target is null?null:Point(map,next);
                var h=p is null?0:Math.Sqrt(Math.Pow(p.X-target!.X,2)+Math.Pow(p.Y-target.Y,2));q.Enqueue((next,ncost),ncost+h);
            }
        }
        return(costs,previous);
    }
    public TerrainWalk? OnwardApproach(TerrainPoint origin,TerrainWalk walk,CancellationToken token)
        => TerrainApproaches.Onward(this,origin,walk,token);

    // A one-way break can send a short city walk up and over an entire building.
    // Use the opposite search only to locate a break. Both visible pieces must be
    // independently walkable in the requested direction. Never reverse a directed edge.
    public (TerrainWalk Before,TerrainWalk After)? SplitDetour(TerrainWalk walk,CancellationToken token)
    {
        var from=walk.Points[0];var to=walk.Points[^1];
        var span=Math.Sqrt(Math.Pow(from.X-to.X,2)+Math.Pow(from.Y-to.Y,2));
        if(span>1200||walk.Yards<Math.Max(600,2*span)||Map(from.Map) is not {} map)return null;
        lock(gate)
        {
            if(Snap(map,from).Node is not {} a||Snap(map,to).Node is not {} b||a==b)return null;
            var back=Search(map,b,a,null,token:token,limit:30000);
            if(!back.Costs.TryGetValue(a,out var length)||length*2>=walk.Yards)return null;
            var forward=Search(map,a,b,null,token:token,limit:30000);
            for(var n=a;back.Previous.TryGetValue(n,out var next);n=next)
            {
                if(!forward.Costs.TryGetValue(n,out var cost)||cost>length*1.25
                    ||forward.Costs.TryGetValue(next,out var beyond)&&beyond<=cost+400)continue;
                var left=Point(map,n);var right=Point(map,next);
                if(Math.Abs(left.Z!.Value-right.Z!.Value)>4||Math.Abs(left.X-right.X)>12||Math.Abs(left.Y-right.Y)>12)return null;
                var before=Find(from,left,token);var after=Find(right,to,token);
                if(before is null||after is null||before.Points[^1]!=left||after.Points[0]!=right
                    ||(before.Yards+after.Yards)*2>=walk.Yards)return null;
                return(before,after);
            }
            return null;
        }
    }
    internal TerrainWalk? FindStreetApproach(TerrainPoint from,TerrainPoint goal,
        IEnumerable<TerrainPoint> anchors,CancellationToken token)
    {
        if(from.Map!=goal.Map || goal.Z!=null || Map(from.Map) is not {} map)return null;
        lock(gate)
        {
            token.ThrowIfCancellationRequested();
            if(Snap(map,from).Node is not {} start)return null;
            const int radius=IRouteTerrain.OriginApproachYards;
            var limit=Math.Min(radius*radius,HorizontalSquared(Point(map,start),goal));
            var targets=anchors.Where(p=>p.Map==goal.Map && HorizontalSquared(p,goal)<limit)
                .Select(p=>Snap(map,p).Node).OfType<long>().Distinct()
                .Where(id=>id!=start && HorizontalSquared(Point(map,id),goal)<limit)
                .OrderBy(id=>HorizontalSquared(Point(map,id),goal)).ToArray();
            if(targets.Length==0)return null;
            // Share one directed search across the street alternatives. Stop
            // when the closest candidate is reached or the local budget runs out.
            var search=Search(map,start,targets[0],null,token:token,limit:32768);
            foreach(var target in targets)
            {
                if(!search.Previous.ContainsKey(target))continue;
                var path=new List<long>{target};
                while(path[^1]!=start)path.Add(search.Previous[path[^1]]);
                path.Reverse();
                return BuildWalk(map,path) with {NearbyEnd=true};
            }
            return null;
        }
    }

    public TerrainWalk? Find(TerrainPoint from,TerrainPoint to,CancellationToken token=default)
    {
        if(from.Map!=to.Map || Map(from.Map) is not { } map)return null;
        lock(gate)
        {
            var start=Snap(map,from).Node;var end=Snap(map,to).Node;if(start is null||end is null)return null;
            var key=$"{map.Id}:{start}:{end}";if(walks.TryGetValue(key,out var known))return known;
            var nodes=FindNodes(map,start.Value,end.Value,token);
            var result=nodes is null?null:BuildWalk(map,nodes);
            if(walks.Count>=512)walks.Clear();walks[key]=result;return result;
        }
    }
    private TerrainWalk BuildWalk(TerrainMap map,List<long> nodes)
    {
        var points=nodes.Select(node=>Point(map,node)).ToList();var yards=0d;var swim=false;var waterYards=0d;
        for(var i=1;i<points.Count;i++){var d=Math.Sqrt(Math.Pow(points[i].X-points[i-1].X,2)+Math.Pow(points[i].Y-points[i-1].Y,2));
            var water=Surface(map,nodes[i])?.Value==2;swim|=water;if(water)waterYards+=d;yards+=d*(water?IRouteTerrain.SwimCost:1);}
        // Only remove collinear cell centres. Never smooth through an untested wall or missing tile.
        var compact=new List<TerrainPoint>();
        for(var i=0;i<points.Count;i++)
        {
            if(i>0&&i+1<points.Count){var a=points[i-1];var b=points[i];var c=points[i+1];
                if(Math.Abs((b.X-a.X)*(c.Y-b.Y)-(b.Y-a.Y)*(c.X-b.X))<.0001
                    && Math.Sign(b.X-a.X)==Math.Sign(c.X-b.X)&&Math.Sign(b.Y-a.Y)==Math.Sign(c.Y-b.Y))continue;}
            compact.Add(points[i]);
        }
        return new TerrainWalk(compact,yards,swim){WaterYards=waterYards};
    }
    private List<Entrance>? Crossings(TerrainMap map,int k)
    {
        var key=(map.Id,k);
        if(crossings.TryGetValue(key,out var entries))return entries;
        if(Load(map,k) is not {} tile)return null;
        var size=tile.Entrances.Sum(e=>8+e.Edges.Count);
        if(size>2_000_000)return tile.Entrances;
        if(crossingSize+size>2_000_000){crossings.Clear();crossingSize=0;}
        crossingSize+=size;
        return crossings[key]=tile.Entrances;
    }
    private List<long>? FindNodes(TerrainMap map,long start,long end,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var sk=Cluster(map,start);var ek=Cluster(map,end);
        List<long>? Fine(long a,long b,int? k,int limit=1500000)
        {
            if(a==b)return[a];var search=Search(map,a,b,k,token:token,limit:limit);if(!search.Previous.ContainsKey(b))return null;
            var list=new List<long>{b};while(list[^1]!=a)list.Add(search.Previous[list[^1]]);list.Reverse();return list;
        }
        // A narrow street or staircase can cross a nearby tile boundary
        // outside the sampled entrances. Only follow actual directed moves.
        List<long>? AcrossSeam()=>Math.Abs(sk/map.Ny-ek/map.Ny)<=1 && Math.Abs(sk%map.Ny-ek%map.Ny)<=1
            ? Fine(start,end,null,16384) : null;
        if(sk==ek && Fine(start,end,sk) is { } direct)return direct;
        var starts=Search(map,start,null,sk,token:token).Costs;var ends=Search(map,end,null,ek,true,token).Costs;
        var q=new PriorityQueue<int,double>();var costs=new Dictionary<int,double>();var prev=new Dictionary<int,int>();
        var first=Load(map,sk);var last=Load(map,ek);if(first is null||last is null)return null;
        if(!last.Entrances.Any(entrance=>ends.ContainsKey(entrance.Node)))return AcrossSeam();
        for(var i=0;i<first.Entrances.Count;i++)if(starts.TryGetValue(first.Entrances[i].Node,out var cost)){var id=sk*4096+i;costs[id]=cost;q.Enqueue(id,cost);}
        var best=-1;var total=double.MaxValue;var expansions=0;
        while(q.TryDequeue(out var id,out var cost))
        {
            if(cost!=costs[id])continue;if(cost>=total)break;if(++expansions%512==0)token.ThrowIfCancellationRequested();
            var k=id/4096;var entries=Crossings(map,k);var ordinal=id%4096;if(entries is null||ordinal>=entries.Count)continue;
            var entrance=entries[ordinal];
            if(k==ek&&ends.TryGetValue(entrance.Node,out var tail)&&cost+tail<total){total=cost+tail;best=id;}
            foreach(var edge in entrance.Edges){var ncost=cost+edge.Cost;if(costs.TryGetValue(edge.Target,out var old)&&old<=ncost)continue;
                costs[edge.Target]=ncost;prev[edge.Target]=id;q.Enqueue(edge.Target,ncost);}
        }
        if(best<0)return AcrossSeam();
        var abstractPath=new List<int>{best};while(prev.TryGetValue(abstractPath[^1],out var p))abstractPath.Add(p);abstractPath.Reverse();
        var waypoints=new List<long>{start};foreach(var id in abstractPath)waypoints.Add(Crossings(map,id/4096)![id%4096].Node);waypoints.Add(end);
        var result=new List<long>{start};
        for(var i=1;i<waypoints.Count;i++)
        {
            var a=waypoints[i-1];var b=waypoints[i];var k=Cluster(map,a);
            var path=k==Cluster(map,b)?Fine(a,b,k):Moves(map,a).Any(e=>e.Node==b)?[a,b]:null;
            // Abstract data can include a drop shortcut excluded by the native safe walking reader.
            if(path is null)return Fine(start,end,null);result.AddRange(path.Skip(1));
        }
        return result;
    }
    public void Dispose()=>archive.Dispose();
}
