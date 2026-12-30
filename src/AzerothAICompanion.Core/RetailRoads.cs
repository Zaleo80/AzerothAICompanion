using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Drawing;
using System.Buffers.Binary;
using System.Numerics;

namespace AzerothAICompanion.Core;

// The UI can show several distinct terrain worlds on the same map.
internal sealed class RetailRoads
{
    internal sealed record Cell(int X, int Y, MapPoint Position, bool Painted, Frame Region)
    {
        internal bool Water => (Region.Data.Value.Flags(X,Y)&16)!=0;
    }
    private sealed record Index(string Client, World[] Worlds, Frame[] Frames, bool WaterMask);
    internal sealed record World([property: System.Text.Json.Serialization.JsonPropertyName("world")] int WorldId,
        int Tiles, string Sha256, int Cells, string HeightSha256, Dictionary<int,int[]>? Areas, string? CorridorSha256=null);
    private const double Step = 100d / 24;
    private static readonly Lazy<Dictionary<int,RetailRoads>> maps = new(Load);
    internal static IReadOnlyDictionary<int,RetailRoads> Catalogue => maps.Value;
    private readonly Frame[] frames;
    private RetailRoads(Frame[] regions) => frames = regions;
    internal static RetailRoads? For(CharacterState? state, int? map) =>
        GameFiles.RetailArtwork && map.HasValue && state != null &&
        SqliteKnowledgeStore.ClientKey(state) == RetailAtlas.Client &&
        RetailAtlas.For(state).SourceClient == RetailAtlas.Client ? maps.Value.GetValueOrDefault(map.Value) : null;

    private static ZipArchive Open() => new(GameFiles.Open("Retail.terrain.zip") ??
        throw new FileNotFoundException(), ZipArchiveMode.Read);

    private static Dictionary<int,RetailRoads> Load()
    {
        try
        {
            using var zip = Open();
            using var stream = zip.GetEntry("index.json")?.Open() ?? throw new InvalidDataException();
            var index = JsonSerializer.Deserialize<Index>(stream, Protocol.Json)!;
            if (index?.Client != RetailAtlas.Client || !index.WaterMask) return [];
            var grids = index.Worlds.ToDictionary(w => w.WorldId, w => new Lazy<Grid>(() => new Grid(w)));
            var areas = index.Worlds.ToDictionary(w=>w.WorldId,w=>w.Areas);
            foreach (var frame in index.Frames)
            {
                if (!grids.TryGetValue(frame.World,out var grid)) return [];
                frame.Data = grid;
                frame.Areas = areas[frame.World];
            }
            return index.Frames.GroupBy(f => f.MapId).ToDictionary(g => g.Key, g => new RetailRoads(g.ToArray()));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // One immutable grid per world, shared by every zone and overview.
    internal sealed class Grid
    {
        private readonly byte[] data;
        private readonly int[] offsets = new int[4096];
        private readonly Lazy<(byte[] Bands,int[] Rows)> elevations;
        private readonly Lazy<byte[]?> corridors;
        internal bool HasCorridors => corridors.Value!=null;
        private const int TileSize=2+8192+2048;
        // Centimetre rounding followed by quarter-yard bands.
        internal const double HeightUncertainty=.005+.125;
        internal Grid(World world)
        {
            using var zip = Open();
            var entry = zip.GetEntry($"{world.WorldId}.bin") ?? throw new InvalidDataException();
            if (world.Tiles is < 1 or > 4096 || entry.Length != world.Tiles * TileSize) throw new InvalidDataException();
            using var stream = entry.Open();
            data = new byte[entry.Length];
            stream.ReadExactly(data);
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(world.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            for (int p = 0; p < data.Length; p += TileSize)
            {
                int x = data[p], y = data[p+1];
                if (x >= 64 || y >= 64 || offsets[y*64+x] != 0) throw new InvalidDataException();
                offsets[y*64+x] = p+2;
            }
            elevations=new(()=>LoadElevations(world));
            corridors=new(()=>LoadCorridors(world));
        }

        private static byte[]? LoadCorridors(World world)
        {
            if(world.CorridorSha256 is not {Length:64} hash)return null;
            using var zip=Open();
            var entry=zip.GetEntry($"{world.WorldId}.corridors");
            if(entry==null || entry.Length!=world.Tiles*8192)return null;
            using var stream=entry.Open();
            var delta=new byte[entry.Length];
            stream.ReadExactly(delta);
            return Convert.ToHexString(SHA256.HashData(delta)).Equals(hash,StringComparison.OrdinalIgnoreCase)
                ? delta : null;
        }

        private (byte[],int[]) LoadElevations(World world)
        {
            using var zip=Open();
            var entry=zip.GetEntry($"{world.WorldId}.height") ?? throw new InvalidDataException();
            if (world.Cells<1 || world.Cells>world.Tiles*16384 || entry.Length!=2*world.Cells)
                throw new InvalidDataException();
            var bands=new byte[entry.Length];
            using var stream=entry.Open();
            stream.ReadExactly(bands);
            if (!Convert.ToHexString(SHA256.HashData(bands)).Equals(world.HeightSha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            // Only occupied cells have a height. Index each row once on the
            // first measured endpoint, leaving ordinary map previews lightweight.
            int count=0;
            var rows=new int[world.Tiles*128];
            for(int i=0;i<rows.Length;i++)
            {
                rows[i]=count;
                int start=(i/128)*TileSize+2+(i%128)*64;
                for(int n=0;n<64;n+=8)
                    count+=BitOperations.PopCount(BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(start+n,8)) & 0x1111111111111111UL);
            }
            if(count!=world.Cells)throw new InvalidDataException();
            return (bands,rows);
        }

        internal double? Height(int x,int y)
        {
            if ((Flags(x,y)&1)==0) return null;
            var (bands,rows)=elevations.Value;
            var tile=offsets[(y>>7)*64+(x>>7)];
            int index=rows[(tile/TileSize)*128+(y&127)];
            int start=tile+(y&127)*64;
            for(int i=0;i<(x&127)/2;i++)
                index+=BitOperations.PopCount((uint)(data[start+i]&0x11));
            if((x&1)!=0)index+=data[start+(x&127)/2]&1;
            return BinaryPrimitives.ReadInt16LittleEndian(bands.AsSpan(2*index,2))/4d;
        }

        internal int Flags(int x, int y,bool useCorridors=false)
        {
            if ((uint)x >= 8192 || (uint)y >= 8192) return 0;
            int offset = offsets[(y >> 7)*64 + (x >> 7)];
            if (offset==0) return 0;
            var cell=(y&127)*128+(x&127);
            int flags=(data[offset+cell/2] >> ((x&1)*4)) & 15;
            // Transit can add dry cells and east/south links. Selection,
            // heights, water, road paint and endpoint snapping stay original.
            if(useCorridors && corridors.Value is {} delta)
                flags|=(delta[offset/TileSize*8192+cell/2] >> ((x&1)*4)) & 13;
            return (data[offset+8192+cell/8] & (1<<(cell&7)))!=0 ? flags|16 : flags;
        }

        internal IEnumerable<(int X,int Y)> Tiles()
        {
            for (int i = 0; i < offsets.Length; i++)
                if (offsets[i] != 0) yield return ((i%64)*128, (i/64)*128);
        }
    }

    internal sealed record AreaRegion(MapBounds View,IReadOnlyList<MapBounds> Parts);
    internal sealed class Frame(int mapId, int world, double[] bounds)
    {
        public int MapId { get; } = mapId;
        public int World { get; } = world;
        public double[] Bounds { get; } = bounds;
        internal Lazy<Grid> Data = null!;
        internal IReadOnlyDictionary<int,int[]>? Areas;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<(int,bool),AreaRegion> regions=new();
        internal AreaRegion? AreaBounds(int id,bool clipForBrowsing=false)
        {
            if (regions.TryGetValue((id,clipForBrowsing),out var cached)) return cached;
            if (Bounds is not [_,_,_,_,0,0,1,1] || Areas?.GetValueOrDefault(id) is not {Length: >0} cells
                || cells.Length>(clipForBrowsing?16384:2048) || cells.Length%4!=0) return null;
            var parts=new List<MapBounds>(cells.Length/4);
            for(int i=0;i<cells.Length;i+=4)
            {
                int x=cells[i],y=cells[i+1],r=cells[i+2],b=cells[i+3];
                if (x<0 || y<0 || r>1024 || b>1024 || x>=r || y>=b) return null;
                double left=U(8*x)-xScale/2, top=V(8*y)-yScale/2;
                double right=U(8*r)-xScale/2, bottom=V(8*b)-yScale/2;
                if (clipForBrowsing)
                {
                    left=Math.Max(0,left);top=Math.Max(0,top);
                    right=Math.Min(1,right);bottom=Math.Min(1,bottom);
                    if (left>=right || top>=bottom) continue;
                }
                var part=new MapBounds(left,top,right-left,bottom-top);
                if (!part.Valid || left<0 || top<0 || right>1 || bottom>1) return null;
                parts.Add(part);
            }
            // Only the camera uses the envelope. Search highlights and arrival
            // checks must leave gaps between the actual terrain strips empty.
            if (parts.Count==0) return null;
            var l=parts.Min(p=>p.Left);
            var t=parts.Min(p=>p.Top);
            var view=new MapBounds(l,t,parts.Max(p=>p.Left+p.Width)-l,parts.Max(p=>p.Top+p.Height)-t);
            return regions.GetOrAdd((id,clipForBrowsing),new AreaRegion(view,parts.AsReadOnly()));
        }
        internal readonly int Left = Math.Max(0,(int)Math.Ceiling(4095.5-bounds[3]/Step));
        internal readonly int Top = Math.Max(0,(int)Math.Ceiling(4095.5-bounds[2]/Step));
        internal readonly int Right = Math.Min(8191,(int)Math.Floor(4095.5-bounds[1]/Step));
        internal readonly int Bottom = Math.Min(8191,(int)Math.Floor(4095.5-bounds[0]/Step));
        internal bool Contains(int x,int y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
        private readonly double xScale = Step*(bounds[6]-bounds[4])/(bounds[3]-bounds[1]);
        private readonly double yScale = Step*(bounds[7]-bounds[5])/(bounds[2]-bounds[0]);
        internal double U(int x) => Bounds[4]+(x-4095.5+Bounds[3]/Step)*xScale;
        internal double V(int y) => Bounds[5]+(y-4095.5+Bounds[2]/Step)*yScale;
        // Grid bounds can project a few floating-point units past a map edge.
        // Leave the inverse transform and genuinely out-of-frame values unchanged.
        private static double Edge(double value) => value is >= -1e-12 and <= 1.000000000001
            ? Math.Clamp(value, 0, 1) : value;
        internal Cell At(int x,int y) => new(x,y,new(Edge(U(x)),Edge(V(y))),(Data.Value.Flags(x,y)&2)!=0,this);

        internal bool Linked(int x,int y)
        {
            var grid=Data.Value;
            return (grid.Flags(x,y)&12)!=0 || (grid.Flags(x-1,y)&4)!=0 || (grid.Flags(x,y-1)&8)!=0;
        }

        internal int Neighbours(int x,int y,Span<int> keys,int mask,bool corridors=false)
        {
            var grid=Data.Value;
            corridors &= mask==1;
            int flags=grid.Flags(x,y,corridors),key=y*8192+x,count=0;
            if (x<Right && (flags&4)!=0 && (grid.Flags(x+1,y,corridors)&mask)!=0) keys[count++]=key+1;
            if (y<Bottom && (flags&8)!=0 && (grid.Flags(x,y+1,corridors)&mask)!=0) keys[count++]=key+8192;
            if (x>Left && (grid.Flags(x-1,y,corridors)&(4|mask))==(4|mask)) keys[count++]=key-1;
            if (y>Top && (grid.Flags(x,y-1,corridors)&(8|mask))==(8|mask)) keys[count++]=key-8192;
            return count;
        }

        private const int ComponentLimit=8192;

        // A missing connection is never inferred from reaching a search limit.
        // Require one fully explored component clear of the map boundary.
        internal (List<Cell> Before,List<Cell> After)? SeparatedPaths(
            IReadOnlyList<Cell> starts,IReadOnlyList<Cell> ends,double span,CancellationToken token,
            MapPoint? origin=null,MapPoint? destination=null)
        {
            if (starts.Count is 0 or > IRouteTerrain.ApproachCandidates+1 ||
                ends.Count is 0 or > IRouteTerrain.ApproachCandidates+1) return null;
            Dictionary<int,(int Parent,int Depth,int Root)> Explore(IReadOnlyList<Cell> roots,out bool complete)
            {
                var seen=new Dictionary<int,(int Parent,int Depth,int Root)>();
                var queue=new Queue<int>();
                for (int i=0;i<roots.Count;i++)
                {
                    int key=roots[i].Y*8192+roots[i].X;
                    if (seen.TryAdd(key,(-1,0,i))) queue.Enqueue(key);
                }
                Span<int> neighbours=stackalloc int[4];
                complete=true;
                while (queue.TryDequeue(out var here))
                {
                    token.ThrowIfCancellationRequested();
                    int x=here%8192,y=here/8192;
                    if (x==Left || x==Right || y==Top || y==Bottom) complete=false;
                    var count=Neighbours(x,y,neighbours,1);
                    var node=seen[here];
                    for (int i=0;i<count;i++)
                    {
                        if (seen.Count>=ComponentLimit) { complete=false; return seen; }
                        if (seen.TryAdd(neighbours[i],(here,node.Depth+1,node.Root))) queue.Enqueue(neighbours[i]);
                    }
                }
                return seen;
            }
            double Offset(Cell cell,MapPoint? point)
            {
                if (point==null) return 0;
                var dx=(cell.Position.X-point.X)/xScale;
                var dy=(cell.Position.Y-point.Y)/yScale;
                return Math.Sqrt(dx*dx+dy*dy)*Step;
            }
            var initial=starts.Select(c=>Offset(c,origin)).ToArray();
            var final=ends.Select(c=>Offset(c,destination)).ToArray();
            var left=Explore(starts,out var leftComplete);
            if (ends.Any(end=>left.ContainsKey(end.Y*8192+end.X)) || left.Count<6) return null;
            var right=Explore(ends,out var rightComplete);
            if ((!leftComplete && !rightComplete) || right.Count<6 || right.Keys.Any(left.ContainsKey)) return null;
            var grid=Data.Value;
            int first=-1,last=-1;
            double best=2*span;
            foreach (var (key,node) in left)
            {
                token.ThrowIfCancellationRequested();
                if (node.Depth<5 || node.Depth*Step>=best) continue;
                int x=key%8192,y=key/8192;
                if ((grid.Flags(x,y)&16)!=0) continue;
                for (int dy=-2;dy<=2;dy++)
                for (int dx=-2;dx<=2;dx++)
                {
                    if (!Contains(x+dx,y+dy)) continue;
                    var other=key+dy*8192+dx;
                    if (!right.TryGetValue(other,out var target) || target.Depth<5) continue;
                    var gap=Step*Math.Sqrt(dx*dx+dy*dy);
                    var missing=initial[node.Root]+final[target.Root]+gap;
                    // With a nearby endpoint, leave at least half the original
                    // span accounted for and rank missing distance explicitly.
                    if (missing>span/2) continue;
                    var score=(node.Depth+target.Depth)*Step+missing;
                    if (gap>12 || score>=best || (grid.Flags(x+dx,y+dy)&16)!=0 ||
                        grid.Height(x,y) is not {} z || grid.Height(x+dx,y+dy) is not {} otherZ ||
                        Math.Abs(z-otherZ)+2*Grid.HeightUncertainty>4) continue;
                    first=key;last=other;best=score;
                }
            }
            if (first<0) return null;
            // Reconstruct only links actually traversed on the undirected grid.
            List<Cell> Trace(int key,Dictionary<int,(int Parent,int Depth,int Root)> seen)
            {
                var cells=new List<Cell>();
                for (;key>=0;key=seen[key].Parent) cells.Add(At(key%8192,key/8192));
                return cells;
            }
            var before=Trace(first,left);
            before.Reverse();
            return (before,Trace(last,right));
        }

        internal int ApproachCost(MapPoint origin,Cell start)
        {
            var dx=(start.Position.X-origin.X)/xScale;
            var dy=(start.Position.Y-origin.Y)/yScale;
            return (int)Math.Ceiling(Math.Sqrt(dx*dx+dy*dy)*2*IRouteTerrain.SwimCost);
        }

        internal List<Cell> NearbyStarts(MapPoint p,Cell? anchor,Cell? goal,CancellationToken token,
            int yards=IRouteTerrain.OriginApproachYards,double? height=null)
        {
            double x0=(p.X-U(0))/xScale, y0=(p.Y-V(0))/yScale;
            double range=yards/Step;
            var candidates=new List<(double Distance,int X,int Y)>();
            var remaining=new HashSet<int>();
            for (var y=(int)Math.Ceiling(y0-range);y<=y0+range;y++)
            {
                token.ThrowIfCancellationRequested();
                for (var x=(int)Math.Ceiling(x0-range);x<=x0+range;x++)
                {
                    var d=(x-x0)*(x-x0)+(y-y0)*(y-y0);
                    if (d>range*range || !Contains(x,y) || x==goal?.X && y==goal.Y ||
                        (Data.Value.Flags(x,y)&1)==0 || !Linked(x,y)) continue;
                    // Height constrains the endpoint, not the intervening links.
                    // A climb within the disc must neither split one patch nor
                    // make a fully enclosed component appear to have an exit.
                    remaining.Add(y*8192+x);
                    if (height is {} observed && (Data.Value.Height(x,y) is not {} surface ||
                        !IRouteTerrain.MatchesHeight(surface,observed,Grid.HeightUncertainty))) continue;
                    candidates.Add((d,x,y));
                }
            }
            // Keep the closest cell in each connected patch within the search disc.
            // A cluster of adjacent cells must not consume every alternative start.
            if (candidates.Count==0) return [];
            var starts=new List<Cell>();
            var queue=new Queue<int>();
            Span<int> neighbours=stackalloc int[4];
            // Limit the omitted distance with the disc. To prove isolation,
            // explore an entire patch even if an arm leaves and re-enters
            // the disc. Reaching the goal, a frame boundary or the work
            // limit leaves the original endpoint fixed.
            if (anchor!=null)
            {
                var root=anchor.Y*8192+anchor.X;
                var visited=new HashSet<int>{root};
                queue.Enqueue(root);
                while (queue.TryDequeue(out var here))
                {
                    token.ThrowIfCancellationRequested();
                    int x=here%8192,y=here/8192;
                    if (x==goal?.X && y==goal.Y || x==Left || x==Right || y==Top || y==Bottom) return [];
                    if (remaining.Remove(here) && remaining.Count==0) return [];
                    int count=Neighbours(x,y,neighbours,1);
                    for (int i=0;i<count;i++)
                    {
                        if (!visited.Add(neighbours[i])) continue;
                        if (visited.Count>ComponentLimit) return [];
                        queue.Enqueue(neighbours[i]);
                    }
                }
            }
            // The opposite exact cell is excluded above. In a two-ended search
            // the opposite disc is disjoint. A patch with no outgoing link to
            // a non-candidate therefore cannot reach any possible destination.
            var eligible=new HashSet<int>(remaining);
            foreach (var candidate in candidates.Order())
            {
                var key=candidate.Y*8192+candidate.X;
                if (!remaining.Remove(key)) continue;
                bool exits=false;
                queue.Enqueue(key);
                while (queue.TryDequeue(out var here))
                {
                    token.ThrowIfCancellationRequested();
                    int count=Neighbours(here%8192,here/8192,neighbours,1);
                    for (int i=0;i<count;i++)
                    {
                        if (remaining.Remove(neighbours[i])) queue.Enqueue(neighbours[i]);
                        else if (!eligible.Contains(neighbours[i])) exits=true;
                    }
                }
                if (!exits) continue;
                starts.Add(At(candidate.X,candidate.Y));
                if (starts.Count==IRouteTerrain.ApproachCandidates) break;
            }
            return starts;
        }

        internal Cell? Nearest(MapPoint p, bool terrain, double? height=null)
        {
            if (p.X < Bounds[4] || p.X > Bounds[6] || p.Y < Bounds[5] || p.Y > Bounds[7]) return null;
            double x0 = (p.X-U(0))/xScale, y0 = (p.Y-V(0))/yScale;
            double best = 25;
            Cell? result = null;
            for (int y = (int)y0-5; y <= (int)y0+5; y++)
            for (int x = (int)x0-5; x <= (int)x0+5; x++)
            {
                if (!Contains(x,y) || (Data.Value.Flags(x,y)&(terrain ? 1 : 2)) == 0) continue;
                double distance = (x-x0)*(x-x0)+(y-y0)*(y-y0);
                if (distance > best) continue;
                if (height is {} observed && (Data.Value.Height(x,y) is not {} surface ||
                    !IRouteTerrain.MatchesHeight(surface,observed,Grid.HeightUncertainty))) continue;
                best = distance;
                result = At(x,y);
            }
            return result;
        }
    }

    internal Cell? Nearest(MapPoint point, bool terrain = false)
    {
        if (!point.Valid) return null;
        Cell? result = null;
        foreach (var frame in frames)
        {
            if (frame.Nearest(point,terrain) is not { } found) continue;
            if (result != null) return null; // Ambiguous overview inset.
            result = found;
        }
        return result;
    }

    internal IEnumerable<Frame> Regions => frames;

    internal int[] Overlay(int width, int height, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var pixels = new int[width*height];
        int blue = Color.DeepSkyBlue.ToArgb(), green = Color.FromArgb(95,65,215,140).ToArgb();
        foreach (var region in frames)
        {
            token.ThrowIfCancellationRequested();
            var grid = region.Data.Value;
            foreach (var (tx,ty) in grid.Tiles())
            {
                token.ThrowIfCancellationRequested();
                if (tx+127 < region.Left || tx > region.Right) continue;
                for (int y = Math.Max(ty,region.Top); y <= Math.Min(ty+127,region.Bottom); y++)
                {
                    int row = Math.Clamp((int)(region.V(y)*height),0,height-1)*width;
                    for (int x = Math.Max(tx,region.Left); x <= Math.Min(tx+127,region.Right); x++)
                    {
                        int flags = grid.Flags(x,y);
                        if ((flags&1) == 0) continue;
                        int pos = row + Math.Clamp((int)(region.U(x)*width),0,width-1);
                        if ((flags&2) != 0) pixels[pos] = blue;
                        else if (pixels[pos] == 0) pixels[pos] = (flags&16)!=0 ? Color.Teal.ToArgb() : green;
                    }
                }
            }
        }
        return pixels;
    }

    // Bits 4 and 8 describe undirected east and south edges, including tile seams.
    internal List<Cell> Route(Cell start, Cell goal, bool terrain = false, CancellationToken token = default) =>
        RouteFrom([start],goal,terrain,token);

    // Alternative starts share one search budget. Every root has no incoming segment.
    internal List<Cell> RouteFrom(IReadOnlyList<Cell> starts,Cell goal,bool terrain,CancellationToken token) =>
        RouteBetween(starts,[goal],terrain,token);

    internal const int SearchLimit=750_000;
    internal List<Cell> RouteBetween(IReadOnlyList<Cell> starts,IReadOnlyList<Cell> goals,bool terrain,CancellationToken token)
    {
        var remaining=SearchLimit;
        return RouteBetween(starts,goals,terrain,token,ref remaining);
    }

    internal List<Cell> RouteBetween(IReadOnlyList<Cell> starts,IReadOnlyList<Cell> goals,bool terrain,
        CancellationToken token,ref int remaining,MapPoint? openOrigin=null,bool useCorridors=false)
    {
        token.ThrowIfCancellationRequested();
        if (goals.Count is 0 or > IRouteTerrain.ApproachCandidates) return [];
        var frame = goals[0].Region;
        if (starts.Count is 0 or > IRouteTerrain.ApproachCandidates || remaining<starts.Count || !frames.Contains(frame)) return [];
        var grid = frame.Data.Value;
        if(useCorridors && (!terrain || starts.Count!=1 || goals.Count!=1 || openOrigin!=null || !grid.HasCorridors))return [];
        int mask = terrain ? 1 : 2;
        bool Valid(Cell cell) => frame.Contains(cell.X,cell.Y) && (grid.Flags(cell.X,cell.Y)&mask) != 0 &&
            frame.At(cell.X,cell.Y) == cell;
        if (goals.Any(goal=>goal.Region!=frame || !Valid(goal))) return [];
        var seen = new Dictionary<int,(int Parent,int Cost)>();
        var queue = new PriorityQueue<int,int>();
        int Estimate(int x,int y)
        {
            var best=int.MaxValue;
            for (var i=0;i<goals.Count;i++)
                best=Math.Min(best,Math.Abs(goals[i].X-x)+Math.Abs(goals[i].Y-y));
            return best;
        }
        foreach (var start in starts)
        {
            if (start.Region!=frame || !Valid(start)) return [];
            var key=start.Y*8192+start.X;
            // With several possible starts a zero-cost gap favours the root
            // closest to the goal. Rank omitted cells at the highest terrain
            // cost. Never add them to the path, its length or its duration.
            int initial=openOrigin!=null && starts.Count>1
                ? frame.ApproachCost(openOrigin,start) : 0;
            if (seen.TryAdd(key,(-1,initial)))
            {
                remaining--;
                queue.Enqueue(key,initial+Estimate(start.X,start.Y));
            }
        }
        // A small isolated destination can otherwise cause a full continent search.
        // Only reject when the entire connected component has been exhausted.
        Span<int> neighbours=stackalloc int[4];
        var targets=goals.Select(goal=>goal.Y*8192+goal.X).ToHashSet();
        var local=new HashSet<int>(targets);
        var fringe=new Queue<int>(targets);
        // Grow the reverse check only as the forward search grows. Reaching
        // a discovered start-side cell proves connectivity, never optimality.
        // Leave path costs and reconstruction entirely to the forward search.
        int nextCheck=0;
        while (queue.TryDequeue(out var here,out var score))
        {
            token.ThrowIfCancellationRequested();
            if (seen.Count>=nextCheck)
            {
                var limit=nextCheck==0 ? 256 : nextCheck*2;
                // On continent frames an enclosed destination can span
                // thousands of cells. Scale only when forward work warrants it.
                nextCheck=limit>=131072 ? int.MaxValue : limit;
                while (local.Count<limit && fringe.TryDequeue(out var cell))
                {
                    token.ThrowIfCancellationRequested();
                    if (seen.ContainsKey(cell))
                    {
                        nextCheck=int.MaxValue;
                        break;
                    }
                    var degree=frame.Neighbours(cell%8192,cell/8192,neighbours,mask,useCorridors);
                    for (int i=0;i<degree;i++)
                        if (local.Add(neighbours[i])) fringe.Enqueue(neighbours[i]);
                    if (fringe.Count==0) return [];
                }
            }
            int x = here%8192, y = here/8192, cost = seen[here].Cost;
            if (score != cost+Estimate(x,y)) continue;
            if (targets.Contains(here))
            {
                var path = new List<Cell>();
                for (int i = here; i >= 0; i = seen[i].Parent) path.Add(frame.At(i%8192,i/8192));
                path.Reverse();
                return path;
            }
            if (remaining<=0) return [];
            int count=frame.Neighbours(x,y,neighbours,mask,useCorridors);
            for (int i=0;i<count;i++)
            {
                int next=neighbours[i],nx=next%8192,ny=next/8192,bits=grid.Flags(nx,ny);
                int total = cost + ((bits&2) != 0 ? 1 : (bits&16)!=0 ? 2*IRouteTerrain.SwimCost : 2);
                if (seen.TryGetValue(next,out var old))
                {
                    if (old.Cost<=total) continue;
                }
                else if (remaining<=0) return [];
                else remaining--;
                seen[next] = (here,total);
                queue.Enqueue(next,total+Estimate(nx,ny));
            }
        }
        return [];
    }
}
