using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ContextRecoveryDiagnosticsTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }

    [Theory]
    [InlineData("nil",2048)]
    [InlineData("function()return 0 end",16384)]
    [InlineData("function()ticks=ticks+.5;return ticks end",256)]
    public void PreparationUsesAvailableTimeButRetainsBothTheDeadlineAndFiniteFallback(string profiler,int expected)
    {
        var lua=AddonTests.Runtime();
        lua.DoString($$"""
            ticks=0;debugprofilestop={{profiler}}
            A.workActive=true;A.workOperations=0;A.workDeadline=debugprofilestop and debugprofilestop()+1 or 0
            worker=coroutine.create(function()for i=1,20000 do A.WorkCheckpoint()end end)
            assert(coroutine.resume(worker));assert(coroutine.status(worker)=='suspended')
            """);
        Assert.Equal(expected,lua.DoString("return A.workOperations").Number);
    }

    private static List<VisualContextPacket> LargePages()
    {
        var random=new byte[88000];new Random(73).NextBytes(random);
        var baseline=new ObservationExport(2,"Player-recovery","session","large",1000,ContextTests.Update().Sections,[],null,false,CollectorRevision:1);
        baseline.Sections["fixture"]=new("available",1000,new(){["data"]=Convert.ToHexString(random)});
        var compressed=VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(baseline,Protocol.Json));
        var count=(ushort)((compressed.Length+1023)/1024);
        return Enumerable.Range(0,count).Select(i=>new VisualContextPacket(VisualLocationPacket.HashCharacter(baseline.CharacterId),
            VisualLocationPacket.Checksum(compressed),1000,1000,compressed.Length,(ushort)i,count,
            compressed.Skip(i*1024).Take(1024).ToArray(),false)).ToList();
    }

    [Theory]
    [InlineData(1,2,3)]
    [InlineData(1,40,2)]
    [InlineData(1,150,1)]
    [InlineData(2,150,3)]
    [InlineData(2,200,2)]
    [InlineData(2,260,1)]
    public void LargeBaselineUsesOnlyRecoveryPassesThatFitTheUnchangedSourceFreshnessLimit(int rate,int preparation,int passes)
    {
        var lua=VisualDeltaTests.Runtime();
        lua.Globals["preparation"]=preparation;
        lua.Globals["passes"]=passes;
        lua.Globals["rate"]=rate;
        lua.DoString("""
            clock=1000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0,visualUpdatesPerSecond=rate}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=1000,sections={character={status='available',observedAt=1000,data={level=17}}},events={},blocked=false}
            -- A generated 116-page payload isolates scheduling from compression and pixels.
            A.VisualContext.Compress=function()return string.rep(value.exportId=='base' and 'a' or 'b',118000)end
            A.VisualContext.EncodeTransfer=function(selected)
                local page={observedAt=selected.observedAt,index=selected.index,count=selected.count}
                selected.index=selected.index+1;return page
            end
            A.VisualContext.Prepare(value)
            for i=1,116*passes do
                clock=1000+preparation+math.floor((i-1)/rate)
                if i==61 or i==301 then
                    value.exportId='replacement-'..i;value.observedAt=clock;value.collectorRevision=i;A.state.version=i
                    A.VisualContext.Prepare(value)
                end
                local page=A.VisualContext.NextPacket(false,true)
                assert(page.count==116 and page.observedAt==1000,'Baseline replaced before its fresh recovery pass at frame '..i)
                assert(page.index==(i-1)%116 and clock-page.observedAt<=360)
            end
            clock=1000+preparation+116*passes/rate
            local replacement=A.VisualContext.NextPacket(false,true)
            assert(replacement.observedAt==1000+preparation+(passes==3 and 300 or 60)/rate and replacement.index==0)
            """);
    }

    [Fact]
    public void HundredPlusPageRecoveryReportsActualHolesAndRepairsThemOnRepeatWithoutResettingForOtherStreams()
    {
        var pages=LargePages();Assert.InRange(pages.Count,100,140);
        var clock=new Clock();var assembler=new VisualContextAssembler(clock);
        foreach(var page in pages)
        {
            clock.Seconds=1000+page.PageIndex;
            if(page.PageIndex is 57 or 58 or 59)continue;
            Assert.Null(assembler.Accept(page with {EmittedAt=clock.Seconds},["Player-recovery"]));
        }
        Assert.Equal(pages.Count-3,assembler.RecoveryReceivedPages);
        Assert.Contains("missing 58,59,60",assembler.RecoveryProgress);
        // A separate incomplete delta must not replace the displayed recovery progress.
        var delta=pages[0] with {IsDelta=true,TransferHash=123,BaseHash=456};
        assembler.Accept(delta with {EmittedAt=clock.Seconds},["Player-recovery"]);
        Assert.Equal(pages.Count-3,assembler.RecoveryReceivedPages);
        ObservationExport? complete=null;
        for(var i=0;i<60;i++)
        {
            clock.Seconds=1000+pages.Count+i;
            complete=assembler.Accept(pages[i] with {EmittedAt=clock.Seconds},["Player-recovery"]);
        }
        Assert.NotNull(complete);Assert.Equal(1,complete.CollectorRevision);
        Assert.Equal(pages.Count,assembler.RecoveryReceivedPages);
        Assert.DoesNotContain("missing",assembler.RecoveryProgress);
        Assert.Equal("",assembler.LastRejection);
        clock.Seconds=1361;
        Assert.Null(assembler.Accept(pages[0] with {EmittedAt=clock.Seconds},["Player-recovery"]));
        Assert.Contains("expired",assembler.LastRejection);
        assembler.Clear();Assert.Equal(0,assembler.RecoveryPageCount);Assert.Equal("",assembler.LastRejection);
    }

    [Fact]
    public void GeneratedReceiverReportsUniquePageProgressAndDoesNotCallMissingPixelsAnAddonReloadRequirement()
    {
        var pages=LargePages();var clock=new Clock();var current=pages[4];
        var settings=new RuntimeSettings(new(){EnableVisualLocationCapture=true,EnableVisualContextImport=true});
        using var receiver=new VisualLocationReceiver(settings,()=>["Player-recovery"],new Capture(()=>current),clock);
        receiver.Tick();receiver.Tick();
        var progress=receiver.ReadReception("Player-recovery");
        Assert.Equal(1,progress.ReceivedContextPages);Assert.Equal(pages.Count,progress.TotalContextPages);
        Assert.Contains("frame 5/",receiver.Status);Assert.Contains("missing 1,2,3,4,6",receiver.Status);
        current=pages[5];receiver.Tick();Assert.Equal(2,receiver.ReadReception("Player-recovery").ReceivedContextPages);
        clock.Seconds=1361;current=current with{EmittedAt=1361};receiver.Tick();
        Assert.Contains("source age 361s",receiver.Status);Assert.DoesNotContain("manual reload",receiver.Status);
    }
    private sealed class Capture(Func<VisualContextPacket> packet):IVisualLocationCapture
    {
        public (System.Drawing.Bitmap?,string) Read(string directory)=>(VisualContextStripCodec.RenderCompactFixture(packet()),"Generated fixture only.");
    }
}
