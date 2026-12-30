using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using SkiaSharp;

namespace AzerothAICompanion.Tests;

public sealed class ReferenceAssetUpdateTests
{
    private static CharacterState State()=>ContextMerger.Apply(null,ContextTests.Update());
    private static readonly MapDefinition Seed=new(101,"Fixture world","https://undying.app/maps/101.webp","https://undying.app/zones/fixture","",[]);
    internal sealed class Source:HttpMessageHandler
    {
        internal byte[] World=Image(1002,668,SKColors.Red),Composite=Image(1002,1336,SKColors.Blue);
        internal bool FailImage,MalformedFloor,MissingFare;
        internal string AtlasSlug="fixture-dungeon";
        internal readonly List<string> Requests=[];
        private static string Page(int id)=>"https://foreverquestlog.com/flight-paths/"+id+"/";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var url=request.RequestUri!.AbsoluteUri;Requests.Add(url);byte[] bytes;
            if(url=="https://undying.app/zones")bytes=Encoding.UTF8.GetBytes("<a href=\"/zones/fixture\">Fixture</a>");
            else if(url=="https://undying.app/zones/fixture")bytes=Encoding.UTF8.GetBytes("<h1>Fixture</h1><img src=\"/maps/101.webp\">");
            else if(url=="https://undying.app/maps/101.webp")
            {
                if(FailImage)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable){RequestMessage=request});
                bytes=World;
            }
            else if(url.StartsWith("https://efficient.games/wowf/world-map",StringComparison.Ordinal))
                bytes=Encoding.UTF8.GetBytes("<script>metadata(\"{\\\"i\\\":101,\\\"n\\\":\\\"Fixture\\\",\\\"f\\\":\\\""+new string('a',64)+".jpg\\\",\\\"w\\\":1002,\\\"h\\\":668}\")</script>");
            else if(url=="https://efficient.games/game-maps/wow/"+new string('a',64)+".jpg")bytes=World;
            else if(url=="https://foreverwowmap.com/data/instances.js")
            {
                var atlas=new{source=new{forever_build="1.60.1.70938"},instances=new[]{new{id=AtlasSlug,name="Fixture dungeon",kind="dungeon",mapID=33,parentZone=101,
                    image="instances/fixture-dungeon.webp",floors=new[]{new{uiMapID=1,name="Lower",y0=0,w=1002,h=668},new{uiMapID=2,name="Upper",y0=MalformedFloor?2000:668,w=1002,h=668}},
                    bosses=new[]{new{name="Fixture boss",floor=2,x=25d,y=75d}},encounters=new[]{new{name="Fixture boss"},new{name="Unplaced boss"}}}}};
                var data=JsonSerializer.SerializeToNode(atlas)!;data["instances"]!.AsArray().Add(new JsonObject{["id"]="fixture-city",["kind"]="city"});
                bytes=Encoding.UTF8.GetBytes("window.ATLAS_INSTANCES = "+data.ToJsonString()+";");
            }
            else if(url=="https://foreverwowmap.com/instances/fixture-dungeon.webp")bytes=Composite;
            else if(url.StartsWith("https://wago.tools/db2/Map/csv?",StringComparison.Ordinal))bytes=Encoding.UTF8.GetBytes("ID,InstanceType\n33,1\n");
            else if(url=="https://foreverquestlog.com/flight-paths/")bytes=Encoding.UTF8.GetBytes("<a href=\"/flight-paths/2/\">Origin</a><a href=\"/flight-paths/4/\">Destination</a><a href=\"/flight-paths/84/\">Unverified tower</a>Data from game build 1.60.1.70938");
            else if(url==Page(84))bytes=Encoding.UTF8.GetBytes("<h1>Unverified tower</h1><p>The data does not record its flight master.</p>Data from game build 1.60.1.70938");
            else if(url=="https://foreverquestlog.com/data-sources/")bytes=Encoding.UTF8.GetBytes("Fixture public data source and GPL-3.0 license page.");
            else if(url==Page(2)||url==Page(4))
            {
                var origin=url==Page(2);var name=origin?"Origin":"Destination";var destination=origin?4:2;
                var sort=MissingFare?"-2":"55";
                bytes=Encoding.UTF8.GetBytes($"<h1>{name}</h1><span>1 direct flight</span><span class=\"badge alliance\">Alliance</span>Speak to flight master <a href=\"/npcs/1/\">Master {name}</a>"+
                    $"<section id=\"flights\"><table><tr><td><a href=\"/flight-paths/{destination}/\">Other</a></td><td data-sort=\"{sort}\">fare</td></tr></table></section>Data from game build 1.60.1.70938");
            }
            else if(url=="https://foreverwowmap.com/flight-paths/")bytes=Encoding.UTF8.GetBytes(string.Join("",new[]{"Origin","Destination"}.Select((name,index)=>
                $"<tr><td>{name}, Zone</td><td>Master {name}</td><td>Alliance</td><td>25, 75</td><td><code>/way #101 {25+index} 75</code></td></tr>")));
            else throw new InvalidOperationException("Unexpected source: "+url);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new ByteArrayContent(bytes)});
        }
    }
    [Fact]
    public async Task ArtworkPublisherMetadataIsReadAsLiteralEscapedDataWithoutExecutingItsScripts()
    {
        using var scope=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"replacement-art-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var client=new HttpClient(new Source());var seed=Seed with{ImageSource="https://efficient.games/game-maps/wow/"+new string('a',64)+".jpg",SourceUrl="https://efficient.games/wowf/world-map?map=101"};
            Assert.True(await new ReferenceAssetUpdater(client,[seed]).Fetch(directory,State(),PublicResourceComponent.WorldArtwork,null,default));
            Assert.Contains("efficient.games",PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)!.Manifest.Maps.Single().ImageSource);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    private static byte[] Image(int width,int height,SKColor color)
    {using var bitmap=new SKBitmap(width,height);bitmap.Erase(color);using var image=SKImage.FromBitmap(bitmap);using var data=image.Encode(SKEncodedImageFormat.Webp,95);return data.ToArray();}

    [Fact]
    public async Task ArtworkFetchIsAtomicReusableUnchangedChecksDoNotRenewEvidenceAndCorruptionFallsBack()
    {
        using var scope=PublicReferenceAssets.Isolate();using var navigation=PublicNavigationData.Use(null);
        var directory=Path.Combine(Path.GetTempPath(),"world-assets-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=State();var before=JsonSerializer.Serialize(state,Protocol.Json);var source=new Source();using var client=new HttpClient(source);
            ReferenceAssetUpdater Updater()=>new(client,[Seed]);
            Assert.Equal(PublicComponentState.FetchAvailable,(await Updater().Check(directory,state,PublicResourceComponent.WorldArtwork,null,default)).State);
            Assert.Null(PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork));
            Assert.True(await Updater().Fetch(directory,state,PublicResourceComponent.WorldArtwork,null,default));
            var first=PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)!;
            var map=MapCatalog.WorldMaps.Single(map=>map.Id==101);using(var bitmap=MapCatalog.Image(map)){Assert.NotNull(bitmap);Assert.True(bitmap.GetPixel(300,300).R>200);}
            Assert.False(await Updater().Fetch(directory,state,PublicResourceComponent.WorldArtwork,null,default));
            Assert.Same(first,PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork));Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
            using(PublicReferenceAssets.Isolate()){PublicReferenceAssets.Load(directory,PublicMapImageCodec.Valid);Assert.Equal(first.Revision,PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)!.Revision);}
            source.World=Image(1002,668,SKColors.Green);
            Assert.Equal(PublicComponentState.UpdateAvailable,(await Updater().Check(directory,state,PublicResourceComponent.WorldArtwork,null,default)).State);
            Assert.Same(first,PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork));
            Assert.True(await Updater().Fetch(directory,state,PublicResourceComponent.WorldArtwork,null,default));
            var second=PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)!;Assert.NotEqual(first.Revision,second.Revision);
            source.FailImage=true;
            await Assert.ThrowsAsync<HttpRequestException>(()=>Updater().Fetch(directory,state,PublicResourceComponent.WorldArtwork,null,default));
            Assert.Same(second,PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork));
            File.WriteAllText(Path.Combine(second.Directory,"101.jpg"),"corrupt image");
            using(PublicReferenceAssets.Isolate()){PublicReferenceAssets.Load(directory,PublicMapImageCodec.Valid);Assert.Equal(first.Revision,PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)!.Revision);}
            File.WriteAllText(Path.Combine(first.Directory,"101.jpg"),"corrupt fallback");
            using(PublicReferenceAssets.Isolate()){PublicReferenceAssets.Load(directory,PublicMapImageCodec.Valid);Assert.Null(PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork));Assert.NotNull(MapCatalog.Maps.FirstOrDefault(map=>map.Id==1432));}
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public async Task AtlasFetchUsesPublishedFloorCropsBossPositionsAndOriginalBuildWithoutPlayerCoordinates()
    {
        using var scope=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"atlas-assets-"+Guid.NewGuid().ToString("N"));
        try
        {
            var source=new Source();using var client=new HttpClient(source);var state=State();
            Assert.True(await new ReferenceAssetUpdater(client).Fetch(directory,state,PublicResourceComponent.InstanceAtlas,null,default));
            var active=PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas)!;Assert.Equal("Forever/1.60.1/70938",active.Manifest.SourceClientKey);
            Assert.Equal("Forever/1.60.1/71139",active.Manifest.TargetClientKey);
            var downloaded = InstanceMapCatalog.Maps.Where(map => map.Instance!.GameMapId == 33).ToArray();
            Assert.Equal(2, downloaded.Length);
            Assert.Contains(InstanceMapCatalog.Maps, map => map.Instance!.Slug == "barrow-deeps");
            Assert.Contains(InstanceMapCatalog.Maps, map => map.Instance!.Slug == "hyjal-summit");
            Assert.All(downloaded,map=>{Assert.True(map.Id>=1_000_000_000);Assert.Equal("1.60.1.70938",map.Instance!.SourceBuild);});
            Assert.All(downloaded,map=>Assert.Equal(new[]{"Unplaced boss"},map.Instance!.UnplacedBosses));
            var upper=downloaded.Single(map=>map.Instance!.Floor==2);var boss=Assert.Single(upper.Points);Assert.Equal(.25,boss.X);Assert.Equal(.75,boss.Y);
            Assert.Equal(2,upper.Instance!.UiMapId);
            using(var bitmap=MapCatalog.Image(upper)){Assert.NotNull(bitmap);Assert.Equal(1002,bitmap.Width);}
            var floorIds=downloaded.OrderBy(map=>map.Instance!.Floor).Select(map=>map.Id).ToArray();
            source.AtlasSlug="changed-publisher-identity";
            Assert.True(await new ReferenceAssetUpdater(client).Fetch(directory,state,PublicResourceComponent.InstanceAtlas,null,default));
            Assert.Equal(floorIds,InstanceMapCatalog.Maps.Where(map=>map.Instance!.GameMapId==33).OrderBy(map=>map.Instance!.Floor).Select(map=>map.Id));
            active=PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas)!;
            source.MalformedFloor=true;await Assert.ThrowsAsync<InvalidDataException>(()=>new ReferenceAssetUpdater(client).Fetch(directory,state,PublicResourceComponent.InstanceAtlas,null,default));
            Assert.Same(active,PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas));
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public async Task LegacyAtlasRecoversFloorIdentityFromOriginalSnapshotWithoutFetchingOrChangingEvidence()
    {
        using var scope=PublicReferenceAssets.Isolate();var directory=Path.Combine(Path.GetTempPath(),"atlas-identity-"+Guid.NewGuid().ToString("N"));
        try
        {
            var source=new Source();using var client=new HttpClient(source);
            await new ReferenceAssetUpdater(client).Fetch(directory,State(),PublicResourceComponent.InstanceAtlas,null,default);
            var captured=PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas)!;
            var original=captured.Manifest with{Maps=captured.Manifest.Maps.Select(map=>map with{Instance=map.Instance! with{UiMapId=null}}).ToList()};
            var files=captured.Manifest.Files.Keys.ToDictionary(name=>name,name=>File.ReadAllBytes(Path.Combine(captured.Directory,name)));
            var legacy=PublicReferenceAssets.Publish(directory,original,files,PublicMapImageCodec.Valid,default);
            var before=File.ReadAllBytes(Path.Combine(legacy.Directory,"manifest.json"));var requests=source.Requests.Count;
            Assert.All(InstanceMapCatalog.Maps.Where(map=>map.Instance!.GameMapId==33),map=>Assert.Equal(map.Instance!.Floor,map.Instance.UiMapId));
            Assert.All(legacy.Manifest.Maps,map=>Assert.Null(map.Instance!.UiMapId));
            Assert.Equal(before,File.ReadAllBytes(Path.Combine(legacy.Directory,"manifest.json")));
            Assert.Equal(captured.Manifest.RetrievedAt,legacy.Manifest.RetrievedAt);Assert.Equal(captured.Manifest.Sources,legacy.Manifest.Sources);
            Assert.Equal(requests,source.Requests.Count);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public async Task FlightFetchChangesPublicFactsOnlyAndKeepsBuildEligibilityAndOriginalCharacterEvidenceSeparate()
    {
        using var scope=PublicReferenceAssets.Isolate();using var navigation=PublicNavigationData.Use(null);
        var directory=Path.Combine(Path.GetTempPath(),"flight-assets-"+Guid.NewGuid().ToString("N"));
        try
        {
            var source=new Source();using var client=new HttpClient(source);var state=State();state.Sections["zone"]=new("available",1000,new(){["mapId"]=101});
            var before=JsonSerializer.Serialize(state,Protocol.Json);
            Assert.True(await new ReferenceAssetUpdater(client).Fetch(directory,state,PublicResourceComponent.FlightCatalogue,null,default));
            var active=PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue)!;
            Assert.Equal(2,FlightReferences.Catalogue.Flights.Count);Assert.Equal("70938",FlightReferences.Catalogue.SourceBuild);
            Assert.Equal("Master Origin",FlightReferences.MapPoints(101).Single(pin=>pin.Id=="flight:2").Name);
            Assert.Empty(NavigationPlanner.Access(state));Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
            var context=JsonSerializer.SerializeToNode(FlightReferences.PlanningContext(state,DateTimeOffset.UtcNow.ToUnixTimeSeconds()),Protocol.Json)!;
            Assert.True(context["requiresCurrentBuildVerification"]!.GetValue<bool>());
            source.MissingFare=true;await Assert.ThrowsAsync<InvalidDataException>(()=>new ReferenceAssetUpdater(client).Fetch(directory,state,PublicResourceComponent.FlightCatalogue,null,default));
            Assert.Same(active,PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue));
            using(PublicReferenceAssets.Isolate()){PublicReferenceAssets.Load(directory,PublicMapImageCodec.Valid);Assert.Equal(2,FlightReferences.Catalogue.Flights.Count);}
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public void RasterDecoderRejectsWrongFramesMalformedImagesAndOutOfBoundsFloorCrops()
    {
        Assert.True(PublicMapImageCodec.Smoke());Assert.Throws<InvalidDataException>(()=>PublicMapImageCodec.Convert([1,2,3]));
        var small=Image(10,10,SKColors.Red);Assert.Throws<InvalidDataException>(()=>PublicMapImageCodec.Convert(small,world:true));
        Assert.Throws<InvalidDataException>(()=>PublicMapImageCodec.Convert(small,new(0,0,20,20)));
        Assert.Throws<InvalidDataException>(()=>PublicResourceDownloads.Maximum(new Uri("https://foreverwowmap.com/data/commands.js")));
        Assert.Throws<InvalidDataException>(()=>PublicResourceDownloads.Maximum(new Uri("https://undying.app/maps/../../commands.exe")));
    }
}
