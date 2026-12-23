using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class ReloadValuePatchTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds=1001;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private static Script Reload(bool budgeted=false)
    {
        var lua=VisualDeltaTests.Runtime();
        var random=new Random(481);
        string Text() {var bytes=new byte[120];random.NextBytes(bytes);return Convert.ToHexString(bytes);}
        var slots=new JsonArray(Enumerable.Range(1,19).Select(slot=>(JsonNode)new JsonObject
        {
            ["slot"]=slot,["annotation"]="Observed item",
            ["tooltip"]=new JsonArray(Enumerable.Range(0,12).Select(line=>(JsonNode)new JsonObject
                {["left"]=Text()}).ToArray())
        }).ToArray());
        var sections=ContextTests.Update().Sections;
        sections["equipment"]=new("available",1000,new(){["slots"]=slots});
        sections["quests"]=new("available",1000,new(){["active"]=new JsonArray(Enumerable.Range(1,60)
            .Select(id=>(JsonNode)new JsonObject{["id"]=id,["title"]=Text(),["complete"]=false}).ToArray())});
        sections["travel"]=new("partial",1000,new(){["hearthstone"]=new JsonObject
            {["observedAt"]=1000,["currentTime"]=1000,["remainingSeconds"]=60,["readyAt"]=1060,["cooldownKnown"]=true}});
        var baseline=new ObservationExport(2,"Player-test","session","disk",1000,sections,
            [new(1,"session_ended","reload",1000)],new("available",1000,new()
                {["mapId"]=1432,["zone"]="Fixture zone",["x"]=.2,["y"]=.3,["facing"]=1}),false,CollectorRevision:10);
        lua.Globals["source"]=JsonSerializer.Serialize(baseline,Protocol.Json);
        lua.DoString("""
            clock=1001;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=2}
            value=A.Json.decode(source);saved=A.Json.encode(value)
            A.VisualContext.UseSavedSnapshot(saved)
            value.observedAt=clock;value.exportId='after-reload';value.collectorRevision=11
            for _,section in pairs(value.sections)do section.observedAt=clock end
            local quests=value.sections.quests.data.active
            for i=1,math.floor(#quests/2)do quests[i],quests[#quests-i+1]=quests[#quests-i+1],quests[i]end
            value.sections.travel.data.hearthstone.observedAt=clock
            value.sections.travel.data.hearthstone.currentTime=clock
            value.sections.travel.data.hearthstone.remainingSeconds=59
            value.sections.equipment.data.slots[1].tooltip[1].left='Temporary effect: 59 sec'
            value.telemetry.observedAt=clock;value.telemetry.data.x=.8;value.telemetry.data.y=.9;value.telemetry.data.facing=2
            value.events[2]={sequence=2,kind='session_started',key='reload',observedAt=clock}
            """);
        if(budgeted)lua.DoString("A.VisualContext.Queue(value);for i=1,10000 do A.VisualContext.Update()end");
        else lua.DoString("A.VisualContext.Prepare(value)");
        return lua;
    }
    private static VisualContextPacket Packet(Script lua,string expression="A.VisualContext.NextPacket(false,true)")
    {
        var table=lua.DoString("return "+expression).Table;
        Assert.NotNull(table);
        return VisualContextPacket.Decode(Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray())!;
    }
    private static VisualContextDelta Delta(VisualContextPacket page)=>JsonSerializer.Deserialize<VisualContextDelta>(
        VisualContextCompression.Decode(page.Payload,page.Encoding),Protocol.Json)!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReloadWithReorderedQuestsAndOneTooltipChangeIsOneCompleteSmallUpdate(bool budgeted)
    {
        var lua=Reload(budgeted);var saved=lua.Globals.Get("saved").String;
        var page=Packet(lua);Assert.Equal(1,page.PageCount);Assert.InRange(page.Payload.Length,1,700);
        Assert.True(page.IsDelta);Assert.Equal(VisualContextEncoding.Zlib,page.Encoding);
        var delta=Delta(page);Assert.Equal(8,delta.SchemaVersion);Assert.Empty(delta.Sections);
        var patches=Assert.Single(delta.SectionPatches!);Assert.Equal("equipment",patches.Key);
        Assert.Equal(2,patches.Value.Count);
        Assert.Contains(patches.Value,p=>p.Path.SequenceEqual(new[]{"data","slots","0","tooltip","0","left"}));
        Assert.Equal(2,Assert.Single(delta.Events).Sequence);Assert.False(delta.ReplaceMap);
        // Saved mode never emits a partial-section revision that moves the complete-context barrier.
        Assert.True(lua.DoString("return A.VisualContext.NextChangedPacket(false)==nil").Boolean);
        var assembler=new VisualContextAssembler(new Clock());Assert.Null(assembler.SeedSavedSnapshot(saved));
        var restored=assembler.Accept(page,["Player-test"],true);Assert.NotNull(restored);
        Assert.False(restored.IsPartialChange);Assert.Equal(11,restored.CollectorRevision);
        Assert.Equal("Temporary effect: 59 sec",restored.Sections["equipment"].Data!["slots"]![0]!["tooltip"]![0]!["left"]!.GetValue<string>());
        Assert.Equal(1000,restored.Sections["quests"].ObservedAt);Assert.Equal(1000,restored.Sections["travel"].ObservedAt);
        Assert.Equal(1000,restored.Sections["zone"].ObservedAt);Assert.Null(restored.Telemetry);
        Assert.False(restored.Sections["zone"].Data!.ContainsKey("x"));Assert.False(restored.Sections["zone"].Data!.ContainsKey("facing"));
        Assert.Equal(saved,lua.Globals.Get("saved").String);
        var notice=PriorityEventNotice.Read(Packet(lua,"A.VisualContext.NextEventPacket(false)"),1001);
        var state=new CharacterState{SessionId=restored.SessionId,CollectorRevision=restored.CollectorRevision,
            History=restored.Events.Select(e=>new HistoricalEvent(restored.SessionId,e,1001)).ToList(),PriorityNotice=notice};
        Assert.False(PriorityScheduling.ContextPending(state));
        Assert.Equal(VisualLocationPacket.Checksum(Encoding.UTF8.GetBytes(saved)),page.BaseHash);
    }

    [Fact]
    public void CumulativePatchSupportsPropertyRemovalAndReturningToFileValuesWithoutPreviousPackets()
    {
        var lua=Reload();var saved=lua.Globals.Get("saved").String;
        lua.DoString("""
            value.sections.equipment.data.slots[2].annotation=nil
            value.sections.equipment.data.slots[3].newFact={known=true}
            A.state.version=1;A.VisualContext.Prepare(value)
            """);
        var page=Packet(lua);var delta=Delta(page);
        Assert.Contains(delta.SectionPatches!["equipment"],p=>p.Remove);
        var clock=new Clock();var assembler=new VisualContextAssembler(clock);
        Assert.Null(assembler.Accept(page,["Player-test"],true));
        var restored=assembler.SeedSavedSnapshot(saved);Assert.NotNull(restored);
        Assert.Null(restored.Sections["equipment"].Data!["slots"]![1]!["annotation"]);
        Assert.True(restored.Sections["equipment"].Data!["slots"]![2]!["newFact"]!["known"]!.GetValue<bool>());
        lua.DoString("""
            clock=1002;value.observedAt=clock;value.exportId='returned';value.collectorRevision=12;A.state.version=2
            value.sections.equipment=A.Json.decode(saved).sections.equipment
            A.VisualContext.Prepare(value)
            """);
        clock.Seconds=1002;var latest=Packet(lua);Assert.Empty(Delta(latest).SectionPatches!);
        restored=assembler.Accept(latest,["Player-test"],true);Assert.NotNull(restored);
        Assert.Equal(1000,restored.Sections["equipment"].ObservedAt);
        Assert.True(JsonNode.DeepEquals(ObservationProtocol.Read(saved).Sections["equipment"].Data,restored.Sections["equipment"].Data));
        // Starting Windows after missing all earlier changes needs only this exact file and latest packet.
        var restarted=new VisualContextAssembler(clock);Assert.Null(restarted.SeedSavedSnapshot(saved));
        Assert.NotNull(restarted.Accept(latest,["Player-test"],true));
    }

    [Fact]
    public void SavedHistoryDoesNotCreateAnotherPriorityNoticeWhileTheFileIsBeingDecoded()
    {
        var lua=Reload();
        lua.DoString("""
            value=A.Json.decode(saved);value.collectorRevision=11;value.exportId='same-history';value.observedAt=1001
            A.VisualContext.UseSavedSnapshot(saved);A.VisualContext.Queue(value)
            assert(A.VisualContext.NextEventPacket(false)==nil)
            for i=1,10000 do A.VisualContext.Update()end
            assert(A.VisualContext.NextEventPacket(false)==nil)
            """);
        var page=Packet(lua);Assert.Empty(Delta(page).Events);Assert.Empty(Delta(page).SectionPatches!);
    }

    [Fact]
    public void PatchesRequireTheExactSavedAnchorAndRejectInvalidPathsOrCompetingReplacements()
    {
        var lua=Reload();var saved=lua.Globals.Get("saved").String;
        var page=Packet(lua);var delta=Delta(page);var baseline=ObservationProtocol.Read(saved);
        ObservationExport Apply(VisualContextDelta candidate,bool file=true)=>VisualContextDelta.Apply(JsonSerializer.Serialize(candidate,Protocol.Json),baseline,file);
        Assert.Throws<ProtocolException>(()=>Apply(delta,false));
        Assert.Throws<ProtocolException>(()=>Apply(delta with{SchemaVersion=7}));
        Assert.Throws<ProtocolException>(()=>Apply(delta with{Sections=new(){["equipment"]=baseline.Sections["equipment"]}}));
        Assert.Throws<ProtocolException>(()=>Apply(delta with{RemovedSections=["equipment"]}));
        foreach(var path in new[]{Array.Empty<string>(),new[]{"events"},new[]{"data","missing","child"},
            new[]{"data","slots","-1"},new[]{"data","slots","019"},new[]{"data","slots","19"},
            Enumerable.Repeat("data",33).ToArray()})
            Assert.Throws<ProtocolException>(()=>Apply(delta with{SectionPatches=new(){["equipment"]=[new(path,Value:JsonValue.Create(1))]}}));
        var duplicate=new VisualContextPatch(["data","slots","0","annotation"],Value:JsonValue.Create("changed"));
        Assert.Throws<ProtocolException>(()=>Apply(delta with{SectionPatches=new(){["equipment"]=[duplicate,duplicate]}}));
        Assert.Throws<ProtocolException>(()=>Apply(delta with{SectionPatches=new(){["equipment"]=Enumerable.Repeat(duplicate,1025).ToList()}}));
        Assert.Throws<ProtocolException>(()=>Apply(delta with{SectionPatches=new(){["other"]=[duplicate]}}));
        Assert.True(JsonNode.DeepEquals(ObservationProtocol.Read(saved).Sections["equipment"].Data,baseline.Sections["equipment"].Data));
    }
}
