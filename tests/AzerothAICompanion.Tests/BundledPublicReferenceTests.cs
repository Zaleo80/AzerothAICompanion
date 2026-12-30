using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class BundledPublicReferenceTests
{
    private static void AssertReviewedRooms()
    {
        using var stream = GameFiles.Open("Maps.instance-rooms.json")!;
        using var json = JsonDocument.Parse(stream);
        var count = 0;
        foreach (var diagram in json.RootElement.EnumerateArray())
        {
            var map = InstanceMapCatalog.Maps.Single(m => m.ArtSha256 == diagram.GetProperty("artSha256").GetString());
            Assert.Equal(map.Instance!.GameMapId, diagram.GetProperty("gameMapId").GetInt32());
            foreach (var name in diagram.GetProperty("rooms").EnumerateArray())
            {
                var points = diagram.GetProperty("outlines").GetProperty(name.GetString()!).Deserialize<int[]>()!;
                Assert.InRange(points.Length, 6, 128);
                Assert.Equal(0, points.Length % 2);
                var twiceArea = 0;
                for (var i = 0; i < points.Length; i += 2)
                {
                    Assert.InRange(points[i], 0, 420);
                    Assert.InRange(points[i + 1], 0, 280);
                    var next = (i + 2) % points.Length;
                    twiceArea += points[i] * points[next + 1] - points[next] * points[i + 1];
                }
                Assert.NotEqual(0, twiceArea);
                count++;
            }
        }
        Assert.Equal(166, count);
    }

    private sealed class MetadataOnly:HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            if(request.RequestUri!.Host=="api.github.com")
            {
                Assert.Equal(HttpMethod.Get,request.Method);Assert.EndsWith("/git/ref/heads/main",request.RequestUri.AbsoluteUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,
                    Content=new StringContent("{\"object\":{\"sha\":\""+PublicNavigationData.Current!.Receipt.SourceCommit+"\"}}")});
            }
            Assert.Equal(HttpMethod.Head,request.Method);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new NoBody()});
        }
        private sealed class NoBody:HttpContent
        {
            protected override bool TryComputeLength(out long length){length=0;return true;}
            protected override Task SerializeToStreamAsync(Stream stream,TransportContext? context)=>throw new InvalidOperationException("Reference content was read.");
        }
    }
    [Fact]
    public async Task DownloadedBaselineHasEveryReferenceOfflineAndStartupDoesNotOfferInitialCollection()
    {
        using var assets=PublicReferenceAssets.Isolate();using var navigation=PublicNavigationData.Use(null);
        var directory=Directory.CreateTempSubdirectory("release-references-").FullName;
        try
        {
            BundledPublicReferences.Load(directory);
            var installed=Assert.IsType<PublicNavigationSet>(PublicNavigationData.Current);
            var player = ContextMerger.Apply(null, ContextTests.Update()) with { Telemetry = null };
            player.Sections["progression"] = new("available", 1000, new() {
                ["currentInstance"] = new System.Text.Json.Nodes.JsonObject {
                    ["instanceId"] = 90, ["kind"] = "party", ["name"] = "Gnomeregan" } });
            player.Sections["zone"] = new("partial", 1001, new() {
                ["zone"] = "Gnomeregan", ["subzone"] = "Engineering Labs", ["mapId"] = 947 });
            var hall = InstanceMapCatalog.Maps.Single(m => m.Instance!.Slug == "gnomeregan" && m.Instance.Floor == 1);
            var likely = InstanceMapCatalog.PlayerMap(player, hall, null, out var room);
            Assert.Equal("Engineering Labs", room?.Name);
            Assert.Equal("Launch Bay", likely?.Instance?.FloorName);
            Assert.Null(InstanceMapCatalog.RoomOutline(likely!, room, PlayerMapSnapshot.From(player), 1002));
            player.Sections["zone"].Data!["minimapMapId"] = likely!.Instance!.UiMapId;
            var observed = PlayerMapSnapshot.From(player);
            Assert.NotNull(InstanceMapCatalog.RoomOutline(likely, room, observed, 1002));
            Assert.Null(InstanceMapCatalog.RoomOutline(hall, room, observed, 1002));
            Assert.Null(InstanceMapCatalog.RoomOutline(likely, room, observed with { MinimapObservedAt = 999 }, 1002));
            Assert.NotNull(hall.Instance!.UiMapId);
            player.Sections["zone"].Data!["minimapMapId"] = hall.Instance.UiMapId;
            Assert.Equal(hall.Id, InstanceMapCatalog.PlayerMap(player, likely, null, out room)?.Id);
            Assert.Null(room);
            AssertReviewedRooms();
            var terrace = InstanceMapCatalog.Maps.Single(map => map.Instance is { GameMapId: 3001, Floor: 1 });
            var cave = Assert.Single(InstanceMapCatalog.Floors(terrace), map => map.Instance?.FloorName == "Prismatic Talus");
            Assert.NotNull(InstanceMapCatalog.NativeFloorSources(cave));
            var instanceAssets = PublicReferenceAssets.Current(PublicResourceComponent.InstanceAtlas)!;
            Assert.Equal(terrace.ArtSha256, Assert.Single(instanceAssets.Manifest.Maps, map => map.Id == terrace.Id).ArtSha256);
            Assert.DoesNotContain(instanceAssets.Manifest.Maps, map => map.Id == cave.Id);
            using (var caveImage = MapCatalog.Image(cave)) Assert.NotNull(caveImage);
            var barrow = InstanceMapCatalog.Maps.Single(map => map.Instance is { GameMapId: 3052, Floor: 1 });
            Assert.Equal(new[] { "The Barrow Deeps", "Vor'danaar Prison", "The Shadow Expanse" },
                InstanceMapCatalog.Floors(barrow).Select(map => map.Instance!.FloorName));
            var upperSpire = InstanceMapCatalog.Maps.Single(map =>
                map.Instance is { Slug: "upper-blackrock-spire", FloorName: "Dragonspire Hall" });
            Assert.Equal(new[] { "Dragonspire Hall", "Hall of Binding", "Blackrock Stadium" },
                InstanceMapCatalog.Floors(upperSpire).Select(map => map.Instance!.FloorName));
            Assert.NotEmpty(installed.Pois.Points);Assert.NotEmpty(installed.Travel.Edges);
            foreach(var component in Enum.GetValues<PublicResourceComponent>().Where(PublicReferenceAssets.Supports))
            {
                var set=Assert.IsType<ReferenceAssetSet>(PublicReferenceAssets.Current(component));
                Assert.True(set.Manifest.RetrievedAt<=BundledPublicReferences.Manifest.PreparedAt);
                Assert.True(File.Exists(Path.Combine(set.Directory,"sources.zip")));
            }
            Assert.NotEmpty(FishingReferences.Current!.Spots);Assert.NotEmpty(FlightReferences.Catalogue.Flights);
            Assert.Null(PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!.Manifest.SourceClientKey);
            using(var image=MapCatalog.Image(MapCatalog.WorldMaps.First(map=>map.Id==1432)))Assert.NotNull(image);
            var vale = Assert.Single(MapCatalog.WorldMaps, map => map.Id == 1434);
            var world = PublicReferenceAssets.Current(PublicResourceComponent.WorldArtwork)!;
            Assert.Equal(Assert.Single(world.Manifest.Maps, map => map.Id == vale.Id).ArtSha256, vale.ArtSha256);
            using var rawVale = new System.Drawing.Bitmap(Path.Combine(world.Directory, "1434.jpg"));
            using var displayedVale = MapCatalog.Image(vale);
            Assert.NotNull(displayedVale);
            Assert.Equal(rawVale.Size, displayedVale.Size);
            Assert.Equal(rawVale.GetPixel(300, 180), displayedVale.GetPixel(300, 180));
            Assert.NotEqual(rawVale.GetPixel(599, 121), displayedVale.GetPixel(599, 121));
            Assert.Contains(InstanceMapCatalog.Maps,map=>map.Instance!.Kind=="Raid");
            Assert.All(InstanceMapCatalog.Maps,map=>Assert.NotNull(InstanceGuideLinks.For(map)));
            var floor=InstanceMapCatalog.Maps.First();var renamed=floor with{Instance=floor.Instance! with{Slug="different-publisher-slug"}};
            Assert.Equal(InstanceGuideLinks.For(floor),InstanceGuideLinks.For(renamed));
            Assert.Contains(InstanceGuideLinks.ForPoi(new("fixture",1432,floor.Instance!.Name,"Dungeon",.5,.5,"fixture")),map=>map.Instance!.Slug==floor.Instance.Slug);
            var state=ContextMerger.Apply(null,ContextTests.Update());var evidence=JsonSerializer.Serialize(state,Protocol.Json);
            var source=new MetadataOnly();using var http=new HttpClient(source);
            var checks=await new PublicRevisionChecks(http,directory,BundledPublicReferences.DirectoryFor(directory)).CheckAllAsync(state,[]);
            Assert.Equal(7,checks.Count);Assert.InRange(source.Calls,10,11);
            Assert.DoesNotContain(checks,check=>check.State is PublicComponentState.FetchAvailable or PublicComponentState.UpdateAvailable or PublicComponentState.Failed);
            Assert.Equal(evidence,JsonSerializer.Serialize(state,Protocol.Json));
            Assert.False(Directory.Exists(Path.Combine(directory,"PublicReferenceAssets")));
            Assert.False(Directory.Exists(Path.Combine(directory,"PublicMapReferences")));
            Assert.All(BundledPublicReferences.Manifest.Files.Keys,path=>Assert.True(BundledPublicReferences.Allowed(path)));
        }
        finally{PublicNavigationData.Current?.Terrain.Dispose();Directory.Delete(directory,true);}
    }
    [Fact]
    public void NewReleaseSupersedesOlderDownloadsButKeepsNewerDownloadsAndOriginalEvidence()
    {
        using var assets=PublicReferenceAssets.Isolate();using var navigation=PublicNavigationData.Use(null);
        var directory=Directory.CreateTempSubdirectory("release-upgrade-").FullName;
        try
        {
            BundledPublicReferences.Load(directory);
            var bundled=PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!;
            var files=bundled.Manifest.Files.ToDictionary(pair=>pair.Key,pair=>File.ReadAllBytes(Path.Combine(bundled.Directory,pair.Key)));
            var older=PublicReferenceAssets.Publish(directory,bundled.Manifest with{RetrievedAt=bundled.Manifest.RetrievedAt-1},files,PublicMapImageCodec.Valid,default);
            var pointer=Path.Combine(PublicReferenceAssets.Root(directory,PublicResourceComponent.FishingCatalogue),"current.json");
            var retainedPointer=File.ReadAllText(pointer);
            PublicNavigationData.Current!.Terrain.Dispose();
            BundledPublicReferences.Load(directory);
            Assert.Equal(bundled.Revision,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!.Revision);
            Assert.Equal(retainedPointer,File.ReadAllText(pointer));
            var newer=PublicReferenceAssets.Publish(directory,bundled.Manifest with{RetrievedAt=bundled.Manifest.RetrievedAt+1},files,PublicMapImageCodec.Valid,default);
            PublicNavigationData.Current!.Terrain.Dispose();
            BundledPublicReferences.Load(directory);
            Assert.Equal(newer.Revision,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!.Revision);
            Assert.Equal(bundled.Manifest.Sources,newer.Manifest.Sources);
            File.WriteAllText(Path.Combine(newer.Directory,"sources.zip"),"damaged");
            PublicNavigationData.Current!.Terrain.Dispose();
            BundledPublicReferences.Load(directory);
            Assert.Equal(bundled.Revision,PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!.Revision);
            Assert.True(Directory.Exists(older.Directory));Assert.True(Directory.Exists(newer.Directory));
        }
        finally{PublicNavigationData.Current?.Terrain.Dispose();Directory.Delete(directory,true);}
    }
    [Theory]
    [InlineData("../Settings.json")]
    [InlineData("PublicReferenceAssets/FishingCatalogue/current.json/../../Settings.json")]
    [InlineData("PublicResourceDownloads/credentials.json")]
    [InlineData("C:/Windows/file")]
    public void BundleRejectsPrivateAndEscapingPaths(string path)
    {
        Assert.False(BundledPublicReferences.Allowed(path));
        var manifest=BundledPublicReferences.Manifest with{Files=new(BundledPublicReferences.Manifest.Files){[path]=new('a',64)}};
        Assert.Throws<InvalidDataException>(()=>BundledPublicReferences.ValidateManifest(manifest));
    }
    [Fact]
    public void NavigationSelectsNewerValidDataWithoutChangingDownloadPointersOrOriginalSources()
    {
        using var navigation=PublicNavigationData.Use(null);
        var directory=Directory.CreateTempSubdirectory("release-navigation-").FullName;
        try
        {
            var bundle=BundledPublicReferences.Ensure(directory);var bundledRoot=Path.Combine(bundle,"PublicMapReferences");
            var id=File.ReadAllText(Path.Combine(bundledRoot,"current.json"));
            var original=Path.Combine(bundledRoot,id);var local=Path.Combine(directory,"PublicMapReferences",id);
            Directory.CreateDirectory(local);
            foreach(var file in Directory.GetFiles(original))File.Copy(file,Path.Combine(local,Path.GetFileName(file)));
            var pointer=Path.Combine(directory,"PublicMapReferences","current.json");File.WriteAllText(pointer,id);
            var receipt=JsonSerializer.Deserialize<PublicMapReceipt>(File.ReadAllText(Path.Combine(local,"receipt.json")),Protocol.Json)!;
            void Load(long collectedAt)
            {
                PublicNavigationData.Current?.Terrain.Dispose();
                File.WriteAllText(Path.Combine(local,"receipt.json"),JsonSerializer.Serialize(receipt with{RetrievedAt=collectedAt},Protocol.Json));
                Assert.NotNull(PublicNavigationData.Load(directory,bundle));
                Assert.Equal(id,File.ReadAllText(pointer));Assert.Equal(receipt.Sources,PublicNavigationData.Current!.Receipt.Sources);
            }
            Load(receipt.RetrievedAt-1);Assert.Equal(receipt.RetrievedAt,PublicNavigationData.Current!.Receipt.RetrievedAt);
            Load(receipt.RetrievedAt+1);Assert.Equal(receipt.RetrievedAt+1,PublicNavigationData.Current!.Receipt.RetrievedAt);
            PublicNavigationData.Current!.Terrain.Dispose();File.WriteAllText(Path.Combine(local,"world-navigation.zip"),"damaged");
            Assert.NotNull(PublicNavigationData.Load(directory,bundle));
            Assert.Equal(receipt.RetrievedAt,PublicNavigationData.Current!.Receipt.RetrievedAt);
        }
        finally{PublicNavigationData.Current?.Terrain.Dispose();Directory.Delete(directory,true);}
    }
    [Fact]
    public void DamagedArchiveIsRejectedBeforeExtraction()
    {
        using var bytes=new MemoryStream(Encoding.UTF8.GetBytes("damaged release archive"));
        var directory=Path.Combine(Path.GetTempPath(),"unextracted-release-"+Guid.NewGuid().ToString("N"));
        Assert.Throws<InvalidDataException>(()=>BundledPublicReferences.Extract(bytes,directory,BundledPublicReferences.Manifest));
        Assert.False(Directory.Exists(directory));
    }
}
