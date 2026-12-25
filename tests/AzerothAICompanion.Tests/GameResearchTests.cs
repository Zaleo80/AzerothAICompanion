using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameResearchTests
{
    private static ContextUpdate Snapshot(CharacterState state) =>
        new(1, "snapshot", state.CharacterId, state.SessionId, "first", 0, 1, 100, state.Sections, []);

    private static JsonNode[] Inputs(ChatGptAdvisorTests.FakeRpc rpc) => rpc.Calls
        .Where(call => call.Method == "turn/start")
        .Select(call => JsonNode.Parse(call.Parameters["input"]![0]!["text"]!.GetValue<string>())!).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdviceAndDeltaRetainGamePlayerAndQuestEvidence(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            PlayerNotes = [new("story", 100, "Follow the story at my own pace.")],
            Preferences = new() { Playstyle = new(Goals:"Explore each zone") { SavedAt=95 } }
        };
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        var advisor = new ChatGptAdvisor(rpc,"fixture","fixture");
        var first = await advisor.RecommendAsync(state,Snapshot(state),default);
        var delta = Snapshot(state) with { Type="delta", BaseVersion=1, SnapshotVersion=2, BatchId="second", Sections=[] };
        state = ContextMerger.Apply(state with { Version=1, ProviderResponseId=first.ProviderResponseId, RequestsSinceRefresh=1 },delta);
        var second = await advisor.RecommendAsync(state,delta,default);
        Assert.False(second.ContextRebuilt);
        var inputs = Inputs(rpc);
        Assert.Equal(2,inputs.Length);
        foreach (var input in inputs)
        {
            var game = input["gameContext"]!;
            Assert.Equal(retail ? "Retail" : "Forever",game["edition"]!.ToString());
            Assert.Equal(retail ? "12.1.7" : "1.60.1",game["version"]!.ToString());
            Assert.Equal(retail ? "71586" : "71542",game["build"]!.ToString());
            Assert.Equal(retail ? 120107 : 16001,game["interface"]!.GetValue<int>());
            Assert.Equal(SqliteKnowledgeStore.ClientKey(state),game["observedClientKey"]!.ToString());
            Assert.Equal(GameProduct.Wowhead(retail),game["wowhead"]!.ToString());
            Assert.Contains("my own pace",input["playerSuppliedNotes"]!.ToJsonString());
            Assert.Equal(7,input["questPlanning"]!["quests"]![0]!["id"]!.GetValue<int>());
            Assert.Contains("Explore each zone",input["strategicIntent"]!["intentions"]!.ToJsonString());
        }
    }

    [Theory]
    [InlineData(true, "https://www.wowhead.com/forever/quest=7")]
    [InlineData(false, "https://www.wowhead.com/de/quest=7")]
    [InlineData(true, "https://www.wowhead.com/classic/item=7")]
    [InlineData(false, "https://www.wowhead.com/ptr/quest=7")]
    public async Task WrongEditionCitationCannotBecomeAdviceOrCachedResearch(bool retail, string url)
    {
        var state = RetailTests.State(retail);
        var key = SqliteKnowledgeStore.ClientKey(state)!;
        var finding = new WorldFinding("quest:7","requires","item:123","",url,key,false);
        Assert.False(finding.Valid(key));
        Assert.True((finding with { SourceUrl=GameProduct.Wowhead(retail)+"quest=7" }).Valid(key));
        var rpc = new ChatGptAdvisorTests.FakeRpc
        {
            WebSearch=true, SearchResultUrl=url,
            Response=new ChatGptAdvisorTests.FakeRpc { WebSearch = true }.Response.Replace("https://example.com",url)
        };
        var error = await Assert.ThrowsAsync<RecommendationRejectedException>(() =>
            new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,Snapshot(state),default));
        Assert.Contains("different game edition",error.Message);
        Assert.Single(Inputs(rpc));
    }

    [Fact]
    public async Task GeneralChatHasNoAssumedGameAndMismatchedCharactersCannotStartATurn()
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        var advisor = new ChatGptAdvisor(rpc,"fixture","fixture");
        var bad = RetailTests.State() with { Sections=RetailTests.State(false).Sections };
        await Assert.ThrowsAsync<ProtocolException>(() => advisor.RecommendAsync(bad,Snapshot(bad),default));
        Assert.Empty(rpc.Calls);
        var general = new CharacterState { CharacterId=ObservationEngine.GeneralChat, SessionId="desktop" };
        await advisor.RecommendAsync(general,Snapshot(general) with { Purpose=RequestPurpose.Chat, Question="Hello" },default);
        var context = Assert.Single(Inputs(rpc))["gameContext"]!.AsObject();
        Assert.Equal("Unknown",context["edition"]!.ToString());
        Assert.Single(context);
    }
}
