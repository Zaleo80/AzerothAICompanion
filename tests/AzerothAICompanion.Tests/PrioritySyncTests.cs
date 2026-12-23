using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class PrioritySyncTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Provider : IAdvisor
    {
        public List<CharacterState> Captured = [];
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Captured.Add(state); return Task.FromResult(new Recommendation("Updated.", [], "fake", Advice: new(NextSteps: "1. Review the observed upgrade."))); }
    }
    private static ObservationExport Export(long revision = 1, long at = 1000) => new(2,"Player-test","session","export-"+revision,at,
        ContextTests.Update().Sections,[],null,false,CollectorRevision:revision);
    private static PriorityEventNotice Notice(long revision=2) => new(4,"event","Player-test","session",1,"level_changed",1001,1001,revision);
    private static VisualContextPacket Packet(Script lua, string call)
    {
        lua.DoString("packet="+call);
        var value=lua.Globals.Get("packet");
        Assert.Equal(DataType.Table,value.Type);
        return VisualContextPacket.Decode(Enumerable.Range(1,value.Table.Length).Select(i=>(byte)value.Table.Get(i).Number).ToArray())!;
    }

    private sealed class Capture(System.Drawing.Bitmap frame) : IVisualLocationCapture
    {
        public int Calls;
        public (System.Drawing.Bitmap? Image,string Status) Read(string directory)
        { Calls++; return ((System.Drawing.Bitmap)frame.Clone(),"Generated fixture only."); }
    }

    private static VisualContextPacket Page(object value,long at,bool delta=false,uint baseline=0)
    {
        var bytes=VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(value,Protocol.Json));
        Assert.True(bytes.Length<=VisualContextPacket.PayloadBytes);
        return new(VisualLocationPacket.HashCharacter("Player-test"),VisualLocationPacket.Checksum(bytes),at,1001,bytes.Length,0,1,bytes,false,delta,baseline);
    }

    [Fact]
    public void ReceiverUsesThreeGeneratedChannelsOnlyWithBothOptInsAndDeduplicatesNotices()
    {
        var baseline=Export() with{Sections=new(){["client"]=new("available",1000,new(){["flavor"]="Forever",["version"]="1.60.1",["build"]="71139"})}};
        var full=Page(baseline,1000);
        var delta=Page(new VisualContextDelta(3,"delta","Player-test","session","changed",baseline.ExportId,1001,
            new(){["character"]=new("available",1001,new(){["level"]=18})},[],[new(1,"level_changed","level",1001)],false,CollectorRevision:2),1001,true,full.TransferHash);
        using var recovery=VisualContextStripCodec.RenderFixture(full,1);
        using var changes=VisualContextStripCodec.RenderFixture(delta,1,VisualContextChannel.Changes);
        using var notice=VisualContextStripCodec.RenderFixture(Page(Notice(),1001),1,VisualContextChannel.Event);
        using var frame=new System.Drawing.Bitmap(150,75);
        using(var graphics=System.Drawing.Graphics.FromImage(frame))
        { graphics.Clear(System.Drawing.Color.Black);graphics.DrawImageUnscaled(recovery,2,2);graphics.DrawImageUnscaled(changes,2,22);graphics.DrawImageUnscaled(notice,2,42); }
        var settings=new RuntimeSettings(new BridgeSettings()); var capture=new Capture(frame);
        var imports=new List<ObservationExport>();var notices=new List<PriorityEventNotice>();
        using var receiver=new VisualLocationReceiver(settings,()=>["Player-test"],capture,new Clock{Seconds=1001},imports.Add,priorityReceived:notices.Add);
        receiver.Tick(); Assert.Equal(0,capture.Calls);
        settings.Current=settings.Current with{EnableVisualLocationCapture=true};
        receiver.Tick();Assert.Empty(imports);Assert.Empty(notices);
        settings.Current=settings.Current with{EnableVisualContextImport=true};
        receiver.Tick();Assert.Equal(Notice(),Assert.Single(notices));
        Assert.Equal(2,Assert.Single(imports).CollectorRevision);
        receiver.Tick();Assert.Single(notices);Assert.Single(imports);
    }

    [Fact]
    public async Task NoticePersistsWithoutInferenceAndWaitsForItsExactContextBeforeFastAssessment()
    {
        var directory=Path.Combine(Path.GetTempPath(),"priority-sync-"+Guid.NewGuid());
        try
        {
            var clock=new Clock(); var store=new SqliteCharacterStore(directory); var provider=new Provider();
            var engine=new ObservationEngine(store,provider,clock);
            await engine.ImportAsync(Export(),default);
            clock.Seconds=1001; await engine.ObservePriorityAsync(Notice(),default);
            var state=(await store.LoadAsync("Player-test",default))!;
            Assert.True(PriorityScheduling.ContextPending(state)); Assert.Empty(provider.Captured);
            Assert.True(BriefingPresentation.From(state.Advice,state).AwaitingAssessment);
            engine=new ObservationEngine(new SqliteCharacterStore(directory),provider,clock);
            await Assert.ThrowsAsync<ProviderRejectedException>(()=>engine.AskAsync("Player-test","Update advice",null,false,default));
            Assert.False(ObservationEngine.AutomaticReady(state,2000));
            // Restarting with an unresolved old notice must not announce another game event.
            var restored = (await engine.ReadAsync("Player-test", default))!;
            Assert.Equal("Waiting for complete context", PriorityScheduling.Status(restored, 100000));
            Assert.Equal("Waiting for complete context", GuidanceStatus.For(restored,
                new(NavigationRoute.Empty(""), [], "", []), 100000));
            Assert.Equal(Notice(), restored.PriorityNotice);
            Assert.True(PriorityScheduling.ContextPending(restored));
            Assert.Empty(provider.Captured);
            var current=Export(2,1001) with {Events=[new(1,"level_changed","level",1001,JsonValue.Create(17),JsonValue.Create(18))]};
            current.Sections["character"]=new("available",1001,new(){["level"]=18});
            clock.Seconds=1002; state=await engine.ImportAsync(current,default);
            Assert.False(PriorityScheduling.ContextPending(state)); Assert.Empty(provider.Captured);
            Assert.False(ObservationEngine.AutomaticReady(state,1004));
            clock.Seconds=1005; Assert.True(ObservationEngine.AutomaticReady(state,1005));
            await engine.AskAsync("Player-test","ignored",null,true,default);
            Assert.Equal(18,Assert.Single(provider.Captured).Sections["character"].Data!["level"]!.GetValue<int>());
            state=(await store.LoadAsync("Player-test",default))!;
            Assert.Empty(state.PendingEvents); Assert.Equal(new long[]{1005},state.AutomaticAttempts);
            await engine.ImportAsync(Export(1,1001),default); // Equal timestamps cannot regress the collector revision.
            Assert.Equal(2,(await store.LoadAsync("Player-test",default))!.CollectorRevision);
        }
        finally {Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Fact]
    public void BurstsHaveBoundedSettlingThrottleBudgetAndExistingFailureGuards()
    {
        var state=new CharacterState {PendingEvents=[new("s",new(1,"level_changed","level",1000),1000),new("s",new(2,"quest_turned_in","q",1014),1014)],
            FirstPendingAt=1000,LastPendingAt=1014};
        Assert.False(ObservationEngine.AutomaticReady(state,1014));
        Assert.False(ObservationEngine.AutomaticReady(state,1028));
        Assert.True(ObservationEngine.AutomaticReady(state,1029));
        Assert.False(ObservationEngine.AutomaticReady(state with{LastAutomaticAttemptAt=1000},1029));
        Assert.True(ObservationEngine.AutomaticReady(state with{LastAutomaticAttemptAt=1000},1030));
        Assert.False(ObservationEngine.AutomaticReady(state with{AutomaticAttempts=Enumerable.Repeat(1000L,20).ToList()},1030));
        Assert.False(ObservationEngine.AutomaticReady(state with{RetryAfter=1100},1030));
        Assert.False(ObservationEngine.AutomaticReady(state with{BlockedAtExport=true},1030));
        Assert.False(ObservationEngine.AutomaticReady(state with{UncertainBatchId="uncertain"},1030));
        var routine=state with{PendingEvents=[new("s",new(1,"bag_gear_changed","bag",1000),1000)],LastPendingAt=1000};
        Assert.False(ObservationEngine.AutomaticReady(routine,1003)); Assert.False(ObservationEngine.AutomaticReady(routine,10000));
    }

    [Fact]
    public void ProductionChannelsAnnounceImmediatelyAndDeliverChangesWithoutInterruptingRecovery()
    {
        var lua=VisualDeltaTests.Runtime(); var clock=new Clock();
        lua.DoString("""
            clock=1000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,observedAt=clock,
                sections={client={status='available',observedAt=clock,data={flavor='Forever',version='1.60.1',build='71139'}},
                    character={status='available',observedAt=clock,data={level=17}},bulk={status='available',observedAt=clock,data={rows={}}}},events={},blocked=false}
            for i=1,2000 do value.sections.bulk.data.rows[i]='Observed item '..i end
            A.VisualContext.Prepare(value)
            """);
        var first=Packet(lua,"A.VisualContext.NextPacket(false,true)"); Assert.True(first.PageCount>4);
        var assembler=new VisualContextAssembler(clock); Assert.Null(assembler.Accept(first,["Player-test"]));
        lua.DoString("""
            clock=1001; value.observedAt=clock; value.exportId='changed'; value.collectorRevision=2
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            value.events={{sequence=1,kind='level_changed',key='level',observedAt=clock,current=18}}
            A.state.collectorSequence=1;A.VisualContext.Prepare(value)
            """);
        clock.Seconds=1001;
        var notice=PriorityEventNotice.Read(Packet(lua,"A.VisualContext.NextEventPacket(false)"),1001);
        Assert.Equal(2,notice.ContextRevision); Assert.Equal("level_changed",notice.Kind);
        var delta=Packet(lua,"A.VisualContext.NextChangedPacket(false)");
        Assert.True(delta.IsDelta); Assert.Equal(first.TransferHash,delta.BaseHash);
        Assert.Null(assembler.Accept(delta,["Player-test"]));
        // The first fast section bundle cannot release the complete-context barrier.
        Assert.Null(assembler.Accept(Packet(lua,"A.VisualContext.NextChangedPacket(false)"),["Player-test"]));
        ObservationExport? complete=null;
        for(var i=1;i<first.PageCount;i++)
        {
            var page=Packet(lua,"A.VisualContext.NextPacket(false,true)");
            Assert.False(page.IsDelta); Assert.Equal(i,page.PageIndex);
            complete=assembler.Accept(page,["Player-test"]);
        }
        Assert.NotNull(complete); Assert.Equal(2,complete.CollectorRevision);
        Assert.Equal(18,complete.Sections["character"].Data!["level"]!.GetValue<int>());
        lua.DoString("clock=1002;value.observedAt=clock;value.collectorRevision=3;A.VisualContext.Prepare(value)");
        Assert.Equal(2,PriorityEventNotice.Read(Packet(lua,"A.VisualContext.NextEventPacket(false)"),1002).ContextRevision);
        // A notification's barrier stays fixed while ordinary samples continue.
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void GeneratedChannelPixelsAreDistinctAndDecodeAtFractionalScale(int channelNumber)
    {
        var channel=(VisualContextChannel)channelNumber;
        var payload=VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(Notice(),Protocol.Json));
        var page=new VisualContextPacket(VisualLocationPacket.HashCharacter("Player-test"),VisualLocationPacket.Checksum(payload),1001,1001,payload.Length,0,1,payload,false);
        using var bitmap=VisualContextStripCodec.RenderFixture(page,1.75,channel);
        Assert.Equal(page.Encode(),VisualContextStripCodec.Find(new VisualPixels(bitmap),channel)!.Encode());
        foreach(var other in Enum.GetValues<VisualContextChannel>().Where(value=>value!=channel))
            Assert.Null(VisualContextStripCodec.Find(new VisualPixels(bitmap),other));
        Assert.Equal(Notice(),PriorityEventNotice.Read(page,1001));
        Assert.Throws<ProtocolException>(()=>PriorityEventNotice.Read(page with{TransferHash=0},1001));
    }
}
