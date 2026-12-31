using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class SelectedPoiContextTests
{
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    {
        AssessedAt = 100, Sections = new(ContextTests.Update().Sections)
        {
            ["quests"] = new("available",100,JsonNode.Parse("""
                {"active":[{"id":42,"title":"Fixture Supplies","level":25,"complete":false,"requiresGroup":false,
                "objectives":[{"text":"Supplies: 2/8","numFulfilled":2,"numRequired":8,"type":"item","finished":false}]}]}
                """)!.AsObject())
        },
        Advice = new(Quests:"[Fixture Supplies] prepares the next part of your chosen story and the researched weapon reward.",
            NextSteps:"1. Collect the remaining supplies for [Fixture Supplies]."),
        PreferredObjectiveOrder=[42]
    };
    private static MapPoi Pin() => new("quest:42",1433,"Fixture Supplies","Quest",.26,.106,
        "Exported game map · Game quest map API",Notes:"Quest map marker; not an exact spawn location",
        QuestId:42,QuestLevel:20,Faction:"Alliance");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewestApplicableQuestResearchPrecedesGenericQuestPage(bool retail)
    {
        var state=RetailTests.State(retail);
        var pin=Pin() with { QuestId=7, MapId=retail?37:1429, QuestPhase="Objective" };
        ResearchKnowledge Entry(string path,long at,long expiry=200) =>
            new(SqliteKnowledgeStore.ClientKey(state)!,at,expiry,
                pin with { Id=path, SourceUrl="https://example.org/"+path, Notes=path }, OwnerCharacterId:state.CharacterId);
        state=state with { Research=[Entry("older",100),Entry("current",110),
            Entry(retail?"forever/location":"retail/location",120),Entry("expired",130,140),Entry("future",160)] };
        var result=SelectedPoiContext.From(pin,state,150);
        Assert.True(result.RelatedGuidance);
        Assert.Equal("current",result.Progression);
        Assert.Equal("https://example.org/current",result.References.First().Url);
        Assert.Contains(result.References,r=>r.Url==QuestCatalog.WowheadUrl(7,retail).AbsoluteUri);
    }

    [Fact]
    public void GamePoiShowsCurrentQuestProgressPlanAndResearchedPurposeWithoutGenericApiNotesOrLevelStrategy()
    {
        var state=State();var before=JsonSerializer.Serialize(state,Protocol.Json);
        var result=SelectedPoiContext.From(Pin(),state,150);
        Assert.Contains("Next step 1",result.Context);Assert.Contains("remaining supplies",result.Context);
        Assert.Contains("Supplies: 2/8",result.Action);
        Assert.Contains("chosen story",result.Progression);Assert.Contains("weapon reward",result.Progression);
        Assert.Contains("Quest level 25 · your level 14",result.Facts);
        Assert.Contains("Faction: Alliance",result.Facts);
        Assert.DoesNotContain("Quest map marker",result.Action);
        Assert.DoesNotContain("Too high",string.Join("\n",result.Context,result.Progression,string.Join("\n",result.Facts)));
        Assert.Equal(QuestCatalog.WowheadUrl(42).AbsoluteUri,Assert.Single(result.References).Url);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void UnplannedQuestExplainsItsVisibilityWithoutInventingItsPriorityRewardsOrLore()
    {
        var state=State() with {Advice=new(NextSteps:"1. Meet a party for an unrelated dungeon.")};
        var result=SelectedPoiContext.From(Pin(),state,150);
        Assert.Contains("in your quest log",result.Context);Assert.Contains("outside the current numbered next steps",result.Context);
        Assert.Empty(result.Progression);Assert.Contains("2/8",result.Action);
        Assert.Contains("opportunity alongside",SelectedPoiContext.From(Pin(),state with {OpportunisticQuestIds=[42]},150).Context);
        Assert.Contains("abandonment review",SelectedPoiContext.From(Pin(),state with {SuggestedAbandonQuestIds=[42]},150).Context);
    }

    [Fact]
    public void ObservedReadyStatusReplacesObsoleteCollectionInstructionsWithoutClaimingTurnIn()
    {
        var state=State();state.Sections["quests"].Data!["active"]![0]!["complete"]=true;
        var result=SelectedPoiContext.From(Pin() with {Source="AI research · Fixture",Notes="Collect more supplies."},state,150);
        Assert.Contains("ready to turn in",result.Action);Assert.DoesNotContain("Collect more supplies",result.Action);
        Assert.DoesNotContain("was turned in",result.Action);
    }

    [Fact]
    public void RemovalAloneCannotBecomeTurnInAndRepeatedQuestsUseTheirCurrentAcceptance()
    {
        var state=State();
        state=state with {AssessedSections=new(state.Sections),Sections=new(state.Sections)
            {["quests"]=new("available",120,new(){["active"]=new JsonArray()})},
            History=[new(state.SessionId,new(1,"quest_removed","42",120),120)]};
        var absent=SelectedPoiContext.From(Pin(),state,150);
        Assert.Contains("no longer in your active quest log",absent.Context);Assert.DoesNotContain("turned in",absent.Context);
        state=state with {History=[..state.History,new(state.SessionId,new(2,"quest_turned_in","42",121),121)]};
        Assert.Contains("has been turned in",SelectedPoiContext.From(Pin(),state,150).Context);
        state=state with {History=[..state.History,new(state.SessionId,new(3,"quest_accepted","42",122),122)]};
        Assert.DoesNotContain("has been turned in",SelectedPoiContext.From(Pin(),state,150).Context);
    }

    [Theory]
    [InlineData("Other-character",LocalTerrain.Client,200,false)]
    [InlineData("character-1","Forever/1.60.1/71140",200,false)]
    [InlineData("character-1",LocalTerrain.Client,150,false)]
    [InlineData("character-1",LocalTerrain.Client,200,true)]
    public void SupplementalQuestContextRequiresOwnedUnexpiredExactBuildResearch(string owner,string client,long expires,bool shown)
    {
        var state=State() with {Advice=new(),Research=[new(client,100,expires,
            Pin() with {Id="research",Source="AI research · Fixture",SourceUrl="https://example.com/quest",Notes="Fixture research explains a worthwhile story prerequisite."},OwnerCharacterId:owner)]};
        var result=SelectedPoiContext.From(Pin(),state,150);
        Assert.Equal(shown,result.Progression.Contains("worthwhile story prerequisite"));
    }

    [Fact]
    public void SourcedRequirementsAndFactionRemainAvailableWithoutConvertingAnInteractionIntoGroupCombat()
    {
        var result=SelectedPoiContext.From(Pin() with {QuestPhase="Pickup",GroupQuest=true,MinimumLevel=10,
            ClassToken="PALADIN",Source="AI research · Fixture",SourceUrl="https://example.com/keeper",
            Notes="Accept [Fixture Follow-up](https://example.com/follow-up) to prepare the next story chapter. The later challenge needs a party."},State(),150);
        Assert.Contains("Faction: Alliance",result.Facts);Assert.Contains("Class: PALADIN",result.Facts);
        Assert.Contains("Requires level 10",result.Facts);Assert.Contains("Quest includes group/elite objectives",result.Facts);
        Assert.Contains("prepare the next story chapter",result.Action);
        Assert.Equal("https://example.com/keeper",result.References[0].Url);
        Assert.Contains(result.References,reference=>reference.Url=="https://example.com/follow-up");
    }

    [Fact]
    public void ObservedLandmarkDescriptionsAndFlightDiscoveryAreKeptAsFacts()
    {
        var landmark=SelectedPoiContext.From(new("area:1",1433,"Festival","Landmark",.2,.3,"Exported game map · Game area POI API",
            Notes:"The current festival lasts until tonight."),State(),150);
        Assert.Contains("festival lasts until tonight",landmark.Action);
        var flightState=State();flightState=flightState with{TravelKnowledge=new(SqliteKnowledgeStore.ClientKey(flightState)!,
            [new("flight:1","Hub",1433,true,100,"MapHint")],[])};
        var flight=SelectedPoiContext.From(new("flight:1",1433,"Hub","Flight",.2,.3,"Exported game map · Game taxi map API",
            Notes:"Flight point on map; a usable route is not confirmed",Faction:"Neutral",FlightUndiscovered:true),flightState,150);
        Assert.Contains("Flight point not yet learned",flight.Facts);Assert.Contains("Faction: Neutral",flight.Facts);
    }
}
