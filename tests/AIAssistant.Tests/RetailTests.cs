using AIAssistant.Bridge;
using AIAssistant.Core;
using System.Text.Json.Nodes;

namespace AIAssistant.Tests;

public sealed class RetailTests
{
    private const string GuidValue="Player-101-AAABBBCC";
    private static CharacterState State(bool retail=true) => new()
    {
        CharacterId=(retail?"Retail:":"")+GuidValue, SessionId="one",
        Sections=new()
        {
            ["character"]=new("available",100,new(){["guid"]=GuidValue,["name"]="Aster",["level"]=15,["maximumLevel"]=90}),
            ["client"]=new("available",100,new(){["flavor"]=retail?"Retail":"Forever",["version"]=retail?"12.1.7":"1.60.1",
                ["interface"]=retail?120107:16001,["build"]=retail?"71586":"71542"}),
            ["quests"]=new("available",100,new(){["active"]=new JsonArray(new JsonObject{["id"]=7,["title"]="Example"})})
        }
    };

    [Fact]
    public async Task SameGuidKeepsSeparateStateAndRejectsCrossProductExports()
    {
        var retail=State();var forever=State(false);
        var update=new ContextUpdate(1,"snapshot",retail.CharacterId,"one","batch",0,1,100,retail.Sections,[]);
        Assert.Equal(RetailAtlas.Client,SqliteKnowledgeStore.ClientKey(ContextMerger.Apply(null,update)));
        Assert.Throws<ProtocolException>(()=>ContextMerger.Apply(null,update with { CharacterId=GuidValue }));
        Assert.Throws<ProtocolException>(()=>ContextMerger.Apply(null,update with { Sections=forever.Sections }));
        Assert.Null(SqliteKnowledgeStore.ClientKey(retail with { CharacterId = GuidValue }));
        Assert.Null(SqliteKnowledgeStore.ClientKey(forever with { CharacterId = retail.CharacterId }));
        Assert.NotEqual(VisualLocationPacket.HashCharacter(retail.CharacterId),VisualLocationPacket.HashCharacter(forever.CharacterId));
        Assert.False(TravelEvidence.CompatibleClients("Forever/12.1.7/71586",RetailAtlas.Client));
        Assert.True(TravelEvidence.CompatibleClients("Retail/12.1.6/71234",RetailAtlas.Client));
        Assert.False(LocalTerrain.Available(retail));
        Assert.Empty(GameDataReferences.Capture(retail));
        Assert.Contains("Retail",CharacterChoice.From(retail).ToString());
        var root=Directory.CreateTempSubdirectory("retail-isolation-");
        try
        {
            var store=new SqliteCharacterStore(root.FullName);
            await store.SaveAsync(retail,default);
            await store.SaveAsync(forever,default);
            Assert.Equal(2,(await store.CharacterIdsAsync(default)).Count);
            Assert.Equal(RetailAtlas.Client,SqliteKnowledgeStore.ClientKey((await store.LoadAsync(retail.CharacterId,default))!));
            Assert.Equal("Forever/1.60.1/71542",SqliteKnowledgeStore.ClientKey((await store.LoadAsync(GuidValue,default))!));
        }
        finally {root.Delete(true);}
    }

    [Fact]
    public void RetailFlightsRequirePersonalEvidenceAndKeepObservedPositions()
    {
        var state = State();
        var atlas = RetailAtlas.For(state);
        var node = atlas.Flights.Flights.First(f => f.MapId != null && f.X != null && f.Y != null);
        var proof = new FlightObservation(node.Id, node.Name, node.MapId!.Value, false, 100, "TaxiWindow");
        Assert.Empty(atlas.LearnedPoints(state, []));
        state = state with { TravelKnowledge = new(RetailAtlas.Client, [proof], []) };
        var pin = Assert.Single(atlas.LearnedPoints(state, []));
        Assert.Equal(state.CharacterId, pin.CharacterId);
        Assert.Empty(atlas.LearnedPoints(state, [pin]));
        Assert.Empty(atlas.LearnedPoints(State(false) with { TravelKnowledge = state.TravelKnowledge }, []));
    }

    [Fact]
    public void LiveInstallationsHaveSeparateManifestsAndProfiles()
    {
        var root=Directory.CreateTempSubdirectory("retail-discovery-");
        try
        {
            string Game(string folder,string marker)
            {
                var game=root.CreateSubdirectory(folder).FullName;
                File.WriteAllText(Path.Combine(game,".flavor.info"),"Product Flavor!STRING:0\n"+marker+"\n");
                File.WriteAllText(Path.Combine(game,"Wow.exe"),"");
                return game;
            }
            var retail=Game("_retail_","wow");var forever=Game("_forever_","wowf");var test=Game("_ptr_","wowt");
            Assert.Equal(new[]{forever,retail},BundledAssets.FindGames([root.FullName]));
            Assert.Throws<InvalidOperationException>(()=>BundledAssets.InstallAddon(test,root.FullName));
            var toc=File.ReadAllText(Path.Combine(BundledAssets.InstallAddon(retail,root.FullName),"AIAssistant.toc"));
            Assert.Contains("Interface: 120107",toc);
            Assert.Contains("AllowLoadGameType: mainline",toc);
            Assert.DoesNotContain("camelot",toc);
            var connection=new BridgeSettings().WithGame(forever,"one").WithGame(retail,"two");
            Assert.Equal("one",connection.AccountFiles["Forever"]);
            var player=State();
            var export=new ObservationExport(2,player.CharacterId,"session","one",100,player.Sections,[],null,false);
            Assert.True(connection.Matches(export));
            Assert.False(connection.WithGame(forever,"one").Matches(export));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void MainlineCollectorScopesTheBaselineBeforeRecordingAnEvent()
    {
        var lua=AddonTests.Runtime();
        void Load(string file)=>lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AIAssistant",file)));
        lua.DoString("""
            WOW_PROJECT_MAINLINE=1; WOW_PROJECT_ID=1
            GetBuildInfo=function() return '12.1.7','71586','date',120107 end
            UnitGUID=function() return 'Player-101-AAABBBCC' end
            time=function()return 1000 end
            SlashCmdList={}
            function CreateFrame() rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            """);
        Load("Collectors.lua");Load("CollectorCore.lua");
        lua.DoString("""
            assert(A.collectors.client().flavor=='Retail')
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            assert(A.state.characterId=='Retail:Player-101-AAABBBCC')
            assert(not AIAssistantDB.characters['Player-101-AAABBBCC'])
            WOW_PROJECT_ID=99
            assert(not pcall(A.collectors.client))
            """);
    }

    [Fact]
    public void ShellSwitchesBetweenTwoProductsWithIdenticalRawGuids()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            var root=Directory.CreateTempSubdirectory("retail-shell-");
            try
            {
                var retail=State() with { Telemetry=new("available",100,new(){["mapId"]=2395,["x"]=.3,["y"]=.4}) };
                var forever=State(false) with { Telemetry=new("available",100,new(){["mapId"]=1432,["x"]=.4,["y"]=.5}) };
                using var form=new MapForm(()=>[retail,forever],root.FullName,forever.CharacterId);
                form.SelectCharacter(retail.CharacterId);
                Assert.Equal(2395,form.Canvas.Tag);
                var notice = Assert.Single(form.Controls.Find("PublicMapDataNotice",true));
                Assert.Empty(notice.Text);
                Assert.False(notice.Visible);
                form.SelectCharacter(forever.CharacterId);
                Assert.Equal(1432,form.Canvas.Tag);
                form.SelectCharacter(retail.CharacterId);
                Assert.Equal(2395,form.Canvas.Tag);
                Assert.Contains("separate worlds",ProgressionOverview.Compare(retail,forever));
            }
            catch(Exception e){error=e;}
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                try { root.Delete(true); } catch (Exception e) { error ??= e; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(40)));
        Assert.Null(error);
    }

    [Theory]
    [InlineData(1024, 683, true)]
    [InlineData(1022, 668, true)]
    [InlineData(1022, 650, false)]
    [InlineData(1024, 681, true)]
    [InlineData(1009, 673, true)]
    [InlineData(1002, 668, true)]
    [InlineData(1024, 512, false)]
    [InlineData(300, 200, false)]
    public void CommunityArtworkUsesTheWholeRetailFrame(int width, int height, bool allowed)
    {
        using var bitmap = new System.Drawing.Bitmap(width,height);
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg);
        var original = stream.ToArray();
        var result = PublicMapImageCodec.RetailFrame(original);
        Assert.Equal(allowed, result != null);
        if (result != null) Assert.True(PublicMapImageCodec.Valid(result));
        Assert.Equal(width == 1002, PublicMapImageCodec.Valid(original));
        Assert.Null(PublicMapImageCodec.RetailFrame([1,2,3]));
    }

    private sealed class MapResponse(byte[] jpeg, int area = 16211) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal($"https://wow.zamimg.com/images/wow/maps/enus/original/{area}-0.jpg", request.RequestUri!.AbsoluteUri);
            var result = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(jpeg) };
            result.Content.Headers.ContentType = new("image/jpeg");
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task EasternKingdomsUsesLocalZoneFramesWithoutInventingAContinentImage()
    {
        var atlas = RetailAtlas.For(State());
        var continent = atlas.World.Single(m => m.Id == 13);
        Assert.Null(atlas.Artwork(continent.Id));
        var targets = RetailMapImage.Targets(atlas.Hierarchy,continent.Id);
        var zone = Assert.Single(targets,t => t.MapId == 37);
        Assert.DoesNotContain(targets,t => t.Kind is "Raid" or "Dungeon");
        var center = zone.Bounds!.Apply(new(.5,.5));
        using var canvas = new MapCanvas { Size = new System.Drawing.Size(1002,668), RetailTargets = true, MapTargets = targets };
        Assert.Equal(zone.MapId,canvas.HitTestLand(new((int)(center.X*1002),(int)(center.Y*668)))?.MapId);
        Assert.Contains(RetailMapImage.Targets(atlas.Hierarchy,12),t => t.MapId == 1 && t.Bounds != null);
        var root = Directory.CreateTempSubdirectory("retail-overview-");
        try
        {
            using var empty = RetailMapImage.Create(continent,root.FullName)!;
            Assert.True(empty.GetPixel((int)(center.X*1002),(int)(center.Y*668)).R < 245);
            using var picture = new System.Drawing.Bitmap(1022,668);
            using (var graphics = System.Drawing.Graphics.FromImage(picture)) graphics.Clear(System.Drawing.Color.Red);
            using var stream = new MemoryStream();
            picture.Save(stream,System.Drawing.Imaging.ImageFormat.Jpeg);
            using var http = new HttpClient(new MapResponse(stream.ToArray(),12));
            await RetailMapImage.Fetch(http,root.FullName,zone.MapId,default);
            using var art = RetailMapImage.Create(continent,root.FullName)!;
            Assert.True(art.GetPixel((int)(center.X*1002),(int)(center.Y*668)).R > 245);
            Assert.Null(RetailMapImage.Read(root.FullName,continent.Id));
        }
        finally {root.Delete(true);}
    }

    [Fact]
    public async Task RetailIslandCacheKeepsOriginalBytesAndRendersTheNormalizedImage()
    {
        var root = Directory.CreateTempSubdirectory("retail-map-");
        try
        {
            using var picture = new System.Drawing.Bitmap(1024,683);
            using (var graphics = System.Drawing.Graphics.FromImage(picture)) graphics.Clear(System.Drawing.Color.Red);
            using var stream = new MemoryStream();
            picture.Save(stream, System.Drawing.Imaging.ImageFormat.Jpeg);
            var bytes = stream.ToArray();
            using var http = new HttpClient(new MapResponse(bytes));
            var map = RetailAtlas.For(State()).World.Single(m => m.Id == 2565);
            await RetailMapImage.Fetch(http,root.FullName,map.Id,default);
            Assert.Equal(bytes, RetailMapImage.Read(root.FullName,map.Id)!.Bytes);
            using var art = RetailMapImage.Create(map,root.FullName)!;
            Assert.Equal(new System.Drawing.Size(1002,668),art.Size);
            Assert.True(art.GetPixel(500,330).R > 245);
            Assert.Null(RetailMapImage.Read(root.FullName,2424));
        }
        finally {root.Delete(true);}
    }

    private sealed class Revisions : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            var response=new HttpResponseMessage(System.Net.HttpStatusCode.OK);
            if(request.RequestUri!.Host=="api.github.com")
                response.Content=new StringContent("{\"object\":{\"sha\":\""+RetailAtlas.Commit+"\"}}");
            else if(request.Method==HttpMethod.Get)
            {
                Assert.Equal(RetailAtlas.FishingUrl,request.RequestUri.AbsoluteUri);
                response.Content=new StringContent("{\"zones\":[],\"total\":0}");
            }
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task RevisionsAreBoundedAndAnEmptyFeedCannotReplaceRetailData()
    {
        var root=Directory.CreateTempSubdirectory("retail-updates-");
        try
        {
            var atlas=RetailAtlas.For(State());
            var handler=new Revisions();
            using var http=new HttpClient(handler);
            var changes=await atlas.CheckAsync(http,RetailAtlas.Client,default);
            Assert.False(changes.Available);
            Assert.Equal(3,handler.Calls);
            await Assert.ThrowsAsync<InvalidDataException>(()=>atlas.RefreshAsync(http,root.FullName,changes with {Fishing=true},default));
            Assert.Same(atlas,RetailAtlas.For(State()));
            Assert.Empty(root.EnumerateFileSystemInfos());
            var gate=new PublicResourceStartup();
            Assert.False(gate.StartRetail(State(false)));
            Assert.True(gate.StartRetail(State()));
            Assert.False(gate.StartRetail(State()));
        }
        finally {root.Delete(true);}
    }

    [Fact]
    public void RetailSourcesStayWithinTheSelectedProduct()
    {
        var state=State();
        Assert.Equal("https://www.wowhead.com/quest=7",QuestCatalog.From(state).Quests.Single().Url.AbsoluteUri);
        Assert.True(ItemReferences.TryId("https://www.wowhead.com/item=7",out _,true));
        Assert.False(ItemReferences.TryId("https://www.wowhead.com/forever/item=7",out _,true));
        Assert.Contains("dataEnv=1&",WowheadItemResolver.LookupUrl(7,true).AbsoluteUri);
        Assert.DoesNotContain("forever",GameplayProgression.Context(state).Guidance,StringComparison.OrdinalIgnoreCase);
        var instructions=EngineFixture.Prompt("advice", retail: true);
        Assert.DoesNotContain("Forever",instructions);
        Assert.Contains("EULA",instructions);
        var atlas=RetailAtlas.For(state);
        var places = Place.Locations(atlas.World.SelectMany(m => m.Points),state);
        var bay = Place.Find(places,"booty bay").First();
        Assert.Equal("Booty Bay",bay.Name);
        Assert.Equal(210,bay.MapId);
        Assert.InRange(bay.Center!.X, .410, .412);
        Assert.InRange(bay.Center.Y, .708, .711);
        Assert.EndsWith("/5287-0.jpg",atlas.Artwork(bay.MapId));
        var freehold = atlas.Floors.Single(m=>m.Instance?.UiMapId==936);
        Assert.EndsWith("/9164-0.jpg",atlas.Artwork(freehold.Id));
        var entry=atlas.World.Single(m=>m.Id==2395);
        Assert.Contains(entry.Points,p=>p.Name=="Windrunner Spire");
        var floor=atlas.Floors.Single(m=>m.Instance?.UiMapId==2494);
        Assert.Equal(2805,floor.Instance!.GameMapId);
        Assert.Contains(floor.Points,p=>p.Name=="Emberdawn" && p.MapId>=1_000_000_000);
        Assert.Contains(atlas.Records(),r=>r.Dataset=="flights");
        Assert.Contains(atlas.Records(),r=>r.Dataset=="transport");
        Assert.All(atlas.Maps,m=>Assert.All(m.Points,p=>Assert.True(p.Valid)));
        Assert.DoesNotContain(atlas.World,m=>m.Id==2494);
        Assert.NotEmpty(atlas.Sources);
    }
}
