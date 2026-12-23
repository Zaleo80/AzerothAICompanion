using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class AddonPerformanceTests
{
    private static string Root => TestRepository.Root;
    private static void Load(Script lua, string file) => lua.Call(lua.Globals.Get("module"),
        File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));

    [Fact]
    public void PositionTicksReuseValidatedSnapshotButExportFreshPositionAndNewEvents()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            clock=1000; x=.2; inspected=0
            time=function() return clock end; UnitGUID=function() return 'Player-test' end
            issecretvalue=function(value) inspected=inspected+1; return value==restricted end
            restricted=function() end
            SlashCmdList={}
            function CreateFrame() rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            A.collectors.location=function()return {mapId=1432,x=x,y=.3}end
            A.Collect=function()
                local rows={}; for i=1,2000 do rows[i]={id=i,name='Observed item '..i} end
                A.sections={bulk={status='available',observedAt=clock,data={rows=rows}}}
            end
            """);
        Load(lua, "CollectorCore.lua");
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export');assert(inspected>10000)
            inspected=0;clock=1001;x=.7;rootFrame.OnUpdate(rootFrame,1)
            assert(inspected<250, 'Position tick walked the observation tree again: '..inspected)
            local value=A.Json.decode(AzerothAICompanionExport)
            assert(value.telemetry.data.x==.7 and value.telemetry.observedAt==1001)
            assert(#value.sections.bulk.data.rows==2000 and value.sections.bulk.observedAt==1000)
            clock=1002;rootFrame.OnEvent(rootFrame,'QUEST_ACCEPTED',123);rootFrame.OnUpdate(rootFrame,1)
            value=A.Json.decode(AzerothAICompanionExport)
            assert(#value.events==2 and value.events[2].kind=='quest_accepted')
            local previous=AzerothAICompanionExport
            A.sections.bulk={status='available',observedAt=clock,data={newValue=restricted}}
            clock=1003;rootFrame.OnUpdate(rootFrame,1)
            assert(AzerothAICompanionExport==previous and A.diagnostics.export~=nil)
            """);
    }

    [Fact]
    public void FrequentEventBurstsRefreshRelevantCollectorsAndRetainTheFullRefreshAndMilestones()
    {
        var lua = AddonTests.Runtime();
        Load(lua, "Collectors.lua");
        lua.DoString("""
            clock=1000;money=10;rank=1;bulkCalls=0;characterCalls=0;professionCalls=0
            time=function()return clock end;UnitGUID=function()return 'Player-test'end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            A.collectors={
                location=function()return {mapId=1432,x=.2,y=.3}end,
                character=function()characterCalls=characterCalls+1;return {moneyCopper=money}end,
                legacy=function()bulkCalls=bulkCalls+1;return {observed='Retain all data'}end,
                professions=function()professionCalls=professionCalls+1;return {observedSkillLines={{skillId=1,rank=rank,maximumRank=2}}}end}
            """);
        Load(lua, "CollectorCore.lua");
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export');assert(bulkCalls==1 and characterCalls==1)
            money=11;for i=1,100 do rootFrame.OnEvent(rootFrame,'PLAYER_MONEY') end
            rootFrame.OnEvent(rootFrame,'UNIT_SPELLCAST_SUCCEEDED','target')
            clock=1001;rootFrame.OnUpdate(rootFrame,1)
            assert(bulkCalls==1 and characterCalls==2)
            local data=A.Json.decode(AzerothAICompanionExport)
            assert(data.sections.character.data.moneyCopper==11 and data.sections.legacy.observedAt==1000)
            rank=2;for i=1,100 do rootFrame.OnEvent(rootFrame,'SKILL_LINES_CHANGED') end
            assert(professionCalls==1)
            clock=1002;rootFrame.OnUpdate(rootFrame,1)
            assert(bulkCalls==1 and professionCalls==2)
            data=A.Json.decode(AzerothAICompanionExport);assert(#data.events==2 and data.events[2].kind=='professions_milestone')
            clock=1060;rootFrame.OnUpdate(rootFrame,58)
            assert(bulkCalls==2 and professionCalls==3)
            """);
    }

    [Fact]
    public void ChangedContextCompressesOnlyTheDeltaBetweenRecoveryRefreshes()
    {
        var lua = VisualDeltaTests.Runtime();
        lua.DoString("""
            clock=1000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={character={status='available',observedAt=clock,data={level=17}}},events={},blocked=false}
            local compress=A.VisualContext.Compress; fullCount=0;deltaCount=0
            A.VisualContext.Compress=function(input)
                local data=A.Json.decode(input)
                if data.schemaVersion==2 then fullCount=fullCount+1 end
                if data.schemaVersion==3 then deltaCount=deltaCount+1 end
                return compress(input)
            end
            A.VisualContext.Prepare(value);A.VisualContext.NextPacket(false,true)
            clock=1001;value.observedAt=clock;value.exportId='changed';value.collectorRevision=2
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            A.state.version=1;A.VisualContext.Prepare(value)
            assert(fullCount==1 and deltaCount==1)
            clock=1061;value.observedAt=clock;value.exportId='recovery';A.VisualContext.Prepare(value)
            assert(fullCount==2)
            """);
    }

    [Fact]
    public void VisualCellsAreWrittenOnlyWhenTheirEncodedColorChanges()
    {
        var lua = VisualDeltaTests.Runtime();
        lua.DoString("""
            writes=0;textures={}
            frame={CreateTexture=function()
                local texture={SetSize=function()end,SetPoint=function()end,SetShown=function()end,
                    SetColorTexture=function(self,r,g,b,a) writes=writes+1;self.color={r,g,b,a} end}
                textures[#textures+1]=texture;return texture
            end}
            A.VisualContext.CreateDisplay(frame,0,0)
            local bytes={1,2,3,4,5,6}
            A.VisualContext.Render(bytes);assert(writes==A.VisualContext.columns*A.VisualContext.rows+6)
            local previous=writes;A.VisualContext.Render(bytes);assert(writes==previous)
            bytes[1]=255;A.VisualContext.Render(bytes);assert(writes==previous+3)
            local color=textures[9].color;assert(color[1]==1 and color[2]==1 and color[3]==0)
            A.VisualContext.Render(nil);assert(textures[1].color[3]==0 and textures[7].color[1]==0)
            previous=writes;A.VisualContext.Render(nil);assert(writes==previous)
            A.VisualContext.Render(bytes);assert(textures[1].color[3]>0 and textures[7].color[1]==1)
            """);
    }

    [Fact]
    public void QueuedCompressionYieldsBetweenFramesAndPreservesTheLatestEventBarrier()
    {
        var lua = VisualDeltaTests.Runtime();
        lua.DoString("""
            clock=1000;time=function()return clock end
            debugprofilestop=function()return 0 end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=1}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={bulk={status='available',observedAt=clock,data={rows={}}}},
                events={{sequence=1,kind='quest_accepted',observedAt=clock}},blocked=false}
            for i=1,2000 do value.sections.bulk.data.rows[i]='Observed item '..i end
            A.VisualContext.Queue(value);A.VisualContext.Update()
            assert(not A.workActive and A.VisualContext.NextPacket(false,true)==nil)
            assert(A.VisualContext.NextEventPacket(false)~=nil)
            local newer=A.Copy(value);newer.exportId='newer';newer.collectorRevision=2
            newer.events[2]={sequence=2,kind='level_changed',observedAt=clock}
            A.state.collectorSequence=2;A.VisualContext.Queue(newer)
            for i=1,1000 do A.VisualContext.Update() end
            bytes=A.VisualContext.NextPacket(false,true);assert(bytes~=nil)
            notice=A.VisualContext.NextEventPacket(false)
            assert(not A.workActive and A.diagnostics.visualContext==nil)
            """);
        var table = lua.Globals.Get("notice").Table;
        var packet = AzerothAICompanion.Core.VisualContextPacket.Decode(Enumerable.Range(1, table.Length)
            .Select(i => (byte)table.Get(i).Number).ToArray())!;
        Assert.Equal(2, AzerothAICompanion.Core.PriorityEventNotice.Read(packet, 1000).ContextRevision);
    }
}
