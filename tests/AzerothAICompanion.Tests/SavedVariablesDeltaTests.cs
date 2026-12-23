using System.Text;
using System.Text.Json;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class SavedVariablesDeltaTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds=20000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private static Script Runtime(bool largeChange=false)
    {
        var lua=VisualDeltaTests.Runtime();
        var baseline=new ObservationExport(2,"Player-saved","session","disk",1000,ContextTests.Update().Sections,
            Enumerable.Range(1,600).Select(i=>new GameplayEvent(i,"quest_accepted",i.ToString(),1000)).ToList(),
            new("available",1000,new(){["mapId"]=1432,["zone"]="Test zone",["x"]=.2,["y"]=.3}),false,
            new("available",1000,new(){["points"]=new System.Text.Json.Nodes.JsonArray()}),CollectorRevision:10);
        baseline.Sections["character"]=new("available",1000,new(){["level"]=17});
        var fixture=new byte[9000];new Random(73).NextBytes(fixture);
        baseline.Sections["bulk"]=new("available",1000,new(){["data"]=Convert.ToHexString(fixture)});
        lua.Globals["source"]=JsonSerializer.Serialize(baseline,Protocol.Json);
        lua.Globals["largeChange"]=largeChange;
        lua.DoString("""
            clock=20000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=601}
            value=A.Json.decode(source);saved=A.Json.encode(value)
            A.VisualContext.UseSavedSnapshot(saved)
            value.observedAt=clock;value.exportId='current';value.collectorRevision=11
            for _,section in pairs(value.sections)do section.observedAt=clock end
            value.map.observedAt=clock;value.telemetry.observedAt=clock
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            value.events[#value.events+1]={sequence=601,kind='session_started',observedAt=clock,key='login'}
            if largeChange then value.sections.bulk.data.data=value.sections.bulk.data.data:reverse()end
            local compress=A.VisualContext.Compress;fullCompressions=0
            A.VisualContext.Compress=function(input,legacy)
                if input:find('"schemaVersion":2',1,true)then fullCompressions=fullCompressions+1 end
                return compress(input,legacy)
            end
            local zlib=A.Deflate.CompressZlib;levels={}
            A.Deflate.CompressZlib=function(self,input,config)
                levels[#levels+1]=config.level;assert(config.level==1)
                return zlib(self,input,config)
            end
            A.VisualContext.Prepare(value)
            """);
        return lua;
    }
    private static VisualContextPacket Packet(Script lua)
    {
        var table=lua.DoString("return A.VisualContext.NextPacket(false,true)").Table;
        Assert.NotNull(table);
        return VisualContextPacket.Decode(Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray())!;
    }
    private static List<VisualContextPacket> Pages(Script lua)
    {
        var first=Packet(lua);var pages=new List<VisualContextPacket>{first};
        for(var i=1;i<first.PageCount;i++)pages.Add(Packet(lua));
        return pages;
    }

    [Fact]
    public void SenderUsesOnlyNewFactsAndEventsAgainstTheExactFileEvenHoursAfterReload()
    {
        var lua=Runtime();var saved=lua.Globals.Get("saved").String;
        var first=Packet(lua);
        Assert.Equal(VisualContextEncoding.Zlib,first.Encoding);Assert.True(first.IsDelta);Assert.Equal(1,first.PageCount);
        var json=Encoding.UTF8.GetString(VisualContextCompression.Decode(first.Payload,first.Encoding));
        var delta=JsonSerializer.Deserialize<VisualContextDelta>(json,Protocol.Json)!;
        Assert.Equal(8,delta.SchemaVersion);Assert.Equal("saved-delta",delta.Type);
        Assert.Equal("disk",delta.BaseExportId);Assert.Equal(VisualLocationPacket.Checksum(Encoding.UTF8.GetBytes(saved)),first.BaseHash);
        Assert.Equal(["character"],delta.Sections.Keys);Assert.Equal(601,Assert.Single(delta.Events).Sequence);
        Assert.False(delta.ReplaceMap);Assert.Null(delta.Map);
        var clock=new Clock();var assembler=new VisualContextAssembler(clock);
        Assert.Null(assembler.SeedSavedSnapshot(saved));
        var result=assembler.Accept(first,["Player-saved"],true);
        Assert.NotNull(result);Assert.Equal(601,result.Events.Count);Assert.Equal(18,result.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Equal(1000,result.Sections["bulk"].ObservedAt);Assert.Equal(1000,result.Map!.ObservedAt);
        Assert.Equal("Test zone",result.Sections["zone"].Data!["zone"]!.GetValue<string>());Assert.Null(result.Telemetry);
        Assert.False(result.Sections["zone"].Data!.ContainsKey("x"));
        lua.DoString("""
            clock=90000;value.observedAt=clock;value.exportId='later';value.collectorRevision=12;A.state.version=1
            value.sections.character={status='available',observedAt=clock,data={level=19}}
            A.VisualContext.Prepare(value)
            """);
        clock.Seconds=90000;var later=Packet(lua);
        Assert.Equal(first.BaseHash,later.BaseHash);Assert.Equal(1,later.PageCount);Assert.Equal(0,lua.Globals.Get("fullCompressions").Number);
        result=assembler.Accept(later,["Player-saved"],true);Assert.NotNull(result);Assert.Equal(12,result.CollectorRevision);
        Assert.Equal(19,result.Sections["character"].Data!["level"]!.GetValue<int>());
        // A Windows restart needs only the unchanged file plus the fresh cumulative update.
        var restarted=new VisualContextAssembler(clock);Assert.Null(restarted.SeedSavedSnapshot(saved));
        Assert.Equal(12,restarted.Accept(later,["Player-saved"],true)!.CollectorRevision);
        Assert.Throws<ProtocolException>(()=>VisualContextDelta.Apply(json,ObservationProtocol.Read(saved)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingPagesAndEitherFileArrivalOrderNeverApplyIncompleteOrUnmatchedUpdates(bool fileFirst)
    {
        var lua=Runtime(true);var saved=lua.Globals.Get("saved").String;var pages=Pages(lua);
        Assert.True(pages.Count>1);Assert.All(pages,p=>Assert.Equal(VisualContextEncoding.Zlib,p.Encoding));
        var clock=new Clock();var assembler=new VisualContextAssembler(clock);
        if(fileFirst)Assert.Null(assembler.SeedSavedSnapshot(saved));
        foreach(var page in pages.Skip(1).Reverse())Assert.Null(assembler.Accept(page,["Player-saved"],true));
        var result=assembler.Accept(pages[0],["Player-saved"],true);
        if(!fileFirst)
        {
            Assert.Null(result);Assert.Null(assembler.SeedSavedSnapshot(saved+" "));
            result=assembler.SeedSavedSnapshot(saved);
        }
        Assert.NotNull(result);Assert.Equal(11,result.CollectorRevision);Assert.Equal(601,result.Events.Count);
        Assert.Null(assembler.Accept(pages[0],["Player-saved"],true));
        assembler.Clear();Assert.Null(assembler.Accept(pages[0],[],true));
        clock.Seconds=20361;Assert.Null(assembler.SeedSavedSnapshot(saved));
        foreach(var page in pages)Assert.Null(assembler.Accept(page with {EmittedAt=clock.Seconds},["Player-saved"],true));
    }

    [Fact]
    public void NextSavedExportBecomesTheAnchorAndPreviouslySavedEventsStopCrossingTheStrip()
    {
        var lua=Runtime();var first=Packet(lua);
        lua.DoString("""
            saved=A.Json.encode(value);A.VisualContext.UseSavedSnapshot(saved)
            clock=20001;value.observedAt=clock;value.exportId='after-next-save';value.collectorRevision=12
            value.events[#value.events+1]={sequence=602,kind='level_changed',observedAt=clock,key='19'}
            value.sections.character={status='available',observedAt=clock,data={level=19}}
            A.VisualContext.Prepare(value)
            """);
        var next=Packet(lua);Assert.NotEqual(first.BaseHash,next.BaseHash);
        var saved=lua.Globals.Get("saved").String;
        var delta=JsonSerializer.Deserialize<VisualContextDelta>(VisualContextCompression.Decode(next.Payload,next.Encoding),Protocol.Json)!;
        Assert.Equal(602,Assert.Single(delta.Events).Sequence);Assert.Equal("current",delta.BaseExportId);
        var assembler=new VisualContextAssembler(new Clock{Seconds=20001});
        Assert.Null(assembler.SeedSavedSnapshot(saved));
        var result=assembler.Accept(next,["Player-saved"],true);
        Assert.NotNull(result);Assert.Equal(602,result.Events.Count);Assert.Equal(12,result.CollectorRevision);
    }

    [Fact]
    public void OldStructuralFileCannotRefreshAnExpiredWaitingDeltaOrForgeItsIdentity()
    {
        var lua=Runtime();var saved=lua.Globals.Get("saved").String;var packet=Packet(lua);var clock=new Clock();
        var assembler=new VisualContextAssembler(clock);Assert.Null(assembler.Accept(packet,["Player-saved"],true));
        clock.Seconds=20361;Assert.Null(assembler.SeedSavedSnapshot(saved));
        var delta=JsonSerializer.Deserialize<VisualContextDelta>(VisualContextCompression.Decode(packet.Payload,packet.Encoding),Protocol.Json)!;
        var baseline=ObservationProtocol.Read(saved);
        foreach(var wrong in new[]{delta with {CharacterId="Player-other"},delta with {SessionId="other"},
            delta with {BaseExportId="wrong"},delta with {CollectorRevision=10}})
            Assert.Throws<ProtocolException>(()=>VisualContextDelta.Apply(JsonSerializer.Serialize(wrong,Protocol.Json),baseline,true));
    }

    [Fact]
    public void NoMatchingSavedFileDoesNotFallBackToSendingFullContext()
    {
        var lua=Runtime();
        lua.DoString("A.VisualContext.UseSavedSnapshot(nil);A.VisualContext.Prepare(value)");
        Assert.True(lua.DoString("return A.VisualContext.NextPacket(false,true)==nil and A.VisualContext.NextChangedPacket(false)==nil").Boolean);
        Assert.Contains("SavedVariables baseline",lua.Globals.Get("A").Table.Get("diagnostics").Table.Get("visualContext").String);
        Assert.Equal(0,lua.Globals.Get("fullCompressions").Number);
    }

    [Fact]
    public void LuaFastZlibPreservesEveryByteAndYieldsWithinTheExistingWorkerBudget()
    {
        var lua=VisualDeltaTests.Runtime();
        var original=Enumerable.Range(0,32000).Select(i=>(byte)(i%256)).ToArray();
        lua.Globals["input"]=Encoding.Latin1.GetString(original);
        lua.DoString("""
            clock=1000;debugprofilestop=function()return 0 end
            yields=0;A.workActive=true;A.workDeadline=1
            local worker=coroutine.create(function()compressed=A.Deflate:CompressZlib(input,{level=1})end)
            for i=1,10000 do
                A.workOperations=0;local ok,err=coroutine.resume(worker);assert(ok,err)
                if coroutine.status(worker)=='dead'then break end
                yields=yields+1
            end
            A.workActive=false;assert(compressed and yields>0)
            """);
        var compressed=Encoding.Latin1.GetBytes(lua.Globals.Get("compressed").String);
        Assert.Equal(original,VisualContextCompression.Decode(compressed,VisualContextEncoding.Zlib));
        Assert.True(compressed.Length<original.Length);
        foreach(var damaged in new[]{compressed[..^1],compressed[..^4],compressed.Select((b,i)=>i==compressed.Length-1?(byte)(b^1):b).ToArray()})
            Assert.Throws<ProtocolException>(()=>VisualContextCompression.Decode(damaged,VisualContextEncoding.Zlib));
        using var buffer=new MemoryStream();
        using(var compressor=new System.IO.Compression.ZLibStream(buffer,System.IO.Compression.CompressionLevel.Fastest,true))
            compressor.Write(new byte[Protocol.MaximumExchangeBytes+1]);
        Assert.Throws<ProtocolException>(()=>VisualContextCompression.Decode(buffer.ToArray(),VisualContextEncoding.Zlib));
    }
}
