using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[CollectionDefinition("Quest briefing fallback",DisableParallelization=true)]
public sealed class QuestBriefingFallbackCollection;

[Collection("Quest briefing fallback")]
public sealed class QuestActionsTests
{
    private static JsonObject Quest(int? current=0)
    {
        var quest=JsonNode.Parse("""
        {"id":297,"title":"Gathering Idols","objectives":[{"type":"item","numRequired":8,"numFulfilled":0,"text":"0/8 Carved Stone Idol","finished":false}]}
        """)!.AsObject();
        quest["objectives"]![0]!["numFulfilled"]=current;
        return quest;
    }
    private static CharacterState State(JsonObject quest)=>new(){Sections=new(){["quests"]=new("available",1000,new(){["active"]=new JsonArray(quest)})}};
    [Fact]
    public void EmptyAssessedBriefingShowsOnlyTheActionWithAGameMapHint()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var quest = Quest(2);
                quest["objectives"]![0]!["type"] = "monster";
                quest["objectives"]![0]!["text"] = "2/8 Forest beasts slain";
                var marker = new MapPoi("quest:297", 1432, "Forest beasts", "Quest", .4, .6, "Game quest map API", QuestId: 297);
                var state = State(quest) with
                {
                    AssessedAt = 1001, Advice = new(Quests: "No activities selected.", Professions: "Skill summary.", Itinerary: new([])),
                    MapObservation = new("available", 1000, new() { ["mapId"] = 1432,
                        ["points"] = System.Text.Json.JsonSerializer.SerializeToNode(new[] { marker }, Protocol.Json) }),
                    Plan = new([new(298,"Unlocated","TurnIn",null,null,"Turn in Unlocated","",[]),
                        new(297,"Gathering Idols","Objective",1432,marker.Id,"Complete Gathering Idols","",[])], 1000)
                };
                using var panel = new AdvicePanels(compact:true);
                panel.Display(state.Advice, [], state:state);
                var briefing = Descendants(panel).OfType<RichTextBox>().Single(box => box.Name == "QuestBriefing");
                Assert.Contains("☐ 1.", briefing.Text);
                Assert.Contains("Gathering Idols", briefing.Text);
                Assert.DoesNotContain("Unlocated", briefing.Text);
                Assert.DoesNotContain(state.Advice.Quests, briefing.Text);
                Assert.DoesNotContain(state.Advice.Professions, briefing.Text);
                Assert.DoesNotContain("Choose a focus", briefing.Text);
                Assert.Single(panel.StepQuestionActions);
                Assert.Equal(1, Assert.Single(LocalNavigationPlanner.Destinations(state, 1002)).AdviceStep);
                panel.Display(state.Advice, [], state:state with { MapObservation = null });
                Assert.DoesNotContain("☐ 1.", briefing.Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void DeferredMixedQuestTracksOnlyMatchingNewGainsAndKeepsOutstandingItems()
    {
        JsonObject Mixed(int count)
        {
            var quest=Quest(0);
            quest["objectives"]!.AsArray().Insert(0,new JsonObject
            {
                ["type"]="monster",["text"]=$"{count}/12 Fixture enemies slain",
                ["numRequired"]=12,["numFulfilled"]=count,["finished"]=count==12
            });
            return quest;
        }
        var state=State(Mixed(10));
        state=state with{AssessedSections=new(){["quests"]=State(Mixed(4)).Sections["quests"] with{ObservedAt=900}},
            Advice=state.Advice with{JourneyReview=new("Goals",[new(297,"Deferred","Later",[])],"Next","Stop")}};
        var note=Assert.Single(QuestActions.DeferredProgress(state));
        Assert.Contains("2 × Fixture enemies slain",note);
        Assert.Contains("8 × Carved Stone Idol",note);
        state.Sections["quests"]=State(Mixed(12)).Sections["quests"];
        Assert.Equal("Remaining for Gathering Idols: 8 × Carved Stone Idol",Assert.Single(QuestActions.DeferredProgress(state)));
        state.Sections["quests"]=State(Mixed(4)).Sections["quests"];
        Assert.Empty(QuestActions.DeferredProgress(state));
        state.Sections["quests"]=State(Mixed(10)).Sections["quests"] with{ObservedAt=899};
        Assert.Empty(QuestActions.DeferredProgress(state));
    }

    [Fact]
    public void OnlyObservedObjectiveCompletionReplacesTheOldInstructionWithAConfirmedCount()
    {
        var quest=Quest(8);
        quest["complete"]=true;
        quest["objectives"]![0]!["finished"]=true;
        quest["objectives"]![0]!["text"]="8/8 Carved Stone Idol";
        var state=State(quest);
        var check=new NextStepCheck("key",1,"Gather 7 more",900,[new(297,"Objective")],false,1000,"Observed");
        Assert.Equal("[Gathering Idols] · 8/8 Carved Stone Idol",QuestActions.CompletedObjectiveLabel(state,check));
        Assert.Equal("Gather 7 more",check.Text);
        Assert.Null(QuestActions.CompletedObjectiveLabel(state,check with{CompletionSource="Manual"}));
        Assert.Null(QuestActions.CompletedObjectiveLabel(state,check with{CompletedAt=null}));
        Assert.Null(QuestActions.CompletedObjectiveLabel(state,check with{Requirements=[new(297,"TurnIn")]}));
        quest["complete"]=false;
        Assert.Null(QuestActions.CompletedObjectiveLabel(state,check));
    }

    [Fact]
    public void ZeroAndUnknownObjectiveProgressNeverImplyStartedAndPositiveCountsGiveRemainingWork()
    {
        Assert.False(QuestActions.HasObservedProgress(Quest()));
        Assert.Equal("Remaining for Gathering Idols: 8 × Carved Stone Idol",QuestActions.ObjectiveAction(Quest(),"Gathering Idols"));
        Assert.True(QuestActions.HasObservedProgress(Quest(3)));
        Assert.Equal("Remaining for Gathering Idols: 5 × Carved Stone Idol",QuestActions.ObjectiveAction(Quest(3),"Gathering Idols"));
        Assert.False(QuestActions.HasObservedProgress(Quest(null)));
        Assert.Equal("Quest requirement for Gathering Idols: 8 × Carved Stone Idol",QuestActions.ObjectiveAction(Quest(null),"Gathering Idols"));
    }
    [Fact]
    public void OldDutchAndEnglishAdviceAndRetainedPlanAreRenderedNeutrallyWithoutMutatingHistory()
    {
        var state=State(Quest());
        const string old="- Ga verder met **Gathering Idols** bij de zoekpin: je laatste queststand is 0/8. [Source]";
        Assert.Equal("- Resterend voor **Gathering Idols**: **8 × Carved Stone Idol** bij de zoekpin: je laatste queststand is 0/8. [Source]",QuestActions.NeutralAdvice(old,state));
        Assert.Equal("Remaining for **Gathering Idols**: **8 × Carved Stone Idol** at the marked area.",QuestActions.NeutralAdvice("Continue Gathering Idols at the marked area.",state));
        Assert.Equal(old,QuestActions.NeutralAdvice(old,State(Quest(3))));
        var step=new ObjectiveStep(297,"Gathering Idols","Objective",1432,"pin","Continue Gathering Idols","",[]);
        Assert.Equal("Remaining for Gathering Idols: 8 × Carved Stone Idol",QuestActions.StepLabel(step,state));
        Assert.Equal("Turn in Gathering Idols",QuestActions.StepLabel(step with{Phase="TurnIn",Action="Turn in Gathering Idols"},state));
        Assert.Contains("Ga verder",old); // Rendering never edits historical provider data.
    }

    [Theory]
    [InlineData("Crafted Widget")]
    [InlineData("Quest Token")]
    public void GenericItemCountersAreFactsOutsideTheFallbackRouteAndNeverInventATravelDestination(string itemName)
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                var quest=Quest(); quest["title"]="Fixture Requirement";
                quest["objectives"]![0]!["text"]="0/4 "+itemName;
                quest["objectives"]![0]!["numRequired"]=4;
                var state=State(quest);
                var oldAction="Collect 4 × "+itemName;
                var requirement=new ObjectiveStep(297,"Fixture Requirement","Objective",null,null,oldAction,"",[]);
                var turnIn=new ObjectiveStep(298,"Ready Delivery","TurnIn",1432,"turn-in","Turn in Ready Delivery","",[]);
                state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject
                    {["id"]=298,["title"]="Ready Delivery",["readyToTurnIn"]=true});
                state=state with {Plan=new([turnIn,requirement],1000)};
                const string professions="Gather the remaining inputs along the questing route, then craft the required outputs.";
                using var panel=new AdvicePanels(compact:true);
                panel.Display(new(Professions:professions),[],state:state);
                var text=Descendants(panel).OfType<RichTextBox>().Single(box=>box.Name=="QuestBriefing").Text;
                Assert.Contains("☐ 1. Turn in",text);
                Assert.Equal(new StepQuestRequirement(298, "TurnIn"),
                    Assert.Single(Assert.Single(NextStepChecklist.Current(state, 1000)).Requirements));
                Assert.DoesNotContain("2.",text);
                Assert.Contains("Required items:",text);
                Assert.Contains("4 × "+itemName,text);
                Assert.DoesNotContain("Collect",text);
                Assert.DoesNotContain("Confirm the destination",text);
                Assert.Contains(professions,text);
                Assert.True(QuestActions.IsRequirementOnly(requirement,state));
                Assert.False(QuestActions.IsRequirementOnly(turnIn,state));
                Assert.Equal(oldAction,requirement.Action);
                // With only an item requirement, do not manufacture a numbered next action.
                state=state with {Plan=new([requirement],1000)};
                panel.Display(new(),[],state:state);
                text=Descendants(panel).OfType<RichTextBox>().Single(box=>box.Name=="QuestBriefing").Text;
                Assert.DoesNotContain("Next steps",text);
                Assert.Empty(NextStepChecklist.Current(state, 1000));
                Assert.Contains("Required items:",text);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void UnknownCountsAreNeverSubtractedAsZeroAndFinishedItemsAreNotRequestedAgain()
    {
        var unknown=Quest(null);
        unknown["objectives"]![0]!["numFulfilled"]=-1;
        Assert.StartsWith("Quest requirement",QuestActions.ObjectiveAction(unknown,"Gathering Idols"));
        var done=Quest(8); done["objectives"]![0]!["finished"]=true;
        Assert.DoesNotContain("8 ×",QuestActions.ObjectiveAction(done,"Gathering Idols"));
        Assert.DoesNotContain("Collect",QuestActions.ObjectiveAction(done,"Gathering Idols"));
    }

    private static IEnumerable<Control> Descendants(Control root)=>root.Controls.Cast<Control>()
        .SelectMany(child=>new[]{child}.Concat(Descendants(child)));
    [Fact]
    public void NewQuestLocationsReplaceOlderAlternativesWhileKeepingSeparatePhasesAndExplicitMultipleLocations()
    {
        var old=new MapPoi("old",1432,"Old area","Quest",.7,.6,"Source","https://example.com/quest",QuestId:297,Geometry:"Area");
        var first=old with{Id="current-1",X=.71}; var second=first with{Id="current-2",X=.74};
        var turnIn=old with{Id="return",QuestPhase="TurnIn"};
        const string key="Forever/1.60.1/71139";
        var entries=new List<ResearchKnowledge>{new(key,1000,2000,old),new(key,1100,2000,first),new(key,1100,2000,second),new(key,1000,2000,turnIn)};
        Assert.Equal(new[]{"current-1","current-2","return"},ResearchMapPins.Latest(entries).Select(e=>e.Location.Id));
        var state=new CharacterState{CharacterId="fixture",Sections=ContextTests.Update().Sections,AdviceMapPins=[first],Research=entries.Select(e=>e with {OwnerCharacterId="fixture"}).ToList()};
        Assert.Equal(new[]{"current-1","return"},ResearchMapPins.Resolve(state,1101).Select(p=>p.Id));
        Assert.Equal(4,entries.Count);
    }
}
