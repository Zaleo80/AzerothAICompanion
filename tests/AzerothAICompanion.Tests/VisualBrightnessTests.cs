using System.Drawing;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class VisualBrightnessTests
{
    [Fact]
    public void CoveredUnusedDiscoveryAreaFallsBackToTheClearStripRegionAndRecoversAfterWindowMovement()
    {
        var capture=new DesktopVisualLocationCapture();
        for(var i=0;i<8;i++)capture.ObserveDecodedFrame(false);
        Assert.Equal(new Size(2048,640),capture.RegionFor(2560,1440,96));
        var selected=capture.VisibleRegion(2560,1440,96,(x,_)=>x<700);
        Assert.Equal(new Size(600,200),selected!.Value.Size);
        Assert.Equal(1,selected.Value.Expansion);
        capture.ObserveDecodedFrame(true);
        Assert.Equal(new Size(600,200),capture.RegionFor(2560,1440,96));
        Assert.Null(capture.VisibleRegion(2560,1440,96,(x,y)=>x>10 && y>10));
        Assert.Equal(new Size(600,200),capture.VisibleRegion(2560,1440,96,(_,_)=>true)!.Value.Size);
    }

    [Fact]
    public void VisibleLocationRowStillDecodesWithTheAreaBelowAndToTheRightCovered()
    {
        var capture = new DesktopVisualLocationCapture();
        var size = capture.VisibleRegion(1920,1080,96,(x,y) => x < 220 && y < 24)!.Value.Size;
        var packet = new AzerothAICompanion.Core.VisualLocationPacket(123, 1455, .2, .4, null, 1000, 1);
        using var row = VisualStripCodec.RenderBinaryFixture(packet);
        using var frame = new Bitmap(size.Width,size.Height);
        using (var graphics = Graphics.FromImage(frame)) graphics.DrawImageUnscaled(row,8,8);
        Assert.Equal(packet, VisualStripCodec.Find(frame));
        Assert.Null(capture.VisibleRegion(1920,1080,96,(x,y) => y < 10));
        Assert.Equal(new Size(600,200),capture.VisibleRegion(1920,1080,96,(_,_) => true)!.Value.Size);
    }

    [Fact]
    public void UnusualScalingExpandsOnlyTheBoundedVisibleRegionAndKeepsAWorkingSize()
    {
        var capture=new DesktopVisualLocationCapture();
        Assert.Equal(new Size(600,200),capture.RegionFor(7680,4320,96));
        for(var i=0;i<4;i++)
        {capture.VisibleRegion(7680,4320,96,(_,_)=>true);capture.ObserveDecodedFrame(false);}
        Assert.Equal(new Size(1200,400),capture.RegionFor(7680,4320,96));
        capture.ObserveDecodedFrame(true);
        Assert.Equal(new Size(1200,400),capture.RegionFor(7680,4320,96));
        for(var i=0;i<20;i++)capture.ObserveDecodedFrame(false);
        Assert.Equal(new Size(2048,640),capture.RegionFor(7680,4320,96));
        Assert.Equal(new Size(320,100),capture.RegionFor(320,100,96));
    }

    internal static Bitmap Transform(Bitmap source,double gain,int offset,double gamma)
    {
        var image=new Bitmap(source.Width+43,source.Height+19);
        using(var graphics=Graphics.FromImage(image))graphics.Clear(Color.FromArgb(25,25,25));
        int Value(byte value)=>(int)Math.Clamp(Math.Round(Math.Pow(value/255d,gamma)*255*gain+offset),0,255);
        for(var y=0;y<source.Height;y++)for(var x=0;x<source.Width;x++)
        {var color=source.GetPixel(x,y);image.SetPixel(x+31,y+11,Color.FromArgb(Value(color.R),Value(color.G),Value(color.B)));}
        return image;
    }

    [Theory]
    [InlineData(96)] [InlineData(120)] [InlineData(144)] [InlineData(192)] [InlineData(240)]
    [InlineData(288)] [InlineData(384)] [InlineData(480)] [InlineData(768)]
    public void CaptureBoundsFitTheFullDisplayAcrossMonitorDpiAndRemainInsideTheClient(uint dpi)
    {
        var region=DesktopVisualLocationCapture.CaptureSize(7680,4320,dpi);
        Assert.True(region.Width>=Math.Min(2048,Math.Ceiling(276*dpi/96d)));Assert.True(region.Height>=Math.Ceiling(75*dpi/96d));
        Assert.InRange(region.Width,1,2048);Assert.InRange(region.Height,1,640);
        Assert.Equal(new Size(320,100),DesktopVisualLocationCapture.CaptureSize(320,100,dpi));
        Assert.Equal(new Size(2048,640),DesktopVisualLocationCapture.CaptureSize(7680,4320,dpi,4));
    }

    [Theory]
    [InlineData(1,1,0,1)] [InlineData(1.3333333,1.3,-10,.6)] [InlineData(1.75,.4,20,2.4)]
    [InlineData(2.5,2,-10,.25)] [InlineData(3.5555556,.6,40,4)] [InlineData(5,1.4,10,1)]
    public void BinaryLocationAndEveryContextChannelSurviveBrightnessGammaOffsetsAndFractionalScaling(double cell,double gain,int offset,double gamma)
    {
        var location=new VisualLocationPacket(123,1432,.23456,.34567,1.2,1000,17);
        using(var fixture=VisualStripCodec.RenderBinaryFixture(location,cell*2))
        using(var image=Transform(fixture,gain,offset,gamma))Assert.Equal(location,VisualStripCodec.Find(image));
        var payload=new byte[1024];new Random(73).NextBytes(payload);
        var page=new VisualContextPacket(123,456,1000,1000,1024,0,1,payload,false);
        foreach(var channel in Enum.GetValues<VisualContextChannel>())
        {
            using var fixture=VisualContextStripCodec.RenderBinaryFixture(page,cell,channel);
            using var image=Transform(fixture,gain,offset,gamma);
            Assert.Equal(page.Encode(),VisualContextStripCodec.Find(new(image),channel)?.Encode());
        }
    }

    [Fact]
    public void CachedGridAdaptsToChangedBrightnessAndScaleAndRejectsDamagedOrIndistinguishableFrames()
    {
        var packet=new VisualLocationPacket(123,1432,.2,.3,null,1000,17);VisualGrid? grid=null;
        foreach(var cell in new[]{2d,3.5555556,1.75})
        {
            using var fixture=VisualStripCodec.RenderBinaryFixture(packet,cell);
            using var image=Transform(fixture,.5,30,2);
            Assert.Equal(packet,VisualStripCodec.Find(new(image),ref grid));Assert.True(grid!.Value.Binary);
        }
        using var valid=VisualStripCodec.RenderBinaryFixture(packet,2);
        using(var graphics=Graphics.FromImage(valid))graphics.FillRectangle(Brushes.White,2,4,2,2);
        Assert.Null(VisualStripCodec.Find(new(valid),ref grid));
        using var erased=Transform(valid,0,255,1);
        Assert.Null(VisualStripCodec.Find(erased));
    }

    [Fact]
    public void LuaDisplayBitsPreserveEveryPayloadBitInWindowsOrder()
    {
        var lua=AddonTests.Runtime();
        var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/VisualLocation.lua")));
        lua.DoString("bytes={};for i=0,255 do bytes[#bytes+1]=i end;bits=A.VisualLocation.DisplayBits(bytes)");
        var bits=lua.Globals.Get("bits").Table;
        Assert.Equal(2048,bits.Length);
        for(var index=0;index<2048;index++)Assert.Equal((index/8>>(7-index%8))&1,bits.Get(index+1).Number);
    }
}
