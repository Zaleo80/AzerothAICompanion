using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CharacterLlmInterruptTests
{
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        internal CharacterState State=state;
        public Task<CharacterState?> LoadAsync(string id,CancellationToken token)=>Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next,CancellationToken token){State=next;return Task.CompletedTask;}
    }
    private sealed class Rpc : ICodexRpc
    {
        internal readonly ChatGptAdvisorTests.FakeRpc Inner = new();
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<JsonNode> Interrupts = [];
        internal bool FailInterrupt;
        internal List<JsonObject> Progress=[];
        public async Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            if (method == "turn/interrupt")
            {
                Assert.False(token.IsCancellationRequested);
                Interrupts.Add(JsonSerializer.SerializeToNode(parameters, Protocol.Json)!);
                if (FailInterrupt) throw new IOException("Fixture interrupt failure");
                return new();
            }
            var result = await Inner.RequestAsync(method, parameters, token);
            if (method == "turn/start") Started.TrySetResult();
            return result;
        }
        public async IAsyncEnumerable<JsonObject> Notifications([EnumeratorCancellation] CancellationToken token)
        {
            foreach (var notice in Progress) yield return notice;
            await Task.Delay(Timeout.Infinite, token);
            yield break;
        }
    }

    [Theory]
    [InlineData("chat", false)]
    [InlineData("assessment", false)]
    [InlineData("navigation", false)]
    [InlineData("chat", true)]
    public async Task CanceledSubscriptionTurnGetsOneBoundedInterruptForItsOwnThreadAndKeepsCancellation(string mode, bool failInterrupt)
    {
        var rpc = new Rpc { FailInterrupt = failInterrupt }; var traffic = new List<LlmCommunication>();
        var update = ContextTests.Update() with
        {
            Purpose = mode == "chat" ? RequestPurpose.Chat : RequestPurpose.Assessment,
            Question = mode == "navigation" ? NavigationRequests.Question : "Fixture question"
        };
        var state = ContextMerger.Apply(null, update); var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: traffic.Add);
        using var lifetime = new CancellationTokenSource();
        var request = advisor.RecommendAsync(state, update, lifetime.Token);
        await rpc.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await lifetime.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TimeSpan.FromSeconds(5)));
        var interrupt = Assert.Single(rpc.Interrupts);
        Assert.Equal("thread-1", interrupt["threadId"]!.GetValue<string>());
        Assert.Equal("turn-1", interrupt["turnId"]!.GetValue<string>());
        Assert.Single(rpc.Inner.Calls, call => call.Method == "turn/start");
        Assert.Contains(traffic, entry => entry.Stage == (failInterrupt ? "Interrupt failed" : "Interrupted"));
        Assert.Empty(state.Conversation); Assert.Empty(state.Receipts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelledMapSearchKeepsRecoveryOnlyForUnconfirmedInterrupt(bool fail)
    {
        var rpc = new Rpc { FailInterrupt = fail };
        var store = new Store(ContextMerger.Apply(null, ContextTests.Update()));
        var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture"), TimeProvider.System);
        using var lifetime = new CancellationTokenSource();
        var request = engine.AskAsync(store.State.CharacterId, "Fixture place", null, false, lifetime.Token, chat: true, mapSearch: true);
        await rpc.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await lifetime.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(rpc.Interrupts);
        Assert.Equal(fail, store.State.ChatUncertainBatchId != null);
        Assert.Empty(store.State.Conversation);
    }

    [Fact]
    public async Task DisabledCharacterCannotReachSubscriptionRpcEvenWithoutTheScheduler()
    {
        var rpc = new Rpc(); var update = ContextTests.Update();
        var state = ContextMerger.Apply(null, update) with { Preferences = new() { LlmRequestsEnabled = false } };
        await Assert.ThrowsAsync<ProviderRejectedException>(() => new ChatGptAdvisor(rpc, "fixture", "fixture")
            .RecommendAsync(state, update, default));
        Assert.Empty(rpc.Inner.Calls); Assert.Empty(rpc.Interrupts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CorrectionTimeoutRequiresAcknowledgedInterruptForFallback(bool acknowledged)
    {
        var rpc = new Rpc { FailInterrupt = !acknowledged };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture")
            { NotificationIdleTimeout = TimeSpan.FromMilliseconds(250) };
        var update = ContextTests.Update() with { RevisionRequest = new(["Check preparation"], []) };
        var error = await Record.ExceptionAsync(() => advisor.RecommendAsync(ContextMerger.Apply(null, update), update, default));
        if (acknowledged) Assert.IsType<InterruptedCorrectionTimeoutException>(error);
        else Assert.IsType<TimeoutException>(error);
        Assert.Single(rpc.Interrupts);
        Assert.Single(rpc.Inner.Calls, c => c.Method == "turn/start");
    }

    [Fact]
    public async Task StalledResearchReportsOnlyKnownWorkAndInterruptsOnce()
    {
        var rpc=new Rpc();
        foreach (var input in new[]{101551,115024,123684})
        {
            if (rpc.Progress.Count>0)
                rpc.Progress.Add(JsonSerializer.SerializeToNode(new {method="item/completed",
                    @params=new {threadId="thread-1",turnId="turn-1",item=new {type="webSearch"}}})!.AsObject());
            rpc.Progress.Add(JsonSerializer.SerializeToNode(new {method="thread/tokenUsage/updated",
                @params=new {threadId="thread-1",turnId="turn-1",tokenUsage=new {modelContextWindow=475000,
                    last=new TokenUsage(input,0,input),total=new TokenUsage(340259,338,340597,290934)}}},Protocol.Json)!.AsObject());
        }
        var events=new List<LlmCommunication>();
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",reportCommunication:events.Add)
            { NotificationIdleTimeout = TimeSpan.FromMilliseconds(300), ResearchIdleTimeout = TimeSpan.FromMilliseconds(750) };
        var update=ContextTests.Update();
        await Assert.ThrowsAsync<TimeoutException>(()=>advisor.RecommendAsync(ContextMerger.Apply(null,update),update,default));
        var timeout=JsonNode.Parse(Assert.Single(events,e=>e.Stage=="Timeout").Detail)!;
        Assert.Equal(2,timeout["searches"]!.GetValue<int>());
        Assert.Equal(.75,timeout["idleSeconds"]!.GetValue<double>(),3);
        Assert.Equal(340597,timeout["requestUsage"]!["totalTokens"]!.GetValue<int>());
        Assert.False(timeout["responseReceived"]!.GetValue<bool>());
        Assert.Single(rpc.Interrupts);
        Assert.Single(rpc.Inner.Calls,c=>c.Method=="turn/start");
    }

    [Fact]
    public async Task SilentChatIsInterruptedOnceAndRetainsUncertaintyAndPriorGuidanceWithoutRetrying()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Keep the accepted journey.")};
        var store=new Store(state);var rpc=new Rpc();var traffic=new List<LlmCommunication>();
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",reportCommunication:traffic.Add)
            {NotificationIdleTimeout=TimeSpan.FromMilliseconds(250)};
        var engine=new ObservationEngine(store,advisor,new ResearchFixture.Clock(1001));
        var error=await Assert.ThrowsAsync<TimeoutException>(()=>engine.AskAsync(state.CharacterId,"Fixture question",null,false,default,chat:true));
        Assert.Contains("stopped reporting progress",error.Message);Assert.Contains("Recovery",error.Message);
        Assert.Single(rpc.Interrupts);Assert.Single(rpc.Inner.Calls,call=>call.Method=="turn/start");
        Assert.Contains(traffic,entry=>entry.Stage=="Timeout");
        Assert.NotNull(store.State.ChatUncertainBatchId);Assert.Null(store.State.UncertainBatchId);
        Assert.Equal(state.Advice,store.State.Advice);Assert.Empty(store.State.AutomaticAttempts);Assert.Empty(store.State.Conversation);
    }
}
