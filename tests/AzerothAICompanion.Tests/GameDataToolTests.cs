using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameDataToolTests
{
    private const string Client = "Forever/1.60.1/71139";
    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static GameDataRecord Record(string id, object? data = null) => new("pois", id, "Named " + id,
        data ?? new { x = .2, y = .4, faction = "Horde", classToken = "MAGE" },
        new("Public reference", "Forever/1.60.1/70938", "original-revision", 100, 200,
            Sources: [new("https://example.com/reference", new string('a', 64), 200)]), 321);
    private static JsonNode Read(JsonObject response)
    {
        Assert.True(response["success"]!.GetValue<bool>(), response.ToJsonString());
        return JsonNode.Parse(response["contentItems"]![0]!["text"]!.GetValue<string>())!;
    }
    private static JsonNode Query(GameDataToolSession tools, string dataset, string? text = null, string? instance = null)
        => Read(tools.Invoke("game_data_query", new() { ["dataset"] = dataset,
            [text is null ? "limit" : "text"] = text is null ? JsonValue.Create(50) : JsonValue.Create(text),
            [instance is null ? "offset" : "instance"] = instance is null ? JsonValue.Create(0) : JsonValue.Create(instance) }));

    [Fact]
    public void MixedObservationPagesShareCapacityAndDoNotDuplicateOverlappingMatches()
    {
        GameDataRecord Fact(string id) => Record(id) with { Dataset = "observations" };
        var tools = new GameDataToolSession(new GameDataSnapshot(
            [Fact("alpha1"), Fact("alpha2"), Fact("alpha3-beta"), Fact("beta4")], Client, Now));
        string[] Page(int offset) => Read(tools.Invoke("game_data_query", new()
        {
            ["dataset"] = "observations", ["textAny"] = new JsonArray("beta", "alpha"),
            ["limit"] = 2, ["offset"] = offset
        }))["records"]!.AsArray().Select(v => v!["id"]!.ToString()).ToArray();
        Assert.Equal(new[] { "alpha1", "alpha3-beta" }, Page(0));
        Assert.Equal(new[] { "alpha2", "beta4" }, Page(2));
    }

    [Fact]
    public void DestinationUsesExactCatalogueFrameAndRejectsMismatchedCachedZone()
    {
        AdvisorMap[] maps = [new(10, "Origin"), new(11, "Other Zone")];
        var answer = JsonNode.Parse("""{"mapPins":[{"mapId":"Other Zone [11]","name":"Other Zone camp"}]}""")!.AsObject();
        AdviceMaps.Resolve(answer, maps);
        Assert.Equal(11, answer["mapPins"]![0]!["mapId"]!.GetValue<int>());
        Assert.True(AdviceMaps.Conflicts(maps, 10, "Other Zone camp"));
        Assert.False(AdviceMaps.Conflicts(maps, 10, "Boat to Other Zone"));
        answer["mapPins"]![0]!["mapId"] = "Other Zone [10]";
        Assert.Throws<ProtocolException>(() => AdviceMaps.Resolve(answer, maps));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LargeQuestHistoryUsesExactFlagValuesAndKeepsOriginalPaths(bool retail)
    {
        var state=RetailTests.State(retail);
        var key=SqliteKnowledgeStore.ClientKey(state)!;
        var flags=JsonSerializer.SerializeToNode(Enumerable.Range(10000,12000),Protocol.Json)!.AsArray();
        flags.Add("42");
        flags.Add(0);
        state.Sections["completedQuests"]=new("partial",12345,new(){["historicalCompletedIds"]=flags});
        var tools=new GameDataToolSession(new(GameDataSnapshot.CharacterRecords(state,12346),key,12346));
        flags.Clear();
        JsonObject Request(params string[] ids)=>tools.Invoke("game_data_query",new(){
            ["dataset"]="observations",["category"]="QuestHistory",["textAny"]=JsonSerializer.SerializeToNode(ids)});
        var page=Read(Request("10001","21999","42","123","10001"));
        Assert.Equal(2,page["total"]!.GetValue<int>());
        Assert.Equal("completedQuests/historicalCompletedIds/1",page["records"]![0]!["id"]!.ToString());
        Assert.Equal(21999,page["records"]![1]!["data"]!["value"]!.GetValue<int>());
        Assert.Contains("Personal turn-in",page["records"]![0]!["provenance"]!["evidence"]!.ToString());
        Assert.Equal(0,Read(Request("42","123"))["total"]!.GetValue<int>());
        Assert.False(Request("0")["success"]!.GetValue<bool>());
        Assert.False(Request("10001x")["success"]!.GetValue<bool>());
        var single=Read(tools.Invoke("game_data_query",new(){
            ["dataset"]="observations",["category"]="questhistory",["text"]="12345"}));
        Assert.Equal(1,single["total"]!.GetValue<int>());
        Assert.Equal(12345,single["records"]![0]!["data"]!["value"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetailQueriesKeepTheEarliestApplicableObservationExpiry(bool retail)
    {
        var state=RetailTests.State(retail);
        var client=SqliteKnowledgeStore.ClientKey(state)!;
        state.Sections["activities"]=new("partial",100,new(){
            ["window"]=new JsonObject {
                ["expiresAt"]=200,
                ["objectives"]=JsonNode.Parse("""[{"id":1},{"expiresAt":180},{"expiresAt":250},{"expiresAt":"bad"}]""")
            },
            ["other"]=new JsonArray(new JsonObject {["id"]=5})
        });
        var rows=GameDataSnapshot.CharacterRecords(state,200).Where(r=>r.Id.StartsWith("activities/")).ToArray();
        JsonNode Detail(string id,long at)
        {
            var tools=new GameDataToolSession(new(rows,client,at));
            return Query(tools,"observations","activities/"+id)["records"]![0]!["provenance"]!;
        }
        Assert.False(Detail("window/objectives/0",199)["expired"]!.GetValue<bool>());
        Assert.True(Detail("window/objectives/0",200)["expired"]!.GetValue<bool>());
        Assert.Equal(180,Detail("window/objectives/1",200)["expiresAt"]!.GetValue<long>());
        Assert.Equal(200,Detail("window/objectives/2",200)["expiresAt"]!.GetValue<long>());
        Assert.Equal(200,Detail("window/objectives/3",200)["expiresAt"]!.GetValue<long>());
        Assert.Null(Detail("other/0",200)["expiresAt"]);
        Assert.Empty(new GameDataSnapshot(rows,retail?Client:RetailAtlas.Client,200).Rows);
    }

    [Theory]
    [InlineData(Client)]
    [InlineData("Retail/12.1.7/71586")]
    public void ComparableSourcesPreferCurrentRecentEvidenceBeforePaging(string client)
    {
        GameDataRecord Fact(string id,long? at,long? expires=null,string? build=null) => Record(id) with
        {
            Name="Same object", Provenance=new("Observation",build??client,ObservedAt:at,
                RetrievedAt:id=="old"?299:280,ExpiresAt:expires)
        };
        var tools=new GameDataToolSession(new([
            Fact("expired",290,300),Fact("future",310),Fact("old",100),Fact("undated",null),
            Fact("different",295,build:client.Split('/')[0]+"/1/1"),Fact("recent",250),Fact("tie",250)
        ],client,300));
        JsonNode Page(int offset)=>Read(tools.Invoke("game_data_query",new()
            {["dataset"]="pois",["text"]="Same object",["limit"]=2,["offset"]=offset}));
        var first=Page(0);
        Assert.Equal(7,first["total"]!.GetValue<int>());
        Assert.Equal("recent",first["records"]![0]!["id"]!.ToString());
        Assert.Equal("tie",first["records"]![1]!["id"]!.ToString());
        Assert.Equal(0,first["records"]![1]!["provenanceFrom"]!.GetValue<int>());
        Assert.Equal("old",Page(2)["records"]![0]!["id"]!.ToString());
        Assert.Equal("different",Page(4)["records"]![1]!["id"]!.ToString());
        Assert.Equal("expired",Page(6)["records"]![0]!["id"]!.ToString());
        Assert.True(JsonNode.DeepEquals(first,Page(0)));
    }

    [Theory]
    [InlineData(Client, "Retail/12.1.7/71586")]
    [InlineData("Retail/12.1.7/71586", Client)]
    public void UnionAndRepeatedPagesPreserveSourceIdentityAndSnapshotIsolation(string client, string other)
    {
        GameDataRecord Fact(string id, string source) => Record(id) with
        { Provenance = new("Observation", source, ObservedAt: 123, ExpiresAt: 200) };
        var snapshot = new GameDataSnapshot([Fact("alpha", client), Fact("beta", client), Fact("alpha-other", other)], client, 300);
        var tools = new GameDataToolSession(snapshot);
        JsonObject Page(int offset, params string[] terms) => new()
        {
            ["dataset"] = "pois", ["textAny"] = JsonSerializer.SerializeToNode(terms), ["offset"] = offset, ["limit"] = 1
        };
        var first = Read(tools.Invoke("game_data_query", Page(0, "alpha", "beta", "alpha")));
        Assert.Equal(2, first["total"]!.GetValue<int>());
        Assert.Equal(1, first["nextOffset"]!.GetValue<int>());
        Assert.True(first["records"]![0]!["provenance"]!["expired"]!.GetValue<bool>());
        var bytes = tools.ResultBytes;
        var replay = Read(tools.Invoke("game_data_query", Page(0, "BETA", "ALPHA")));
        Assert.True(JsonNode.DeepEquals(first, replay));
        Assert.Equal(1, tools.ReusedPages);
        Assert.Equal(bytes * 2, tools.ResultBytes);
        var next = Read(tools.Invoke("game_data_query", Page(1, "alpha", "beta")));
        Assert.Equal("beta", next["records"]![0]!["id"]!.ToString());
        Assert.Equal(1, tools.ReusedPages);
        foreach (var missing in new string?[] { null, other })
        {
            var isolated = new GameDataToolSession(new([Fact("alpha", client)], missing, 301));
            Assert.Equal(0, Read(isolated.Invoke("game_data_query", Page(0, "alpha", "beta")))["total"]!.GetValue<int>());
            Assert.Equal(0, isolated.ReusedPages);
        }
    }

    [Fact]
    public void MultipleTermsRespectNumericResearchIdentityAndRejectInvalidFilters()
    {
        var tools = new GameDataToolSession(new([Record("q1", new { questId = 12 }) with { Dataset = "research" },
            Record("q2", new { questId = 123 }) with { Dataset = "research" }], Client, Now));
        JsonObject QueryTerms(string json) => tools.Invoke("game_data_query",
            new() { ["dataset"] = "research", ["textAny"] = JsonNode.Parse(json) });
        Assert.Equal(1, Read(QueryTerms("""["12","98"]"""))["total"]!.GetValue<int>());
        foreach (var invalid in new[] { "[]", "null", "[1]", "[null]", """[" "]""", """["a","b","c","d","e","f","g","h","i"]""" })
            Assert.False(QueryTerms(invalid)["success"]!.GetValue<bool>());
        Assert.False(tools.Invoke("game_data_query", new() { ["dataset"] = "research", ["text"] = "12",
            ["textAny"] = new JsonArray("12") })["success"]!.GetValue<bool>());
    }


    [Fact]
    public void LiteralFiltersPagingAndProvenancePreserveSourceIdentityWithoutRenewal()
    {
        var mutable = new JsonObject { ["note"] = "original" };
        var snapshot = new GameDataSnapshot(Enumerable.Range(0, 60).Select(i => Record(i.ToString("D3"), mutable)), Client, Now);
        mutable["note"] = "changed after request";
        var tools = new GameDataToolSession(snapshot);
        var first = Read(tools.Invoke("game_data_query", new() { ["dataset"] = "pois", ["mapId"] = 321, ["limit"] = 3 }));
        Assert.Equal(60, first["total"]!.GetValue<int>()); Assert.Equal(3, first["nextOffset"]!.GetValue<int>());
        var row = first["records"]![0]!;
        Assert.Equal("original", row["data"]!["note"]!.GetValue<string>());
        Assert.Equal("Forever/1.60.1/70938", row["provenance"]!["sourceClientKey"]!.GetValue<string>());
        Assert.Equal(100, row["provenance"]!["observedAt"]!.GetValue<long>());
        Assert.Equal(200, row["provenance"]!["retrievedAt"]!.GetValue<long>());
        Assert.True(row["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.Equal(new string('a', 64), row["provenance"]!["sources"]![0]!["sha256"]!.GetValue<string>());
        Assert.Equal(0, first["records"]![1]!["provenanceFrom"]!.GetValue<int>());
        Assert.Null(first["records"]![1]!["provenance"]);
        var next = Read(tools.Invoke("game_data_query", new() { ["dataset"] = "pois", ["offset"] = 3, ["limit"] = 3 }));
        Assert.Equal("003", next["records"]![0]!["id"]!.GetValue<string>());
        Assert.NotNull(next["records"]![0]!["provenance"]);
        Assert.Equal(0, Query(tools, "pois", "'; DELETE FROM anything; --")["total"]!.GetValue<int>());
        Assert.Equal(1, Read(tools.Invoke("game_data_query", new() { ["dataset"] = "pois", ["id"] = "059" }))["total"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("{\"dataset\":\"../../secret\"}")]
    [InlineData("{\"dataset\":\"pois\",\"path\":\"C:/secret\"}")]
    [InlineData("{\"dataset\":\"pois\",\"url\":\"https://example.com\"}")]
    [InlineData("{\"dataset\":\"pois\",\"characterId\":\"another-character\"}")]
    [InlineData("{\"dataset\":\"pois\",\"limit\":51}")]
    [InlineData("{\"dataset\":\"pois\",\"offset\":-1}")]
    [InlineData("{\"dataset\":\"pois\",\"mapId\":null}")]
    [InlineData("{\"dataset\":\"pois\",\"text\":{}}")]
    public void UnsafeOrMalformedArgumentsAreRejectedAsData(string json)
    {
        var tools = new GameDataToolSession(new([Record("one")], Client, Now));
        Assert.False(tools.Invoke("game_data_query", JsonNode.Parse(json)!.AsObject())["success"]!.GetValue<bool>());
        Assert.False(tools.Invoke("shell", new())["success"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(Client, true, true, 240)]
    [InlineData("Retail/12.0.0/70000", true, true, 240)]
    [InlineData(Client, true, false, 256)]
    [InlineData(Client, false, true, 128)]
    [InlineData(Client, false, false, 128)]
    public void AdviceCanReadMoreWithoutCrowdingOutSourceVerification(string client, bool advice, bool verify, int lookupKiB)
    {
        const string url = "https://example.com/verified";
        var check = new ResearchCheck();
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/verified"}]}""")!);
        var record = Record("large", new string('a', 11000)) with { Provenance = new("Observation", client, ObservedAt: Now) };
        var tools = new GameDataToolSession(new([record], client, Now))
        {
            Advice = advice, SearchReceipts = verify ? check : null
        };
        JsonObject Page() => tools.Invoke("game_data_query", new() { ["dataset"] = "pois" });
        Assert.Equal(1, Read(Page())["total"]!.GetValue<int>());
        var size = tools.ResultBytes;
        var count = lookupKiB * 1024 / size;
        for (var i = 1; i < count; i++) Read(Page());
        var denied = Page();
        Assert.False(denied["success"]!.GetValue<bool>());
        Assert.Equal(size * count, tools.ResultBytes);
        Assert.Equal(count - 1, tools.ReusedPages);
        if (!advice || !verify) return;
        Assert.Contains("check_search_sources", denied.ToJsonString());
        var checkedUrls = Read(tools.Invoke("check_search_sources", new() { ["urls"] = new JsonArray(url, url + "-other") }));
        Assert.Equal("[true,false]", checkedUrls["observed"]!.ToJsonString());
        Assert.InRange(tools.ResultBytes, size * count + 1, 256 * 1024);
        for (var i = count + 2; i < GameDataToolSession.MaximumCalls; i++)
            Read(tools.Invoke("check_search_sources", new() { ["urls"] = new JsonArray(url) }));
        Assert.False(tools.Invoke("check_search_sources", new() { ["urls"] = new JsonArray(url) })["success"]!.GetValue<bool>());
    }

    [Fact]
    public void Utf8ResponseAndRequestBudgetsBoundLargeAndRepeatedLookups()
    {
        var tools = new GameDataToolSession(new(Enumerable.Range(0, 80).Select(i => Record(i.ToString("D3"), new string('魚', 1100))), Client, Now));
        var result = tools.Invoke("game_data_query", new() { ["dataset"] = "pois", ["limit"] = 50 });
        var page = Read(result);
        Assert.InRange(page["records"]!.AsArray().Count, 1, 49);
        Assert.True(Encoding.UTF8.GetByteCount(result["contentItems"]![0]!["text"]!.GetValue<string>()) <= GameDataToolSession.MaximumResultBytes);
        Assert.NotNull(page["nextOffset"]);
        for (var i = 0; i < GameDataToolSession.MaximumCalls; i++)
            result = tools.Invoke("game_data_query", new() { ["dataset"] = "pois", ["limit"] = 50 });
        Assert.False(result["success"]!.GetValue<bool>());
        var huge = new GameDataToolSession(new([Record("huge", new string('a', 60_000))], Client, Now));
        Assert.False(huge.Invoke("game_data_query", new() { ["dataset"] = "pois" })["success"]!.GetValue<bool>());
    }

    [Fact]
    public void CharacterQueriesRetainStaleEvidenceAndExcludeOtherCharactersExpiredResearchAndPlayerCoordinates()
    {
        var update = ContextTests.Update();
        update.Sections["bank"] = new("stale", 250, JsonNode.Parse("""
            {"items":[{"id":42,"name":"Retained bank item","quantity":2,"x":0.123456789}],"position":{"x":0.987654321}}
            """)!.AsObject());
        var pin = new MapPoi("owned", 321, "Owned location", "Landmark", .22, .44, "Observed web research", "https://example.com/owned");
        var state = ContextMerger.Apply(null, update) with { Research = [
            new(Client, Now - 10, Now + 100, pin, OwnerCharacterId: update.CharacterId),
            new(Client, Now - 10, Now + 100, pin with { Name = "Other character secret" }, OwnerCharacterId: "another"),
            new(Client, Now - 100, Now - 1, pin with { Name = "Expired secret" }, OwnerCharacterId: update.CharacterId)],
            Telemetry = new("available", Now, new() { ["x"] = .999888777, ["y"] = .888777666, ["mapId"] = 321 }) };
        var original = JsonSerializer.Serialize(state, Protocol.Json);
        var tools = new GameDataToolSession(new(GameDataSnapshot.CharacterRecords(state, Now), Client, Now));
        var bank = Query(tools, "observations", "Retained bank item")["records"]![0]!;
        Assert.Equal("stale", bank["data"]!["status"]!.GetValue<string>());
        Assert.Equal(250, bank["provenance"]!["observedAt"]!.GetValue<long>());
        var text = Query(tools, "observations").ToJsonString();
        foreach (var coordinate in new[] { "0.123456789", "0.987654321", "0.999888777", "0.888777666" }) Assert.DoesNotContain(coordinate, text);
        var research = Query(tools, "research");
        Assert.Single(research["records"]!.AsArray()); Assert.Contains("Owned location", research.ToJsonString());
        Assert.DoesNotContain("Other character secret", research.ToJsonString()); Assert.DoesNotContain("Expired secret", research.ToJsonString());
        Assert.Equal(original, JsonSerializer.Serialize(state, Protocol.Json));
    }

    [Fact]
    public void QuestingRangesMatchMapTooltipsAndFilterBothEndpointsInclusively()
    {
        using var assets = PublicReferenceAssets.Isolate();
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var records = GameDataReferenceCatalog.Capture(state, Path.GetTempPath())
            .Where(record => record.Dataset == "zoneLevels").ToList();
        Assert.Equal(42, records.Count);
        var tools = new GameDataToolSession(new(records, Client, Now));
        foreach (var level in new[] { 47, 48, 55, 56 })
        {
            var matches = Query(tools, "zoneLevels", level.ToString())["records"]!.AsArray();
            Assert.Equal(level is 48 or 55, matches.Any(row => row!["mapId"]!.GetValue<int>() == 1449));
        }
        var result = Read(tools.Invoke("game_data_query", new() { ["dataset"] = "zoneLevels", ["mapId"] = 1449 }));
        var row = Assert.Single(result["records"]!.AsArray())!;
        Assert.Equal(ZoneLevelRange.For(1449), row["data"]!.Deserialize<ZoneLevelRange>(Protocol.Json));
        Assert.True(row["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
    }

    [Fact]
    public void BundledAtlasPoisFlightsTransportAndTerrainAreQueryableWithOriginalBossBuilds()
    {
        using var assets = PublicReferenceAssets.Isolate(); using var navigation = PublicNavigationData.Use(null);
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var records = GameDataReferences.Capture(state).Concat(GameDataReferenceCatalog.Capture(state, Path.GetTempPath())).ToList();
        var tools = new GameDataToolSession(new(records, Client, Now));
        foreach (var dataset in new[] { "maps", "pois", "instances", "bosses", "flights", "transport", "terrain", "mapHierarchy", "resources", "sources", "assets" })
            Assert.True(Query(new GameDataToolSession(new(records, Client, Now)), dataset)["total"]!.GetValue<int>() > 0, dataset);
        var floor = InstanceMapCatalog.Maps.First(map => map.Instance?.SourceBuild is not null && map.Points.Count > 0);
        var bosses = Query(tools, "bosses", floor.Points[0].Name, instance: floor.Instance!.Slug);
        Assert.Contains(bosses["records"]!.AsArray(), row => row!["name"]!.GetValue<string>() == floor.Points[0].Name);
        var boss = bosses["records"]!.AsArray().First(row => row!["name"]!.GetValue<string>() == floor.Points[0].Name)!;
        Assert.Equal("Forever/1.60.1/70938", boss["provenance"]!["sourceClientKey"]!.GetValue<string>());
        Assert.True(boss["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.True(boss["mapId"]!.GetValue<int>() >= 1_000_000_000);
        Assert.Contains("floor-relative", Query(tools, "maps", instance: floor.Instance.Slug).ToJsonString());
        Assert.Contains(records, record => record.Dataset == "bosses" && record.Category == "Boss" && JsonSerializer.Serialize(record.Data, Protocol.Json).Contains("\"positionAvailable\":false"));
        var unplaced = records.First(record => record.Dataset == "bosses" && JsonSerializer.Serialize(record.Data, Protocol.Json).Contains("\"positionAvailable\":false"));
        Assert.Null(unplaced.MapId); Assert.Contains("\"floor\":null", JsonSerializer.Serialize(unplaced.Data, Protocol.Json));
        var sourceRecord = records.First(record => record.Dataset == "sources" && record.Id.StartsWith("InstanceAtlas:bundled:", StringComparison.Ordinal));
        Assert.Equal(64, JsonSerializer.SerializeToNode(sourceRecord.Data, Protocol.Json)!["sha256"]!.GetValue<string>().Length);
    }

    private sealed class FishingSource : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Assert.Equal(FishingReferences.SourceUrl, request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { RequestMessage = request,
                Content = new StringContent("""
                {"updated":"2026-12-03","total":2,"zones":[{"zone":"Unmapped distant zone","total":2,"spots":[{"spot":"Named distant lake","total":2,"fish":[{"id":42,"name":"Sample fish","count":2}]}]}]}
                """) });
        }
    }

    [Fact]
    public async Task FishingQueriesIncludeUnmappedOffPlanSpotsWithoutFetchingOrInventingCoordinates()
    {
        using var assets = PublicReferenceAssets.Isolate(); using var navigation = PublicNavigationData.Use(null);
        var directory = Path.Combine(Path.GetTempPath(), "game-data-" + Guid.NewGuid().ToString("N"));
        try
        {
            var state = ContextMerger.Apply(null, ContextTests.Update());
            var source = new FishingSource(); using var http = new HttpClient(source);
            await new ReferenceAssetUpdater(http).Fetch(directory, state, PublicResourceComponent.FishingCatalogue, null, default);
            var set = PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)!;
            var tools = new GameDataToolSession(new(GameDataReferences.Capture(state), Client, Now));
            var fish = Query(tools, "fishing", "Sample fish")["records"]![0]!;
            Assert.Equal("Named distant lake", fish["data"]!["name"]!.GetValue<string>());
            Assert.Null(fish["mapId"]); Assert.Null(fish["data"]!["x"]); Assert.Null(fish["provenance"]!["sourceClientKey"]);
            Assert.Equal(set.Manifest.RetrievedAt, fish["provenance"]!["retrievedAt"]!.GetValue<long>());
            Assert.Equal(set.Manifest.Sources.Single().Sha256, fish["provenance"]!["sources"]![0]!["sha256"]!.GetValue<string>());
            Assert.Contains("not probabilities", fish.ToJsonString()); Assert.Equal(1, source.Calls);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static JsonObject Call(string thread, string turn, string tool = "game_data_query", string id = "one") => new()
    {
        ["id"] = id, ["method"] = "item/tool/call", ["params"] = new JsonObject
        { ["threadId"] = thread, ["turnId"] = turn, ["callId"] = "call-" + id, ["tool"] = tool,
            ["arguments"] = new JsonObject { ["dataset"] = "pois" } }
    };

    [Fact]
    public async Task RouterSeparatesConcurrentTurnsRejectsOtherCapabilitiesAndCleansUpScopes()
    {
        var router = new CodexToolRouter();
        using var a = router.Register("thread-a", new(new([Record("A")], Client, Now)), default);
        using var b = router.Register("thread-b", new(new([Record("B")], Client, Now)), default);
        // Simulate a tool arriving before the turn/start response, while the other turn remains usable.
        var early = router.RespondAsync(Call("thread-a", "turn-a"));
        Assert.False(early.IsCompleted); b.BindTurn("turn-b");
        var replyB = await router.RespondAsync(Call("thread-b", "turn-b"));
        Assert.Contains("Named B", Read(replyB["result"]!.AsObject()).ToJsonString());
        a.BindTurn("turn-a");
        var replyA = await early.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("one", replyA["id"]!.GetValue<string>());
        Assert.Contains("Named A", Read(replyA["result"]!.AsObject()).ToJsonString());
        Assert.False((await router.RespondAsync(Call("thread-a", "turn-b")))["result"]!["success"]!.GetValue<bool>());
        Assert.False((await router.RespondAsync(Call("thread-x", "turn-a")))["result"]!["success"]!.GetValue<bool>());
        Assert.False((await router.RespondAsync(Call("thread-a", "turn-a", "shell")))["result"]!["success"]!.GetValue<bool>());
        var approval = Call("thread-a", "turn-a"); approval["method"] = "item/commandExecution/requestApproval";
        Assert.Equal(-32601, (await router.RespondAsync(approval))["error"]!["code"]!.GetValue<int>());
        a.Dispose();
        Assert.False((await router.RespondAsync(Call("thread-a", "turn-a")))["result"]!["success"]!.GetValue<bool>());
        using var cancelled = new CancellationTokenSource();
        using var c = router.Register("thread-c", new(new([Record("C")], Client, Now)), cancelled.Token);
        var waiting = router.RespondAsync(Call("thread-c", "turn-c")); cancelled.Cancel();
        Assert.False((await waiting.WaitAsync(TimeSpan.FromSeconds(2)))["result"]!["success"]!.GetValue<bool>());
    }

    private sealed class ToolRpc : ICodexRpc
    {
        internal readonly ChatGptAdvisorTests.FakeRpc Inner = new();
        internal readonly CodexToolRouter Router = new();
        internal JsonNode? Result;
        private string thread = "", turn = "";
        public async Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            var result = await Inner.RequestAsync(method, parameters, token);
            if (method == "thread/start") thread = result["thread"]!["id"]!.GetValue<string>();
            if (method == "turn/start") turn = result["turn"]!["id"]!.GetValue<string>();
            return result;
        }
        public CodexToolScope RegisterTools(string threadId, GameDataToolSession tools, CancellationToken token) => Router.Register(threadId, tools, token);
        public async IAsyncEnumerable<JsonObject> Notifications([EnumeratorCancellation] CancellationToken token)
        {
            Result = Read((await Router.RespondAsync(Call(thread, turn)))["result"]!.AsObject());
            await foreach (var notification in Inner.Notifications(token)) yield return notification;
        }
    }

    [Fact]
    public async Task AdvisorExecutesLookupsOnSnapshotAndDeltaWhileKeepingLargeCataloguesOutOfPromptsAndResearchUnchanged()
    {
        var rpc = new ToolRpc(); var trace = new List<LlmCommunication>();
        var records = new List<GameDataRecord> { Record("first") };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", [new(321, "Map name should be queried", Edition: "Forever")],
            reportCommunication: trace.Add, referenceData: _ => records);
        var update = ContextTests.Update(); var state = ContextMerger.Apply(null, update) with
        { ItemReferences = Enumerable.Range(1, 256).Select(id => new ItemReference(Client, id,
            "Cached reference " + id + " " + new string('x', 100), "https://example.com/item/" + id, Now - 10, Now + 100)).ToList() };
        var answer = await advisor.RecommendAsync(state, update, default);
        Assert.False(answer.WebResearchPerformed); Assert.Null(answer.MapPins);
        Assert.Contains("Named first", rpc.Result!.ToJsonString());
        records.Clear(); records.Add(Record("second"));
        var delta = ContextTests.Update("delta", 1, 2, "new") with { Sections = [] };
        state = ContextMerger.Apply(state with { ProviderResponseId = answer.ProviderResponseId, RequestsSinceRefresh = 1 }, delta);
        await advisor.RecommendAsync(state, delta, default);
        Assert.Contains("Named second", rpc.Result!.ToJsonString()); Assert.DoesNotContain("Named first", rpc.Result.ToJsonString());
        foreach (var input in rpc.Inner.Calls.Where(call => call.Method == "turn/start").Select(call => JsonNode.Parse(call.Parameters["input"]![0]!["text"]!.GetValue<string>())!))
        {
            Assert.NotNull(input["gameData"]!["datasets"]);
            foreach (var field in new[] { "cachedResearch", "cachedItems", "cachedNavigation", "flightReferences", "publicFishingSamples" }) Assert.Null(input[field]);
            Assert.DoesNotContain("Named first", input.ToJsonString()); Assert.DoesNotContain("Named second", input.ToJsonString());
            Assert.DoesNotContain("Cached reference", input.ToJsonString());
            Assert.True(Encoding.UTF8.GetByteCount(input.ToJsonString()) < JsonSerializer.SerializeToUtf8Bytes(state.ItemReferences, Protocol.Json).Length);
        }
        var start = rpc.Inner.Calls.Single(call => call.Method == "thread/start").Parameters;
        Assert.Equal(new[] { "game_data_catalog", "game_data_query", "strategy_read", "strategy_propose_objective", "strategy_propose_preferences", "strategy_propose_development", "check_search_sources" }, start["dynamicTools"]!.AsArray().Select(tool => tool!["name"]!.GetValue<string>()));
        Assert.All(start["dynamicTools"]!.AsArray(), tool => Assert.Equal("function", tool!["type"]!.GetValue<string>()));
        Assert.DoesNotContain("Map name should be queried", start["baseInstructions"]!.GetValue<string>());
        Assert.Contains(trace, entry => entry.Stage == "Local data lookup");
        Assert.False((await rpc.Router.RespondAsync(Call("thread-1", "turn-2")))["result"]!["success"]!.GetValue<bool>());
    }
}
