using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class FishingCatalogueTests
{
    private const string Json="""
        {"updated":"2026-12-03","total":10,"zones":[
          {"zone":"Elwynn Forest","total":8,"spots":[
            {"spot":"Crystal Lake","total":6,"fish":[{"id":6291,"name":"Smallfish","count":4},{"id":6289,"name":"Mud Snapper","count":2}]},
            {"spot":"Open water","total":2,"fish":[{"id":6291,"name":"Smallfish","count":2}]}]},
          {"zone":"Unmapped fixture","total":2,"spots":[{"spot":"Unplaced shore","total":2,"fish":[{"id":6291,"name":"Smallfish","count":2}]}]}]}
        """;
    private sealed class Source:HttpMessageHandler
    {
        internal string Body=Json;
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.Equal(FishingReferences.SourceUrl,request.RequestUri!.AbsoluteUri);Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new StringContent(Body)});
        }
    }
    [Fact]
    public async Task FishingIsAnIndependentAtomicResourceWithOriginalSamplesAndPreviousFallback()
    {
        using var scope=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"fishing-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());var original=JsonSerializer.Serialize(state,Protocol.Json);
            var source=new Source();using var client=new HttpClient(source);
            ReferenceAssetUpdater Updater()=>new(client);
            Assert.Equal(PublicComponentState.FetchAvailable,(await Updater().Check(directory,state,PublicResourceComponent.FishingCatalogue,null,default)).State);
            Assert.Null(FishingReferences.Current);
            Assert.True(await Updater().Fetch(directory,state,PublicResourceComponent.FishingCatalogue,null,default));
            var first=PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!;
            Assert.Equal(10,FishingReferences.Current!.Total);Assert.Null(first.Manifest.SourceClientKey);
            Assert.Equal("Publisher build unspecified",PublicComponentUpdates.Describe(PublicResourceComponent.FishingCatalogue,state).Compatibility);
            Assert.Equal(1429,FishingReferences.Current.Spots[0].MapId);Assert.Null(FishingReferences.Current.Spots[2].MapId);
            Assert.Equal("Unspecified",FishingReferences.Current.Spots[0].WaterKind);Assert.Equal("OpenWater",FishingReferences.Current.Spots[1].WaterKind);
            Assert.False(await Updater().Fetch(directory,state,PublicResourceComponent.FishingCatalogue,null,default));
            Assert.Same(first,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue));
            source.Body=Json.Replace("2026-12-03","2026-12-04",StringComparison.Ordinal);
            Assert.True(await Updater().Fetch(directory,state,PublicResourceComponent.FishingCatalogue,null,default));
            var second=PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!;
            source.Body=Json.Replace("\"total\":10","\"total\":999",StringComparison.Ordinal);
            await Assert.ThrowsAsync<InvalidDataException>(()=>Updater().Fetch(directory,state,PublicResourceComponent.FishingCatalogue,null,default));
            Assert.Same(second,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue));
            File.WriteAllText(Path.Combine(second.Directory,"manifest.json"),"invalid");
            using(PublicReferenceAssets.Isolate()){PublicReferenceAssets.Load(directory,_=>throw new InvalidOperationException("Fishing must not decode images."));Assert.Equal(first.Revision,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!.Revision);}
            Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));
            Assert.True(File.Exists(Path.Combine(first.Directory,"sources.zip")));
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Theory]
    [InlineData("\"count\":4","\"count\":0")]
    [InlineData("\"total\":10","\"total\":11")]
    [InlineData("\"id\":6289","\"id\":6291")]
    [InlineData("2026-12-03","9999-12-03")]
    public void InconsistentOrUnboundedFishingDataIsRejected(string before,string after)=>
        Assert.Throws<InvalidDataException>(()=>FishingReferences.Parse(Encoding.UTF8.GetBytes(Json.Replace(before,after,StringComparison.Ordinal)),MapCatalog.WorldMaps));

    [Fact]
    public void CatchSearchUsesDistinctMappedZonesAndScalesToRetail()
    {
        var places=Place.Catches(FishingReferences.Parse(Encoding.UTF8.GetBytes(Json),MapCatalog.WorldMaps)).ToList();
        Assert.Equal(2,places.Count);
        Assert.All(places,p=>{Assert.Equal(1429,p.MapId);Assert.Null(p.Center);Assert.Empty(p.Sources);});
        var atlas=RetailAtlas.For(RetailTests.State());
        var zones=Enumerable.Range(1,235).Select(i=>new { zone="Fixture "+i,total=1,
            spots=new[]{new { spot="Water",total=1,fish=new[]{new {id=1,name="Example",count=1}} }} });
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {updated="2026-12-03",total=235,zones});
        Assert.Equal(235,FishingReferences.Parse(bytes,atlas.World).Spots.Count);
        Assert.Throws<InvalidDataException>(()=>FishingReferences.Parse(bytes,MapCatalog.WorldMaps));
    }

    [Fact]
    public void OnlyThePublicForeverJsonEndpointIsAllowed()
    {
        Assert.Equal(2*1024*1024,PublicResourceDownloads.Maximum(new(FishingReferences.SourceUrl)));
        Assert.Throws<InvalidDataException>(()=>PublicResourceDownloads.Maximum(new("https://thesaltybobber.com/data/catch-tables-classic.json")));
        Assert.Throws<InvalidDataException>(()=>PublicResourceDownloads.Maximum(new("https://thesaltybobber.com/assets/app.js")));
    }
    [Fact]
    public void AvailabilityReceiptsNeverAddFishingToStartupMapPolling()
    {
        var directory=Path.Combine(Path.GetTempPath(),"fishing-check-"+Guid.NewGuid().ToString("N"));
        try{new PublicComponentChecks(directory).RecordAllCurrent(ContextMerger.Apply(null,ContextTests.Update()));Assert.DoesNotContain(new PublicComponentChecks(directory).Read(),row=>row.Component==PublicResourceComponent.FishingCatalogue);}
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
