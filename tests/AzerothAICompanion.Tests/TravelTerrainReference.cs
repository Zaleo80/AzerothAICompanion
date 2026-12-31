using System.Collections;
using System.IO.Compression;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

// Connectivity only, independent of A*, entrance tables, cost heuristics and the
// ordered solver. Share coordinate transforms and the actual endpoint policy.
internal static class TravelTerrainReference
{
    internal static Func<TerrainPoint,TerrainPoint,bool> Retail(IEnumerable<TerrainPoint> endpoints)
    {
        var labels=new Dictionary<TerrainPoint,int>();
        int component=0;
        var seen=new BitArray(8192*8192);
        var pending=new Queue<int>();
        Span<int> neighbours=stackalloc int[4];
        foreach(var group in endpoints.Distinct().GroupBy(p=>p.Map))
        {
            var frame=RetailRoads.Catalogue.Values.SelectMany(m=>m.Regions)
                .Where(f=>f.World==group.Key && group.All(p=>RetailTerrain.Project(f,p)!=null))
                .MaxBy(f=>(f.Right-f.Left)*(f.Bottom-f.Top));
            Assert.NotNull(frame);
            var corridors=frame.Data.Value.HasCorridors;
            var anchors=group.Select(p=>(Point:p, Cell:frame.Nearest(RetailTerrain.Project(frame,p)!,true,p.Z)))
                .Where(a=>a.Cell!=null).ToLookup(a=>a.Cell!.Y*8192+a.Cell.X);
            seen.SetAll(false);
            foreach(var anchor in anchors)
            {
                if(seen[anchor.Key])continue;
                component++;
                seen[anchor.Key]=true;
                pending.Enqueue(anchor.Key);
                while(pending.TryDequeue(out var here))
                {
                    if(anchors.Contains(here))
                        foreach(var item in anchors[here])labels[item.Point]=component;
                    int count=frame.Neighbours(here%8192,here/8192,neighbours,1,corridors);
                    for(int i=0;i<count;i++)
                    {
                        var next=neighbours[i];
                        if(seen[next])continue;
                        seen[next]=true;
                        pending.Enqueue(next);
                    }
                }
            }
        }
        return (a,b)=>labels.TryGetValue(a,out var id)&&labels.GetValueOrDefault(b)==id;
    }

    // Collapse reciprocal ground moves. Keep one-way moves and floor links
    // directed, including across tile boundaries. Never consult HPA* entrances.
    internal static Func<TerrainPoint,TerrainPoint,bool> Forever(LocalTerrain terrain,IEnumerable<TerrainPoint> endpoints)
    {
        using var zip=new ZipArchive(GameFiles.Open("LocalNavigation.world-navigation.zip")!);
        var cells=new Dictionary<TerrainPoint,int>();
        var graph=new Dictionary<int,HashSet<int>>();
        int serial=0;
        foreach(var group in endpoints.Distinct().GroupBy(p=>p.Map))
        {
            var map=terrain.ReferenceMetadata.Maps.Single(m=>m.Id==group.Key);
            int size=map.Cells,height=map.Ny*size,width=map.Nx*size;
            var flags=new byte[height*width];
            var occupied=new BitArray(flags.Length);
            var extra=new HashSet<long>();
            var links=new List<(long From,long To)>();
            foreach(var entry in zip.Entries.Where(e=>e.FullName.StartsWith(group.Key+"/",StringComparison.Ordinal)))
            {
                var k=int.Parse(Path.GetFileNameWithoutExtension(entry.Name));
                int Cell(int i)=>(k/map.Ny*size+i/size)*height+k%map.Ny*size+i%size;
                using var read=new BinaryReader(entry.Open());
                Assert.Equal(1,read.ReadInt32());
                int count=read.ReadInt32(),floors=read.ReadInt32();
                var values=read.ReadBytes(count);
                var moves=read.ReadBytes(count);
                read.ReadBytes(count*5);
                for(int i=0;i<count;i++)
                {
                    int index=Cell(i);
                    occupied[index]=values[i]!=0;
                    flags[index]=moves[i];
                }
                var layers=new byte[count];
                var nodes=new long[floors];
                for(int i=0;i<floors;i++)
                {
                    var cell=read.ReadUInt16();
                    read.ReadByte();read.ReadSingle();
                    nodes[i]=Cell(cell)*64L+(++layers[cell]);
                    extra.Add(nodes[i]);
                }
                int edges=read.ReadInt32();
                for(int i=0;i<edges;i++)
                {
                    int src=read.ReadInt32();
                    links.Add((src<count?Cell(src)*64L:nodes[src-count],read.ReadInt64()));
                }
            }
            int[] offsets=[height,-height,1,-1,height+1,-height-1,height-1,1-height];
            int[] bits=[1,2,4,8,16,128,32,64];
            var ids=new int[flags.Length];
            var queue=new Queue<int>();
            for(int cell=0;cell<flags.Length;cell++)
            {
                if(!occupied[cell]||ids[cell]!=0)continue;
                ids[cell]=++serial;
                queue.Enqueue(cell);
                while(queue.TryDequeue(out int here))
                {
                    for(int i=0;i<8;i++)
                    {
                        if((flags[here]&bits[i])==0)continue;
                        int next=here+offsets[i];
                        if((uint)next>=flags.Length||!occupied[next]||Math.Abs(next%height-here%height)>1)continue;
                        if((flags[next]&bits[i^1])==0){links.Add((here*64L,next*64L));continue;}
                        if(ids[next]!=0)continue;
                        ids[next]=serial;
                        queue.Enqueue(next);
                    }
                }
            }
            var layersById=extra.ToDictionary(n=>n,_=>++serial);
            int Id(long n)=>n%64!=0?layersById.GetValueOrDefault(n):n/64<ids.Length?ids[n/64]:0;
            foreach(var link in links)
            {
                int a=Id(link.From),b=Id(link.To);
                if(a==b||a==0||b==0)continue;
                if(!graph.TryGetValue(a,out var adjacent))graph[a]=adjacent=[];
                adjacent.Add(b);
            }
            foreach(var point in group)
                if(terrain.ResolveCell(point).Node is {} node)cells[point]=Id(node);
        }
        return (a,b)=>
        {
            if(!cells.TryGetValue(a,out var start)||!cells.TryGetValue(b,out var end)||start==0||end==0)return false;
            var seen=new HashSet<int>{start};
            var q=new Queue<int>();
            q.Enqueue(start);
            while(q.TryDequeue(out var here))
            {
                if(here==end)return true;
                if(graph.TryGetValue(here,out var adjacent))
                    foreach(var next in adjacent)if(seen.Add(next))q.Enqueue(next);
            }
            return false;
        };
    }
}
