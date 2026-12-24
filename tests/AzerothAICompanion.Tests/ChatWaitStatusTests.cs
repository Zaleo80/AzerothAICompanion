using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

public sealed class ChatWaitStatusTests
{
    private sealed class Clock : TimeProvider
    {
        internal long Now=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Now);
    }
    private static IEnumerable<Control> Children(Control parent)=>parent.Controls.Cast<Control>()
        .SelectMany(child=>new[]{child}.Concat(Children(child)));

    [Fact]
    public void ActivitiesCycleDotsTwiceBeforeChangingAndRestartOnSend()
    {
        var wait = new ChatWaitStatus();
        wait.Start(100);
        var first = wait.Text(100).Split("  ·  ")[1];
        Assert.EndsWith(".", first);
        Assert.EndsWith(first + ".", wait.Text(101));
        Assert.EndsWith(first + "..", wait.Text(102));
        Assert.EndsWith(first, wait.Text(103));
        Assert.Equal(wait.Text(103), wait.Text(103));
        Assert.DoesNotContain(first, wait.Text(106));
        wait.Start(200);
        Assert.StartsWith("0:00", wait.Text(200));
    }

    [Fact]
    public void BusyChatShowsElapsedTimeAndTimeoutLeavesQuestionInHistory()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                var clock=new Clock();var reply=new TaskCompletionSource<string>();
                using var view=new AdviceView(()=> (null,"Navigation paused after a failed attempt"),compact:true,timeProvider:clock,
                    sendChat:(_,_,_)=>reply.Task);
                using var host=new Form{Opacity=0,ShowInTaskbar=false,Size=new(475,650)};
                host.Controls.Add(view);host.Show();
                var composer=Children(view).OfType<ChatComposerTextBox>().Single();
                var status=Children(view).OfType<Label>().Single(label=>label.Name=="ChatStatus");
                composer.Text="Fixture question";composer.PressEnter();
                Assert.False(composer.CanSend);Assert.True(status.Visible);Assert.StartsWith("0:00",status.Text);
                Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
                Assert.Equal("ChatLog",status.Parent!.Name);
                Assert.True(status.Width >= TextRenderer.MeasureText(status.Text,status.Font).Width);
                clock.Now+=65;
                ((Action)typeof(AdviceView).GetField("refreshNow",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(view)!)();
                Assert.Contains("1:05",status.Text);Assert.DoesNotContain("Navigation paused",status.Text);
                reply.SetException(new TimeoutException("Fixture stalled request; review Recovery."));Application.DoEvents();
                Assert.True(composer.CanSend);Assert.Empty(composer.Text);
                composer.PressKey(Keys.Up);
                Assert.Equal("Fixture question",composer.Text);
                Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus"); Assert.True(status.Visible);
                Assert.Contains("Fixture stalled request",status.Text);Assert.DoesNotContain("1:05",status.Text);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();Assert.Null(failure);
    }
}
