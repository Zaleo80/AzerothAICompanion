using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

GameFiles.UseFixtures(Path.GetFullPath("vendor"));
string Required(string option)
{var index=Array.IndexOf(args,option);return index>=0&&index+1<args.Length?args[index+1]:throw new ArgumentException("Supply "+option);}
if (args.Contains("--retail-artwork"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
    using var http = PublicRevisionChecks.CreateClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("AzerothAICompanion-PublicReferences/1.0");
    var directory = Path.GetFullPath(Required("--output"));
    RetailAtlas.Restore(directory);
    var result = await RetailMapImage.PrepareMissing(http, directory, timeout.Token);
    Console.WriteLine($"Retail artwork ready for {result.Available} of {result.Total} candidate maps.");
    return;
}
var client=Required("--client");var parts=client.Split('/');
if(parts.Length!=3||parts[0]!="Forever"||!Version.TryParse(parts[1],out _)||parts[2].Length==0||!parts[2].All(char.IsAsciiDigit))
    throw new ArgumentException("Supply the supported observed release client key.");
var output=Path.GetFullPath(Required("--output"));
var working=Path.Combine(Path.GetTempPath(),"ai-release-references-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(working);
var seed=args.Contains("--source")?Path.GetFullPath(Required("--source")):BundledPublicReferences.Ensure(working);
var state=new CharacterState{CharacterId="release-public-references",Sections=new(){["client"]=new("available",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
    new(){["flavor"]=parts[0],["version"]=parts[1],["build"]=parts[2]})}};
var progress=new Progress<string>(Console.WriteLine);
try
{
    // Load only validated public generations; settings, characters, consent and AI history are never read.
    PublicNavigationData.Load(seed);PublicReferenceAssets.Load(seed,PublicMapImageCodec.Valid);
    if (args.Contains("--retain-bundled"))
    {
        if (args.Contains("--source") || client != BundledPublicReferences.Manifest.TargetClientKey)
            throw new InvalidDataException("Only a matching embedded release snapshot can be retained.");
        Console.WriteLine("Revalidating existing embedded components offline. Source evidence dates are unchanged.");
    }
    else using(var http=PublicResourceDownloads.CreateClient(working))
    using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(15)))
    {
        http.Timeout=TimeSpan.FromSeconds(90);http.DefaultRequestHeaders.UserAgent.ParseAdd("AzerothAICompanion-ReleaseReferences/1.0");
        var pages=MapCatalog.WorldMaps.Select(map=>new PublicPoiPage(map.Id,map.Points.Select(pin=>pin.SourceUrl)
            .FirstOrDefault(url=>url?.StartsWith("https://undying.app/zones/",StringComparison.Ordinal)==true)??""))
            .Where(page=>page.Url.Length>0).ToList();
        // This is an explicit release-authoring action, never application startup or an automated test.
        await new PublicMapUpdates(http).RefreshIfChangedAsync(working,state,pages,progress,timeout.Token);
        foreach(var component in Enum.GetValues<PublicResourceComponent>().Where(PublicReferenceAssets.Supports))
        {
            try{await new ReferenceAssetUpdater(http).Fetch(working,state,component,progress,timeout.Token);}
            catch(HttpRequestException error) when(error.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone
                &&PublicReferenceAssets.Current(component) is not null)
            {
                Console.WriteLine($"{component} source unavailable ({error.StatusCode}). Retaining the validated release snapshot with its original provenance.");
            }
        }
    }
    var members=new Dictionary<string,string>();var sources=new List<PublicPoiSource>();
    void Add(string name,string path)
    {if(!BundledPublicReferences.Allowed(name)||!members.TryAdd(name,path))throw new InvalidDataException("Invalid release member: "+name);}
    void Generation(string prefix,string directory,IEnumerable<string> names)
    {
        var id=Path.GetFileName(directory);if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid public generation identity.");
        var pointer=Path.Combine(working,Guid.NewGuid().ToString("N")+".pointer");File.WriteAllText(pointer,id);
        Add(prefix+"/current.json",pointer);
        foreach(var name in names)Add(prefix+"/"+id+"/"+name,Path.Combine(directory,name));
    }
    var navigation=PublicNavigationData.Current??throw new InvalidDataException("Missing release terrain/transport/POIs.");
    // An unchanged seeded generation remains the selected immutable view, with its original receipt.
    var navDirectory=new[]{working,seed}.Select(location=>Path.Combine(location,"PublicMapReferences")).Where(Directory.Exists)
        .SelectMany(location=>Directory.GetFiles(location,"receipt.json",SearchOption.AllDirectories))
        .First(path=>JsonSerializer.Serialize(JsonSerializer.Deserialize<PublicMapReceipt>(File.ReadAllText(path),Protocol.Json),Protocol.Json)
            ==JsonSerializer.Serialize(navigation.Receipt,Protocol.Json));
    Generation("PublicMapReferences",Path.GetDirectoryName(navDirectory)!,navigation.Receipt.Files.Keys.Append("receipt.json"));
    sources.AddRange(navigation.Receipt.Sources);sources.AddRange(navigation.Pois.Sources);
    foreach(var component in Enum.GetValues<PublicResourceComponent>().Where(PublicReferenceAssets.Supports))
    {
        var set=PublicReferenceAssets.Current(component)??throw new InvalidDataException("Missing release component "+component);
        Generation("PublicReferenceAssets/"+component,set.Directory,set.Manifest.Files.Keys.Append("manifest.json"));
        sources.AddRange(set.Manifest.Sources);
    }
    foreach(var source in sources.DistinctBy(source=>source.Url))
    {
        var name="PublicResourceDownloads/"+PublicMapUpdates.Hash(Encoding.UTF8.GetBytes(source.Url))+".json";
        var captured=new[]{working,seed}.Select(location=>Path.Combine(location,name)).FirstOrDefault(File.Exists);
        if(captured is not null&&PublicResourceDownloads.CapturedRevision(Path.GetDirectoryName(Path.GetDirectoryName(captured)!)!,source) is not null)Add(name,captured);
    }
    Directory.CreateDirectory(output);var candidate=Path.Combine(output,"bundle.pending.zip");
    using(var archive=ZipFile.Open(candidate,ZipArchiveMode.Create))
        foreach(var pair in members.OrderBy(pair=>pair.Key,StringComparer.Ordinal))
            archive.CreateEntryFromFile(pair.Value,pair.Key,CompressionLevel.Optimal);
    string Hash(string path){using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();}
    var manifest=new PublicReferenceBundleManifest(1,typeof(BundledPublicReferences).Assembly.GetName().Version!.ToString(3),client,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),Hash(candidate),
        members.ToDictionary(pair=>pair.Key,pair=>Hash(pair.Value)));
    BundledPublicReferences.ValidateManifest(manifest);
    var check=Path.Combine(working,"verify");using(var input=File.OpenRead(candidate))BundledPublicReferences.Extract(input,check,manifest);
    using(PublicNavigationData.Use(null))using(PublicReferenceAssets.Isolate())
    {
        if(PublicNavigationData.Load(check) is null)throw new InvalidDataException("Release navigation validation failed.");
        PublicReferenceAssets.Load(check,PublicMapImageCodec.Valid);
        if(Enum.GetValues<PublicResourceComponent>().Where(PublicReferenceAssets.Supports).Any(component=>PublicReferenceAssets.Current(component) is null))
            throw new InvalidDataException("Release reference validation failed.");
    }
    File.Move(candidate,Path.Combine(output,"bundle.zip"),true);
    File.WriteAllText(Path.Combine(output,"manifest.json"),JsonSerializer.Serialize(manifest,new JsonSerializerOptions(Protocol.Json){WriteIndented=true}));
    Console.WriteLine($"Prepared all seven public components for {client}; original source builds, hashes, dates and attribution retained.");
}
finally
{
    // Confine cleanup to this tool's own temporary workspace; never remove a supplied source directory.
    var prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))+Path.DirectorySeparatorChar;
    if(Path.GetFullPath(working).StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(working).StartsWith("ai-release-references-",StringComparison.Ordinal))
        try{Directory.Delete(working,true);}catch(IOException){}
}
