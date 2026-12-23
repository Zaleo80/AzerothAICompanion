using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class BriefingPresentationTests
{
    private static Dictionary<string, ObservedSection> Snapshot(bool done) => new()
    {
        ["quests"] = new("available", 1000, JsonNode.Parse(done ? """{"active":[]}"""
            : """{"active":[{"id":297,"title":"Gathering Idols","complete":false}]}""")!.AsObject()),
        ["completedQuests"] = new("available", 1000, JsonNode.Parse(done
            ? """{"historicalCompletedIds":[297]}""" : """{"historicalCompletedIds":[]}""")!.AsObject()),
        ["equipment"] = new("available", 1000, JsonNode.Parse(done
            ? """{"slots":[{"slot":6,"itemId":6548,"name":"Soldier's Girdle of the Gorilla"}]}"""
            : """{"slots":[{"slot":6,"itemId":2172,"name":"Rustic Belt"}]}""")!.AsObject())
    };
    private static AdviceSections OldAdvice => new("Collect three more idols, then return to Magmar.",
        "Train at the next town stop.", "Equip Soldier's Girdle from your bags.", "1. Equip the girdle.\n2. Collect three more idols.");

    [Fact]
    public void NewQuestAndEquipmentObservationsKeepPreviousAdviceUntilReplacementIsComplete()
    {
        var advice = OldAdvice;
        var state = new CharacterState { Advice = advice, AssessedSections = Snapshot(false), Sections = Snapshot(true) };
        var result = BriefingPresentation.From(advice, state);
        Assert.True(result.AwaitingAssessment);
        Assert.Equal(advice, result.Advice);
        Assert.Contains("previous advice", result.Update);
        Assert.Equal(advice, state.Advice); Assert.Contains("Equip", state.Advice.Gear);
    }

    [Fact]
    public void LatestGameplayAcknowledgementStaysInBriefingAfterUnrelatedChat()
    {
        const string completed = "Gathering Idols is turned in, and your new girdle is equipped.";
        var state = new CharacterState { Advice = OldAdvice, AssessedSections = Snapshot(true), Sections = Snapshot(true),
            Conversation = [new("Review", completed, new("Next quest details", "", "Repair", "1. Visit the forge.")),
                new("Hello", "Hello!", new())] };
        var result = BriefingPresentation.From(state.Advice, state);
        Assert.False(result.AwaitingAssessment); Assert.Equal(completed, result.Update);
    }

    [Fact]
    public void CoordinatesAndRefreshedTimestampsDoNotInvalidateAdvice()
    {
        var assessed = Snapshot(true);
        var current = assessed.ToDictionary(p => p.Key, p => p.Value with { ObservedAt = 2000 });
        var state = new CharacterState { AssessedSections = assessed, Sections = current,
            Telemetry = new("available", 2000, new() { ["x"] = .5, ["y"] = .6 }) };
        var result = BriefingPresentation.From(OldAdvice, state);
        Assert.False(result.AwaitingAssessment); Assert.Equal(OldAdvice, result.Advice);
    }

    [Fact]
    public void NavigationUncertaintyKeepsFreshAdviceAndRequiresRecoveryWithoutPretendingAssessmentFailed()
    {
        var state = new CharacterState { Advice = OldAdvice, Sections = Snapshot(true), AssessedSections = Snapshot(true),
            UncertainBatchId = "interrupted-navigation", UncertainWorkKind = AdviceWorkKind.Navigation };
        var shown = BriefingPresentation.From(state.Advice, state);
        Assert.False(shown.AwaitingAssessment); Assert.Equal(OldAdvice, shown.Advice);
        Assert.Contains("Navigation research needs recovery", shown.Update);
        Assert.NotNull(state.UncertainBatchId);
        var changed = state with { Sections = Snapshot(false) };
        Assert.True(BriefingPresentation.From(changed.Advice, changed).AwaitingAssessment);
        var legacy = state with { UncertainWorkKind = AdviceWorkKind.Advice };
        Assert.True(BriefingPresentation.From(legacy.Advice, legacy).AwaitingAssessment);
    }

    [Fact]
    public void EquipmentChangeKeepsUnaffectedQuestDetails()
    {
        var current = Snapshot(false);
        current["equipment"] = Snapshot(true)["equipment"];
        var result = BriefingPresentation.From(OldAdvice, new() { AssessedSections = Snapshot(false), Sections = current });
        Assert.True(result.AwaitingAssessment); Assert.Equal(OldAdvice.Quests, result.Advice.Quests);
        Assert.Equal(OldAdvice, result.Advice);
    }

    [Fact]
    public void PendingExactContextKeepsAdviceVisibleWithoutAllowingInference()
    {
        var state = new CharacterState { CharacterId = "fixture", SessionId = "session", Advice = OldAdvice,
            Sections = Snapshot(false), AssessedSections = Snapshot(false), CollectorRevision = 1,
            PriorityNotice = new(4, "event", "fixture", "session", 1, "quest_accepted", 1001, 1001, 2) };
        var shown = BriefingPresentation.From(state.Advice, state);
        Assert.Equal(OldAdvice, shown.Advice); Assert.True(shown.AwaitingAssessment);
        Assert.Contains("complete context", shown.Update);
        Assert.False(ObservationEngine.AutomaticReady(state, 1100));
        Assert.Empty(state.PendingEvents);
    }
}
