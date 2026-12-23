using System.Drawing;
using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class AdaptiveVisualTests
{
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1002);
    }
    private sealed class Provider : IAdvisor
    {
        public int Calls;
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls++; throw new InvalidOperationException("Imports must remain local."); }
    }
    private static byte[] Bytes(Script lua, string expression)
    {
        var table=lua.DoString("return "+expression).Table;
        return Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray();
    }
    private static VisualContextPacket Packet(Script lua,string expression) => VisualContextPacket.Decode(Bytes(lua,expression))!;

    [Theory]
    [InlineData(1,1)] [InlineData(27,1.3333333)] [InlineData(229,1.75)]
    [InlineData(700,2.5)] [InlineData(1024,3.5555556)]
    public void CompactPixelsPreserveTheOriginalChecksumAcrossChannelsScalingAndBrightness(int length,double cell)
    {
        var payload=new byte[length];new Random(73).NextBytes(payload);
        var packet=new VisualContextPacket(123,456,1000,1000,length,0,1,payload,false,true,77,5);
        var lua=VisualDeltaTests.Runtime();
        lua.Globals["raw"]=DynValue.NewTable(TableFrom(lua,packet.Encode()));
        Assert.Equal(VisualBinaryStrip.Compact(packet.Encode()),Bytes(lua,"A.VisualContext.DisplayBytes(raw)"));
        foreach(var channel in Enum.GetValues<VisualContextChannel>())
        {
            using var fixture=VisualContextStripCodec.RenderCompactFixture(packet,cell,channel);
            using var image=VisualBrightnessTests.Transform(fixture,.5,20,2);
            VisualGrid? grid=null;
            Assert.Equal(packet.Encode(),VisualContextStripCodec.Find(new(image),channel,ref grid)?.Encode());
            Assert.True(grid!.Value.Compact);
            Assert.Equal(packet.Encode(),VisualContextStripCodec.Find(new(image),channel,ref grid)?.Encode());
            using var old=VisualContextStripCodec.RenderBinaryFixture(packet,cell,channel);
            Assert.Equal(packet.Encode(),VisualContextStripCodec.Find(new(old),channel,ref grid)?.Encode());
            Assert.False(grid!.Value.Compact);
        }
    }
    private static Table TableFrom(Script lua,byte[] bytes)
    {
        var table=new Table(lua);
        for(var i=0;i<bytes.Length;i++)table[i+1]=bytes[i];
        return table;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void PackedChannelDiscoveryAcceptsAHeaderWhoseFirstColorAlsoAppearsImmediatelyAboveIt(int channelNumber)
    {
        var channel=(VisualContextChannel)channelNumber;
        var packet=new VisualContextPacket(1,2,1000,1000,200,0,1,new byte[200],false);
        using var bitmap=VisualContextStripCodec.RenderCompactFixture(packet,channel:channel);
        // A preceding packed channel can end with the same RGB bit color as this header.
        bitmap.SetPixel(2,1,channel==VisualContextChannel.Recovery?Color.Blue:Color.Lime);
        Assert.Equal(packet.Encode(),VisualContextStripCodec.Find(new(bitmap),channel)?.Encode());
    }

    [Fact]
    public void ActualLuaDisplayPacksChannelsWithoutOverlappingRowsAndTracksUiScaleChanges()
    {
        var lua=VisualDeltaTests.Runtime();
        lua.DoString("""
            scale=.7;textures={};visibilityWrites=0
            UIParent={GetEffectiveScale=function()return scale end}
            function CreateFrame()
                displayFrame={SetSize=function(self,w,h)self.width=w;self.height=h end,
                    SetScale=function(self,s)self.scale=s end,SetPoint=function()end,SetFrameStrata=function()end,
                    EnableMouse=function()end,Show=function()end,Hide=function()end,
                    CreateTexture=function()
                        local t={SetSize=function()end,SetAllPoints=function()end,
                            SetPoint=function(self,_,_,_,x,y)self.x=x;self.y=-y end,
                            SetShown=function(self,shown)self.shown=shown;visibilityWrites=visibilityWrites+1 end,
                            SetColorTexture=function(self,r,g,b)self.r=r;self.g=g;self.b=b end}
                        textures[#textures+1]=t;return t
                    end}
                return displayFrame
            end
            time=function()return 1000 end
            A.state={visualLocationEnabled=true,collectContext=true,characterId='Player-test'}
            """);
        var packet=new VisualContextPacket(VisualLocationPacket.HashCharacter("Player-test"),123,1000,1000,200,0,1,new byte[200],false);
        lua.Globals["page"]=DynValue.NewTable(TableFrom(lua,packet.Encode()));
        lua.DoString("""
            A.VisualContext.NextPacket=function()return page end
            A.VisualContext.NextChangedPacket=function()return page end
            A.VisualContext.NextEventPacket=function()return page end
            location={status='available',observedAt=1000,data={mapId=1432,x=.2,y=.3}}
            A.RenderVisualLocation(location)
            assert(displayFrame.width==196 and displayFrame.height==23)
            assert(displayFrame.scale==1/scale)
            local previous=visibilityWrites
            scale=1.5;A.RenderVisualLocation(location)
            assert(displayFrame.scale==1/scale and visibilityWrites==previous)
            """);
        // Render the actual Lua texture colors and positions, rather than a C# packet fixture.
        using var bitmap=new Bitmap(196,23);
        using(var graphics=Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Black);
            var textures=lua.Globals.Get("textures").Table;
            foreach(var pair in textures.Pairs)
            {
                var texture=pair.Value.Table;
                if(texture.Get("x").IsNil() || texture.Get("r").IsNil() || texture.Get("shown").Type==DataType.Boolean && !texture.Get("shown").Boolean)continue;
                var x=(int)texture.Get("x").Number;var y=(int)texture.Get("y").Number;
                var color=Color.FromArgb((int)(texture.Get("r").Number*255),(int)(texture.Get("g").Number*255),(int)(texture.Get("b").Number*255));
                if(y>=6)bitmap.SetPixel(x,y,color);
            }
        }
        foreach(var channel in Enum.GetValues<VisualContextChannel>())
            Assert.Equal(packet.Encode(),VisualContextStripCodec.Find(new(bitmap),channel)?.Encode());
        lua.DoString("""
            A.VisualContext.NextChangedPacket=function()return nil end
            A.VisualContext.NextEventPacket=function()return nil end
            A.RenderVisualLocation(location);assert(displayFrame.height==13)
            for _,t in ipairs(textures)do
                if t.shown then assert(t.y<displayFrame.height) end
            end
            """);
    }

    [Fact]
    public void BudgetedFastLaneUsesCachedFragmentsBeforeLargeDeltaCompression()
    {
        var lua=VisualDeltaTests.Runtime();
        lua.DoString("""
            clock=1000;time=function()return clock end;debugprofilestop=function()return 0 end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={character={status='available',observedAt=clock,data={level=17}}},events={},blocked=false}
            A.VisualContext.Prepare(value);A.VisualContext.NextPacket(false,true)
            clock=1001;value.observedAt=clock;value.exportId='changed';value.collectorRevision=2;A.state.version=1
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            value.sections.bulk={status='available',observedAt=clock,data={rows={}}}
            for i=1,10000 do value.sections.bulk.data.rows[i]='Unrelated inventory row '..i end
            local fragments={[value.sections.bulk]=A.Json.encode(value.sections.bulk)}
            local compress=A.VisualContext.Compress;normalStarted=false
            A.VisualContext.Compress=function(input)
                if input:find('"schemaVersion":3',1,true) then normalStarted=true end
                return compress(input)
            end
            A.VisualContext.Queue(value,fragments)
            for i=1,1000 do
                A.VisualContext.Update();page=A.VisualContext.NextChangedPacket(false)
                if page then break end
            end
            assert(page and not normalStarted and not A.workActive)
            """);
        Assert.True(Packet(lua,"page").IsDelta);
    }

    [Fact]
    public void CompactDecoderRejectsDamageTruncationWrongChannelsAndResizesItsCachedGrid()
    {
        var packet=new VisualContextPacket(1,2,1000,1000,200,0,1,new byte[200],false);
        VisualGrid? grid=null;
        using(var shortFrame=VisualContextStripCodec.RenderCompactFixture(packet))
        {
            Assert.Equal(9,shortFrame.Height); // Header plus four occupied data rows and margins.
            Assert.NotNull(VisualContextStripCodec.Find(new(shortFrame),VisualContextChannel.Recovery,ref grid));
            Assert.Null(VisualContextStripCodec.Find(new(shortFrame),VisualContextChannel.Changes));
            using var truncated=shortFrame.Clone(new Rectangle(0,0,shortFrame.Width,shortFrame.Height-3),shortFrame.PixelFormat);
            Assert.Null(VisualContextStripCodec.Find(new(truncated)));
            shortFrame.SetPixel(2,3,Color.White);
            Assert.Null(VisualContextStripCodec.Find(new(shortFrame),VisualContextChannel.Recovery,ref grid));
        }
        packet=packet with {TotalBytes=1024,Payload=new byte[1024]};
        using var larger=VisualContextStripCodec.RenderCompactFixture(packet,2.5);
        Assert.Equal(packet.Encode(),VisualContextStripCodec.Find(new(larger),VisualContextChannel.Recovery,ref grid)?.Encode());
    }

    [Fact]
    public void SmallSectionChangesArriveBeforeLargeDeltaAndRecoveryWithoutClaimingCompleteContext()
    {
        var lua=VisualDeltaTests.Runtime();
        lua.DoString("""
            clock=1000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={client={status='available',observedAt=clock,data={flavor='Forever',version='1.60.1',build='71139'}},
                    character={status='available',observedAt=clock,data={level=17}},
                    inventory={status='available',observedAt=clock,data={rows={}}}},events={},blocked=false}
            for i=1,2000 do value.sections.inventory.data.rows[i]='Observed item '..i end
            A.VisualContext.Prepare(value)
            """);
        var assembler=new VisualContextAssembler(new Clock());
        var first=Packet(lua,"A.VisualContext.NextPacket(false,true)");
        Assert.True(first.PageCount>4);
        ObservationExport? baseline=assembler.Accept(first,["Player-test"]);
        for(var i=1;i<first.PageCount;i++)baseline=assembler.Accept(Packet(lua,"A.VisualContext.NextPacket(false,true)"),["Player-test"]);
        Assert.NotNull(baseline);
        lua.DoString("""
            A.VisualContext.NextPacket(false,true)
            clock=1001;value.observedAt=clock;value.exportId='changed';value.collectorRevision=2
            A.state.version=1
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            value.sections.inventory={status='available',observedAt=clock,data={rows={}}}
            for i=1,2000 do value.sections.inventory.data.rows[i]='Changed inventory item '..i end
            value.events={{sequence=1,kind='level_changed',key='level',observedAt=clock,current=18}}
            A.state.collectorSequence=1;A.VisualContext.Prepare(value)
            """);
        var quick=Packet(lua,"A.VisualContext.NextChangedPacket(false)");
        Assert.Equal(1,quick.PageCount);
        var partial=assembler.Accept(quick,["Player-test"]);
        Assert.NotNull(partial);Assert.True(partial.IsPartialChange);Assert.False(partial.IsQuestChange);
        Assert.Equal(["character"],partial.ChangedSections!);
        Assert.Equal(18,partial.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Equal(1,Packet(lua,"A.VisualContext.NextPacket(false,true)").PageIndex);
        var normal=Packet(lua,"A.VisualContext.NextChangedPacket(false)");
        Assert.True(normal.PageCount>4);Assert.False(assembler.Accept(normal,["Player-test"])?.IsPartialChange==true);
        ObservationExport? complete=null;
        for(var i=0;i<normal.PageCount*2 && complete is null;i++)
        {
            var received=assembler.Accept(Packet(lua,"A.VisualContext.NextChangedPacket(false)"),["Player-test"]);
            if(received is {IsPartialChange:false})complete=received;
        }
        Assert.NotNull(complete);Assert.Equal(2,complete.CollectorRevision);
        // Movement-only frames do not create more fast-lane transfers.
        lua.DoString("value.telemetry={status='available',observedAt=clock,data={mapId=1432,x=.7,y=.3}};A.VisualContext.Prepare(value)");
    }

    [Fact]
    public async Task PartialSectionImportPreservesUnrelatedObservationsAndBlocksInferenceUntilFullRevisionSurvivesRestart()
    {
        var directory=Path.Combine(Path.GetTempPath(),"adaptive-visual-"+Guid.NewGuid());
        try
        {
            var clock=new Clock();var provider=new Provider();var store=new SqliteCharacterStore(directory);
            var engine=new ObservationEngine(store,provider,clock);
            var baseline=new ObservationExport(2,"Player-test","session","base",1000,ContextTests.Update().Sections,[],null,false,CollectorRevision:1);
            await engine.ImportAsync(baseline,default);
            var delta=new VisualContextDelta(6,"section-change","Player-test","session","quick","base",1001,
                new(){["character"]=new("available",1001,new(){["level"]=18,["moneyCopper"]=100})},[],[new(1,"level_changed","level",1001)],false,CollectorRevision:3);
            var partial=VisualContextDelta.Apply(JsonSerializer.Serialize(delta,Protocol.Json),baseline);
            Assert.False(ObservationProtocol.Read(JsonSerializer.Serialize(partial,Protocol.Json)).IsPartialChange);
            var state=await engine.ImportAsync(partial,default);
            Assert.Equal("base",state.LastExportId);Assert.Equal(1000,state.ExportedAt);Assert.Equal(1,state.CollectorRevision);
            Assert.True(PriorityScheduling.ContextPending(state));Assert.Equal(3,state.QuestContextRevision);
            Assert.Equal(baseline.Sections.Count,state.Sections.Count);Assert.Single(state.History);
            var replay=delta with {ExportId="same-observations-later",ObservedAt=1002,CollectorRevision=4,
                Sections=new(){["character"]=new("available",1002,new(){["moneyCopper"]=100,["level"]=18})}};
            var previousVersion=state.Version;
            state=await engine.ImportAsync(VisualContextDelta.Apply(JsonSerializer.Serialize(replay,Protocol.Json),baseline),default);
            Assert.Equal(3,state.QuestContextRevision);Assert.Equal(previousVersion,state.Version);
            engine=new ObservationEngine(new SqliteCharacterStore(directory),provider,clock);
            Assert.True(PriorityScheduling.ContextPending((await engine.ReadAsync("Player-test",default))!));
            state=await engine.ImportAsync(baseline with {ExportId="old",CollectorRevision=2,ObservedAt=1001},default);
            Assert.Equal(18,state.Sections["character"].Data!["level"]!.GetValue<int>());
            state=await engine.ImportAsync(baseline with {ExportId="complete",CollectorRevision=3,ObservedAt=1001,Sections=new(state.Sections),Events=delta.Events},default);
            Assert.False(PriorityScheduling.ContextPending(state));Assert.Single(state.History);Assert.Equal(0,provider.Calls);
            var newEvent=replay with {ExportId="new-event",Events=[..delta.Events,new(2,"equipment_changed","gear",1002)]};
            state=await engine.ImportAsync(VisualContextDelta.Apply(JsonSerializer.Serialize(newEvent,Protocol.Json),baseline),default);
            Assert.Equal(4,state.QuestContextRevision);Assert.True(PriorityScheduling.ContextPending(state));Assert.Equal(2,state.History.Count);
            var newFacts=newEvent with {ExportId="new-facts",CollectorRevision=5,
                Sections=new(){["character"]=new("available",1002,new(){["level"]=18,["moneyCopper"]=101})}};
            state=await engine.ImportAsync(VisualContextDelta.Apply(JsonSerializer.Serialize(newFacts,Protocol.Json),baseline),default);
            Assert.Equal(5,state.QuestContextRevision);Assert.Equal(101,state.Sections["character"].Data!["moneyCopper"]!.GetValue<int>());
            foreach(var invalid in new[]{delta with {BaseExportId="wrong"},delta with {SessionId="other"},delta with {ReplaceMap=true},
                delta with {RemovedSections=["quests"]},delta with {CollectorRevision=1},delta with {Sections=[]}})
                Assert.Throws<ProtocolException>(()=>VisualContextDelta.Apply(JsonSerializer.Serialize(invalid,Protocol.Json),baseline));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if(Directory.Exists(directory))Directory.Delete(directory,true);
        }
    }

    [Fact]
    public void RepeatedSmallSectionObservationsDoNotPublishANewerFastRevisionForTimestampOrExportChanges()
    {
        var lua=VisualDeltaTests.Runtime();
        lua.DoString("""
            clock=1000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={character={status='available',observedAt=clock,data={level=17}}},events={},blocked=false}
            A.VisualContext.Prepare(value);A.VisualContext.NextPacket(false,true)
            clock=1001;value.exportId='changed';value.observedAt=clock;value.collectorRevision=2;A.state.version=1
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            value.events={{sequence=1,kind='level_changed',key='level',observedAt=1001,current=18}}
            A.state.collectorSequence=1;A.VisualContext.Prepare(value)
            """);
        var first=Packet(lua,"A.VisualContext.NextChangedPacket(false)");
        Assert.Equal(1001,first.ObservedAt);
        Packet(lua,"A.VisualContext.NextChangedPacket(false)"); // Complete-delta slot.
        lua.DoString("""
            clock=1002;value.exportId='same-but-later';value.observedAt=clock;value.collectorRevision=3;A.state.version=2
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            A.VisualContext.Prepare(value)
            """);
        var repeated=Packet(lua,"A.VisualContext.NextChangedPacket(false)");
        Assert.Equal(first.TransferHash,repeated.TransferHash);Assert.Equal(1001,repeated.ObservedAt);
        Packet(lua,"A.VisualContext.NextChangedPacket(false)");
        lua.DoString("""
            clock=1003;value.exportId='back-to-base';value.observedAt=clock;value.collectorRevision=4;A.state.version=3
            value.sections.character={status='available',observedAt=clock,data={level=17}};A.VisualContext.Prepare(value)
            A.VisualContext.NextChangedPacket(false);A.VisualContext.NextChangedPacket(false)
            clock=1004;value.exportId='changed-again';value.observedAt=clock;value.collectorRevision=5;A.state.version=4
            value.sections.character={status='available',observedAt=clock,data={level=18}};A.VisualContext.Prepare(value)
            """);
        Assert.Equal(1004,Packet(lua,"A.VisualContext.NextChangedPacket(false)").ObservedAt);
    }
}
