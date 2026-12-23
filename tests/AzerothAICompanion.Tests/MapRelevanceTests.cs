using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapRelevanceTests
{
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
