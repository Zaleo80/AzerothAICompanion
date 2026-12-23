using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class VisualDeltaTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds=1002;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private static List<VisualContextPacket> Pages(string json,long observed,bool delta=false,uint baseHash=0)
    {
        var encoded=VisualContextCompression.Encode(Encoding.UTF8.GetBytes(json));
        var count=(ushort)((encoded.Length+1023)/1024);
        return Enumerable.Range(0,count).Select(i=>new VisualContextPacket(VisualLocationPacket.HashCharacter("Player-test"),
            VisualLocationPacket.Checksum(encoded),observed,1002,encoded.Length,(ushort)i,count,encoded.Skip(i*1024).Take(1024).ToArray(),false,delta,baseHash)).ToList();
    }
    [Fact]
    public void DeltaWaitsForExactBaselineAndRecoversOutOfOrderWithoutLosingEventsOrUnchangedSections()
    {
        var baseline=new ObservationExport(2,"Player-test","session","base",1000,ContextTests.Update().Sections,
            [new(1,"quest_accepted","1",1000)],null,false);
        var full=Pages(JsonSerializer.Serialize(baseline,Protocol.Json),1000);
        var delta=new VisualContextDelta(3,"delta","Player-test","session","new","base",1001,
            new(){["quests"]=new("available",1001,new(){["active"]=new JsonArray()})},[],[new(2,"quest_objectives_completed","1",1001)],false);
        var pages=Pages(JsonSerializer.Serialize(delta,Protocol.Json),1001,true,full[0].TransferHash);
        var assembler=new VisualContextAssembler(new Clock());
        foreach(var page in pages.AsEnumerable().Reverse())
        { Assert.Equal(page.Encode(),VisualContextPacket.Decode(page.Encode())!.Encode()); Assert.Null(assembler.Accept(page,["Player-test"])); }
        ObservationExport? result=null;
        foreach(var page in full.AsEnumerable().Reverse()) result=assembler.Accept(page,["Player-test"]);
        Assert.NotNull(result); Assert.Equal("new",result.ExportId); Assert.Equal(2,result.Events.Count);
        Assert.True(result.Sections.ContainsKey("client")); Assert.Empty(result.Sections["quests"].Data!["active"]!.AsArray());
        Assert.Null(assembler.Accept(pages[0],["Player-test"]));
        Assert.Throws<ProtocolException>(()=>VisualContextDelta.Apply(JsonSerializer.Serialize(delta with{BaseExportId="wrong"},Protocol.Json),baseline));
        Assert.Throws<ProtocolException>(()=>VisualContextDelta.Apply(JsonSerializer.Serialize(delta with{Events=[new(1,"rewritten","1",1001)]},Protocol.Json),baseline));
        assembler.Clear(); foreach(var page in pages) Assert.Null(assembler.Accept(page,["Player-test"]));
    }

    [Fact]
    public void IncompleteRecoveryBaselineSurvivesChangingPartiallyReceivedDeltas()
    {
        var clock = new Clock();
        var random = new byte[12000]; new Random(42).NextBytes(random);
        var sections = ContextTests.Update().Sections;
        sections["fixture"] = new("available",1000,new(){["data"]=Convert.ToHexString(random)});
        sections["character"] = new("available",1000,new(){["level"]=17});
        var baseline = new ObservationExport(2,"Player-test","session","baseline",1000,sections,[],null,false);
        var full = Pages(JsonSerializer.Serialize(baseline,Protocol.Json),1000);
        Assert.True(full.Count>4);
        var assembler = new VisualContextAssembler(clock);
        Assert.Null(assembler.Accept(full[0],["Player-test"]));
        for(var revision=1;revision<=8;revision++)
        {
            var delta = new VisualContextDelta(3,"delta","Player-test","session","delta-"+revision,"baseline",1001,
                new(){["character"]=new("available",1001,new(){["level"]=18,["fixture"]=Convert.ToHexString(random)})},[],
                [new(1,"level_changed","level",1001,null,JsonValue.Create(18))],false);
            var pages=Pages(JsonSerializer.Serialize(delta,Protocol.Json),1001,true,full[0].TransferHash);
            Assert.True(pages.Count>1);
            // A missed display frame leaves an incomplete delta while newer changes arrive.
            Assert.Null(assembler.Accept(pages[0],["Player-test"]));
        }
        var latestDelta=new VisualContextDelta(3,"delta","Player-test","session","latest","baseline",1002,
            new(){["character"]=new("available",1002,new(){["level"]=18})},[],
            [new(1,"level_changed","level",1001,null,JsonValue.Create(18))],false);
        foreach(var page in Pages(JsonSerializer.Serialize(latestDelta,Protocol.Json),1002,true,full[0].TransferHash))
            Assert.Null(assembler.Accept(page,["Player-test"]));
        ObservationExport? recovered=null;
        foreach(var page in full.Skip(1)) recovered=assembler.Accept(page,["Player-test"]);
        Assert.NotNull(recovered);
        Assert.Equal(18,recovered.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Single(recovered.Events);
        Assert.Equal("latest",recovered.ExportId);
    }

    internal static MoonSharp.Interpreter.Script Runtime()
    {
        var root=Path.Combine(TestRepository.Root, "addon/AzerothAICompanion_Collector");
        var lua=AddonTests.Runtime();
        // MoonSharp's default string.byte uses ASCII and maps 0xFF to '?'. WoW Lua strings are byte strings.
        lua.Globals.Get("string").Table.Set("byte",MoonSharp.Interpreter.DynValue.NewCallback((_,args)=>
        {
            var value=args[0].String; var start=args.Count>1?(int)args[1].Number:1;
            var end=args.Count>2?(int)args[2].Number:start;
            if(start<0) start=value.Length+start+1; if(end<0) end=value.Length+end+1;
            return MoonSharp.Interpreter.DynValue.NewTuple(Enumerable.Range(Math.Max(1,start),Math.Max(0,Math.Min(end,value.Length)-Math.Max(1,start)+1))
                .Select(i=>MoonSharp.Interpreter.DynValue.NewNumber((byte)value[i-1])).ToArray());
        }));
        Assert.Equal(255,lua.DoString("return string.byte(string.char(255))").Number);
        foreach(var file in new[]{"Lib/LibDeflate.lua","VisualContext.lua","VisualLocation.lua"}) lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,file)));
        return lua;
    }
    private static VisualContextPacket Packet(MoonSharp.Interpreter.Script lua)
    {
        lua.DoString("bytes=A.VisualContext.NextPacket(false)");
        var table=lua.Globals.Get("bytes").Table;
        return VisualContextPacket.Decode(Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray())!;
    }
    [Fact]
    public void LuaQuestDeltaIsSmallerThanFullAndPositionOnlyDoesNotCreateAnotherTransfer()
    {
        var lua=Runtime();
        lua.DoString("""
            clock=1000; time=function() return clock end
            local compressor=A.VisualContext.Compress
            A.VisualContext.Compress=function(input) sourceFull=input; return compressor(input) end
            A.state={visualLocationEnabled=true,collectContext=true,version=1,collectorSequence=1}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',observedAt=1000,
                sections={client={status='available',observedAt=1000,data={flavor='Forever',version='1.60.1',build='71139'}},
                    quests={status='available',observedAt=1000,data={active={{id=1,complete=false}}}},
                    bulk={status='available',observedAt=1000,data={rows={}}}},
                events={{sequence=1,kind='quest_accepted',key='1',observedAt=1000}},blocked=false,
                telemetry={status='available',observedAt=1000,data={zone='Test',mapId=1432,x=.2,y=.3}}}
            for i=1,2000 do value.sections.bulk.data.rows[i]='Observed item number '..i end
            A.VisualContext.Prepare(value); bytes=A.VisualContext.NextPacket(false)
            """);
        VisualContextPacket Packet()
        {
            var table=lua.Globals.Get("bytes").Table;
            return VisualContextPacket.Decode(Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray())!;
        }
        var full=Packet(); var assembler=new VisualContextAssembler(new Clock());
        var fullBytes=new List<byte>(full.Payload);
        Assert.Null(assembler.Accept(full,["Player-test"]));
        ObservationExport? baselineResult=null;
        for(var i=1;i<full.PageCount;i++) {lua.DoString("bytes=A.VisualContext.NextPacket(false)"); var next=Packet(); fullBytes.AddRange(next.Payload); baselineResult=assembler.Accept(next,["Player-test"]);}
        var decodedFull=Encoding.UTF8.GetString(VisualContextCompression.Decode(fullBytes.ToArray()));
        Assert.Equal(VisualContextCompression.Encode(Encoding.UTF8.GetBytes(lua.Globals.Get("sourceFull").String)),fullBytes.ToArray());
        Assert.Equal(lua.Globals.Get("sourceFull").String,decodedFull);
        Assert.True(baselineResult is not null,$"Initial baseline failed: {full.PageCount} pages");
        lua.DoString("""
            clock=1001; value.observedAt=clock; value.exportId='next'; value.sections.quests.data.active[1].complete=true
            value.events[2]={sequence=2,kind='quest_objectives_completed',key='1',observedAt=clock}
            A.state.collectorSequence=2; A.visualQuestRevision=1; A.VisualContext.Prepare(value)
            """);
        ObservationExport? update=null; VisualContextPacket? change=null;
        for(var i=0;i<16 && update is null;i++)
        {
            lua.DoString("bytes=A.VisualContext.NextPacket(false)"); var page=Packet();
            if(page.IsDelta) change=page;
            update=assembler.Accept(page,["Player-test"]);
        }
        Assert.True(change is not null,$"No delta after baseline of {full.PageCount} pages");
        Assert.True(update is not null,$"Delta could not reconstruct baseline: {change.PageCount} pages, base {change.BaseHash}/{full.TransferHash}");
        Assert.True(change.TotalBytes<full.TotalBytes/4);
        Assert.True(update.Sections["quests"].Data!["active"]![0]!["complete"]!.GetValue<bool>());
        Assert.Equal(2,update.Events.Count); Assert.Null(update.Telemetry);
        lua.DoString("clock=1002; value.telemetry.data.x=.9; value.telemetry.data.y=.8; A.VisualContext.Prepare(value)");
        for(var i=0;i<8;i++)
        {
            lua.DoString("bytes=A.VisualContext.NextPacket(false)"); var page=Packet();
            Assert.True(page.TransferHash==full.TransferHash || page.TransferHash==change.TransferHash);
        }
    }

    private sealed class Advisor : IAdvisor
    {
        internal CharacterState? Captured;
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        {Captured=state; return Task.FromResult(new Recommendation("Updated",[],"fake",Advice:new("Visit the trainer.","","")));}
    }

    [Fact]
    public async Task StartupPrioritizesFullBaselineAndRepeatsMissingPagesBeforeReplacingItSoLevelAndTurnInReachAutomaticAdvice()
    {
        var lua=Runtime(); var clock=new Clock{Seconds=1000};
        lua.DoString("""
            clock=1000; time=function() return clock end
            A.state={visualLocationEnabled=true,collectContext=true,version=1,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',observedAt=clock,
                sections={client={status='available',observedAt=clock,data={flavor='Forever',version='1.60.1',build='71139'}},
                    character={status='available',observedAt=clock,data={level=15}},
                    quests={status='available',observedAt=clock,data={active={{id=1578,title='Supplying the Front',level=12,complete=true,requiresGroup=false}}}},
                    bulk={status='available',observedAt=clock,data={rows={}}}},events={},blocked=false}
            for i=1,2000 do value.sections.bulk.data.rows[i]='Observed item '..i end
            A.VisualContext.Prepare(value)
            """);
        var first=Packet(lua); Assert.True(first.PageCount>3);
        var assembler=new VisualContextAssembler(clock); Assert.Null(assembler.Accept(first,["Player-test"]));
        lua.DoString("""
            clock=1001; value.exportId='after-level'; value.observedAt=clock
            value.sections.character={status='available',observedAt=clock,data={level=16}}
            value.sections.quests={status='available',observedAt=clock,data={active={}}}
            value.events={{sequence=1,kind='quest_turned_in',key='1578',observedAt=clock},
                {sequence=2,kind='level_changed',key='level',observedAt=clock,current=16}}
            A.state.version=2; A.state.collectorSequence=2; A.VisualContext.Prepare(value)
            """);
        clock.Seconds=1001;
        for(var i=1;i<first.PageCount;i++)
        {
            var page=Packet(lua); Assert.False(page.IsDelta); Assert.Equal(first.TransferHash,page.TransferHash);
            if(i!=1) Assert.Null(assembler.Accept(page,["Player-test"])); // One missed page must be recoverable.
        }
        lua.DoString("clock=1061; value.exportId='new-periodic'; value.observedAt=clock; A.VisualContext.Prepare(value)");
        clock.Seconds=1061;
        ObservationExport? recovered=null;
        for(var i=0;i<first.PageCount*3 && recovered is null;i++)
        {
            var page=Packet(lua);
            if(!page.IsDelta) Assert.Equal(first.TransferHash,page.TransferHash); // Do not discard the incomplete receiver baseline.
            recovered=assembler.Accept(page,["Player-test"]);
        }
        Assert.NotNull(recovered); Assert.Equal(16,recovered.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Empty(recovered.Sections["quests"].Data!["active"]!.AsArray()); Assert.Equal(2,recovered.Events.Count);
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-events-"+Guid.NewGuid());
        try
        {
            var store=new SqliteCharacterStore(directory); var provider=new Advisor();
            var engine=new ObservationEngine(store,provider,clock);
            var state=await engine.ImportAsync(recovered,default);
            Assert.Null(provider.Captured); Assert.Equal(2,state.PendingEvents.Count); Assert.Empty(state.Plan.Steps);
            Assert.False(ObservationEngine.AutomaticReady(state,clock.Seconds));
            clock.Seconds+=60; Assert.True(ObservationEngine.AutomaticReady(state,clock.Seconds));
            await engine.AskAsync(state.CharacterId,"Reassess key gameplay changes",null,true,default);
            Assert.Equal(16,provider.Captured!.Sections["character"].Data!["level"]!.GetValue<int>());
            Assert.Empty(provider.Captured.Sections["quests"].Data!["active"]!.AsArray());
            Assert.Empty((await store.LoadAsync(state.CharacterId,default))!.PendingEvents);
        }
        finally {if(Directory.Exists(directory)) Directory.Delete(directory,true);}
    }
}
