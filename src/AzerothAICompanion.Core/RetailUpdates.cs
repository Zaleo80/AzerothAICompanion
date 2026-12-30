using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed partial class RetailAtlas
{
    public const string FishingUrl="https://thesaltybobber.com/data/catch-tables-retail.json";
    // Revision evidence only. The original empty publication is documented in retail-isolation.md.
    internal const string EmptyFishingTag="W/\"6b228fc6-83\"";
    internal const long EmptyFishingModified=1797427142;
    private const string HeadUrl="https://api.github.com/repos/tr0tsky0/Mapzeroth/git/ref/heads/main";
    private static readonly string[] Tables=["UiMap","UiMapAssignment","UiMapXMapArt","TaxiNodes","TaxiPath","JournalInstance",
        "JournalEncounter","JournalEncounterXMapLoc","UiMapGroupMember","Map","AreaPOI"];
    private static readonly string[] AreaTables=["AreaTable","UiMapArt","UiMapArtStyleLayer","WorldMapOverlay"];
    private static readonly string[] Modern=["Edges","NodeNames_enUS","Nodes_Argus","Nodes_BfA","Nodes_BrokenIsles",
        "Nodes_Draenor","Nodes_DragonIsles","Nodes_EK","Nodes_IsolatedMaps","Nodes_Kalimdor","Nodes_KhazAlgar",
        "Nodes_Northrend","Nodes_Outlands","Nodes_Pandaria","Nodes_Shadowlands","Nodes_Zandalar"];
    private static Dictionary<string,string> Addresses(string build,string commit,bool includeAreas=true,bool includeSkills=true,
        bool includeLevels=true,bool includeMapLinks=true)
    {
        if(!Regex.IsMatch(build,@"\A12\.1\.7\.[1-9][0-9]{0,8}\z") || !Regex.IsMatch(commit,@"\A[a-f0-9]{40}\z"))
            throw new InvalidDataException("Invalid Retail revision.");
        var urls=Tables.Concat(includeAreas ? AreaTables : []).ToDictionary(t=>t+".csv",t=>$"https://wago.tools/db2/{t}/csv?build={build}");
        if (includeSkills) urls.Add("SkillLine.csv",$"https://wago.tools/db2/SkillLine/csv?build={build}");
        if (includeLevels) urls.Add("ContentTuning.csv",$"https://wago.tools/db2/ContentTuning/csv?build={build}");
        if (includeMapLinks) urls.Add("UiMapLink.csv",$"https://wago.tools/db2/UiMapLink/csv?build={build}");
        var repo="https://raw.githubusercontent.com/tr0tsky0/Mapzeroth/"+commit;
        urls.Add("LICENSE",repo+"/LICENSE");
        foreach(var name in Modern)urls.Add(name+".lua",repo+"/Data/Modern/"+name+".lua");
        return urls;
    }

    private void ValidateSources()
    {
        // Earlier saved generations lack the entire group. Reject partial upgrades.
        var expected=Addresses(Build,SourceCommit,AreaTables.Any(t=>inputs.ContainsKey(t+".csv")),inputs.ContainsKey("SkillLine.csv"),
            inputs.ContainsKey("ContentTuning.csv"),inputs.ContainsKey("UiMapLink.csv"));
        if(inputs.ContainsKey("fishing.json")) expected.Add("fishing.json",FishingUrl);
        if(inputs.Count!=expected.Count || expected.Any(pair=>!inputs.TryGetValue(pair.Key,out var r) || pair.Value!=r.Url
            || r.RetrievedAt>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300))
            throw new InvalidDataException("Unexpected Retail reference source.");
    }

    public sealed record Changes(string? Build,string? Commit,bool Fishing,string Status)
    {
        public bool Available=>Build!=null || Commit!=null || Fishing;
    }

    private static async Task<HttpResponseMessage> Request(HttpClient http,HttpMethod method,string url,CancellationToken token)
    {
        using var request=new HttpRequestMessage(method,url);
        request.Headers.UserAgent.ParseAdd("AzerothAICompanion-PublicRevisions/1.0");
        var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
        if(response.StatusCode==HttpStatusCode.OK && (response.RequestMessage?.RequestUri is not {} actual || actual.AbsoluteUri==url))
            return response;
        response.Dispose();
        throw new HttpRequestException("Retail source unavailable: "+new Uri(url).Host);
    }

    private static string? Marker(HttpResponseMessage r) =>
        PublicResourceDownloads.RevisionMarker(r.Headers.ETag?.ToString(),r.Content.Headers.LastModified);

    public async Task<Changes> CheckAsync(HttpClient http,string key,CancellationToken token,bool manual=false)
    {
        if(!GameProduct.RetailKey(key))throw new InvalidDataException("Retail client required.");
        var build=key["Retail/".Length..].Replace('/','.');
        var urls=Addresses(build,SourceCommit);
        var notes=new List<string>();
        string? db=null,travel=null;bool fishing=false;
        try
        {
            using var r=await Request(http,HttpMethod.Head,urls["UiMap.csv"],token);
            if(Version.Parse(build)>Version.Parse(Build))db=build;
            if (manual && build==Build && (!inputs.ContainsKey("AreaTable.csv") || !inputs.ContainsKey("SkillLine.csv")
                || !inputs.ContainsKey("ContentTuning.csv") || !inputs.ContainsKey("UiMapLink.csv")))
            {
                db=build;
                notes.Add("Additional reference tables available for this build.");
            }
            notes.Add("DB2 "+build+(db==null?" · current":" · available"));
        }
        catch(Exception e) when(!token.IsCancellationRequested && e is HttpRequestException or OperationCanceledException)
        { notes.Add("DB2 revision unknown"); }
        try
        {
            using var r=await Request(http,HttpMethod.Get,HeadUrl,token);
            await r.Content.LoadIntoBufferAsync(65536,token);
            using var data=JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync(token));
            var sha=data.RootElement.GetProperty("object").GetProperty("sha").GetString();
            if(sha is null || !Regex.IsMatch(sha,@"\A[a-f0-9]{40}\z"))throw new InvalidDataException();
            if(sha!=SourceCommit)travel=sha;
            notes.Add("Mapzeroth "+sha[..10]+(travel==null?" · current":" · available"));
        }
        catch(Exception e) when(!token.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        { notes.Add("Mapzeroth revision unknown"); }
        try
        {
            using var r=await Request(http,HttpMethod.Head,FishingUrl,token);
            var marker=Marker(r);
            var baseline=inputs.TryGetValue("fishing.json",out var prior) ? prior.Marker :
                r.Headers.ETag!=null ? "etag:"+EmptyFishingTag : "modified:"+EmptyFishingModified;
            var comparable=baseline!=null && marker!=null && baseline.Split(':')[0]==marker.Split(':')[0];
            fishing=comparable && PublicRevisionChecks.Changed(baseline,marker);
            notes.Add(fishing?"Fishing · update available":!comparable?"Fishing revision unknown":
                Fishing==null?"Fishing · no detected change since empty publication":"Fishing · no detected change");
        }
        catch(Exception e) when(!token.IsCancellationRequested && e is HttpRequestException or OperationCanceledException)
        {notes.Add("Fishing revision unknown");}
        return new(db,travel,fishing,string.Join("\n",notes));
    }

    private static string Location(string root)=>Path.Combine(root,"RetailReferences","current.zip");
    public static void Restore(string root)
    {
        var path=Location(root);
        foreach(var file in new[]{path,path+".previous"})
        {
            try
            {
                var info=new FileInfo(file);
                if(!info.Exists || info.Length is <=0 or >16777216 || info.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                var bytes=File.ReadAllBytes(file);
                using var input=new MemoryStream(bytes);
                var atlas=new RetailAtlas(input,bytes);
                if(Version.Parse(atlas.Build)<Version.Parse(bundled.Value.Source.Build))continue;
                try { atlas=atlas.WithBundledTables(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // A missing or unreadable local supplement must not hide a valid download.
                }
                Volatile.Write(ref installed,new AtlasViews(atlas));
                return;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
                or ArgumentException or FormatException or OverflowException or KeyNotFoundException or InvalidOperationException
                or NullReferenceException or IndexOutOfRangeException or RegexMatchTimeoutException){ }
        }
        Volatile.Write(ref installed,null);
    }

    // Older same-build downloads can own newer travel or catch data but lack
    // entire DB2 tables. Keep the saved generation intact and compose in memory.
    private RetailAtlas WithBundledTables()
    {
        var package=bundled.Value.Source;
        if (archive==null || Build!=package.Build) return this;
        var missing=package.inputs.Values.Where(r=>r.File.EndsWith(".csv",StringComparison.Ordinal)
            && !inputs.ContainsKey(r.File)).ToArray();
        if (missing.Length==0 || inputs.Values.Any(r=>r.File.EndsWith(".csv",StringComparison.Ordinal)
            && (!package.inputs.TryGetValue(r.File,out var same) || r.Sha256!=same.Sha256))) return this;
        using var source=GameFiles.Open("Retail.references.zip");
        if (source==null) return this;
        using var original=new ZipArchive(source,ZipArchiveMode.Read);
        using var memory=new MemoryStream();
        memory.Write(archive);
        memory.Position=0;
        using (var combined=new ZipArchive(memory,ZipArchiveMode.Update,true))
        {
            foreach (var receipt in missing)
            {
                var entry=original.GetEntry(receipt.File);
                if (entry==null || entry.Length is <1 or >8388608) return this;
                using var input=entry.Open();
                using var output=combined.CreateEntry(receipt.File).Open();
                input.CopyTo(output);
            }
            combined.GetEntry("manifest.json")!.Delete();
            using var manifest=combined.CreateEntry("manifest.json").Open();
            JsonSerializer.Serialize(manifest,inputs.Values.Concat(missing),Protocol.Json);
        }
        if (memory.Length>16777216) return this;
        var bytes=memory.ToArray();
        using var merged=new MemoryStream(bytes);
        return new RetailAtlas(merged,bytes);
    }

    public async Task RefreshAsync(HttpClient http,string directory,Changes changes,CancellationToken token)
    {
        if(!changes.Available)return;
        var urls=Addresses(changes.Build??Build,changes.Commit??SourceCommit,
            changes.Build!=null || inputs.ContainsKey("AreaTable.csv"),changes.Build!=null || inputs.ContainsKey("SkillLine.csv"),
            changes.Build!=null || inputs.ContainsKey("ContentTuning.csv"),changes.Build!=null || inputs.ContainsKey("UiMapLink.csv"));
        if(changes.Fishing || Fishing!=null)urls.Add("fishing.json",FishingUrl);
        using var input=archive==null?GameFiles.Open("Retail.references.zip")!:new MemoryStream(archive);
        using var old=new ZipArchive(input,ZipArchiveMode.Read);
        using var memory=new MemoryStream();
        var receipts=new List<Source>();
        var total=0L;
        var changed=false;
        using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))
        {
            foreach(var (file,url) in urls)
            {
                token.ThrowIfCancellationRequested();
                using var output=zip.CreateEntry(file).Open();
                if(inputs.TryGetValue(file,out var prior) && prior.Url==url && !(file=="fishing.json" && changes.Fishing))
                {
                    var existing=old.GetEntry(file)!;
                    total+=existing.Length;
                    using var original=existing.Open();
                    await original.CopyToAsync(output,token);
                    receipts.Add(prior);
                    continue;
                }
                using var response=await Request(http,HttpMethod.Get,url,token);
                await response.Content.LoadIntoBufferAsync(file=="fishing.json"?2097152:8388608,token);
                var bytes=await response.Content.ReadAsByteArrayAsync(token);
                if((total+=bytes.Length)>32*1024*1024)throw new InvalidDataException("Oversized Retail reference generation.");
                var digest=Hash(bytes);
                if(file=="LICENSE" && prior?.Sha256!=digest)throw new InvalidDataException("Mapzeroth license changed. Review required.");
                changed|=digest!=prior?.Sha256;
                await output.WriteAsync(bytes,token);
                receipts.Add(new(file,url,digest,digest==prior?.Sha256?prior.RetrievedAt:DateTimeOffset.UtcNow.ToUnixTimeSeconds(),Marker(response)));
            }
            using var receipt=zip.CreateEntry("manifest.json").Open();
            await JsonSerializer.SerializeAsync(receipt,receipts,Protocol.Json,token);
        }
        if(!changed)return;
        if(memory.Length>16777216)throw new InvalidDataException("Oversized Retail reference archive.");
        var next=memory.ToArray();
        var atlas=await Task.Run(()=>{using var stream=new MemoryStream(next);return new RetailAtlas(stream,next);},token);
        if (Fishing!=null && string.CompareOrdinal(atlas.Fishing?.PublishedDate,Fishing.PublishedDate)<0)
            throw new InvalidDataException("Older Retail catch publication. Current samples retained.");
        var path=Location(directory);
        if(Directory.CreateDirectory(Path.GetDirectoryName(path)!).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Linked cache directory.");
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp,next,token);
            token.ThrowIfCancellationRequested();
            if(!ReferenceEquals(For(null),this))throw new InvalidOperationException("Retail references changed.");
            if(File.Exists(path))File.Replace(temp,path,path+".previous");
            else File.Move(temp,path);
            Volatile.Write(ref installed,new AtlasViews(atlas));
        }
        finally {File.Delete(temp);}
    }
}
