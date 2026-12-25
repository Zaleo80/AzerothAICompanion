using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class JourneyPresentationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void RequestedActionHasItsOwnCheckboxAndLocalCancelLink(int after)
    {
        var state = JourneyAcceptanceTests.State() with
        {
            RequestedSteps = [new("requested:test", "Visit the merchant", "Add it", 1000, true, null, null, after)]
        };
        using var panel = new AdvicePanels();
        string? cancelled = null;
        panel.CancelStepRequested += key => cancelled = key;
        panel.Display(state.Advice, [], state: state);
        var text = panel.Controls.Find("QuestBriefing", true).OfType<RichTextBox>().Single().Text;
        Assert.Contains($"☐ {after + 1}. Visit the merchant", text);
        Assert.Equal(4, panel.StepQuestionActions.Count);
        var cancel = Assert.Single(panel.CancelStepActions);
        Assert.Equal("Cancel", text.Substring(cancel.Start, cancel.Length));
        cancel.Invoke();
        Assert.Equal("requested:test", cancelled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LookingAheadRequestsConciseCharacterSpecificPayoffs(bool pathfinding)
    {
        if (EngineFixture.Official)
        {
            var prompt = EngineFixture.Prompt("advice", paths: pathfinding);
            Assert.Contains("what this step unlocks or helps achieve", prompt);
            Assert.Contains("Warcraft attitude", prompt);
            Assert.Contains("this character's known identity and playstyle", prompt);
        }
        var outlook = AdviceFormat.Schema(pathfinding)["properties"]!["itinerary"]!["items"]!
            ["properties"]!["outlook"]!;
        var guidance = outlook["description"]!.GetValue<string>();
        Assert.Contains("12 words or fewer", guidance);
        Assert.Contains("verified benefit", guidance);
        Assert.Contains("Keep prerequisites conditional", guidance);
        Assert.Equal(240, outlook["maxLength"]!.GetValue<int>());
    }

    [Fact]
    public void FocusFollowsManualAndObservedProgressWithoutRewritingTheRoute()
    {
        var state = JourneyAcceptanceTests.State();
        var original = ProgressionItineraries.ConfirmationScope(state);
        var actions = state.Advice.Itinerary!.Actions.Select(action => action with
            { Tip = $"Insight {action.Number}", Outlook = $"Milestone {action.Number}" }).ToList();
        var payload = JsonSerializer.SerializeToNode(actions, Protocol.Json)!;
        var itinerary = ProgressionItineraries.Read(payload, state.Advice.NextSteps);
        state = state with { Advice = state.Advice with { Itinerary = itinerary } };
        Assert.Equal(original, ProgressionItineraries.ConfirmationScope(state));
        using var panel = new AdvicePanels();
        string Display()
        {
            panel.Display(state.Advice, [], state: state);
            return panel.Controls.Find("QuestBriefing", true).OfType<RichTextBox>().Single().Text;
        }
        var text = Display();
        Assert.Contains("Insight 1", text); Assert.DoesNotContain("Insight 2", text);
        state = NextStepChecklist.Set(state, NextStepChecklist.Current(state, 1000)[0].Key, true, 1001);
        var quest = state.Sections["quests"].Data!["active"]![0]!;
        quest["objectives"] = JsonNode.Parse("""[{"text":"Supplies: 2/6","numRequired":6,"numFulfilled":2}]""");
        text = Display();
        Assert.Contains("Supplies 2/6", text); Assert.Contains("Milestone 2", text);
        Assert.DoesNotContain("Insight 1", text); Assert.DoesNotContain("Milestone 3", text);
        quest["complete"] = true;
        text = Display();
        Assert.Contains("Insight 3", text); Assert.DoesNotContain("Supplies 2/6", text);
        Assert.Equal(3, panel.StepQuestionActions.Count);
        payload[0]!["tip"] = "One line\n☐ 4. Extra task";
        Assert.Throws<ProtocolException>(() => ProgressionItineraries.Read(payload, state.Advice.NextSteps));
    }

    [Fact]
    public void OrdinaryQuestOpportunityAppearsBesideItsStepWithoutRequiringAProfessionOrBlockingCompletion()
    {
        var state=JourneyAcceptanceTests.State();
        var actions=state.Advice.Itinerary!.Actions.Select(action=>action.Number==1?action with
        {
            Opportunities=[new("Collect 4 Fixture Meat for Camp provisions along the approach.",
                "If suitable creatures are encountered; leave unfinished gathering for later.")]
        }:action).ToList();
        state=state with{Advice=state.Advice with{Itinerary=new(actions)}};
        using var panel=new AdvicePanels();panel.Display(state.Advice,[],state:state);
        var text=panel.Controls.Find("QuestBriefing",true).OfType<RichTextBox>().Single().Text;
        Assert.Contains("Optional: Collect 4 Fixture Meat for Camp provisions",text);
        Assert.Contains("leave unfinished gathering for later",text);
        Assert.DoesNotContain("Fish if you see",text); // The unobserved profession opportunity stays hidden.
        Assert.Empty(NextStepChecklist.Current(state,1001)[0].Requirements);
        state=NextStepChecklist.Set(state,NextStepChecklist.Current(state,1001)[0].Key,true,1001);
        panel.Display(state.Advice,[],state:state);
        text=panel.Controls.Find("QuestBriefing",true).OfType<RichTextBox>().Single().Text;
        Assert.DoesNotContain("Optional: Collect",text);
        Assert.Empty(state.History);
    }

    [Fact]
    public void OpportunitiesAreBriefInlineEqualProfessionNotesWithoutDedicatedFishingAdvice()
    {
        var state=JourneyAcceptanceTests.State();state.Sections["professions"]=new("available",1000,JsonNode.Parse("""
            {"observedSkillLines":[{"skillId":356,"rank":25},{"skillId":186,"rank":25}]}
            """)!.AsObject());
        var actions=state.Advice.Itinerary!.Actions.Select(action=>action.Number==1?action with{Opportunities=[new("Gather suitable materials nearby.","Only along this trip.",186)]}:action).ToList();
        state=state with{Advice=state.Advice with{Itinerary=new(actions)}};
        using var panel=new AdvicePanels();panel.Display(state.Advice,[],state:state);
        var text=panel.Controls.Find("QuestBriefing",true).OfType<RichTextBox>().Single().Text;
        Assert.Contains("Optional: Gather suitable materials",text);Assert.Contains("Optional: Fish if you see",text);
        Assert.DoesNotContain("Along the way",text);Assert.DoesNotContain("Fishing advice",text);
        state.Sections.Remove("professions");panel.Display(state.Advice,[],state:state);
        text=panel.Controls.Find("QuestBriefing",true).OfType<RichTextBox>().Single().Text;Assert.DoesNotContain("Optional:",text);
    }
    [Fact]
    public void StatusIsLocalAndProvidesTheAppropriateManualActionWithoutChangingThePlan()
    {
        var state=JourneyAcceptanceTests.State();var before=JsonSerializer.Serialize(state,Protocol.Json);
        var missing=new NavigationPresentation(NavigationRoute.Empty(""),[],"",[],NeedsResearch:true);
        Assert.Contains("Research navigation",GuidanceStatus.For(state,missing,1001));
        Assert.Contains("Recovery",GuidanceStatus.For(state with{UncertainBatchId="uncertain"},missing,1001));
        Assert.Contains("Pathfinding",GuidanceStatus.For(state with{NavigationOptions=new(Enabled:false)},missing,1001));
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Theory]
    [InlineData(AdviceWorkKind.Advice, "Updating advice")]
    [InlineData(AdviceWorkKind.Navigation, "Updating navigation")]
    public void InFlightRequestIsUpdatingRatherThanPausedEvenWithPersistedUncertainty(AdviceWorkKind work, string expected)
    {
        var state = JourneyAcceptanceTests.State() with { UncertainBatchId = "in-flight" };
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        var missing = new NavigationPresentation(NavigationRoute.Empty(""), [], "", [], NeedsResearch: true);
        Assert.Equal(expected, GuidanceStatus.For(state, missing, 1001, work, automaticRecovery: true));
        Assert.Contains("Update advice", GuidanceStatus.For(state, missing, 1001, automaticRecovery: true));
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        Assert.Contains("budget reached", GuidanceStatus.For(state with { UncertainBatchId = null, AutomaticAttempts = Enumerable.Repeat(1000L, PriorityScheduling.RequestsPerHour).ToList() },
            missing, 1001, automaticRecovery: true));
    }

    [Fact]
    public void VisiblePartialRouteDistinguishesLaterMissingFactsWithoutSchedulingResearch()
    {
        var state=JourneyAcceptanceTests.State();var before=JsonSerializer.Serialize(state,Protocol.Json);
        var route=new NavigationRoute([],30,0,1,1,"Grounded first destination");
        var path=new MapPoi("path",1431,"First destination","Route",.2,.3,"Fixture",Geometry:"Path",
            ShapePoints:[new(.2,.3),new(.3,.4)]);
        var partial=new NavigationPresentation(route,[path],"Follow the plotted path",[],NeedsResearch:true);
        var status=GuidanceStatus.For(state,partial,1001);
        Assert.Contains("Route shown",status);Assert.Contains("later destinations unresolved",status);
        var optional=partial with{OnlyMissingBind=true};
        Assert.Equal("Route shown without Hearthstone",GuidanceStatus.For(state,optional,1001));
        Assert.Equal("Check the approach",GuidanceStatus.For(state,optional with
            {UnresolvedOriginApproach=true,LocalRouteNotice="Check the approach"},1001));
        Assert.Contains("Research navigation",status);Assert.DoesNotContain("Destination facts incomplete",status);
        Assert.Equal("",GuidanceStatus.For(state,partial with{NeedsResearch=false,Complete=true},1001));
        Assert.Contains("Destination facts incomplete",GuidanceStatus.For(state,partial with{Paths=[]},1001));
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(state.AutomaticAttempts);Assert.Null(state.PendingAutomaticRefresh);
    }
    [Fact]
    public void ChangedStructuredBindingsCannotReuseOldStopsEvenWhenProseIsIdentical()
    {
        var state=JourneyAcceptanceTests.State();const string url="https://example.com/journey";
        var graph=new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!,1000,2000,[new("old","Wrong old destination",1431,.5,.5,url)],[],[new(1,"old")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps)){ItineraryFingerprint=ProgressionItineraries.ConfirmationScope(state)};
        Assert.True(NavigationNetworks.Valid(graph));Assert.True(ProgressionItineraries.MatchesNetwork(state,graph));
        var actions=state.Advice.Itinerary!.Actions.Select(action=>action.Number==1?action with{DestinationKeys=["missing"]}:action).ToList();
        state=state with{Advice=state.Advice with{Itinerary=new(actions)},NavigationNetwork=graph};
        Assert.False(ProgressionItineraries.MatchesNetwork(state,graph));Assert.Empty(LocalNavigationPlanner.Destinations(state,1001));
    }
}
