using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AdviceQueueStatusTests
{
    [Fact]
    public void RejectedNavigationStaysQuietUnlessRecoveryIsNeeded()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{UncertainWorkKind=AdviceWorkKind.Navigation};
        state=state with{FailedAdviceBatchFingerprint=PriorityScheduling.BatchFingerprint(state)};
        var navigation=new NavigationPresentation(NavigationRoute.Empty(""),[],"",[]);
        var status=GuidanceStatus.For(state,navigation,1000);
        Assert.Empty(status);
        Assert.Contains("Recovery", GuidanceStatus.For(state with { UncertainBatchId = "interrupted" },navigation,1000));
        Assert.Null(state.ChatUncertainBatchId);Assert.Null(state.UncertainBatchId);
    }
    [Theory]
    [InlineData("blocked","")]
    [InlineData("backoff","")]
    [InlineData("quiet","")]
    [InlineData("pacing","")]
    [InlineData("ready","")]
    [InlineData("stale","fresh character data")]
    [InlineData("manual","manual update")]
    public void RoutineWaitsStayQuietAndStaleContextNamesTheBlocker(string gate,string expected)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{PendingEvents=[new("fixture",new(1,"level_changed","25",900),900)]};
        state=state with{BlockedAtExport=gate=="blocked",RetryAfter=gate=="backoff"?1020:0,LastAutomaticAttemptAt=gate=="pacing"?999:0,
            Preferences=state.Preferences with{GoalPreferences=state.Preferences.GoalPreferences with{Companion=gate=="manual"?CompanionMode.OnDemand:CompanionMode.Proactive,CompanionOverride=true}}};
        if(gate=="quiet")state=state with{PendingEvents=[..state.PendingEvents,new("fixture",new(2,"quest_turned_in","42",999),999)]};
        state=state with { ExportedAt=gate=="stale"?699:1000 };
        var navigation=new NavigationPresentation(NavigationRoute.Empty(""),[],"",[]);
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var status=GuidanceStatus.For(state,navigation,1000,automaticRecovery:true);
        if(expected=="")Assert.Empty(status);else Assert.Contains(expected,status);
        Assert.DoesNotContain("Updating",status);
        Assert.Equal("Updating advice",GuidanceStatus.For(state,navigation,1000,AdviceWorkKind.Advice,true));
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }
}
