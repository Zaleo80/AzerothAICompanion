using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class NavigationMapImageTests
{
    [Fact]
    public async Task OutOfAreaMapImagesAndMapMetadataAreRemovedTogetherBeforeTransmission()
    {
        var state=State();var local=Reference(state);var remote=local with {MapId=1411,Name="Unrelated other island"};
        var rpc=new ChatGptAdvisorTests.FakeRpc();
        var maps=new List<AdvisorMap>{new(local.MapId,local.Name),new(remote.MapId,remote.Name)};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",maps);
        await advisor.RecommendAsync(state,ContextTests.Update() with {Question=NavigationRequests.Question,NavigationMapImages=[local,remote]},default);
        var body=rpc.Calls.Last(call=>call.Method=="turn/start").Parameters;
        var content=body["input"]!.AsArray();
        Assert.Equal(2,content.Count); // One request text plus the selected public map image.
        var input=JsonNode.Parse(content[0]!["text"]!.GetValue<string>())!;
        var metadata=Assert.Single(input["navigationReferenceMaps"]!.AsArray());
        Assert.Equal(local.MapId,metadata!["mapId"]!.GetValue<int>());Assert.Equal(1,metadata["imageIndex"]!.GetValue<int>());
        var instructions=rpc.Calls.Single(call=>call.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
        Assert.DoesNotContain(remote.Name,instructions);Assert.DoesNotContain(remote.Name,input.ToJsonString());
    }

    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    {
        Advice = new(NextSteps: "1. Visit the onward town."),
        Telemetry = new("available", Now, new() { ["mapId"] = 1455, ["x"] = .987654, ["y"] = .876543 })
    };
    private static NavigationMapImage Reference(CharacterState state) => new(1455, "Public map", "https://example.com/map.png",
        "https://example.com/map", new string('A', 64), SqliteKnowledgeStore.ClientKey(state)!, Now - 100, Now + 1000, ChatImageTests.Fixture());

    [Fact]
    public async Task SubscriptionReceivesPublicMapPixelsAndMetadataWithoutLoggingImagesOrPrivatePosition()
    {
        var state = State(); var map = Reference(state);
        var update = ContextTests.Update() with { Question = NavigationRequests.Question + NavigationRequests.RepairSuffix, NavigationMapImages = [map] };
        var traffic = new List<LlmCommunication>(); var rpc = new ChatGptAdvisorTests.FakeRpc();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: traffic.Add);
        var answer = await advisor.RecommendAsync(state, update, default);
        Assert.False(answer.WebResearchPerformed); Assert.Null(answer.NavigationNetwork);
        var body = rpc.Calls.Last(call => call.Method == "turn/start").Parameters;
        Assert.Equal(map.Image.DataUrl, body["input"]![1]!["url"]!.GetValue<string>());
        var text = body["input"]![0]!["text"]!.GetValue<string>();
        var capturedInput = JsonNode.Parse(text)!;
        Assert.True(capturedInput["navigationRepair"]!.GetValue<bool>());
        if (EngineFixture.Official)
        {
            var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("single bounded repair", instructions);
        }
        var metadata = capturedInput["navigationReferenceMaps"]![0]!;
        Assert.Equal(map.MapId, metadata["mapId"]!.GetValue<int>()); Assert.Equal(map.SourceUrl, metadata["sourceUrl"]!.GetValue<string>());
        Assert.Equal(map.ResearchedAt, metadata["researchedAt"]!.GetValue<long>());
        Assert.DoesNotContain("0.987654", text); Assert.DoesNotContain("0.876543", text);
        Assert.DoesNotContain(map.Image.PngBase64, JsonSerializer.Serialize(update, Protocol.Json));
        Assert.DoesNotContain(traffic, entry => entry.Detail.Contains(map.Image.PngBase64));
        Assert.Contains(traffic, entry => entry.Detail.Contains("Image data not retained"));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("wrong-client")]
    [InlineData("chat")]
    [InlineData("assessment")]
    [InlineData("pasted-background")]
    [InlineData("too-many")]
    public async Task InvalidReferenceChannelsAreRejectedBeforeAnyProviderCall(string condition)
    {
        var state = State(); var map = Reference(state);
        var update = ContextTests.Update() with { Question = NavigationRequests.Question, NavigationMapImages = [map] };
        if (condition == "expired") update = update with { NavigationMapImages = [map with { ExpiresAt = Now }] };
        if (condition == "wrong-client") update = update with { NavigationMapImages = [map with { ClientKey = "other" }] };
        if (condition == "chat") update = update with { Purpose = RequestPurpose.Chat };
        if (condition == "assessment") update = update with { Question = "Update advice" };
        if (condition == "pasted-background") update = update with { ChatImages = [map.Image] };
        if (condition == "too-many") update = update with { NavigationMapImages = Enumerable.Repeat(map, 7).ToArray() };
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        await Assert.ThrowsAsync<ProtocolException>(() => new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default));
        Assert.Empty(rpc.Calls);
    }

    [Fact]
    public async Task DepartureMapWithoutCachedRoadsStillReachesTheProviderAsVerifiedPublicPixels()
    {
        var now=ResearchFixture.NavigationAt;
        var state = State() with { Telemetry = new("available", now, new() { ["mapId"] = 1431, ["x"] = .739389, ["y"] = .446821 }),
            Advice = new(NextSteps: "1. Visit the onward town."),
            AdviceMapPins = [new("onward", 1433, "the onward town", "Landmark", .4, .5, "Fixture", "https://example.com/map", NextStep: true)] };
        Assert.DoesNotContain(NavigationReferences.For(state, now)!.Nodes, node => node.MapId == 1431);
        var maps = BundledNavigationMaps.For(state, now);
        Assert.Equal(1431, maps[0].MapId);
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        await new ChatGptAdvisor(rpc, "fixture", "fixture",clock:new ResearchFixture.Clock(now)).RecommendAsync(state, ContextTests.Update() with
            { Question = NavigationRequests.Question, NavigationMapImages = maps }, default);
        var input = rpc.Calls.Last(call => call.Method == "turn/start").Parameters["input"]!.AsArray();
        Assert.Equal(maps[0].Image.DataUrl, input[1]!["url"]!.GetValue<string>());
        var context = input[0]!["text"]!.GetValue<string>();
        Assert.DoesNotContain("0.739389", context); Assert.DoesNotContain("0.446821", context);
        Assert.Equal(1431, JsonNode.Parse(context)!["navigationReferenceMaps"]![0]!["mapId"]!.GetValue<int>());
    }

    [Fact]
    public void BundledMapsUseOnlyVersionMatchedVerifiedPublicAssetsAndKeepTheirOriginalExpiry()
    {
        var now=ResearchFixture.NavigationAt;
        var state = State() with { Advice = new(NextSteps: "1. Visit the onward town."),
            AdviceMapPins = [new("onward", 1426, "the onward town", "Landmark", .4, .5, "Fixture", "https://example.com/map", NextStep: true)] };
        var maps = BundledNavigationMaps.For(state, now); Assert.NotEmpty(maps);
        Assert.Contains(maps, map => map.MapId == 1455); Assert.Contains(maps, map => map.MapId == 1426);
        var reference = NavigationReferences.For(state, now)!;
        Assert.All(maps, map =>
        {
            Assert.Equal(reference.ResearchedAt, map.ResearchedAt); Assert.Equal(reference.ExpiresAt, map.ExpiresAt);
            Assert.Equal(MapCatalog.Maps.Single(asset => asset.Id == map.MapId).ArtSha256, map.ArtSha256);
        });
        Assert.Equal(maps, NavigationMapImages.Capture(state, ContextTests.Update() with
            { Question = NavigationRequests.Question, NavigationMapImages = maps }, now));
        var changed = state with { Sections = new(state.Sections) { ["client"] = new("available", now,
            new() { ["flavor"] = "Forever", ["version"] = "other", ["build"] = "other" }) } };
        Assert.Empty(BundledNavigationMaps.For(changed, now));
        var map = maps[0]; var node = new NavigationNode("stop", "Stop", map.MapId, .3, .4, map.SourceUrl);
        var graph = new NavigationNetwork(reference.ClientKey, now, now + 7 * 86400, [node], [], [new(1, node.Id)], [new("Map", map.SourceUrl)]);
        var constrained = NavigationMapImages.PreserveExpiry(graph, maps)!;
        Assert.Equal(reference.ResearchedAt, constrained.ResearchedAt); Assert.Equal(reference.ExpiresAt, constrained.ExpiresAt);
        Assert.Equal(now, constrained.UpdatedAt);
    }

}
