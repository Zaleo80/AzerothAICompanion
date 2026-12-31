using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace AzerothAICompanion.Core;

// Additional matched building and street surfaces. The base terrain remains
// independent, including its endpoint heights, water, and road presentation.
internal sealed class CitySurfaces
{
    internal const string Archive = "Retail.cities.zip";
    private sealed record Index(string Client, City[] Cities);
    private sealed record City(int MapId, int World, int Left, int Top, int Width, int Height, string Sha256);
    private const double Origin = 51200d/3;
    private const int Climb = 6;
    private readonly City city;
    private readonly byte[] data;
    private readonly int[] blocks;
    private readonly int heights, flags, regions;
    private static readonly Lazy<(City City, Lazy<CitySurfaces?> Grid)[]> grids = new(Load);

    private static (City, Lazy<CitySurfaces?>)[] Load()
    {
        try
        {
            using var zip = new ZipArchive(GameFiles.Open(Archive) ?? throw new InvalidDataException());
            using var stream = zip.GetEntry("index.json")?.Open() ?? throw new InvalidDataException();
            var index = JsonSerializer.Deserialize<Index>(stream, Protocol.Json);
            if (index?.Client != RetailAtlas.Client || index.Cities is not {Length: >0 and <=64}) return [];
            return index.Cities.Select(c => (c, new Lazy<CitySurfaces?>(() => Read(c)))).ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        { return []; }
    }

    private static CitySurfaces? Read(City city)
    {
        try
        {
            using var zip = new ZipArchive(GameFiles.Open(Archive) ?? throw new InvalidDataException());
            var entry = zip.GetEntry($"{city.MapId}.bin");
            if (entry is not {Length: >=8 and <=100_000_000}) return null;
            using var stream = entry.Open();
            byte[] raw = new byte[entry.Length];
            stream.ReadExactly(raw);
            return Convert.ToHexString(SHA256.HashData(raw)).Equals(city.Sha256, StringComparison.OrdinalIgnoreCase)
                ? new(city, raw) : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { return null; }
    }

    private CitySurfaces(City source, byte[] raw)
    {
        city = source;
        data = raw;
        int columns = BitConverter.ToInt32(raw), cells = BitConverter.ToInt32(raw, 4);
        if (city.Width is <1 or >8192 || city.Height is <1 or >8192 || columns <= 0 ||
            columns > city.Width*city.Height || cells <= 0 || 8L+columns+5L*cells != raw.Length)
            throw new InvalidDataException();
        heights = 8+columns;
        flags = heights+2*cells;
        regions = flags+cells;
        blocks = new int[(columns+15)/16];
        int total = 0;
        for (int i=0; i<columns; i++)
        {
            if (i%16 == 0) blocks[i/16] = total;
            total += data[8+i];
        }
        if (total != cells) throw new InvalidDataException();
    }

    private static (double X, double Y) Project(City c, TerrainPoint p) =>
        ((Origin-p.Y)*2-c.Left-.5, (Origin-p.X)*2-c.Top-.5);

    internal static CitySurfaces? For(TerrainPoint a, TerrainPoint b)
    {
        if (a.Map != b.Map || !GameFiles.CitySurfaces) return null;
        foreach (var (c, grid) in grids.Value)
        {
            bool Inside(TerrainPoint p)
            {
                var (x,y) = Project(c,p);
                return x>=0 && x<c.Width && y>=0 && y<c.Height;
            }
            if (a.Map==c.World && Inside(a) && Inside(b)) return grid.Value;
        }
        return null;
    }

    private int First(int column)
    {
        int n = blocks[column/16];
        for (int i=column&~15; i<column; i++) n += data[8+i];
        return n;
    }

    private readonly record struct Cell(int Column, int Id);
    private int Height(int i) => BitConverter.ToUInt16(data, heights+2*i);
    private int Region(int i) => BitConverter.ToUInt16(data, regions+2*i);
    private TerrainPoint World(Cell p) => new(city.World, Origin-(city.Top+p.Column/city.Width+.5)/2,
        Origin-(city.Left+p.Column%city.Width+.5)/2, Height(p.Id)/8d-384);

    private IEnumerable<(Cell Cell, double Offset)> Near(TerrainPoint p, int yards)
    {
        var (u,v) = Project(city,p);
        for (int y=Math.Max(0,(int)v-2*yards); y<=Math.Min(city.Height-1,(int)v+2*yards); y++)
        for (int x=Math.Max(0,(int)u-2*yards); x<=Math.Min(city.Width-1,(int)u+2*yards); x++)
        {
            double d = ((x-u)*(x-u)+(y-v)*(y-v))/4;
            int k = y*city.Width+x;
            if (d>yards*yards || k>=heights-8 || data[8+k]==0) continue;
            int first = First(k);
            for (int i=first; i<first+data[8+k]; i++)
            {
                double dz = p.Z is {} z ? Math.Abs(Height(i)/8d-384-z) : 0;
                if (dz<=2.5) yield return (new(k,i),d+dz*dz);
            }
        }
    }

    // Use the same tight endpoints and reciprocal components for coverage
    // queries as for a walk to an exact service, without running a second path search.
    internal bool Connected(TerrainPoint from, TerrainPoint to) =>
        Near(from,2).Select(c=>Region(c.Cell.Id)).Intersect(Near(to,2).Select(c=>Region(c.Cell.Id))).Any();

    // A landing is only a candidate. Its remaining walk must be solved on
    // this same surface, without jumping to a roof above an indoor contact.
    internal TerrainPoint? Landing(TerrainPoint target)
    {
        var ends = Near(target,2).Select(c=>Region(c.Cell.Id)).ToHashSet();
        if (ends.Count==0) return null;
        var options = Near(target with{Z=null},24)
            .Where(p=>(data[flags+p.Cell.Id]&16)!=0 && ends.Contains(Region(p.Cell.Id)))
            .OrderBy(p=>p.Offset);
        foreach (var option in options)
        {
            var point=World(option.Cell);
            if (Near(point with{Z=null},1).Any(c=>Height(c.Cell.Id)<Height(option.Cell.Id)-20)) continue;
            return point;
        }
        return null;
    }

    internal TerrainWalk? Find(TerrainPoint from, TerrainPoint to, CancellationToken token,
        bool fromArea=false, bool toArea=false)
    {
        token.ThrowIfCancellationRequested();
        // A game quest-area marker is approximate. Use at most one base
        // terrain cell around it. Named contacts and services keep the tight snap.
        IEnumerable<(Cell Cell,double Offset)> Options(TerrainPoint p,bool area) =>
            Near(p,area && p.Z==null ? 5 : 2)
                .Where(c=>!area || c.Offset<=Math.Pow(100d/24,2))
                .GroupBy(c=>Region(c.Cell.Id)).Select(g=>g.MinBy(c=>c.Offset));
        var starts = Options(from,fromArea);
        var ends = Options(to,toArea);
        // One component must contain both ends. Never change levels at a
        // crossing merely because the projected coordinates happen to agree.
        var candidates = starts.Join(ends, s=>Region(s.Cell.Id), t=>Region(t.Cell.Id),
            (s,t)=>(Start:s.Cell, End:t.Cell, Distance:s.Offset+t.Offset)).ToList();
        if (candidates.Count==0) return null;
        var (start,end,_) = candidates.MinBy(c=>c.Distance);
        int width=city.Width;
        int Heuristic(int k) => Math.Abs(k%width-end.Column%width)+Math.Abs(k/width-end.Column/width);
        int[] offsets = [-1,width,1,-width];
        var pending = new PriorityQueue<Cell,(int,int)>();
        var seen = new Dictionary<int,(int Steps, Cell Parent)> { [start.Id]=(0,start) };
        pending.Enqueue(start,(Heuristic(start.Column),0));
        while (pending.TryDequeue(out var here, out var score))
        {
            token.ThrowIfCancellationRequested();
            int steps = seen[here.Id].Steps;
            if (steps != -score.Item2) continue;
            if (here == end)
            {
                var points = new List<TerrainPoint>();
                int previous = 0;
                while (here != start)
                {
                    var parent = seen[here.Id].Parent;
                    int direction = parent.Column-here.Column;
                    if (direction!=previous) points.Add(World(here));
                    previous=direction;
                    here=parent;
                }
                points.Add(World(start));
                points.Reverse();
                if (points.Count>32768) return null;
                return new(points, steps*.5, false) { PathMapId=city.MapId, CityPath=true };
            }
            if (seen.Count>1_000_000) return null;
            for (int direction=0; direction<4; direction++)
            {
                if ((data[flags+here.Id] & (1<<direction))==0) continue;
                int k=here.Column+offsets[direction];
                if ((uint)k>=(uint)(heights-8)) continue;
                int first=First(k);
                for (int i=first; i<first+data[8+k]; i++)
                {
                    if (Math.Abs(Height(i)-Height(here.Id))>Climb || Region(i)!=Region(here.Id)
                        || (data[flags+i] & (1<<(direction^2)))==0) continue;
                    if (seen.TryGetValue(i,out var old) && old.Steps<=steps+1) break;
                    seen[i]=(steps+1,here);
                    pending.Enqueue(new(k,i),(steps+1+Heuristic(k),-steps-1));
                    break;
                }
            }
        }
        return null;
    }
}
