using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameDataReceptionTests
{
    private const string Character="Player-reception";
    private sealed class Clock:TimeProvider
    {
        public long Seconds=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Capture(Func<Bitmap?> frame):IVisualLocationCapture
    {
        public int Calls;
        public (Bitmap?,string) Read(string directory){Calls++;return(frame(),"Generated fixture only.");}
    }

    [Fact]
    public void FreshLocationReceivesGreenBetweenSamplesButReplaySavedDataAndDisabledCaptureCannotKeepItGreen()
    {
        var clock=new Clock();var packet=new VisualLocationPacket(VisualLocationPacket.HashCharacter(Character),1432,.2,.3,null,1000,1);
        var capture=new Capture(()=>VisualStripCodec.RenderBinaryFixture(packet));
        var settings=new RuntimeSettings(new(){EnableVisualLocationCapture=true});
        using var receiver=new VisualLocationReceiver(settings,()=>[Character],capture,clock);
        Assert.False(receiver.ReceivingGameData(Character));
        receiver.Tick();Assert.True(receiver.ReceivingGameData(Character));Assert.False(receiver.ReceivingGameData("Player-other"));
        clock.Seconds=1002;receiver.Tick();Assert.True(receiver.ReceivingGameData(Character));
        clock.Seconds=1004;receiver.Tick();Assert.False(receiver.ReceivingGameData(Character));
        packet=packet with{Sequence=2,ObservedAt=1004};receiver.Tick();Assert.True(receiver.ReceivingGameData(Character));
        settings.Current=settings.Current with{EnableVisualLocationCapture=false};Assert.False(receiver.ReceivingGameData(Character));
        var calls=capture.Calls;receiver.Tick();Assert.Equal(calls,capture.Calls);
    }

    [Fact]
    public void ValidContextPagesCountAsIncomingDataWithoutClaimingAFreshPositionOrRenewingOldPages()
    {
        var clock=new Clock();var page=new VisualContextPacket(VisualLocationPacket.HashCharacter(Character),123,1000,1000,2048,0,2,new byte[1024],false);
        var capture=new Capture(()=>VisualContextStripCodec.RenderBinaryFixture(page));
        var settings=new RuntimeSettings(new(){EnableVisualLocationCapture=true,EnableVisualContextImport=true});
        using var receiver=new VisualLocationReceiver(settings,()=>[Character],capture,clock);
        receiver.Tick();Assert.True(receiver.ReceivingGameData(Character));Assert.Null(receiver.Read(Character));
        Assert.Null(receiver.ActiveCharacterId); // Partial pages cannot select a profile.
        clock.Seconds=1004;receiver.Tick();Assert.False(receiver.ReceivingGameData(Character));
        page=page with{EmittedAt=1004};receiver.Tick();Assert.True(receiver.ReceivingGameData(Character));
        settings.Current=settings.Current with{EnableVisualContextImport=false};Assert.False(receiver.ReceivingGameData(Character));
        receiver.Tick();settings.Current=settings.Current with{EnableVisualContextImport=true};
        page=page with{CharacterHash=VisualLocationPacket.HashCharacter("Player-other")};receiver.Tick();
        Assert.False(receiver.ReceivingGameData(Character));
    }

    [Fact]
    public void FooterPlacesAccessibleIndicatorBeforeCoordinatesAndRefreshesItWithoutReloadingCharacterState()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-reception-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var receiving=false;var reads=0;
                var state=new CharacterState{CharacterId=Character,Telemetry=new("available",now,new(){["mapId"]=1432,["x"]=.523,["y"]=.354})};
                using var form=new MapForm(()=>{reads++;return[state];},directory,Character,
                    readGameDataReception:_=>receiving){Opacity=0,ShowInTaskbar=false};
                form.Show();form.PerformLayout();Application.DoEvents();
                var status=form.Controls.OfType<SplitContainer>().Single().Panel2.Controls.OfType<Panel>().Single(p=>p.Name=="MapStatus");
                var indicator=status.Controls.OfType<Label>().Single(l=>l.Name=="GameDataReception");
                var coordinates=status.Controls.OfType<Label>().Single(l=>l.Dock==DockStyle.Fill);
                Assert.True(indicator.Right<=coordinates.Left);Assert.Contains("52,3",coordinates.Text.Replace("52.3","52,3"));
                Assert.True(indicator.ForeColor.R>indicator.ForeColor.G);Assert.Equal("Disconnected for game",indicator.AccessibleDescription);
                var tooltip=(ToolTip)typeof(MapForm).GetField("closeTip",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(form)!;
                Assert.StartsWith("Disconnected for game",tooltip.GetToolTip(indicator));
                var previousReads=reads;
                void Refresh()=>typeof(MapForm).GetMethod("RefreshVisualPosition",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                void Preview(string name)
                {
                    if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is not {} output)return;
                    Directory.CreateDirectory(output);using var bitmap=new Bitmap(status.Width,status.Height);
                    status.DrawToBitmap(bitmap,new(Point.Empty,status.Size));bitmap.Save(Path.Combine(output,name));
                }
                receiving=true;Refresh();Assert.Equal(Color.LimeGreen,indicator.ForeColor);
                Assert.Equal("Receiving game data; awaiting fresh position",indicator.AccessibleDescription);Preview("game-data-green.png");
                receiving=false;Refresh();Assert.True(indicator.ForeColor.R>indicator.ForeColor.G);
                Assert.Equal("Disconnected for game",indicator.AccessibleDescription);Preview("game-data-red.png");
                Assert.StartsWith("Disconnected for game",tooltip.GetToolTip(indicator));
                Assert.Equal(previousReads,reads);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
