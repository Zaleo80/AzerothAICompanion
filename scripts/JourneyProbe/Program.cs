using System.Diagnostics;
using System.Text;
using System.Text.Json;
using AzerothAICompanion.Core;

if(args.Length is 2 or 3&&args[0]=="--navigation-state")
{
    var file=Path.GetFullPath(args[1]);
    if(new FileInfo(file).Length>32_000_000)throw new InvalidDataException("Oversized character replay.");
    var state=JsonSerializer.Deserialize<CharacterState>(File.ReadAllText(file),Protocol.Json)
        ??throw new InvalidDataException("Missing character replay.");
    if(args.Length==3)PublicNavigationData.Load(Path.GetFullPath(args[2]));
    var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var plan=LocalNavigationPlanner.Build(state,PlayerMapSnapshot.From(state),now,allowPrevious:true);
    Console.WriteLine(JsonSerializer.Serialize(new{plan.Complete,plan.NeedsResearch,plan.UnresolvedOriginApproach,plan.UnresolvedApproach,
        plan.LocalRouteNotice,plan.Route.Status,plan.Route.CompletedStops,plan.Route.RequestedStops,
        Paths=plan.Paths.Count,Maps=plan.Paths.Select(pin=>pin.MapId).Distinct(),
        Modes=plan.Route.Legs.Where(leg=>!leg.Edge.LocalJoin).Select(leg=>leg.Edge.Mode).Distinct(),
        ProviderRequestSent=false},new JsonSerializerOptions(Protocol.Json){WriteIndented=true}));
    return;
}

if(args.Length==2&&args[0]=="--revision-sources")
{
    var parts=args[1].Split('/');if(parts.Length!=3||parts[0]!="Forever"||!Version.TryParse(parts[1],out _)||!parts[2].All(char.IsAsciiDigit))throw new ArgumentException("Supply a supported observed client key.");
    var temporary=Path.Combine(Path.GetTempPath(),"ai-public-revision-probe-"+Guid.NewGuid().ToString("N"));
    try
    {
        var state=new CharacterState{CharacterId="public-reference-probe",Sections=new(){["client"]=new("available",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            new(){["flavor"]=parts[0],["version"]=parts[1],["build"]=parts[2]})}};
        using var http=PublicRevisionChecks.CreateClient();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var revisionResults=await new PublicRevisionChecks(http,temporary).CheckAllAsync(state,[],token:timeout.Token);
        Console.WriteLine(JsonSerializer.Serialize(revisionResults.Select(row=>new{Component=row.Component.ToString(),State=row.State.ToString(),row.Detail}),new JsonSerializerOptions(Protocol.Json){WriteIndented=true}));
    }
    finally
    {
        if(Path.GetFullPath(temporary).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
            &&Path.GetFileName(temporary).StartsWith("ai-public-revision-probe-",StringComparison.Ordinal)&&Directory.Exists(temporary))Directory.Delete(temporary,true);
    }
    return;
}

if(args.Length==2&&args[0]=="--fishing-source")
{
    var fish=FishingReferences.Parse(File.ReadAllBytes(Path.GetFullPath(args[1])));
    Console.WriteLine(JsonSerializer.Serialize(new{fish.PublishedDate,fish.Total,Zones=fish.Spots.Select(spot=>spot.Zone).Distinct().Count(),Spots=fish.Spots.Count,
        Items=fish.Spots.SelectMany(spot=>spot.Catches).Select(item=>item.ItemId).Distinct().Count(),PublisherBuild="Unspecified"},Protocol.Json));return;
}
var directory=Path.Combine(Path.GetTempPath(),"ai-journey-profile-"+Guid.NewGuid().ToString("N"));
var results=new List<object>();
try
{
    var store=new SqliteCharacterStore(directory);
    foreach(var count in new[]{1000,20000})
    {
        var state=new CharacterState{CharacterId="benchmark",SessionId="fixture",History=Enumerable.Range(1,count)
            .Select(i=>new HistoricalEvent("fixture",new(i,"quest_accepted","fixture-"+i,1000+i))).ToList()};
        await store.SaveAsync(state,default);await store.LoadAsync(state.CharacterId,default);
        var samples=new List<double>();var allocated=GC.GetTotalAllocatedBytes(true);var watch=Stopwatch.StartNew();
        for(var i=0;i<20;i++)
        {
            var iteration=Stopwatch.StartNew();await store.SaveAsync(state,default);var restored=await store.LoadAsync(state.CharacterId,default);
            if(restored!.History.Count!=count)throw new InvalidOperationException("Profile lost evidence.");samples.Add(iteration.Elapsed.TotalMilliseconds);
        }
        watch.Stop();var bytes=Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(state,Protocol.Json));
        results.Add(new{Events=count,Iterations=20,MeanSaveLoadMilliseconds=watch.Elapsed.TotalMilliseconds/20,P95Milliseconds=samples.Order().ElementAt(18),
            AllocatedBytesPerSaveLoad=(GC.GetTotalAllocatedBytes(true)-allocated)/20,SerializedBytes=bytes,DatabaseBytes=new FileInfo(Path.Combine(directory,"AzerothAICompanion.db")).Length});
    }
    Console.WriteLine(JsonSerializer.Serialize(results,new JsonSerializerOptions(Protocol.Json){WriteIndented=true}));
}
finally
{
    var root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))+Path.DirectorySeparatorChar;
    if(Path.GetFullPath(directory).StartsWith(root,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(directory).StartsWith("ai-journey-profile-",StringComparison.Ordinal)&&Directory.Exists(directory))Directory.Delete(directory,true);
}
