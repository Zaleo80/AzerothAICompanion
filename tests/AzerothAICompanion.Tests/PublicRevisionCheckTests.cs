using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AzerothAICompanion.Core;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

public sealed class PublicRevisionCheckTests
{
    private sealed class HeadersOnly:HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>throw new InvalidOperationException("A revision check read reference content.");
        protected override bool TryComputeLength(out long length){length=100_000_000;return true;}
    }
    private sealed class Source:HttpMessageHandler
    {
        internal string Revision="one";internal bool NoHeaders,FailAtlas,ServeFishing;
        internal readonly List<(HttpMethod Method,string Url)> Requests=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Requests.Add((request.Method,request.RequestUri!.AbsoluteUri));
            if(request.Method==HttpMethod.Head||request.RequestUri.Host=="api.github.com")Assert.Contains("AzerothAICompanion-PublicRevisions",request.Headers.UserAgent.ToString());
            if(ServeFishing&&request.Method==HttpMethod.Get&&request.RequestUri.AbsoluteUri==FishingReferences.SourceUrl)
            {
                var fish=new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new StringContent("""
                    {"updated":"2026-12-03","total":1,"zones":[{"zone":"Fixture","total":1,"spots":[{"spot":"Open water","total":1,"fish":[{"id":1,"name":"Fixture catch","count":1}]}]}]}
                    """)};fish.Headers.ETag=new EntityTagHeaderValue("\""+Revision+"\"");return Task.FromResult(fish);
            }
            if(request.RequestUri.Host=="api.github.com")
            {
                Assert.Equal(HttpMethod.Get,request.Method);Assert.EndsWith("/git/ref/heads/main",request.RequestUri.AbsoluteUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new StringContent("{\"object\":{\"sha\":\""+LocalTerrain.Source.Split('/').Last()+"\"}}")});
            }
            Assert.Equal(HttpMethod.Head,request.Method);
            var result=new HttpResponseMessage(FailAtlas&&request.RequestUri.AbsolutePath.EndsWith("instances.js",StringComparison.Ordinal)?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
                {RequestMessage=request,Content=new HeadersOnly()};
            if(!NoHeaders)result.Headers.ETag=new EntityTagHeaderValue("\""+Revision+"\"");return Task.FromResult(result);
        }
    }
    [Fact]
    public async Task EveryPublicComponentChecksOnlyMetadataWithoutCollectingContentOrChangingEvidence()
    {
        using var assets=PublicReferenceAssets.Isolate();using var navigation=PublicNavigationData.Use(null);
        var directory=Path.Combine(Path.GetTempPath(),"public-revisions-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());var original=JsonSerializer.Serialize(state,Protocol.Json);
            var source=new Source();using var http=new HttpClient(source);var checks=new PublicRevisionChecks(http,directory);
            var results=await checks.CheckAllAsync(state,[]);
            Assert.Equal(Enum.GetValues<PublicResourceComponent>().Length,results.Count);
            Assert.Equal(10,source.Requests.Count);Assert.Single(source.Requests,request=>request.Method==HttpMethod.Get);
            Assert.DoesNotContain(source.Requests,request=>request.Url.EndsWith(".jpg",StringComparison.Ordinal)||request.Url.EndsWith(".zip",StringComparison.Ordinal));
            Assert.All(results.Where(result=>result.Component is not (PublicResourceComponent.TerrainTransport or PublicResourceComponent.FishingCatalogue)),result=>Assert.Equal(PublicComponentState.Unverified,result.State));
            Assert.Equal(PublicComponentState.FetchAvailable,results.Single(result=>result.Component==PublicResourceComponent.FishingCatalogue).State);
            Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));Assert.Null(PublicNavigationData.Current);Assert.Null(FishingReferences.Current);
            Assert.False(Directory.Exists(Path.Combine(directory,"PublicResourceDownloads")));Assert.False(Directory.Exists(Path.Combine(directory,"PublicReferenceAssets")));
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Theory]
    [InlineData(PublicResourceComponent.FlightCatalogue)]
    [InlineData(PublicResourceComponent.WorldArtwork)]
    [InlineData(PublicResourceComponent.ZonePois)]
    public async Task ChangingHtmlIndexAloneDoesNotOfferAnUpdateAcrossLaunches(PublicResourceComponent component)
    {
        using var assets=PublicReferenceAssets.Isolate();using var navigation=PublicNavigationData.Use(null);
        var directory=Directory.CreateTempSubdirectory("index-revisions-").FullName;
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());var source=new Source();using var http=new HttpClient(source);
            foreach(var revision in new[]{"6b28af0f-7904","6b28af11-7904","6b28af10-7904"})
            {
                source.Revision=revision;
                var result=await new PublicRevisionChecks(http,directory).CheckAsync(state,component,[]);
                Assert.Equal(PublicComponentState.Unverified,result.State);
                Assert.Equal(result,new PublicComponentChecks(directory).Find(PublicComponentUpdates.Describe(component,state),state));
            }
            Assert.All(source.Requests,request=>Assert.Equal(HttpMethod.Head,request.Method));
        }
        finally{Directory.Delete(directory,true);}
    }
    [Theory]
    [InlineData("etag:W/\"one\"","etag:\"one\"",false)]
    [InlineData("etag:\"one\"","modified:100",false)]
    [InlineData("modified:200","modified:100",false)]
    [InlineData("modified:100","modified:200",true)]
    public void OnlyComparableChangesTriggerNotices(string prior,string current,bool changed)
        =>Assert.Equal(changed,PublicRevisionChecks.Changed(prior,current));
    [Fact]
    public async Task DismissedChangesRemainAvailableNextLaunchUntilAnExplicitSuccessfulCollection()
    {
        using var assets=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"public-revision-dismiss-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());var source=new Source();using var http=new HttpClient(source);
            Task<PublicComponentCheck> Check()=>new PublicRevisionChecks(http,directory).CheckAsync(state,PublicResourceComponent.InstanceAtlas,[]);
            Assert.Equal(PublicComponentState.Unverified,(await Check()).State);source.Revision="two";
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Check()).State);
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Check()).State); // A later process must still offer an ignored revision.
            source.NoHeaders=true;
            Assert.Equal(PublicComponentState.Unverified,(await Check()).State);
            source.NoHeaders=false;source.Revision="one";
            Assert.Equal(PublicComponentState.Unverified,(await Check()).State);
            source.Revision="two";
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Check()).State);
            new PublicRevisionChecks(http,directory).CollectionCompleted(state,PublicResourceComponent.InstanceAtlas);
            Assert.Equal(PublicComponentState.Unverified,(await Check()).State);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public async Task AFailedOrHeaderlessPublisherDoesNotBlockChecksForLaterComponentsOrInventCurrentness()
    {
        using var assets=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"public-revision-failure-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var http=new HttpClient(new Source{NoHeaders=true,FailAtlas=true});var state=ContextMerger.Apply(null,ContextTests.Update());
            var results=await new PublicRevisionChecks(http,directory).CheckAllAsync(state,[]);
            Assert.Equal(7,results.Count);Assert.Equal(PublicComponentState.Failed,results.Single(result=>result.Component==PublicResourceComponent.InstanceAtlas).State);
            Assert.Equal(PublicComponentState.Unverified,results.Single(result=>result.Component==PublicResourceComponent.FlightCatalogue).State);
            Assert.Equal(PublicComponentState.FetchAvailable,results.Single(result=>result.Component==PublicResourceComponent.FishingCatalogue).State);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public async Task RevisionHeadersAreComparedWithTheActualCollectedSourceAndUnchangedFetchClearsAnOldNotice()
    {
        using var assets=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"bound-public-revision-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());var source=new Source();using var metadata=new HttpClient(source);
            async Task<bool> Fetch()
            {
                using var content=new HttpClient(new PublicResourceDownloads(directory,new Source{Revision=source.Revision,ServeFishing=true}));
                return await new ReferenceAssetUpdater(content).Fetch(directory,state,PublicResourceComponent.FishingCatalogue,null,default);
            }
            Task<PublicComponentCheck> Check()=>new PublicRevisionChecks(metadata,directory).CheckAsync(state,PublicResourceComponent.FishingCatalogue,[]);
            Assert.True(await Fetch());var original=PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!;
            Assert.Equal(PublicComponentState.Current,(await Check()).State);source.Revision="two";
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Check()).State);Assert.False(await Fetch());
            new PublicRevisionChecks(metadata,directory).CollectionCompleted(state,PublicResourceComponent.FishingCatalogue);
            Assert.Equal(PublicComponentState.Current,(await Check()).State);Assert.Same(original,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue));
            source.Revision="head-only";
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Check()).State);
            source.Revision="two";Assert.False(await Fetch());
            new PublicRevisionChecks(metadata,directory).CollectionCompleted(state,PublicResourceComponent.FishingCatalogue);
            source.Revision="head-only";
            Assert.Equal(PublicComponentState.Unverified,(await Check()).State);
            source.Revision="three";
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Check()).State);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
