using System.Buffers.Binary;
using System.Drawing;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class VisualLocationTests
{
    [Fact]
    public void SameMapMetadataCannotVetoFreshVisualCoordinatesAndSavedFallbackIsExplicit()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-location-order-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state=new CharacterState{CharacterId=Character,
                    Telemetry=new("available",now-20,new(){["mapId"]=1453,["x"]=.455,["y"]=.636}),
                    MapObservation=new("available",now+1,new(){["mapId"]=1453}),
                    Sections=new(){["zone"]=new("available",now+1,new(){["mapId"]=1453})}};
                VisualLocationPacket? visual=Packet(time:now) with { Dead=true, Corpse=new(1453,new(.2,.3)) };
                var snapshot=PlayerMapSnapshot.From(state);
                Assert.True(snapshot.CanUseVisual(visual));
                Assert.False(snapshot.CanUseVisual(visual with{MapId=1426}));
                var statistics = new VisualReceptionStatistics(2, 5, 79);
                using var form=new MapForm(()=>[state],directory,Character,_=>visual,readGameDataReception:_=>true,
                    readReceptionStatistics: _ => statistics);
                var tooltip = (ToolTip)typeof(MapForm).GetField("closeTip",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
                var indicator = Children(form).Single(c=>c.Name=="GameDataReception");
                Assert.StartsWith("FPS: 2 - Page: 5/79", tooltip.GetToolTip(indicator));
                Assert.Equal(new MapPoint(visual.X,visual.Y),form.Canvas.Player);
                Assert.Equal(new MapPoint(.2,.3),form.Canvas.Corpse);
                visual=visual with{X=.620805,Sequence=2,Dead=false,Corpse=null};
                statistics = new(3, 6, 79);
                typeof(MapForm).GetMethod("RefreshVisualPosition",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(form,null);
                Assert.StartsWith("FPS: 3 - Page: 6/79", tooltip.GetToolTip(indicator));
                Assert.Equal(new MapPoint(visual.X,visual.Y),form.Canvas.Player);
                Assert.Null(form.Canvas.Corpse);
                visual=null;form.SelectCharacter(Character);
                Assert.True(form.Canvas.Stale);
                static IEnumerable<Control> Children(Control c)=>c.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Children(child)));
                Assert.Null(form.Canvas.Player);
                Assert.Contains(Children(form).OfType<Label>(),label=>!label.Text.Contains("Saved ") && label.Text.Contains("Awaiting fresh location"));
                Assert.Equal("Receiving game data; awaiting fresh position",Children(form).Single(c=>c.Name=="GameDataReception").AccessibleDescription);
                Assert.Equal(.455,state.Telemetry.Data!["x"]!.GetValue<double>());
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    private const string Character = "Player-0000-00000001";
    private static string Root => TestRepository.Root;
    private static VisualLocationPacket Packet(ushort sequence = 1, long time = 1000) =>
        new(VisualLocationPacket.HashCharacter(Character), 1453, .620905, .333043, 2.253926, time, sequence);
    private sealed class Clock : TimeProvider
    {
        internal long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Capture : IVisualLocationCapture
    {
        internal int Calls;
        internal VisualLocationPacket? Next;
        public (Bitmap? Image, string Status) Read(string directory)
        { Calls++; return (Next is null ? null : VisualStripCodec.RenderFixture(Next), "Fake capture only."); }
    }

    [Fact]
    public void LuaAndWindowsProduceIdenticalPacketsIncludingChecksumAndSequenceWrap()
    {
        var lua = AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector/VisualLocation.lua")));
        foreach (var facing in new double?[] { null, 0, 2.253926 })
        {
            var packet = Packet(65535) with { Facing = facing };
            lua.DoString($"bytes=A.VisualLocation.Encode({{mapId=1453,x=.620905,y=.333043,facing={(facing is null ? "nil" : facing.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))}}},'{Character}',1000,65535)");
            var table = lua.Globals.Get("bytes").Table;
            var bytes = Enumerable.Range(1, table.Length).Select(i => (byte)table.Get(i).Number).ToArray();
            Assert.Equal(packet.Encode(), bytes);
            Assert.Equal(packet, VisualLocationPacket.Decode(bytes));
        }
    }

    [Fact]
    public void CorpseUsesFreshDeathMapCoordinatesAcrossReleaseAndClearsOnResurrection()
    {
        var lua = AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector/VisualLocation.lua")));
        lua.DoString("""
            dead=true
            function UnitIsDeadOrGhost(unit) assert(unit=="player");return dead end
            C_DeathInfo={GetCorpseMapPosition=function(id)
                if id==1453 then return {GetXY=function() return .23,.42 end} end
            end}
            """);
        void Check(VisualLocationPacket packet)
        {
            lua.DoString($"bytes=A.VisualLocation.Encode({{mapId={packet.MapId},x=.620905,y=.333043,facing=2.253926}},'{Character}',1000,1)");
            var table=lua.Globals.Get("bytes").Table;
            var bytes=Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray();
            Assert.Equal(packet.Encode(),bytes);
            using var bitmap=VisualStripCodec.RenderBinaryFixture(packet);
            Assert.Equal(packet,VisualStripCodec.Find(bitmap));
            bytes[^5]^=1;
            Assert.Null(VisualLocationPacket.Decode(bytes));
        }
        var body=Packet() with {Dead=true,Corpse=new(1453,new(.23,.42))};
        Check(body);
        Check(body with {MapId=1426});
        lua.DoString("issecretvalue=function(v) return v==.23 end");
        Check(body with {Corpse=null});
        lua.DoString("issecretvalue=nil; C_DeathInfo=nil");
        Check(body with {Corpse=null});
        lua.DoString("dead=false");
        Check(Packet() with {Dead=false});
        Assert.Throws<ArgumentException>(()=>(body with {Dead=false}).Encode());
    }

    [Fact]
    public void DecoderRejectsDamagedWrongVersionAndOutOfRangePackets()
    {
        var original = Packet().Encode();
        for (var i = 0; i < original.Length; i++)
        {
            var damaged = original.ToArray(); damaged[i] ^= 1;
            Assert.Null(VisualLocationPacket.Decode(damaged));
        }
        foreach (var offset in new[] { 3, 4, 5, 9, 13, 17, 31 })
        {
            var invalid = original.ToArray();
            if (offset is 3 or 4 or 31) invalid[offset] = 255;
            else BinaryPrimitives.WriteUInt32LittleEndian(invalid.AsSpan(offset), uint.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(invalid.AsSpan(32), VisualLocationPacket.Checksum(invalid.AsSpan(0, 32)));
            Assert.Null(VisualLocationPacket.Decode(invalid));
        }
        Assert.Null(VisualLocationPacket.Decode(original.AsSpan(0, 35)));
        Assert.Throws<ArgumentException>(() => (Packet() with { X = double.NaN }).Encode());
        Assert.Throws<ArgumentException>(() => (Packet() with { MapId = 0 }).Encode());
    }

    [Fact]
    public void CacheRequiresFreshKnownUnambiguousCharacterAndRejectsReplay()
    {
        var clock = new Clock(); var cache = new VisualLocationCache(clock);
        Assert.False(cache.Accept(Packet(), []));
        Assert.False(cache.Accept(Packet(), [Character, Character]));
        Assert.False(cache.Accept(Packet() with { ObservedAt = 996 }, [Character]));
        Assert.False(cache.Accept(Packet() with { ObservedAt = 1003 }, [Character]));
        Assert.True(cache.Accept(Packet(65535), [Character]));
        Assert.False(cache.Accept(Packet(65535), [Character]));
        Assert.True(cache.Accept(Packet(0), [Character]));
        Assert.False(cache.Accept(Packet(65534), [Character]));
        Assert.Null(cache.Read("another-character"));
        clock.Seconds = 1004; Assert.Null(cache.Read(Character));
        Assert.True(cache.Accept(Packet(0, 1004), [Character])); // New addon session after expiry.
        cache.Clear(); Assert.Null(cache.Read(Character));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(15)]
    [InlineData(24)]
    [InlineData(32)]
    [InlineData(1.75)]
    [InlineData(2.6666667)]
    [InlineData(3.5)]
    [InlineData(3.5555556)]
    [InlineData(4.375)]
    public void FixtureStripDecodesAtOffsetsAndScalesAndRejectsCorruption(double size)
    {
        using var strip = VisualStripCodec.RenderFixture(Packet(), size);
        using var canvas = new Bitmap(900, 112);
        using (var graphics = Graphics.FromImage(canvas))
        { graphics.Clear(Color.DarkSlateGray); graphics.DrawImageUnscaled(strip, 37, 11); }
        Assert.Equal(Packet(), VisualStripCodec.Find(canvas));
        using (var graphics = Graphics.FromImage(canvas))
        { graphics.FillRectangle(Brushes.White, 37 + 2, (float)(11 + 2 + size), (float)size, (float)size); }
        Assert.Null(VisualStripCodec.Find(canvas));
        using var cropped = new Bitmap((int)(size * 12), 16);
        using (var graphics = Graphics.FromImage(cropped)) graphics.DrawImageUnscaled(strip, 0, 0);
        Assert.Null(VisualStripCodec.Find(cropped));
    }

    [Fact]
    public void CaptureRequiresSeparateExplicitConsentAndExpiredFramesFallBack()
    {
        var clock = new Clock(); var capture = new Capture { Next = Packet() };
        var settings = new RuntimeSettings(new BridgeSettings());
        using var receiver = new VisualLocationReceiver(settings, () => [Character], capture, clock);
        receiver.Tick(); Assert.Equal(0, capture.Calls); Assert.Null(receiver.Read(Character));
        settings.Current = settings.Current with { EnableVisualLocationCapture = true };
        receiver.Tick(); Assert.Equal(1, capture.Calls); Assert.Equal(Packet(), receiver.Read(Character));
        clock.Seconds = 1004;
        receiver.Tick(); Assert.Null(receiver.Read(Character));
        capture.Next = Packet(2, 1004); receiver.Tick(); Assert.NotNull(receiver.Read(Character));
        settings.Current = settings.Current with { EnableVisualLocationCapture = false };
        Assert.Null(receiver.Read(Character));
        var calls = capture.Calls; receiver.Tick(); Assert.Equal(calls, capture.Calls);
        settings.Current = settings.Current with { EnableVisualLocationCapture = true };
        Assert.Null(receiver.Read(Character)); // Disabled tick cleared the temporary cache.
    }

    [Fact]
    public void AddonWaitsForLoginAndDisplayErrorsDoNotBreakSnapshotExport()
    {
        var lua = AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector/VisualLocation.lua")));
        lua.DoString("""
            frames=0
            function CreateFrame() frames=frames+1; error('Must not create a display frame') end
            A.state={characterId='Player-test',collectContext=true}
            A.RenderVisualLocation({status='available',observedAt=1000,data={mapId=1453,x=.4,y=.5}})
            assert(frames==0 and not A.state.visualLocationEnabled)
            A.state.visualLocationEnabled=true
            A.RenderVisualLocation({status='unavailable'})
            assert(frames==0)
            A.state.collectContext=false
            A.RenderVisualLocation({status='available',observedAt=1000,data={mapId=1453,x=.4,y=.5}})
            assert(frames==0)
            time=function() return 1000 end
            UnitGUID=function() return 'Player-test' end
            SlashCmdList={}
            function CreateFrame() rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}; return rootFrame end
            A.collectors.location=function() return {mapId=1453,x=.4,y=.5} end
            A.Collect=function() A.sections={} end
            A.RenderVisualLocation=function() error('Experimental display failed') end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            assert(AzerothAICompanionExport~=nil and A.diagnostics.visualLocation~=nil)
            assert(A.state.visualLocationEnabled)
            SlashCmdList.AZEROTHAICOMPANION('visual on'); assert(A.state.visualLocationEnabled)
            SlashCmdList.AZEROTHAICOMPANION('visual off'); assert(not A.state.visualLocationEnabled)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingSettingsDiscardRetiredFlagsAndEnableCompanion(bool oldSharing)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, $$"""{"allowContextSharing":{{oldSharing.ToString().ToLowerInvariant()}},"automaticAdvice":false}""");
            var settings = BridgeSettings.Load(path);
            Assert.True(settings.AutomaticAdvice);
            Assert.True(settings.EnableVisualLocationCapture);
            Assert.True(settings.EnableVisualContextImport);
            settings.Save(path);
            Assert.DoesNotContain("allowContextSharing", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MapUsesVisualMapAndPositionWithoutChangingSavedContextAndFallsBack()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-visual-map-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = new CharacterState { CharacterId = Character, ExportedAt = 900, ImportedAt = 950,
                    Telemetry = new("available", 1000, JsonNode.Parse("""{"mapId":1426,"x":0.2,"y":0.3}""")!.AsObject()) };
                VisualLocationPacket? visual = Packet();
                using var form = new MapForm(() => [state], directory, Character, _ => visual,
                    () => "Context pages: 12/70.");
                Assert.Equal(1453, form.Canvas.Tag); Assert.Equal(new MapPoint(.620905, .333043), form.Canvas.Player);
                Assert.Contains("Context pages: 12/70", form.ConnectionDetails);
                Assert.Contains("Character context exported", form.ConnectionDetails);
                Assert.Contains("Imported", form.ConnectionDetails);
                Assert.Equal(.2, state.Telemetry.Data!["x"]!.GetValue<double>());
                visual = null; form.SelectCharacter(Character);
                Assert.Equal(1453, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                Assert.Contains(Descendants(form).OfType<Label>(), label => label.Text.Contains("Awaiting fresh location", StringComparison.Ordinal));
                // Explicitly returning to the available saved map remains possible.
                form.ViewItem("Map")
                    .DropDownItems.OfType<ToolStripMenuItem>().Single(m => m.Text == "Show player map").PerformClick();
                Assert.Equal(1426, form.Canvas.Tag); Assert.Equal(new MapPoint(.2, .3), form.Canvas.Player);
                using var settings = new SettingsDialog(new BridgeSettings());
                static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
                Assert.Empty(Descendants(settings).OfType<CheckBox>());
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
