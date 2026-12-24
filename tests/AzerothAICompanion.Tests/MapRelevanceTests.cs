using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapRelevanceTests
{
    [Theory]
    [InlineData("Profession")]
    [InlineData("Skill")]
    [InlineData("ProfessionMastery")]
    public void ExpansionGoalsUseTheExactRankObservation(string kind)
    {
        var state=RetailTests.State();
        var criterion=new ObjectiveCriterion("skill","Reach rank 25",kind) { Target="2916",Minimum=25 };
        var section=new ObservedSection("partial",120,new()
        {
            ["visibleExpansions"]=JsonNode.Parse("""[{"professionID":2916,"parentProfessionID":186,"skillLevel":25}]""")
        });
        state.Sections["professionSpecializations"]=section;
        var proof=ProgressionEvidence.Check(state,criterion,"test",110,125).Proof;
        Assert.NotNull(proof);
        Assert.Equal(120,proof.ObservedAt);
        Assert.Equal(RecommendationLifecycle.SectionHash(state,"professionSpecializations"),proof.ContentHash);
        Assert.Null(ProgressionEvidence.Check(state,criterion,"test",121,125).Met);
        Assert.Null(ProgressionEvidence.Check(state,criterion with { Target="186" },"test",110,125).Met);
        var forever=RetailTests.State(false);
        forever.Sections["professionSpecializations"]=section;
        Assert.Null(ProgressionEvidence.Check(forever,criterion,"test",110,125).Met);
        state.Sections["professions"]=new("available",120,new()
        {
            ["observedSkillLines"]=JsonNode.Parse("""[{"skillId":2916,"rank":10}]""")
        });
        Assert.Null(ProgressionEvidence.Check(state,criterion,"test",110,125).Met);
        state.Sections["professions"]=state.Sections["professions"] with { ObservedAt=122 };
        Assert.False(ProgressionEvidence.Check(state,criterion,"test",110,125).Met);
    }

    [Fact]
    public void ExpansionRanksNeverBorrowAnotherRankOrTrainingLimit()
    {
        var state=RetailTests.State();
        var node=Node(required:5,trivial:40) with { RequiredSkillId=2916 };
        state.Sections["professions"]=Character(125).Sections["professions"];
        var rank=new JsonObject { ["professionID"]=2916,["parentProfessionID"]=186,["professionName"]="Expansion Mining",
            ["skillLevel"]=4,["maxSkillLevel"]=100 };
        var visible=new JsonArray(rank);
        state.Sections["professionSpecializations"]=new("partial",123,new()
        {
            ["professions"]=JsonNode.Parse("""[{"professionID":2571,"parentProfessionID":186,"skillLevel":90,"maxSkillLevel":100}]"""),
            ["visibleExpansions"]=visible
        });
        Assert.False(MapRelevance.Includes(node,state));
        rank["skillLevel"]=5;
        state.Sections.Remove("professions");
        Assert.True(MapRelevance.HasProfession(state,186));
        Assert.True(MapRelevance.Includes(node,state));
        Assert.Equal(MapRelevance.GatheringState.SkillUpsPossible,MapRelevance.Gathering(node,state));
        var variants=node with { FirstTrivialRank=10 };
        Assert.Equal(MapRelevance.GatheringState.SkillUpsPossible,MapRelevance.Gathering(variants,state));
        rank["skillLevel"]=10;
        Assert.False(MapRelevance.Includes(variants,state));
        rank["maxSkillLevel"]=10;
        Assert.Equal(MapRelevance.GatheringState.NoSkillUps,MapRelevance.Gathering(variants,state));
        rank["skillLevel"]=5;
        rank["maxSkillLevel"]=100;
        Assert.False(MapRelevance.Includes(node with { Category="Herbalism" },state));
        Assert.False(MapRelevance.Includes(node with { RequiredSkillId=186 },state));
        Assert.False(MapRelevance.Includes(node with { RequiredSkillId=null },state));
        Assert.False(MapRelevance.Includes(node with { GatheringNoSkillUpAt=null },state));
        rank["maxSkillLevel"]=5;
        Assert.Equal(MapRelevance.GatheringState.NoSkillUps,MapRelevance.Gathering(node,state));
        rank["maxSkillLevel"]=100;
        rank["skillLevel"]=40;
        Assert.Equal(MapRelevance.GatheringState.NoSkillUps,MapRelevance.Gathering(node,state));
        var duplicate=rank.DeepClone();
        visible.Add(duplicate);
        Assert.Equal(2,ObservedSkills.Read(state).Count());
        duplicate["skillLevel"]=41;
        Assert.False(MapRelevance.Includes(node,state));
        visible.Remove(duplicate);
        Assert.False(MapRelevance.HasProfession(RetailTests.State(false) with {Sections=new()
            {["professionSpecializations"]=state.Sections["professionSpecializations"]}},186));
        state.Sections["client"].Data!["build"]="71587";
        Assert.False(MapRelevance.Includes(node,state));
        Assert.False(MapRelevance.Includes(node,null));
    }

    [Fact]
    public void QuestTipsRequireTheirCharacterAndAnActiveQuest()
    {
        var character = new CharacterState { CharacterId = "Player-one", Sections = new()
            { ["quests"] = new("available", 1000, JsonNode.Parse("""{"active":[{"id":273}]}""")!.AsObject()) } };
        var tip = new MapPoi("tip", 1432, "Quest search area", "Quest", .522, .693, "Researched tip", CharacterId: "Player-one", QuestId: 273);
        Assert.True(MapRelevance.Includes(tip, character));
        Assert.False(MapRelevance.Includes(tip, character with { CharacterId = "Player-two" }));
        Assert.False(MapRelevance.Includes(tip, character with { Sections = [] }));
    }
    private static CharacterState Character(int rank, int cap = 150) => new() { Sections = new()
    {
        ["character"] = new("available", 1000, JsonNode.Parse("""{"classToken":"PALADIN","faction":"Alliance","level":15}""")!.AsObject()),
        ["professions"] = new("partial", 1000, new JsonObject { ["observedSkillLines"] = new JsonArray(new JsonObject
            { ["skillId"] = 186, ["rank"] = rank, ["maximumRank"] = cap }) })
    } };
    private static MapPoi Node(string category = "Mining", int required = 1, int trivial = 100) => new("node", 1432,
        "Test reference node", category, .3, .4, "Test", GatheringRequiredSkill: required, GatheringNoSkillUpAt: trivial);

    [Fact]
    public void GatheringUsesKnownProfessionRankNodeThresholdAndTrainingCap()
    {
        Assert.True(MapRelevance.Includes(Node(), Character(77)));
        Assert.Equal(MapRelevance.GatheringState.SkillUpsPossible, MapRelevance.Gathering(Node(), Character(77)));
        Assert.Equal(MapRelevance.GatheringState.NoSkillUps, MapRelevance.Gathering(Node(), Character(100)));
        Assert.Equal(MapRelevance.GatheringState.NoSkillUps, MapRelevance.Gathering(Node(required: 65, trivial: 165), Character(75, 75)));
        Assert.False(MapRelevance.Includes(Node(required: 125, trivial: 225), Character(77)));
        Assert.False(MapRelevance.Includes(Node("Herbalism"), Character(77)));
        Assert.False(MapRelevance.Includes(Node(), null));
        Assert.False(MapRelevance.Includes(Node() with { GatheringNoSkillUpAt = null }, Character(77)));
        Assert.False(MapRelevance.Includes(Node(), Character(77, 0)));
    }
    [Fact]
    public void OtherFactionClassAndLevelRestrictedPinsAreHidden()
    {
        var pin = new MapPoi("p", 1432, "Service", "Trainer", .3, .4, "Test", ClassToken: "PALADIN", NextStep: true);
        var player = Character(77) with { AdviceMapPins = [pin], Advice = new(NextSteps: "1. Train at the planned stop.") };
        Assert.True(MapRelevance.Includes(pin, player));
        Assert.False(MapRelevance.Includes(pin with { Faction = "Horde" }, player));
        Assert.False(MapRelevance.Includes(pin with { ClassToken = "MAGE" }, player));
        Assert.False(MapRelevance.Includes(pin with { MinimumLevel = 20 }, player));
        Assert.False(MapRelevance.Includes(pin with { MaximumLevel = 10 }, player));
        Assert.False(MapRelevance.Includes(pin with { RequiredSkillId = 182 }, player));
        Assert.True(MapRelevance.Includes(pin with { Faction = "Alliance", ClassToken = "PALADIN", MinimumLevel = 10 }, player));
    }
}
