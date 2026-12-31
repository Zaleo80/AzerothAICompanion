namespace AzerothAICompanion.Core;

// A researched objective can cover a region. A display radius, quest-map
// hint, pickup or hand-in is never authority to move an interaction.
internal static class ObjectiveEntrances
{
    internal static bool Bounded(MapPoi pin)=>pin is {Valid:true,QuestId:>0,QuestPhase:"Objective",Geometry:"Area"}
        && (pin.ShapePoints is {Count:>=3} || pin.Radius is >0);

    internal static bool Contains(MapPoi pin,MapPoint point)
    {
        if(!point.Valid || !Bounded(pin))return false;
        if(pin.ShapePoints is not {Count:>=3} polygon)
            return Math.Pow(point.X-pin.X,2)+Math.Pow(point.Y-pin.Y,2)<=pin.Radius*pin.Radius;
        bool inside=false;
        var a=polygon[^1];
        foreach(var b in polygon)
        {
            if((a.Y>point.Y)!=(b.Y>point.Y) && point.X<a.X+(b.X-a.X)*(point.Y-a.Y)/(b.Y-a.Y))inside=!inside;
            a=b;
        }
        return inside;
    }

    internal static IEnumerable<MapPoint> Candidates(IRouteTerrain terrain,MapPoi pin,
        TerrainPoint? previous,TerrainPoint? following,CancellationToken token,IEnumerable<TerrainPoint>? landings=null)
    {
        if(!Bounded(pin))yield break;
        var center=new MapPoint(pin.X,pin.Y);
        if(terrain.World(pin.MapId,center) is not {} anchor)yield break;
        var polygon=pin.ShapePoints is {Count:>=3} vertices?vertices:null;
        var radius=pin.Radius.GetValueOrDefault();
        double left=polygon?.Min(p=>p.X)??center.X-radius, right=polygon?.Max(p=>p.X)??center.X+radius;
        double top=polygon?.Min(p=>p.Y)??center.Y-radius, bottom=polygon?.Max(p=>p.Y)??center.Y+radius;
        // A service can land inside the objective even though its departure
        // and the next required stop are both on a different continent.
        // This only supplies samples. The solver still checks the entire ride.
        var targets=(landings??[]).Where(p=>p.Map==anchor.Map && terrain.OnMap(p,pin.MapId) is {} view
                && Contains(pin,view.Point))
            .Distinct().OrderBy(p=>Gap(p,anchor)).Take(2)
            .Concat(new[]{previous,following,anchor}.OfType<TerrainPoint>().Where(t=>t.Map==anchor.Map)).Distinct().ToList();
        var samples=new List<MapPoint>{center};
        foreach(var p in targets)
            if(terrain.OnMap(p,pin.MapId) is {} view)samples.Add(view.Point);
        // Stratify the entire extent, including concave polygons whose
        // centre can be outside. Only real cells inside the shape survive.
        for(int i=0;i<7;i++)
        for(int j=0;j<7;j++)
            samples.Add(new(left+(i+.5)*(right-left)/7,top+(j+.5)*(bottom-top)/7));
        var cells=new Dictionary<MapPoint,TerrainPoint>();
        foreach(var sample in samples)
        {
            token.ThrowIfCancellationRequested();
            if(!Contains(pin,sample)||terrain.World(pin.MapId,sample) is not {} world||world.Map!=anchor.Map
                ||terrain.Find(world,world,token) is not {Points.Count:>0} walk)continue;
            var cell=walk.Points[0];
            if(terrain.OnMap(cell,pin.MapId) is not {} mapped||!Contains(pin,mapped.Point)
                ||terrain.HasAmbiguousFloor(cell with{Z=null}))continue;
            cells.TryAdd(mapped.Point,cell);
        }
        if(cells.Count==0)yield break;
        static double Gap(TerrainPoint a,TerrainPoint b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
        var chosen=new List<TerrainPoint>();
        foreach(var target in targets)
        {
            if(cells.Count==0)yield break;
            var nearest=cells.MinBy(c=>Gap(c.Value,target));
            chosen.Add(nearest.Value);
            cells.Remove(nearest.Key);
            yield return nearest.Key;
        }
        while(cells.Count>0 && chosen.Count<5)
        {
            var far=cells.MaxBy(c=>chosen.Min(a=>Gap(a,c.Value)));
            chosen.Add(far.Value);
            cells.Remove(far.Key);
            yield return far.Key;
        }
    }
}
