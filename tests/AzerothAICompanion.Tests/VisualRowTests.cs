using System.Drawing;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class VisualRowTests
{
    [Fact]
    public void MovedOriginalUsesOnlyTheIndicatedVisibleBlock()
    {
        var block = new Rectangle(470,320,260,56);
        Bitmap Copy(Rectangle area)
        {
            if (area==block) return new Bitmap(area.Width,area.Height);
            Assert.Equal(new Rectangle(0,0,16,1),area);
            var marker=new Bitmap(16,1);
            Color[] header=[Color.Red,Color.Lime,Color.Blue,Color.Cyan,Color.Magenta,Color.Yellow];
            for(int i=0;i<6;i++)marker.SetPixel(i,0,header[i]);
            int value=block.X+(block.Y<<15);
            for(int i=6;i<16;i++,value>>=3)
                marker.SetPixel(i,0,Color.FromArgb((value&1)*255,((value>>1)&1)*255,((value>>2)&1)*255));
            return marker;
        }
        using var display=DesktopVisualLocationCapture.ReadPlaced(1920,1080,(_,_)=>true,Copy);
        Assert.Equal(block.Size,display!.Size);
    }

    [Fact]
    public void CollectorMovesLocksAndFallsBackWithoutAdvancingPacketsTwice()
    {
        var lua = AddonTests.Runtime();
        foreach (var file in new[]{"VisualContext.lua","VisualLocation.lua"})
            lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector",file)));
        lua.DoString("""
            local check,n=assert,0
            local function assert(ok)
                n=n+1
                check(ok,"placement check "..n)
            end
            local width,cursor,updates=960,1080,0
            UIParent={GetEffectiveScale=function() return 2 end,GetWidth=function() return width end,GetHeight=function() return 540 end}
            function GetCursorPosition() return 0,cursor end
            local row,button,legacy
            local function noop() end
            function CreateFrame(kind,name)
                local f={shown=true,SetScale=noop,SetFrameStrata=noop,ClearAllPoints=noop,SetAllPoints=noop,
                    SetColorTexture=noop,SetText=noop,RegisterForDrag=noop,CreateTexture=function(self) return {} end}
                function f:CreateTexture() return {ClearAllPoints=noop,SetPoint=noop,SetSize=noop,SetAllPoints=noop,SetColorTexture=noop,Show=noop,Hide=noop} end
                function f:SetSize(w,h) self.w=w; self.h=h end
                function f:SetPoint(a,b,c,x,y) self.x=x; self.y=y end
                function f:EnableMouse(value) self.mouse=value end
                function f:IsShown() return self.shown end
                function f:Show() self.shown=true end
                function f:Hide() self.shown=false end
                function f:SetScript(key,fn) self[key]=fn end
                if kind=="Button" then button=f elseif name then if name~='AzerothAICompanionLocator' then legacy=f end else row=f end
                return f
            end
            A.VisualContext.NextPacket=function() updates=updates+1 end
            A.VisualContext.NextChangedPacket=noop
            A.VisualContext.NextEventPacket=noop
            A.VisualContext.CreateDisplay=noop
            A.VisualContext.MoveDisplay=noop
            A.VisualContext.Render=noop
            A.Print=noop
            A.state={visualLocationEnabled=true,collectContext=true,characterId="Player-test"}
            local function tick()
                A.RenderVisualLocation({data={mapId=42,x=.2,y=.3},status="available",observedAt=1000})
            end
            tick()
            assert(row.shown and row.w==1920 and row.h==1 and row.y==0 and row.mouse==false)
            A.StripeCommand("legacy")
            tick()
            assert(legacy.shown and not row.shown)
            A.StripeCommand("unlock")
            button.OnDragStart()
            cursor=540
            button.OnUpdate()
            button.OnDragStop()
            A.StripeCommand("lock")
            assert(not button.shown and legacy.y==-540)
            A.StripeCommand("reset")
            tick()
            assert(legacy.x==8 and legacy.y==-8)
            A.StripeCommand("compact")
            tick()
            assert(row.shown and row.w==640 and row.h==3 and row.y==0)
            A.state.stripeSize=1
            A.StripeCommand("bottom")
            tick()
            assert(row.shown and row.y==-1079 and not legacy.shown and updates==5)
            width=540
            local physicalWidth,physicalHeight=3640,1920
            function GetPhysicalScreenSize() return physicalWidth,physicalHeight end
            function row:SetIgnoreParentScale(value) self.independent=value end
            function row:SetScale(value) self.scale=value end
            function row:GetEffectiveScale() return self.scale end
            tick()
            assert(row.independent and math.abs(row.scale*1920/768-1)<0.000001)
            A.StripeCommand('top')
            tick()
            assert(row.shown and row.w==3640 and row.h==1 and row.y==0 and not legacy.shown)
            A.StripeCommand("left")
            tick()
            assert(row.w==1 and row.h==1920 and row.x==0 and row.y==0)
            A.StripeCommand("right")
            tick()
            assert(row.w==1 and row.h==1920 and row.x==3639 and row.y==0)
            physicalWidth,physicalHeight=2560,1440
            tick()
            assert(row.shown and row.w==2 and row.h==960 and row.x==2558)
            assert(math.abs(row.scale*1440/768-1)<0.000001)
            physicalWidth,physicalHeight=3640,1920
            tick()
            assert(row.w==1 and row.x==3639 and row.h==1920)
            A.StripeCommand("top")
            physicalWidth=1080
            tick()
            assert(row.w==960 and row.h==2 and row.x==0)
            physicalWidth,physicalHeight=1920,1080
            tick()
            assert(row.w==1920 and row.h==1 and row.y==0)
            function GetPhysicalScreenSize() error("unavailable") end
            tick()
            assert(row.shown and row.w==960 and row.h==2)
            A.state.visualLocationEnabled=false
            tick()
            assert(not row.shown and not legacy.shown and updates==14)
            """);
    }

    [Theory]
    [InlineData(1773,5)]
    [InlineData(1920,5)]
    [InlineData(2560,4)]
    [InlineData(3440,3)]
    [InlineData(3840,3)]
    [InlineData(5120,2)]
    public void LuaFullLoadSurvivesMovementAndBrightnessChanges(int width,int depth)
    {
        Assert.Equal(depth,VisualRow.Depth(width));
        var lua = AddonTests.Runtime();
        foreach (var file in new[]{"VisualContext.lua","VisualLocation.lua"})
            lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector",file)));
        var location = new VisualLocationPacket(5,42,.25,.5,null,1000,1,5,true,new(42,new(.2,.3)));
        var random = new Random(11);
        byte[] Page(uint id)
        {
            var payload = new byte[1024];
            random.NextBytes(payload);
            return new VisualContextPacket(5,id,1000,1000,1024,0,1,payload,false,UpdatesPerSecond:5).Encode();
        }
        var packets = new[]{location.Encode(),Page(11),Page(12),Page(13)};
        var args = string.Join(",",packets.Select(bytes=>"{" + string.Join(",",bytes) + "}"));
        using var bitmap = new Bitmap(width,1);
        // A clipped display maps the first two full-range 5-bit levels to black.
        int Channel(double value, int gain, int offset) => width == 1920
            ? Math.Clamp((int)(value * 280) - 10, 0, 254)
            : (int)(value * gain) + offset;
        lua.Globals["paint"] = (Action<int,double,double,double>)((i,r,g,b) =>
            bitmap.SetPixel(i-1,0,Color.FromArgb(Channel(r,190,10),Channel(g,200,8),Channel(b,210,6))));
        lua.DoString($"assert(A.VisualLocation.PackRow({width},{args},paint))");
        var capture = new DesktopVisualLocationCapture();
        int y = 0;
        Bitmap Copy(Rectangle area)
        {
            var image = new Bitmap(area.Width,area.Height);
            if (area.Top <= y && y < area.Bottom)
                for (int x=0;x<area.Width;x++) image.SetPixel(x,y-area.Top,bitmap.GetPixel(x,0));
            return image;
        }
        foreach (int top in new[]{0,1079,521})
        {
            y = top;
            using var found = capture.ReadRow(width,1080,(_,_)=>true,Copy);
            Assert.NotNull(found);
            var row = VisualRow.Decode(new VisualPixels(found));
            Assert.NotNull(row);
            Assert.Equal(location,row.Location);
            Assert.Equal(packets[1],row.Recovery!.Encode());
            Assert.Equal(packets[2],row.Changes!.Encode());
            Assert.Equal(packets[3],row.Event!.Encode());
        }
        if (width == 1920)
        {
            foreach(var (w,h,x,originY,run,vertical) in new[]{
                (3640,1920,16,0,640,false),(3640,1920,64,0,960,false),(1600,900,0,897,640,false),
                (2560,1440,2558,160,960,true),(1600,900,0,0,640,true)})
            {
                Bitmap Sample(Rectangle area)
                {
                    var image=new Bitmap(area.Width,area.Height);
                    for(int i=0;i<1920;i++)
                    {
                        int px=x+(vertical?i/run:i%run),py=originY+(vertical?i%run:i/run);
                        if(area.Contains(px,py))image.SetPixel(px-area.X,py-area.Y,i==0?(run==640?Color.White:Color.Lime):bitmap.GetPixel(i,0));
                    }
                    return image;
                }
                using var placed=DesktopVisualLocationCapture.ReadPlaced(w,h,(px,_)=>w!=3640||px<1080,Sample);
                Assert.NotNull(placed);
                var decoded=VisualRow.Decode(new VisualPixels(placed));
                Assert.Equal(location,decoded!.Location);
                Assert.Equal(packets[3],decoded.Event!.Encode());
                Assert.Null(DesktopVisualLocationCapture.ReadPlaced(w,h,(_,_)=>false,Sample));
            }
            var edges = new DesktopVisualLocationCapture();
            foreach (var edge in new[] { 0,3639 })
            {
                using var column = edges.ReadRow(3640,1920,(x,_)=>x==edge,area=>
                {
                    Assert.Equal(1,area.Width);
                    var image=new Bitmap(1,area.Height);
                    for(int i=0;i<area.Height;i++) image.SetPixel(0,i,bitmap.GetPixel(i,0));
                    return image;
                });
                Assert.NotNull(column);
                var vertical=VisualRow.Decode(new VisualPixels(column));
                Assert.Equal(location,vertical!.Location);
                Assert.Equal(packets[3],vertical.Event!.Encode());
            }
        }
        bitmap.SetPixel(90,0,bitmap.GetPixel(90,0).R>100 ? Color.Black : Color.White);
        Assert.Null(VisualRow.Decode(new VisualPixels(bitmap)));
        Assert.Null(capture.ReadRow(width,1080,(x,_)=>x<width-1,Copy));
        Assert.Equal(0,VisualRow.Depth(1772));
        lua.DoString("assert(not A.VisualLocation.PackRow(1772))");
    }
}
