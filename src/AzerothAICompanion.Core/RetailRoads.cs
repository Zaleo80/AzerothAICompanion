using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Drawing;

namespace AzerothAICompanion.Core;

// The UI can show several distinct terrain worlds on the same map.
internal sealed class RetailRoads
{
    internal sealed record Cell(int X, int Y, MapPoint Position, bool Painted, Frame Region);
    private sealed record Index(string Client, World[] Worlds, Frame[] Frames);
    internal sealed record World([property: System.Text.Json.Serialization.JsonPropertyName("world")] int WorldId, int Tiles, string Sha256);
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
            if (index?.Client != RetailAtlas.Client) return [];
            var grids = index.Worlds.ToDictionary(w => w.WorldId, w => new Lazy<Grid>(() => new Grid(w)));
            foreach (var frame in index.Frames)
            {
                if (!grids.TryGetValue(frame.World,out var grid)) return [];
                frame.Data = grid;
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
        internal Grid(World world)
        {
            using var zip = Open();
            var entry = zip.GetEntry($"{world.WorldId}.bin") ?? throw new InvalidDataException();
            if (world.Tiles is < 1 or > 4096 || entry.Length != world.Tiles * 8194) throw new InvalidDataException();
            using var stream = entry.Open();
            data = new byte[entry.Length];
            stream.ReadExactly(data);
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(world.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            for (int p = 0; p < data.Length; p += 8194)
            {
                int x = data[p], y = data[p+1];
                if (x >= 64 || y >= 64 || offsets[y*64+x] != 0) throw new InvalidDataException();
                offsets[y*64+x] = p+2;
            }
        }

        internal int Flags(int x, int y)
        {
            if ((uint)x >= 8192 || (uint)y >= 8192) return 0;
            int offset = offsets[(y >> 7)*64 + (x >> 7)];
            return offset == 0 ? 0 : (data[offset + (y&127)*64 + (x&127)/2] >> ((x&1)*4)) & 15;
        }

        internal IEnumerable<(int X,int Y)> Tiles()
        {
            for (int i = 0; i < offsets.Length; i++)
                if (offsets[i] != 0) yield return ((i%64)*128, (i/64)*128);
        }
    }

    internal sealed class Frame(int mapId, int world, double[] bounds)
    {
        public int MapId { get; } = mapId;
        public int World { get; } = world;
        public double[] Bounds { get; } = bounds;
        internal Lazy<Grid> Data = null!;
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

        internal Cell? Nearest(MapPoint p, bool terrain)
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
                        else if (pixels[pos] == 0) pixels[pos] = green;
                    }
                }
            }
        }
        return pixels;
    }

    // Bits 4 and 8 describe undirected east and south edges, including tile seams.
    internal List<Cell> Route(Cell start, Cell goal, bool terrain = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var frame = start.Region;
        if (goal.Region != frame || !frames.Contains(frame)) return [];
        var grid = frame.Data.Value;
        int mask = terrain ? 1 : 2;
        bool Valid(Cell cell) => frame.Contains(cell.X,cell.Y) && (grid.Flags(cell.X,cell.Y)&mask) != 0 &&
            frame.At(cell.X,cell.Y) == cell;
        if (!Valid(start) || !Valid(goal)) return [];
        int key = start.Y*8192+start.X;
        var seen = new Dictionary<int,(int Parent,int Cost)> { [key] = (-1,0) };
        var queue = new PriorityQueue<int,int>();
        int Estimate(int x,int y) => Math.Abs(goal.X-x)+Math.Abs(goal.Y-y);
        queue.Enqueue(key,Estimate(start.X,start.Y));
        while (queue.TryDequeue(out var here,out var score))
        {
            token.ThrowIfCancellationRequested();
            int x = here%8192, y = here/8192, cost = seen[here].Cost;
            if (score != cost+Estimate(x,y)) continue;
            if (x == goal.X && y == goal.Y)
            {
                var path = new List<Cell>();
                for (int i = here; i >= 0; i = seen[i].Parent) path.Add(frame.At(i%8192,i/8192));
                path.Reverse();
                return path;
            }
            if (seen.Count >= 750_000) return [];
            int flags = grid.Flags(x,y);
            Visit(x+1,y,(flags&4)!=0);
            Visit(x,y+1,(flags&8)!=0);
            Visit(x-1,y,(grid.Flags(x-1,y)&4)!=0);
            Visit(x,y-1,(grid.Flags(x,y-1)&8)!=0);

            void Visit(int nx,int ny,bool linked)
            {
                if (!linked || !frame.Contains(nx,ny)) return;
                int next = ny*8192+nx, bits = grid.Flags(nx,ny);
                if ((bits&mask) == 0) return;
                int total = cost + ((bits&2) != 0 ? 1 : 2);
                if (seen.TryGetValue(next,out var old) && old.Cost <= total) return;
                seen[next] = (here,total);
                queue.Enqueue(next,total+Estimate(nx,ny));
            }
        }
        return [];
    }
}
