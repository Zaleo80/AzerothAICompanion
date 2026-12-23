using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PublicPoiUpdateTests
{
    private static string Root
    {
        get {return TestRepository.Root;}
    }
    private sealed class Handler(bool fail=false,bool missingZone=false):HttpMessageHandler
    {
        public readonly List<Uri> Requests=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var uri=request.RequestUri!;Requests.Add(uri);
            if(fail)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if(missingZone&&uri.Host=="undying.app")return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var page="self.__next_f.push([1,"+JsonSerializer.Serialize("payload:{\"pois\":[{\"name\":\"Auberdine\",\"kind\":\"place\",\"pos\":[38.6,43.4]},{\"name\":\"Hidden flight\",\"kind\":\"flight\",\"pos\":[36.4,45.6]}]}")+"])";
            var bytes=uri.Host=="undying.app"?Encoding.UTF8.GetBytes(page):File.ReadAllBytes(Path.Combine(Root,"vendor","travel","build-71309",uri.Segments[2].TrimEnd('/')+"-71309.csv"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes),RequestMessage=request});
        }
    }
    [Fact]
    public async Task RemovedPageCanRetainOnlyTheMatchingValidatedZoneSetWithOriginalEvidence()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var page=new PublicPoiPage(1439,"https://undying.app/zones/darkshore");
        using var online=new HttpClient(new Handler());
        var prior=await new PublicPoiUpdates(online).RefreshAsync(state,[page]);
        prior=prior with{UpdatedAt=1000,Sources=prior.Sources.Select(s=>s with{RetrievedAt=1000}).ToList()};
        using var offline=new HttpClient(new Handler(missingZone:true));
        var updater=new PublicPoiUpdates(offline);
        var result=await updater.RefreshAsync(state,[page],transportPoints:[],previousZones:prior);
        Assert.True(result.RetainedZones);Assert.Equal(1000,result.UpdatedAt);
        Assert.Equal("Auberdine",Assert.Single(result.Points).Name);
        Assert.Equal(1000,result.Sources.Single(s=>s.Url==page.Url).RetrievedAt);
        Assert.All(result.Sources.Where(s=>s.Url!=page.Url),s=>Assert.True(s.RetrievedAt>1000));
        await Assert.ThrowsAsync<HttpRequestException>(()=>updater.RefreshAsync(state,[page]));
        await Assert.ThrowsAsync<HttpRequestException>(()=>updater.RefreshAsync(state,[page with{MapId=42}],previousZones:prior));
    }
    [Fact]
    public async Task PublicRefreshUsesCurrentTablesPreservesEligibilityAndRoundTripsWithoutTrustingJsonFlags()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());state.Sections["client"].Data!["build"]="71309";
        state.Sections["character"].Data!["faction"]="Alliance";
        var handler=new Handler();using var client=new HttpClient(handler);
        var result=await new PublicPoiUpdates(client).RefreshAsync(state,[new(1439,"https://undying.app/zones/darkshore")]);
        Assert.Equal(30,result.Points.Count);Assert.Equal(4,result.Sources.Count);Assert.Equal([1439],result.UpdatedMaps);
        Assert.All(result.Points,pin=>Assert.True(pin.ReviewedPublicReference));
        Assert.DoesNotContain(result.Points,pin=>pin.Name=="Hidden flight");
        Assert.All(handler.Requests.Where(uri=>uri.Host=="wago.tools"),uri=>Assert.Contains("1.60.1.71309",uri.Query));
        var boat=result.Points.First(pin=>pin.Category=="Boat"&&pin.MapId==1439);
        Assert.True(MapRelevance.Includes(boat,state));Assert.NotEmpty(TransportMapReferences.Destinations(boat,state,result.Points));
        state.Sections["character"].Data!["faction"]="Horde";Assert.False(MapRelevance.Includes(boat,state));
        var directory=Path.Combine(Path.GetTempPath(),"public-poi-"+Guid.NewGuid().ToString("N"));
        try
        {
            PublicPoiUpdates.Save(directory,result);var loaded=PublicPoiUpdates.Load(directory)!;
            Assert.Equal(result.Points.Count,loaded.Points.Count);Assert.True(loaded.Points[0].ReviewedPublicReference);
            Assert.DoesNotContain("reviewedPublicReference",File.ReadAllText(Path.Combine(directory,"PublicPoiReferences.json")));
            using var broken=new HttpClient(new Handler(true));
            await Assert.ThrowsAsync<HttpRequestException>(()=>new PublicPoiUpdates(broken).RefreshAsync(state,[]));
            Assert.Equal(result.UpdatedAt,PublicPoiUpdates.Load(directory)!.UpdatedAt);
            Assert.Throws<InvalidDataException>(()=>PublicPoiUpdates.Save(directory,result with{Sources=[]}));
            Assert.NotNull(PublicPoiUpdates.Load(directory));
            File.WriteAllText(Path.Combine(directory,"PublicPoiReferences.json"),"{\"clientKey\":\"Forever/test\",\"updatedAt\":1}");
            Assert.Null(PublicPoiUpdates.Load(directory));
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public void CsvSupportsQuotesAndRejectsChangedResponses()
    {
        var rows=PublicPoiUpdates.Csv(Encoding.UTF8.GetBytes("ID,Name\r\n1,\"Harbor, \"\"North\"\"\"\r\n"));
        Assert.Equal("Harbor, \"North\"",Assert.Single(rows)["Name"]);
        Assert.Throws<InvalidDataException>(()=>PublicPoiUpdates.Csv(Encoding.UTF8.GetBytes("<html>Unavailable</html>")));
        Assert.Throws<InvalidDataException>(()=>PublicPoiUpdates.Csv(Encoding.UTF8.GetBytes("ID,Name\n1,\"unfinished")));
    }
    [Theory]
    [InlineData("1.60.1","71309",false)]
    [InlineData("1.60.2","90000",false)]
    [InlineData("1.61.0","90000",true)]
    public void NewBuildsKeepPublicMapsAndRoutingAvailable(string version,string build,bool notice)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());state.Sections["client"].Data!["version"]=version;state.Sections["client"].Data!["build"]=build;
        Assert.True(LocalTerrain.Available(state));Assert.NotEmpty(TransportMapReferences.MapPoints(state,1439));
        Assert.Equal(notice,PublicReferenceVersions.MapNotice(state,LocalTerrain.Client).Length>0);
    }
    [Fact]
    public void MapLoadsTheDownloadedDockAndExposesTheUpdateActionAndNonblockingNotice()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"public-poi-ui-"+Guid.NewGuid().ToString("N"));
        var thread=new Thread(()=>
        {
            try
            {
                var state=ContextMerger.Apply(null,ContextTests.Update());state.Sections["character"].Data!["faction"]="Alliance";
                state.Sections["client"].Data!["version"]="1.61.0";
                state=state with{Telemetry=new("available",1000,new(){["mapId"]=1439,["x"]=.5,["y"]=.5})};
                const string source="https://wago.tools/db2/TaxiPathNode/csv?build=1.61.0.90000";
                var dock=TransportMapReferences.MapPoints(state,1439).First(pin=>pin.Category=="Boat") with{X=.15,Name="Updated dock fixture",SourceUrl=source};
                PublicPoiUpdates.Save(directory,new("Forever/1.61.0/90000",1000,[dock],[],[new(source,new string('a',64),1000)]));
                var before=JsonSerializer.Serialize(state,Protocol.Json);
                using var form=new MapForm(()=>[state],directory,state.CharacterId,useLocalRouting:false){Opacity=0,ShowInTaskbar=false};
                form.Show();form.PerformLayout();
                Assert.Contains(form.Canvas.Points,pin=>pin.Id==dock.Id&&pin.X==.15&&pin.ReviewedPublicReference);
                var menu=form.ViewItem("Map");
                Assert.Contains(menu.DropDownItems.OfType<ToolStripMenuItem>(),item=>item.Text=="Update maps and POIs from public sources…"&&item.Enabled);
                var notice=Assert.Single(form.Controls.Find("PublicMapDataNotice",true));Assert.True(notice.Visible);Assert.Contains("needs updating",notice.Text);
                Assert.True(notice.Top >= form.Canvas.Bottom);
                Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
