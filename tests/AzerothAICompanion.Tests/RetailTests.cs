using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Tests;

public sealed class RetailTests
{
    private const string GuidValue="Player-101-AAABBBCC";
    internal static CharacterState State(bool retail=true) => new()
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
    public async Task NavigationUsesRetailContinentsAndOnlySendsACompactFlightIndex()
    {
        var state = State() with
        {
            Advice = new(NextSteps: "1. Complete [Example](https://www.wowhead.com/quest=7)."),
            Telemetry = new("available", 100, new() { ["mapId"] = 37, ["x"] = .2, ["y"] = .3 }),
            Plan = new([new(7, "Example", "Objective", 1, null, "Example", "Current", [])], 100)
        };
        state.Sections["travel"] = new("available", 100, new() { ["hearthstone"] = new JsonObject
            { ["bindName"] = "Example inn", ["bindMapId"] = 84, ["owned"] = true, ["cooldownKnown"] = true, ["readyAt"] = 0 } });
        var scope = NavigationRequestContext.For(state, 100);
        Assert.True(scope.WorldJourney);
        Assert.Contains(84, scope.MapIds);
        Assert.DoesNotContain(scope.MetadataMapIds, id => id >= 1_000_000_000);
        var local = NavigationRequestContext.For(state with { Plan = new([], 100) }, 100);
        Assert.False(local.WorldJourney);
        Assert.Contains(84, local.MapIds);
        Assert.DoesNotContain(1, local.MetadataMapIds);
        var rpc = new ChatGptAdvisorTests.FakeRpc { WebSearch = true };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", retailAtlas: scope.Atlas);
        var update = new ContextUpdate(1,"snapshot",state.CharacterId,"one","batch",0,1,100,state.Sections,[])
            { Question = NavigationRequests.Question };
        await advisor.RecommendAsync(state, update, default);
        var turn = rpc.Calls.Single(c => c.Method == "turn/start").Parameters;
        var input = JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.True(input["navigationArea"]!["worldJourney"]!.GetValue<bool>());
        var index = input["flightReferences"]!;
        Assert.Equal("Retail", index["flavor"]!.GetValue<string>());
        Assert.InRange(index["flights"]!.AsArray().Count, 1, 24);
        var records = scope.Atlas!.Records().Where(r => r.Dataset == "flights").ToDictionary(r => r.Id);
        foreach (var item in index["flights"]!.AsArray())
        {
            var record = records[item!["lookupId"]!.GetValue<string>()];
            Assert.Equal(record.MapId, item["mapId"]!.GetValue<int>());
        }
        Assert.DoesNotContain("costCopper", index.ToJsonString());
        Assert.DoesNotContain("connections", index.ToJsonString());
        Assert.Null(FlightReferences.PlanningContext(state with { NavigationOptions = new(Enabled: false) }, 100));
    }

    [Fact]
    public void TravelMapShowsDirectedPublicLinksWithoutGrantingAccess()
    {
        var state = State();
        var atlas = RetailAtlas.For(state);
        var flights = atlas.Flights.Flights.Where(f => f.MapId != null).ToDictionary(f => f.Id);
        var (from, to) = (from departure in flights.Values
                          from edge in departure.Connections
                          let arrival = flights.GetValueOrDefault(edge.To)
                          where arrival != null && arrival.MapId == departure.MapId
                              && !arrival.Connections.Any(reverse => reverse.To == departure.Id)
                          select (departure, arrival)).First();
        MapPoi Pin(FlightReference f) => new(f.Id, f.MapId!.Value, f.Name, "Flight", f.X!.Value, f.Y!.Value, "Fixture");
        var pages = TravelMapPage.Create(Pin(from), state, []);
        var destination = Assert.Single(pages.SelectMany(p => p.Markers), m => m.Pin.Id == to.Id);
        Assert.True(destination.Direct);
        Assert.Null(destination.Pin.FlightUndiscovered);
        Assert.Contains((from.Id, to.Id), pages.SelectMany(p => p.Lines));
        Assert.DoesNotContain((to.Id, from.Id), TravelMapPage.Create(Pin(to), state, []).SelectMany(p => p.Lines));
        var dock = atlas.World.SelectMany(m => m.Points).First(p => p.Id.StartsWith("retail:DOCK_") && atlas.TransfersFrom(p).Any());
        var links = TravelMapPage.Create(dock, state, []).SelectMany(p => p.Markers).ToList();
        Assert.Contains(links, m => m.Direct && atlas.TransfersFrom(dock).Any(t => t.To.Id == m.Pin.Id));
        Assert.Empty(TravelEvidence.Merge(state).Flights);
    }

    [Fact]
    public void RetailQuestPinsRequireTheCurrentFloorAndCitedActiveObjective()
    {
        var state = State();
        var floors = RetailAtlas.For(state).Floors.GroupBy(m => m.Instance!.Slug).First(g => g.Count() > 1).ToList();
        var map = floors[0];
        var boss = map.Points.First();
        const string url = "https://example.com/fixture";
        var pin = new MapPoi("objective", map.Id, "Example", "Quest", .4, .5, "AI research", url, QuestId: 7)
            { ItineraryKey = InstanceMapCatalog.FloorKey(map) };
        var answer = new Recommendation("Assessment", [new("Quest", url)], "work", WebResearchPerformed: true,
            MapPins: [pin, pin with { Id = "boss", ObjectiveKind = "Combat", ItineraryKey = InstanceMapCatalog.BossKey(map, boss) },
                pin with { Id = "wrong", ItineraryKey = InstanceMapCatalog.FloorKey(floors[1]) },
                pin with { Id = "uncited", SourceUrl = "https://example.com/uncited" }]);
        state = state with { Research = ResearchMapPins.FromAnswer(state, answer, 100), AdviceMapPins = answer.MapPins! };
        var pins = InstanceMapCatalog.QuestPoints(state, map, 101).ToList();
        Assert.Equal(2, pins.Count);
        Assert.Contains(pin, pins);
        Assert.Contains(pins, p => p.Id == "boss" && p.X == boss.X && p.Y == boss.Y);
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, floors[1], 101));
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, map with { ArtSha256 = "stale" }, 101));
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, map, 100 + 7 * 86400));
        Assert.Empty(ResearchMapPins.ForPlan(state, 101));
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
        Assert.True(MapRelevance.Includes(pin, state));
        Assert.False(MapRelevance.Includes(pin with { LearnedRetailFlight = false }, state));
        Assert.False(MapRelevance.Includes(pin with { FlightUndiscovered = null }, state));
        Assert.False(MapRelevance.Includes(pin, State(false)));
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
            var addon=BundledAssets.InstallAddon(retail,root.FullName);
            var toc=File.ReadAllText(Path.Combine(addon,"AzerothAICompanion_Collector.toc"));
            Assert.Contains("RetailCollectors.lua",toc);
            Assert.Equal(File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/RetailCollectors.lua")),
                File.ReadAllText(Path.Combine(addon,"RetailCollectors.lua")));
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
        void Load(string file)=>lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector",file)));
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
            assert(not AzerothAICompanionDB.characters['Player-101-AAABBBCC'])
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

    private sealed class ArtworkRevisions : HttpMessageHandler
    {
        internal readonly List<string> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Head, request.Method);
            Requests.Add(request.RequestUri!.AbsoluteUri);
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
            if (Requests.Count == 1) throw new HttpRequestException("Fixture offline");
            if (Requests.Count > 2) response.Headers.ETag = new("\"new\"");
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task ArtworkChecksRotateAcrossLaunchesAndPreserveUnknownRevisions()
    {
        var root = Directory.CreateTempSubdirectory("retail-revision-");
        try
        {
            var atlas = RetailAtlas.For(State());
            var folder = root.CreateSubdirectory("RetailArtwork");
            var ids = atlas.Maps.Select(m => m.Id).Where(id => atlas.Artwork(id) != null)
                .DistinctBy(atlas.Artwork).Order().Take(83).ToArray();
            Assert.Equal(83, ids.Length);
            byte[] bytes = [1, 2, 3];
            foreach (var id in ids)
            {
                var receipt = new RetailMapImage.Receipt(id, atlas.Artwork(id)!, PublicMapUpdates.Hash(bytes),
                    "\"old\"", 100, atlas.Build, bytes);
                File.WriteAllText(Path.Combine(folder.FullName, id + ".json"),
                    System.Text.Json.JsonSerializer.Serialize(receipt, Protocol.Json));
            }
            var handler = new ArtworkRevisions();
            using var http = new HttpClient(handler);
            var changed = new List<int>();
            await RetailMapImage.CheckRevisions(http, root.FullName, changed, () => true, default);
            Assert.Equal(70, handler.Requests.Count);
            Assert.Equal(ids.Skip(2).Take(68), changed);
            changed.Clear();
            await RetailMapImage.CheckRevisions(http, root.FullName, changed, () => true, default);
            Assert.Equal(ids.Skip(70), changed.Take(13));
            Assert.Equal(83, handler.Requests.Distinct().Count());
            var before = handler.Requests.Count;
            await RetailMapImage.CheckRevisions(http, root.FullName, [], () => handler.Requests.Count < before + 2, default);
            Assert.Equal(before + 2, handler.Requests.Count);
            await RetailMapImage.CheckRevisions(http, root.FullName, [], () => true, default);
            Assert.Equal(atlas.Artwork(ids[(before + 2) % ids.Length]), handler.Requests[before + 2]);
            Assert.Equal(100, RetailMapImage.Read(root.FullName, ids[0])!.At);
            Assert.Equal("\"old\"", RetailMapImage.Read(root.FullName, ids[^1])!.Tag);
        }
        finally { root.Delete(true); }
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
