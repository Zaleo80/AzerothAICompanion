using System.Buffers.Binary;
using System.Drawing;
using System.Reflection;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class VisualRateTests
{
    [Fact]
    public void WalkingFramesReachTheNativeMarkerAfterOversizedDiscoveryOverlapsAnotherWindow()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-walking-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var clock=new Clock{Seconds=now};
                var selector=new DesktopVisualLocationCapture();for(var i=0;i<8;i++)selector.ObserveDecodedFrame(false);
                var packet=new VisualLocationPacket(VisualLocationPacket.HashCharacter(Character),1432,.2,.3,null,now,1);
                var capture=new Capture(()=>
                {
                    var region=selector.VisibleRegion(2560,1440,96,(x,_)=>x<700)!.Value.Size;
                    var image=new Bitmap(region.Width,region.Height);
                    using var fixture=VisualStripCodec.RenderBinaryFixture(packet,2);
                    using var graphics=Graphics.FromImage(image);graphics.Clear(Color.Black);graphics.DrawImageUnscaled(fixture,20,20);
                    return image;
                });
                var diagnostics=new List<string>();var settings=new RuntimeSettings(new(){EnableVisualLocationCapture=true});
                using var receiver=new VisualLocationReceiver(settings,()=>[Character],capture,clock,diagnostics:diagnostics.Add);
                receiver.Tick();var reads=0;
                var state=new CharacterState{CharacterId=Character,Sections=ContextTests.Update().Sections};
                using var form=new MapForm(()=>{reads++;return[state];},directory,Character,receiver.Read);
                var initialReads=reads;
                for(var i=1;i<=10;i++)
                {
                    clock.Seconds=now+i;packet=packet with{X=.2+i*.001,ObservedAt=clock.Seconds,Sequence=(ushort)(i+1)};
                    receiver.Tick();typeof(MapForm).GetMethod("RefreshVisualPosition",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                    Assert.NotNull(form.Canvas.Player);
                    Assert.Equal(packet.X,form.Canvas.Player.X,6);Assert.Equal(packet.Y,form.Canvas.Player.Y,6);
                }
                Assert.Equal(initialReads,reads);Assert.Contains("movement samples: 10",diagnostics.Last());
                Assert.Equal(new Size(600,200),selector.RegionFor(2560,1440,96));
                settings.Current=settings.Current with{EnableVisualLocationCapture=false};
                var calls=capture.Calls;receiver.Tick();Assert.Equal(calls,capture.Calls);Assert.Null(receiver.Read(Character));
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    private const string Character="Player-test";
    private sealed class Clock : TimeProvider
    {
        public long Seconds=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Capture(Func<Bitmap?> read, DesktopVisualLocationCapture? selector=null) : IVisualLocationCapture
    {
        public void ObserveStripWidth(int width) => selector?.ObserveStripWidth(width);
        public void ObserveDecodedFrame(bool decoded) => selector?.ObserveDecodedFrame(decoded);
        public int Calls;
        public (Bitmap?,string) Read(string directory) {Calls++;return(read(),"Generated fixture only.");}
    }
    [Theory]
    [InlineData(96)]
    [InlineData(240)]
    public void WiderDeathStripRecoversAlongsideReadableContextAndTracksMovementAndResurrection(uint dpi)
    {
        var clock=new Clock();
        var selector=new DesktopVisualLocationCapture();
        var hash=VisualLocationPacket.HashCharacter(Character);
        var packet=new VisualLocationPacket(hash,1431,.2,.3,1.1,1000,1,Dead:true,Corpse:new(1431,new(.4,.5)));
        var context=new VisualContextPacket(hash,42,1000,1000,1500,0,2,new byte[1024],false);
        using var page=VisualContextStripCodec.RenderBinaryFixture(context,2.5);
        var capture=new Capture(()=>
        {
            var size=selector.VisibleRegion(3440,1440,dpi,(_,_)=>true)!.Value.Size;
            var frame=new Bitmap(size.Width,size.Height);
            using var g=Graphics.FromImage(frame);
            g.Clear(Color.Black);
            using var strip=VisualStripCodec.RenderBinaryFixture(packet,5);
            g.DrawImageUnscaled(strip,23,23);
            g.DrawImageUnscaled(page,23,35);
            return frame;
        },selector);
        var settings=new RuntimeSettings(new(){EnableVisualLocationCapture=true,EnableVisualContextImport=true});
        using var receiver=new VisualLocationReceiver(settings,()=>[Character],capture,clock);
        receiver.Tick();
        if(dpi==96) Assert.Null(receiver.Read(Character));
        Assert.True(selector.RegionFor(3440,1440,dpi).Width>=665);
        receiver.Tick();
        Assert.Equal(packet,receiver.Read(Character));
        packet=packet with { Sequence=2,X=.21,Facing=2.3 };
        receiver.Tick();
        Assert.Equal(packet,receiver.Read(Character));
        packet=packet with { Sequence=3,Dead=false,Corpse=null };
        receiver.Tick();
        Assert.Equal(packet,receiver.Read(Character));
    }

    private static byte[] Bytes(MoonSharp.Interpreter.Script lua,string expression)
    {
        var table=lua.DoString("return "+expression).Table;
        return Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray();
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void LuaAndWindowsMatchRateMetadataForLocationAndAllContextFormats(int rate)
    {
        var lua=VisualDeltaTests.Runtime();
        lua.DoString($"time=function()return 1000 end;A.state={{visualUpdatesPerSecond={rate}}}");
        var location=new VisualLocationPacket(VisualLocationPacket.HashCharacter(Character),1432,.2,.3,null,1000,1,rate);
        Assert.Equal(location.Encode(),Bytes(lua,$"A.VisualLocation.Encode({{mapId=1432,x=.2,y=.3}},'{Character}',1000,1,{rate})"));
        Assert.Equal(location,VisualLocationPacket.Decode(location.Encode()));
        foreach(var delta in new[]{false,true})
        {
            lua.DoString($"selected={{characterHash=A.VisualLocation.HashCharacter('{Character}'),hash=123,observedAt=1000,encoded='abc',index=0,count=1,baseHash={(delta?"456":"nil")}}}");
            var context=new VisualContextPacket(VisualLocationPacket.HashCharacter(Character),123,1000,1000,3,0,1,"abc"u8.ToArray(),false,delta,delta?456u:0u,rate);
            Assert.Equal(context.Encode(),Bytes(lua,"A.VisualContext.EncodeTransfer(selected,false)"));
            Assert.Equal(rate,VisualContextPacket.Decode(context.Encode())!.UpdatesPerSecond);
        }
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void FpsCommandChangesOnlyDisplayCadenceAndPersistsWithoutChangingOptIns(int rate)
    {
        var lua=AddonTests.Runtime();
        lua.DoString("""
            clock=1000;collections=0;draws=0
            time=function()return clock end;UnitGUID=function()return 'Player-test'end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            A.collectors.location=function()return {mapId=1432,x=.2,y=.3}end
            A.Collect=function()collections=collections+1;A.sections={}end
            A.RenderVisualLocation=function()draws=draws+1 end
            """);
        var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString($$"""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            assert(A.VisualUpdatesPerSecond()==2 and A.state.collectContext and A.state.visualLocationEnabled)
            SlashCmdList.AZEROTHAICOMPANION('fps:{{rate}}')
            assert(A.state.visualUpdatesPerSecond=={{rate}} and A.state.collectContext and A.state.visualLocationEnabled)
            for _,invalid in ipairs({'fps:0','fps:6','fps:2.5','fps:x','fps:3 extra'})do
                SlashCmdList.AZEROTHAICOMPANION(invalid);assert(A.VisualUpdatesPerSecond()=={{rate}})
            end
            rootFrame.OnUpdate(rootFrame,1)
            assert(AzerothAICompanionExport and draws>0)
            draws=0
            local revision=A.state.collectorExport
            for i=1,1200 do clock=1000+math.floor(i/20);rootFrame.OnUpdate(rootFrame,.05) end
            assert(draws==60*{{rate}},'Unexpected display tick count: '..draws)
            assert(collections==2 and A.state.collectorExport==revision+60)
            assert(AzerothAICompanionDB.characters['Player-test'].visualUpdatesPerSecond=={{rate}})
            SlashCmdList.AZEROTHAICOMPANION('stop');SlashCmdList.AZEROTHAICOMPANION('visual off')
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            assert(not A.state.collectContext and not A.state.visualLocationEnabled and A.VisualUpdatesPerSecond()=={{rate}})
            """);
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void ReceiverAutomaticallyMatchesKnownFreshPacketsAndResetsAfterExpiryOrConsentWithdrawal(int rate)
    {
        var clock=new Clock();
        var packet=new VisualLocationPacket(VisualLocationPacket.HashCharacter(Character),1432,.2,.3,null,1000,1,rate);
        var capture=new Capture(()=>VisualStripCodec.RenderFixture(packet,2));
        var settings=new RuntimeSettings(new(){EnableVisualLocationCapture=true});
        using var receiver=new VisualLocationReceiver(settings,()=>[Character],capture,clock);
        receiver.Tick();Assert.Equal(TimeSpan.FromTicks(VisualLocationReceiver.PollInterval.Ticks/rate),receiver.CurrentPollInterval);
        packet=packet with{CharacterHash=123,Sequence=2};clock.Seconds=1004;
        receiver.Tick();Assert.Equal(VisualLocationReceiver.PollInterval,receiver.CurrentPollInterval);
        packet=packet with{CharacterHash=VisualLocationPacket.HashCharacter(Character),ObservedAt=1004};
        receiver.Tick();Assert.Equal(TimeSpan.FromTicks(VisualLocationReceiver.PollInterval.Ticks/rate),receiver.CurrentPollInterval);
        settings.Current=settings.Current with{EnableVisualLocationCapture=false};
        var calls=capture.Calls;receiver.Tick();Assert.Equal(calls,capture.Calls);
        Assert.Equal(VisualLocationReceiver.PollInterval,receiver.CurrentPollInterval);
    }

    [Fact]
    public void CachedGridStillChecksHeadersChecksumsAndRediscoversAfterScaleChanges()
    {
        var packet=new VisualLocationPacket(1,1432,.2,.3,null,1000,1,5);
        VisualGrid? grid=null;
        using(var image=VisualStripCodec.RenderFixture(packet,2))
        {Assert.Equal(packet,VisualStripCodec.Find(new(image),ref grid));Assert.NotNull(grid);}
        var oldGrid=grid;
        using(var image=VisualStripCodec.RenderFixture(packet,3.5))
        {Assert.Equal(packet,VisualStripCodec.Find(new(image),ref grid));Assert.NotEqual(oldGrid,grid);}
        var context=new VisualContextPacket(1,2,1000,1000,3,0,1,"abc"u8.ToArray(),false,UpdatesPerSecond:5);
        grid=null;
        using(var image=VisualContextStripCodec.RenderFixture(context,1))
        {Assert.Equal(context.Encode(),VisualContextStripCodec.Find(new(image),VisualContextChannel.Recovery,ref grid)!.Encode());}
        using(var image=VisualContextStripCodec.RenderFixture(context,2))
        {
            Assert.Equal(context.Encode(),VisualContextStripCodec.Find(new(image),VisualContextChannel.Recovery,ref grid)!.Encode());
            using(var graphics=Graphics.FromImage(image)) graphics.FillRectangle(Brushes.White,2,4,2,2);
            Assert.Null(VisualContextStripCodec.Find(new(image),VisualContextChannel.Recovery,ref grid));
        }
    }

    [Fact]
    public void InvalidRateMetadataIsRejectedEvenWithARecomputedChecksum()
    {
        var location=new VisualLocationPacket(1,1432,.2,.3,null,1000,1).Encode();location[31]=6;
        BinaryPrimitives.WriteUInt32LittleEndian(location.AsSpan(32),VisualLocationPacket.Checksum(location.AsSpan(0,32)));
        Assert.Null(VisualLocationPacket.Decode(location));
        var context=new VisualContextPacket(1,2,1000,1000,3,0,1,"abc"u8.ToArray(),false).Encode();context[35]=6;
        BinaryPrimitives.WriteUInt32LittleEndian(context.AsSpan(context.Length-4),VisualLocationPacket.Checksum(context.AsSpan(0,context.Length-4)));
        Assert.Null(VisualContextPacket.Decode(context));
    }

    [Fact]
    public void FasterMapPositionUpdatesDoNotReloadStatesPanelsOrMapPreferences()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-rate-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var reads=0;
                var state=new CharacterState{CharacterId=Character,Sections=ContextTests.Update().Sections};
                var packet=new VisualLocationPacket(VisualLocationPacket.HashCharacter(Character),1432,.2,.3,null,now,1,5);
                using var form=new MapForm(()=>{reads++;return[state];},directory,Character,_=>packet);
                reads=0;packet=packet with{X=.4,Sequence=2};
                typeof(MapForm).GetMethod("RefreshVisualPosition",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                Assert.Equal(new MapPoint(.4,.3),form.Canvas.Player);Assert.Equal(0,reads);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
