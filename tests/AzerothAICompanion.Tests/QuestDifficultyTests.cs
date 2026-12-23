using System.Drawing;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestDifficultyTests
{
    [Fact]
    public void FailedAttemptOverridesCountersAndClearsOnRetry()
    {
        var data = JsonNode.Parse("""{"active":[{"id":42,"title":"Trial","level":15,"requiresGroup":false,"failed":true,"complete":true,"objectives":[{"finished":true}]},{"id":43}]}""")!.AsObject();
        var state = new CharacterState { Sections = new() { ["quests"] = new("available",1000,data) } };
        JsonNode Index() => System.Text.Json.JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state), Protocol.Json)!["quests"]!;
        state.Sections["character"] = new("available",1000,new JsonObject { ["level"] = 15 });
        Assert.Empty(ObjectivePlanner.Refresh(state,1000).Plan.Steps);
        var index = Index();
        Assert.Contains("retry", System.Text.Json.JsonSerializer.Serialize(QuestDifficulty.PlanningContext(state), Protocol.Json));
        Assert.True(index[0]!["failed"]!.GetValue<bool>());
        Assert.False(index[0]!["readyToTurnIn"]!.GetValue<bool>());
        Assert.False(index[0]!["observedObjectiveProgress"]!.GetValue<bool>());
        Assert.Contains("Failed", index[0]!["objectiveAction"]!.ToString());
        Assert.Null(index[1]!["failed"]);
        data["active"]![0]!["failed"] = false;
        Assert.True(Index()[0]!["readyToTurnIn"]!.GetValue<bool>());
        Assert.Single(ObjectivePlanner.Refresh(state,1001).Plan.Steps);
    }

    [Theory]
    [InlineData(12, QuestDifficulty.Band.Easy)]
    [InlineData(14, QuestDifficulty.Band.Suitable)]
    [InlineData(15, QuestDifficulty.Band.Suitable)]
    [InlineData(16, QuestDifficulty.Band.Suitable)]
    [InlineData(17, QuestDifficulty.Band.Challenging)]
    [InlineData(18, QuestDifficulty.Band.Challenging)]
    [InlineData(19, QuestDifficulty.Band.TooHardSolo)]
    [InlineData(30, QuestDifficulty.Band.TooHardSolo)]
    public void ConservativeSoloBandsAtLevelFifteen(int quest, QuestDifficulty.Band expected)
    { Assert.Equal(expected, QuestDifficulty.Classify(15, quest, false)); }

    [Fact]
    public void GroupRequirementsAndUnknownLevelsNeverImplyAnOrdinarySoloQuest()
    {
        Assert.Equal(QuestDifficulty.Band.TooHardSolo, QuestDifficulty.Classify(15, 12, true));
        Assert.Equal(QuestDifficulty.Band.Unknown, QuestDifficulty.Classify(15, null, false));
        Assert.Equal(Color.Red, MapCanvas.QuestColor(QuestDifficulty.Band.TooHardSolo));
        Assert.Equal(Color.DarkOrange, MapCanvas.QuestColor(QuestDifficulty.Band.Challenging));
        var character = new CharacterState { Sections = new()
        {
            ["character"] = new("available",1000,JsonNode.Parse("""{"level":15}""")!.AsObject()),
            ["quests"] = new("available",1000,JsonNode.Parse("""{"active":[{"id":255,"title":"Mercenaries","level":19,"requiresGroup":true},{"id":2038,"title":"Bingles' Missing Supplies","level":15}]}""")!.AsObject())
        } };
        var elite = new MapPoi("quest:255",1432,"Area","Quest",.4,.4,"Fixture",MinimumLevel:10);
        var assessed=QuestDifficulty.Assess(elite,character);
        Assert.Equal(19,assessed.Level); Assert.True(assessed.RequiresGroup); Assert.Equal(QuestDifficulty.Band.TooHardSolo,assessed.Difficulty);
        Assert.True(assessed.GroupKnown);
        Assert.Equal(QuestDifficulty.Band.Suitable,QuestDifficulty.Assess(elite with { Id="other",QuestId=2038,Geometry="Path",ShapePoints=[new(.4,.4),new(.5,.5)] },character).Difficulty);
        Assert.Equal(QuestDifficulty.Band.Unknown,QuestDifficulty.Assess(elite with { Id="unknown",MinimumLevel=10 },character).Difficulty);
        Assert.False(QuestDifficulty.Assess(elite with { Id="unknown",MinimumLevel=10 },character).GroupKnown);
    }

    [Fact]
    public void CollectorPreservesLevelEliteAndSuggestedGroupWithoutLosingQuestsWhenOptionalTagFails()
    {
        var lua=AddonTests.Runtime(); var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            Enum={QuestTag={Group=1,Dungeon=81}}
            C_QuestLog={GetNumQuestLogEntries=function() return 2 end,
                GetInfo=function(index) return {questID=index,title='Quest',level=index==1 and 19 or 15,suggestedGroup=index==1 and 3 or 0} end,
                GetQuestTagInfo=function(id) if id==1 then return {tagID=1,isElite=true,tagName='Elite'} end return nil end}
            local quests=A.collectors.quests().active
            assert(quests[1].failed==nil)
            C_QuestLog.IsFailed=function(id) return id==1 end
            quests=A.collectors.quests().active
            assert(quests[1].failed==true and quests[2].failed==false)
            C_QuestLog.IsFailed=function() error('Unavailable') end
            assert(A.collectors.quests().active[1].failed==nil)
            assert(quests[1].level==19 and quests[1].suggestedGroup==3 and quests[1].requiresGroup)
            assert(quests[2].level==15 and quests[2].requiresGroup==false)
            C_QuestLog.GetQuestTagInfo=function() error('Unavailable') end
            assert(#A.collectors.quests().active==2)
            """);
    }
}
