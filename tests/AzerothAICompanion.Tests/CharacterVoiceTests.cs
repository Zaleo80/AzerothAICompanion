using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CharacterVoiceTests
{
    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
        {
            Advice=new(NextSteps:"1. Visit the chosen destination."),
            PlayerNotes=[new("voice",1000,"She is a patient, practical travelling scholar who values the story.")],
            Preferences=new(SoloRole:"Damage",GroupRole:"Healer") {Playstyle=new(Experience:"Returning player",
                PaceAndStory:"Efficient leveling with meaningful story",SoloPlay:"Relaxed solo questing",
                GroupPlay:"Learning to heal groups",ContentInterests:"PvE now, PvP later",Goals:"Prepare for group content") {SavedAt=1001}}
        };
        var character=state.Sections["character"].Data!;
        character["race"]="Dwarf";character["raceToken"]="Dwarf";
        character["gender"]="Female";character["classToken"]="SHAMAN";character["faction"]="Alliance";
        return state;
    }
    private static ContextUpdate Update(string mode)=>ContextTests.Update() with
    {
        Purpose=mode=="Chat"?RequestPurpose.Chat:RequestPurpose.Assessment,
        Question=mode=="Navigation"?NavigationRequests.Question:"What should I do next?"
    };

    [Theory]
    [InlineData("Chat")]
    [InlineData("Advice")]
    [InlineData("Navigation")]
    public async Task SubscriptionDeliversSharedVoiceAndActualIdentityArchetypeAndSeparateRoles(string mode)
    {
        var state=State();var rpc=new ChatGptAdvisorTests.FakeRpc();
        await new ChatGptAdvisor(rpc,"fixture-model","fixture-workspace").RecommendAsync(state,Update(mode),default);
        var instructions=rpc.Calls.Single(call=>call.Method=="thread/start").Parameters["baseInstructions"]!.ToString();
        foreach (var style in new[] { "preserve the existing voice, vocabulary", "Australian surfer", "Liverpool rock star",
            "Scottish cadence", "posh English", "High Order", "Windshaper", "New York patter", "Haranir" })
            Assert.Contains(style, instructions);
        if (EngineFixture.Official)
        {
            Assert.Contains("For guidance, lead with the next useful action",instructions);
            Assert.Contains("lead with the next useful action", instructions);
            Assert.Contains("Skip praise, status recaps", instructions);
            Assert.DoesNotContain("explain that existing advice remains valid", instructions);
            if (mode == "Advice") Assert.Contains("introduce the next priority", instructions);
            Assert.Contains("characterPreferences.bankAlt is the player's declared storage arrangement",instructions);
            Assert.Contains("close to the human fantasy register",instructions);
            foreach(var race in new[]{"Humans (Human)","Dwarves (Dwarf)","Gnomes (Gnome)","Night Elves (NightElf)",
                "Orcs (Orc)","Trolls (Troll)","Tauren (Tauren)","Undead/Forsaken","Skyborne","High Order","Windshaper"})
                Assert.Contains(race,instructions);
        }
        Assert.Contains(ChatGptAdvisor.GameBoundaryPolicy,instructions);
        var turn=rpc.Calls.Single(call=>call.Method=="turn/start").Parameters;
        Assert.Equal(mode=="Advice"?"high":"low",turn["effort"]!.ToString());
        var input=JsonNode.Parse(rpc.Calls.Single(call=>call.Method=="turn/start").Parameters["input"]![0]!["text"]!.ToString())!;
        AssertIdentity(input);
        AssertProgressionVoice(input,mode);
        Assert.Equal("Dwarf",state.Sections["character"].Data!["race"]!.ToString());
        Assert.Equal("1. Visit the chosen destination.",state.Advice.NextSteps);
    }

    private static void AssertIdentity(JsonNode input)
    {
        var character=input["sections"]!["character"]!["data"]!;
        Assert.Equal("Dwarf",character["raceToken"]!.ToString());
        Assert.Equal("Female",character["gender"]!.ToString());Assert.Equal("SHAMAN",character["classToken"]!.ToString());
        Assert.Equal("Damage",input["characterPreferences"]!["soloRole"]!.ToString());
        Assert.Equal("Healer",input["characterPreferences"]!["groupRole"]!.ToString());
        var profile=input["characterPreferences"]!["playstyle"]!;
        Assert.Equal("Returning player",profile["experience"]!.ToString());
        Assert.Equal("PvE now, PvP later",profile["contentInterests"]!.ToString());
        Assert.Equal("Prepare for group content",profile["goals"]!.ToString());
        Assert.Equal(1001,profile["savedAt"]!.GetValue<long>());
        var notes=input["playerSuppliedNotes"]??input["playerNotes"];
        Assert.Contains("travelling scholar",Assert.Single(notes!.AsArray())!["text"]!.ToString());
    }

    private static void AssertProgressionVoice(JsonNode input,string mode)
    {
        if(mode!="Advice") { Assert.Null(input["progressionVoice"]); return; }
        var voice=input["progressionVoice"]!;
        Assert.Equal("Dwarf",voice["raceToken"]!.ToString());
        Assert.Equal("SHAMAN",voice["classToken"]!.ToString());
        Assert.Equal("Female",voice["gender"]!.ToString());
        Assert.Equal("Damage",voice["soloRole"]!.ToString());
        Assert.Equal("Healer",voice["groupRole"]!.ToString());
    }

    [Fact]
    public async Task ProgressionDeltaRepeatsKnownIdentityAndCurrentRolesWithoutManufacturingObservations()
    {
        var state=State(); var rpc=new ChatGptAdvisorTests.FakeRpc();
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var answer=await advisor.RecommendAsync(state,Update("Advice"),default);
        var delta=ContextTests.Update("delta",1,2,"voice-delta") with {Sections=[]};
        state=ContextMerger.Apply(state with {ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1,
            Preferences=state.Preferences with {SoloRole="Tank",GroupRole="Damage"}},delta);
        await advisor.RecommendAsync(state,delta,default);
        var turn=rpc.Calls.Where(call=>call.Method=="turn/start").Last().Parameters;
        var input=JsonNode.Parse(turn["input"]![0]!["text"]!.ToString())!;
        Assert.Null(input["sections"]!["character"]);
        Assert.Equal("Dwarf",input["progressionVoice"]!["raceToken"]!.ToString());
        Assert.Equal("SHAMAN",input["progressionVoice"]!["classToken"]!.ToString());
        Assert.Equal("Tank",input["progressionVoice"]!["soloRole"]!.ToString());
        Assert.Equal("Damage",input["progressionVoice"]!["groupRole"]!.ToString());
        Assert.Equal("Prepare for group content",input["characterPreferences"]!["playstyle"]!["goals"]!.ToString());
        Assert.Single(rpc.Calls,call=>call.Method=="thread/start");
        Assert.Equal("1. Visit the chosen destination.",state.Advice.NextSteps);
    }

    [Fact]
    public async Task GeneralChatKeepsMissingIdentityAbsentAndReceivesNeutralFallback()
    {
        var rpc=new ChatGptAdvisorTests.FakeRpc();
        var state=new CharacterState{CharacterId=ObservationEngine.GeneralChat};
        await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,
            Update("Chat") with{CharacterId=state.CharacterId,Sections=[]},default);
        var input=JsonNode.Parse(rpc.Calls.Single(call=>call.Method=="turn/start").Parameters["input"]![0]!["text"]!.ToString())!;
        Assert.Null(input["sections"]!["character"]);Assert.Empty(state.PlayerNotes);
        Assert.DoesNotContain("Australian surfer", rpc.Calls.Single(call => call.Method == "thread/start")
            .Parameters["baseInstructions"]!.ToString());
        if (EngineFixture.Official)
        {
            var instructions=rpc.Calls.Single(call=>call.Method=="thread/start").Parameters["baseInstructions"]!.ToString();
            Assert.Contains("Do not infer gender/pronouns",instructions);
            Assert.Contains("General Chat without a selected character stays natural",instructions);
            Assert.Contains("Do not research or request inference merely to establish a voice",instructions);
        }
    }

}
