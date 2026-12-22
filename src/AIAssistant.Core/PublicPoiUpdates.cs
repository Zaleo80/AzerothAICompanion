using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIAssistant.Core;

public sealed record PublicPoiSource(string Url,string Sha256,long RetrievedAt);
public sealed record PublicPoiSnapshot(string ClientKey,long UpdatedAt,List<MapPoi> Points,List<int> UpdatedMaps,List<PublicPoiSource> Sources)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool RetainedZones {get;init;}
}
public sealed record PublicPoiPage(int MapId,string Url);

/// <summary>Explicit, bounded public reference downloads. No provider, game access or executable content.</summary>
public sealed class PublicPoiUpdates(HttpClient http)
{
    private const int MaximumResponse=8*1024*1024;
    private static readonly Regex NextChunks=new("self\\.__next_f\\.push\\(\\[1,(\"(?:[^\"\\\\]|\\\\.)*\")\\]\\)",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    private static bool SourceUrl(string? value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme=="https"
        &&uri.UserInfo.Length==0&&(uri.Host=="wago.tools"||uri.Host=="undying.app"||uri.Host=="github.com"
            &&Regex.IsMatch(uri.AbsolutePath,@"^/cjber/shortest-path-forever/blob/[a-f0-9]{40}/Data/(Routes|Portals)\.lua$",RegexOptions.CultureInvariant));
    public static bool Valid(PublicPoiSnapshot value)=>value.ClientKey?.StartsWith("Forever/",StringComparison.Ordinal)==true
        &&value.UpdatedAt>0&&value.Points is {Count:>0 and <=20000}&&value.UpdatedMaps is {Count:<=100}&&value.UpdatedMaps.All(id=>id>0)
        &&value.Points.All(pin=>pin is not null)
        &&value.Points.Select(pin=>pin.Id).Distinct().Count()==value.Points.Count
        &&value.Sources is {Count:>0 and <=100}&&value.Sources.All(source=>source is not null&&SourceUrl(source.Url)&&source.Sha256 is {Length:64} hash&&hash.All(char.IsAsciiHexDigit)&&source.RetrievedAt>0)
        &&value.Points.All(pin=>pin.Valid&&pin.Id is {Length:>0 and <=200}&&pin.Source is {Length:>0 and <=300}
            &&!pin.Personal&&pin.CharacterId is null&&!pin.NextStep&&pin.Geometry=="Point"
            &&pin.Category is "Boat" or "Zeppelin" or "Tram" or "Portal" or "Landmark" or "Dungeon"
            &&SourceUrl(pin.SourceUrl)&&value.Sources.Any(source=>source.Url==pin.SourceUrl));
    private static PublicPoiSnapshot Trusted(PublicPoiSnapshot value)=>value with{Points=value.Points.Select(pin=>pin with{ReviewedPublicReference=true}).ToList()};
    public static PublicPoiSnapshot? Load(string directory)
    {
        var path=Path.Combine(directory,"PublicPoiReferences.json");
        try
        {
            if(!File.Exists(path)||new FileInfo(path).Length>16*1024*1024)return null;
            var value=JsonSerializer.Deserialize<PublicPoiSnapshot>(File.ReadAllText(path),Protocol.Json);
            return value is not null&&Valid(value)?Trusted(value):null;
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    public static void Save(string directory,PublicPoiSnapshot value)
    {
        if(!Valid(value))throw new InvalidDataException("Invalid public POI update.");
        Directory.CreateDirectory(directory);var path=Path.Combine(directory,"PublicPoiReferences.json");
        var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temporary,JsonSerializer.Serialize(value,Protocol.Json));
        if(File.Exists(path))File.Copy(path,Path.Combine(directory,"PublicPoiReferences.previous.json"),true);
        File.Move(temporary,path,true);
    }
    private async Task<byte[]> Download(string url,List<PublicPoiSource> sources,long now,CancellationToken token)
    {
        if(!SourceUrl(url))throw new InvalidDataException("Unsupported public POI source.");
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri is {} final&&!SourceUrl(final.AbsoluteUri))throw new InvalidDataException("Unsupported public POI redirect.");
        if(response.Content.Headers.ContentLength>MaximumResponse)throw new InvalidDataException("Public POI source exceeds its size limit.");
        await using var input=await response.Content.ReadAsStreamAsync(token);using var output=new MemoryStream();var buffer=new byte[32768];
        int read;while((read=await input.ReadAsync(buffer,token))>0)
        {if(output.Length+read>MaximumResponse)throw new InvalidDataException("Public POI source exceeds its size limit.");await output.WriteAsync(buffer.AsMemory(0,read),token);}
        var bytes=output.ToArray();sources.Add(new(url,Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),now));return bytes;
    }
    internal static List<Dictionary<string,string>> Csv(byte[] data)
    {
        var text=Encoding.UTF8.GetString(data).TrimStart('\ufeff');
        if(text.TrimStart().StartsWith('<'))throw new InvalidDataException("Expected a public client CSV table.");
        var rows=new List<List<string>>();var row=new List<string>();var field=new StringBuilder();var quoted=false;
        for(var i=0;i<text.Length;i++)
        {
            var c=text[i];if(c=='"'){if(quoted&&i+1<text.Length&&text[i+1]=='"'){field.Append('"');i++;}else quoted=!quoted;}
            else if(!quoted&&(c==','||c=='\n')){row.Add(field.ToString().TrimEnd('\r'));field.Clear();if(c=='\n'){rows.Add(row);row=[];}}
            else field.Append(c);
        }
        if(quoted)throw new InvalidDataException("Incomplete public CSV table.");
        if(field.Length>0||row.Count>0){row.Add(field.ToString().TrimEnd('\r'));rows.Add(row);}
        if(rows.Count<2||rows.Count>200000||rows[0].Distinct().Count()!=rows[0].Count)throw new InvalidDataException("Invalid public CSV table.");
        var header=rows[0];return rows.Skip(1).Where(r=>r.Count>1).Select(r=>r.Count==header.Count
            ?header.Zip(r).ToDictionary(pair=>pair.First,pair=>pair.Second):throw new InvalidDataException("Public CSV columns changed.")).ToList();
    }
    private static double Number(Dictionary<string,string> row,string key)=>row.TryGetValue(key,out var text)
        &&double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number)?number:throw new InvalidDataException("Missing public coordinate field: "+key);

    public async Task<PublicPoiSnapshot> RefreshAsync(CharacterState state,IReadOnlyList<PublicPoiPage> pages,
        IProgress<string>? progress=null,CancellationToken token=default,IReadOnlyList<MapPoi>? transportPoints=null,IReadOnlyList<PublicPoiSource>? transportSources=null,
        PublicPoiSnapshot? previousZones=null)
    {
        var key=SqliteKnowledgeStore.ClientKey(state)??throw new InvalidOperationException("Select a character with game version information.");
        var client=state.Sections["client"].Data!;var version=client["version"]!.ToString();var build=client["build"]!.ToString();
        if(!Version.TryParse(version,out _)||!build.All(char.IsAsciiDigit))throw new InvalidDataException("Invalid client version.");
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var sources=new List<PublicPoiSource>();
        sources.AddRange(transportSources??[]);
        var tables=new Dictionary<string,List<Dictionary<string,string>>>();
        foreach(var name in new[]{"UiMapAssignment","TaxiPathNode","AreaTrigger"})
        {
            progress?.Report("Updating public POIs · "+name);
            tables[name]=Csv(await Download($"https://wago.tools/db2/{name}/csv?build={version}.{build}",sources,now,token));
        }
        using var seedStream=typeof(PublicPoiUpdates).Assembly.GetManifestResourceStream("Travel.reviewed-map-points.json")!;
        using var seeds=await JsonDocument.ParseAsync(seedStream,cancellationToken:token);var seed=seeds.RootElement[0];
        var seedPoints=seed.GetProperty("points").Deserialize<List<MapPoi>>(Protocol.Json)!.ToDictionary(pin=>pin.Id);
        var points=transportPoints?.ToList()??[];
        foreach(var locator in transportPoints is null?seed.GetProperty("evidence").EnumerateArray():[])
        {
            var table=locator.GetProperty("table").GetString()!;var id=locator.GetProperty("recordId").GetString()!;
            var pin=seedPoints[locator.GetProperty("poiId").GetString()!];
            var row=tables[table].SingleOrDefault(row=>row.GetValueOrDefault("ID")==id)
                ??throw new InvalidDataException("A transport entrance is missing from the source; the previous POIs were retained.");
            var map=(int)Number(row,"ContinentID");var prefix=table=="TaxiPathNode"?"Loc_":"Pos_";
            var x=Number(row,prefix+"0");var y=Number(row,prefix+"1");
            var frame=tables["UiMapAssignment"].FirstOrDefault(f=>Number(f,"UiMapID")==pin.MapId&&Number(f,"MapID")==map
                &&Number(f,"UiMin_0")==0&&Number(f,"UiMin_1")==0&&Number(f,"UiMax_0")==1&&Number(f,"UiMax_1")==1)
                ??throw new InvalidDataException("A transport map frame is missing; the previous POIs were retained.");
            var width=Number(frame,"Region_4")-Number(frame,"Region_1");var height=Number(frame,"Region_3")-Number(frame,"Region_0");
            if(width<=0||height<=0)throw new InvalidDataException("Invalid public map frame.");
            points.Add(pin with{X=(Number(frame,"Region_4")-y)/width,Y=(Number(frame,"Region_3")-x)/height,
                Source="Forever reference · updated public transport",SourceUrl=sources.Single(s=>s.Url.Contains("/"+table+"/csv?",StringComparison.Ordinal)).Url});
        }
        var updatedMaps=new List<int>();
        var requested=pages.DistinctBy(page=>page.MapId).Take(70).ToList();
        var transportCount=points.Count;var sourceCount=sources.Count;
        foreach(var page in requested)
        {
            if(!SourceUrl(page.Url)||!page.Url.StartsWith("https://undying.app/zones/",StringComparison.Ordinal))continue;
            progress?.Report("Updating public POIs · map "+page.MapId);
            string html;
            try{html=Encoding.UTF8.GetString(await Download(page.Url,sources,now,token));}
            catch(HttpRequestException error) when(error.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone
                &&previousZones is not null&&Valid(previousZones))
            {
                // A removed zone page cannot invalidate independently refreshed terrain.
                // Keep the entire validated zone set together, including its original evidence.
                var prior=previousZones.Sources.Where(s=>s.Url.StartsWith("https://undying.app/zones/",StringComparison.Ordinal)).ToList();
                if(requested.Any(p=>!previousZones.UpdatedMaps.Contains(p.MapId)||!prior.Any(s=>s.Url==p.Url)))throw;
                var pins=previousZones.Points.Where(p=>p.Category is "Landmark" or "Dungeon"&&prior.Any(s=>s.Url==p.SourceUrl));
                var retained=previousZones with{Points=[..points.Take(transportCount),..pins],Sources=[..sources.Take(sourceCount),..prior],RetainedZones=true};
                if(!Valid(retained))throw;
                progress?.Report("A zone page is unavailable. Keeping the validated zone catalogue.");
                return Trusted(retained);
            }
            var found=false;
            foreach(Match chunk in NextChunks.Matches(html))
            {
                var content=JsonSerializer.Deserialize<string>(chunk.Groups[1].Value)!;var start=content.IndexOf("\"pois\":[",StringComparison.Ordinal);
                if(start<0)continue;
                var reader=new Utf8JsonReader(Encoding.UTF8.GetBytes(content[(start+7)..]));using var document=JsonDocument.ParseValue(ref reader);
                if(document.RootElement.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Public POI format changed.");
                var index=0;
                foreach(var entry in document.RootElement.EnumerateArray())
                {
                    var item=index++;if(!entry.TryGetProperty("pos",out var position)||position.ValueKind!=JsonValueKind.Array||position.GetArrayLength()!=2)continue;
                    var kind=entry.TryGetProperty("kind",out var k)?k.GetString():"landmark";
                    if(kind is "flight" or "flightpoint")continue;
                    points.Add(new("reference:"+page.MapId+":"+item,page.MapId,entry.GetProperty("name").GetString()!,
                        kind is "dungeon" or "raid" or "entrance"?"Dungeon":"Landmark",position[0].GetDouble()/100,position[1].GetDouble()/100,
                        "Forever reference · Undying",page.Url,"Published public map reference; original source retained."));
                }
                found=true;break;
            }
            if(!found)throw new InvalidDataException("The public POI page format changed; the previous cache was retained.");
            updatedMaps.Add(page.MapId);
        }
        var result=new PublicPoiSnapshot(key,now,points,updatedMaps,sources);
        if(!Valid(result))throw new InvalidDataException("The public POI update failed validation; previous data was retained.");
        return Trusted(result);
    }
}
