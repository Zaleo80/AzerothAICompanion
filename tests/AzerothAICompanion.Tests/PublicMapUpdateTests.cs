using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PublicMapUpdateTests
{
    [Fact]
    public void ColumnFloorsRestoreDeltasMasksAndDropsBeforeReadingClearance()
    {
        // Binary masks can equal the ASCII delimiters !, | and ~.
        byte[] packed=[..":AAC"u8,1,2,0,255,8,15,33,124,.."A/AAAAAB"u8,126,.."BAAA|AAB"u8,
            1,0,0,0x89,2,64,0,.."^"u8,1,255];
        var records=PublicTerrainImport.FloorRecords(packed);
        Assert.Equal("AAC"+"ABgAAh"+"/AAACf/B8"+"AABB"+"B+"+"AAA"+"AAB"+"AABIJCBA",Encoding.ASCII.GetString(records));
        Assert.Equal(records,PublicTerrainImport.FloorRecords(records));
        Assert.Throws<InvalidDataException>(()=>PublicTerrainImport.FloorRecords(packed[..^4]));
        Assert.Throws<InvalidDataException>(()=>PublicTerrainImport.FloorRecords(":AAB"u8.ToArray()));
        Assert.Throws<InvalidDataException>(()=>PublicTerrainImport.FloorRecords(":AAAAAAAAA"u8.ToArray()));
    }
    private const string Commit="06c540a994c72d355e9caf27f7054fb67c7e37fa";
    private static string Root
    {get{return TestRepository.Root;}}
    private sealed class Handler:HttpMessageHandler
    {
        internal bool Fail;
        internal bool ChangedTables;
        internal int ArchiveRequests;
        internal List<string> Requests=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(Fail)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var uri=request.RequestUri!;
            Requests.Add(uri.AbsoluteUri);
            if(uri.Host=="codeload.github.com")ArchiveRequests++;
            var bytes=uri.Host switch
            {
                "api.github.com"=>Encoding.UTF8.GetBytes("{\"sha\":\""+Commit+"\"}"),
                "codeload.github.com"=>File.ReadAllBytes(Path.Combine(Root,"artifacts/spf-source-06c540a/source.zip")),
                _=>File.ReadAllBytes(Path.Combine(Root,"vendor/travel/build-71309",uri.Segments[2].TrimEnd('/')+"-71309.csv"))
            };
            if(ChangedTables&&uri.Host=="wago.tools"&&uri.AbsolutePath=="/db2/UiMap/csv")bytes=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("Durotar,","Durotar updated,",StringComparison.Ordinal));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes),RequestMessage=request});
        }
    }
    [Fact]
    public async Task ManagedPublicImportMatchesEveryBundledCollisionTileAndPublishesOneCompleteReusableDataset()
    {
        using var scope=PublicNavigationData.Use(null);
        var directory=Path.Combine(Path.GetTempPath(),"public-map-update-"+Guid.NewGuid().ToString("N"));
        PublicNavigationSet? installed=null;
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());state.Sections["character"].Data!["faction"]="Alliance";
            var before=JsonSerializer.Serialize(state,Protocol.Json);var handler=new Handler();using var client=new HttpClient(handler);
            var pois=await new PublicMapUpdates(client).RefreshAsync(directory,state,[]);
            installed=PublicNavigationData.Current;Assert.NotNull(installed);Assert.Same(installed.Terrain,LocalTerrain.Current);Assert.Same(installed.Travel,LocalNavigationPlanner.Travel);
            Assert.Equal(29,pois.Points.Count);Assert.All(pois.Points,pin=>Assert.True(pin.ReviewedPublicReference));
            var pointer=Path.Combine(directory,"PublicMapReferences/current.json");var generation=Path.Combine(directory,"PublicMapReferences",File.ReadAllText(pointer));
            using var expected=ZipFile.OpenRead(Path.Combine(Root,"vendor/local-navigation/world-navigation.zip"));
            using var actual=ZipFile.OpenRead(Path.Combine(generation,"world-navigation.zip"));
            var expectedTiles=expected.Entries.Where(entry=>entry.FullName.EndsWith(".bin",StringComparison.Ordinal)).ToList();Assert.Equal(expectedTiles.Count,actual.Entries.Count);
            foreach(var entry in expectedTiles)
                Assert.True(PublicTerrainImport.Bytes(entry,16*1024*1024).SequenceEqual(PublicTerrainImport.Bytes(actual.GetEntry(entry.FullName)!,16*1024*1024)),"Managed collision/graph parity: "+entry.FullName);
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var a=installed.Travel.Nodes.Single(node=>node.Id=="spf:dock:25");var b=installed.Travel.Nodes.Single(node=>node.Id=="spf:dock:24");
            Assert.Contains(installed.Travel.Edges,edge=>edge.From==a.Id&&edge.To==b.Id&&edge.Mode=="Boat");
            Assert.DoesNotContain(installed.Travel.Edges,edge=>edge.Id.StartsWith("spf:route:295:",StringComparison.Ordinal));
            var portal=installed.Travel.Nodes.First(node=>node.Id=="spf:portal:1");
            Assert.Contains(portal.AccessToken,NavigationPlanner.Access(state,now));
            state.Sections["character"].Data!["faction"]="Horde";Assert.DoesNotContain(portal.AccessToken,NavigationPlanner.Access(state,now));state.Sections["character"].Data!["faction"]="Alliance";
            var unchanged=await new PublicMapUpdates(client).RefreshIfChangedAsync(directory,state,[]);
            Assert.False(unchanged.Updated);Assert.Same(installed.Pois,unchanged.Snapshot);Assert.Equal(1,handler.ArchiveRequests);
            handler.Requests.Clear();
            var componentCheck=await new PublicMapUpdates(client).CheckComponentAsync(directory,state,PublicResourceComponent.MapTables,[]);
            Assert.Equal(PublicComponentState.Current,componentCheck.State);Assert.Equal(4,handler.Requests.Count);
            Assert.All(handler.Requests,url=>Assert.StartsWith("https://wago.tools/",url));Assert.Same(installed,PublicNavigationData.Current);
            var patch=ContextMerger.Apply(null,ContextTests.Update());patch.Sections["client"].Data!["build"]="71309";
            Assert.False((await new PublicMapUpdates(client).RefreshIfChangedAsync(directory,patch,[])).Updated);Assert.Equal(1,handler.ArchiveRequests);
            handler.ChangedTables=true;var oldPointer=File.ReadAllText(pointer);
            var available=await new PublicMapUpdates(client).CheckComponentAsync(directory,state,PublicResourceComponent.MapTables,[]);
            Assert.Equal(PublicComponentState.UpdateAvailable,available.State);Assert.Equal(oldPointer,File.ReadAllText(pointer));
            Assert.Equal(PublicComponentState.UpdateAvailable,new PublicComponentChecks(directory).Find(PublicComponentUpdates.Describe(PublicResourceComponent.MapTables,state),state)!.State);
            Assert.True((await new PublicMapUpdates(client).FetchComponentAsync(directory,state,PublicResourceComponent.MapTables,[])).Updated);
            Assert.NotEqual(oldPointer,File.ReadAllText(pointer));var oldSet=installed;installed=PublicNavigationData.Current!;oldSet.Terrain.Dispose();
            Assert.Equal(PublicComponentState.Current,new PublicComponentChecks(directory).Find(PublicComponentUpdates.Describe(PublicResourceComponent.MapTables,state),state)!.State);
            generation=Path.Combine(directory,"PublicMapReferences",File.ReadAllText(pointer));
            handler.Fail=true;var previousPointer=File.ReadAllText(pointer);
            await Assert.ThrowsAsync<HttpRequestException>(()=>new PublicMapUpdates(client).RefreshAsync(directory,state,[]));
            Assert.Equal(previousPointer,File.ReadAllText(pointer));Assert.Same(installed,PublicNavigationData.Current);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
            using(PublicNavigationData.Use(null)){Assert.NotNull(PublicNavigationData.Load(directory));Assert.Equal(installed.Receipt.SourceCommit,PublicNavigationData.Current!.Receipt.SourceCommit);PublicNavigationData.Current!.Terrain.Dispose();}
            File.AppendAllText(Path.Combine(generation,"travel.json"),"tampered");
            using(PublicNavigationData.Use(null)){Assert.NotNull(PublicNavigationData.Load(directory));PublicNavigationData.Current!.Terrain.Dispose();}
            File.AppendAllText(Path.Combine(directory,"PublicMapReferences",oldPointer,"travel.json"),"tampered");
            using(PublicNavigationData.Use(null)){Assert.Null(PublicNavigationData.Load(directory));Assert.Same(LocalTerrain.Bundled,LocalTerrain.Current);}
        }
        finally{installed?.Terrain.Dispose();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public void LiteralParserNeverEvaluatesDownloadedExpressions()
    {
        Assert.Throws<InvalidDataException>(()=>new PublicLuaData("ns.X = { value = os.execute('anything') }").Read("ns.X"));
        var table=new PublicLuaData("ns.X = { [12] = { name = \"Dock\", faction = \"Alliance\" }, 2, -- comment\n 3 }").Read("ns.X");
        Assert.Equal(2,table.Items.Count);Assert.Equal("Alliance",((PublicLuaTable)table.Fields["12"]).Text("faction"));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PublicTransportTablesCanAddConnectionsAndRetainClassRestrictionsWithoutCompiledRouteEntries(bool restrictFirstPortal)
    {
        using var source=ZipFile.OpenRead(Path.Combine(Root,"artifacts/spf-source-06c540a/source.zip"));using var bytes=new MemoryStream();var prefix="shortest-path-forever-"+Commit+"/";
        using(var modified=new ZipArchive(bytes,ZipArchiveMode.Create,true))
        {
            foreach(var name in new[]{"Taxi","Zones","ZoneCells","Routes","Portals"})
            {
                var text=PublicTerrainImport.Text(source.GetEntry(prefix+"Data/"+name+".lua")!);
                if(name=="Routes")text=text.Replace("ns.Routes = {","ns.Routes = {\n [999999] = { kind = \"boat\", faction = \"Alliance\", stops = { { dock = 25 }, { dock = 17 } }, frames = { { 0, 0, 0, -8654.5, 1344.4 }, { 0, 0, 0, -1102.6, -554.7 } } },",StringComparison.Ordinal);
                if(name=="Portals")text=text.Replace("kind = \"portal\",","kind = \"portal\", class = \"MAGE\",",StringComparison.Ordinal);
                if(name=="Portals"&&restrictFirstPortal)text=text.Insert(text.IndexOf("kind = \"portal\"",StringComparison.Ordinal),"raceID = 95, ");
                using var output=new StreamWriter(modified.CreateEntry(prefix+"Data/"+name+".lua").Open());output.Write(text);
            }
        }
        bytes.Position=0;using var archive=new ZipArchive(bytes,ZipArchiveMode.Read);
        var frames=PublicMapUpdates.Frames(File.ReadAllBytes(Path.Combine(Root,"vendor/travel/build-71309/UiMapAssignment-71309.csv")));
        var names=PublicPoiUpdates.Csv(File.ReadAllBytes(Path.Combine(Root,"vendor/travel/build-71309/UiMap-71309.csv"))).ToDictionary(row=>int.Parse(row["ID"],System.Globalization.CultureInfo.InvariantCulture),row=>row["Name_lang"]);
        var result=PublicTravelImport.Convert(archive,prefix,LocalTerrain.Client,Commit,frames,names);
        Assert.Contains(result.Edges,edge=>edge.Id=="spf:route:999999:0:1"&&edge.From=="spf:dock:25"&&edge.To=="spf:dock:17"&&edge.Faction=="Alliance");
        Assert.All(result.Nodes.Where(node=>node.Mode=="Portal"),node=>Assert.Equal("MAGE",node.ClassToken));
        Assert.All(result.MapPoints!.Where(pin=>pin.Category=="Portal"),pin=>Assert.Equal("MAGE",pin.ClassToken));
        Assert.Equal(!restrictFirstPortal,result.Nodes.Any(node=>node.Id=="spf:portal:1"));
        Assert.Equal(!restrictFirstPortal,result.Nodes.Any(node=>node.Id=="spf:portal:2"));
        Assert.DoesNotContain(LocalNavigationPlanner.Travel.Edges,edge=>edge.Id.StartsWith("spf:route:999999:",StringComparison.Ordinal));
    }
}
