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
        wait.Start(0);
        var initial = wait.Text(0);
        Assert.EndsWith("_", initial);
        Assert.Equal(initial, wait.Frame(29));
        Assert.Equal(initial.Length + 1, wait.Frame(30).Length);
        Assert.DoesNotContain("_", wait.Frame(200));
        Assert.EndsWith("_", wait.Frame(400));
        Assert.True(wait.IsTyping);

        Assert.StartsWith("0:00  ·  ", wait.Frame(1000));
        Assert.StartsWith("0:01  ·  ", wait.Text(1000));
        var full = wait.Text(2000).Split("  ·  ")[1];
        Assert.False(wait.IsTyping);
        Assert.EndsWith("...", full);
        Assert.StartsWith(initial[..^1].Split("  ·  ")[1], full);
        Assert.EndsWith(full[..^2], wait.Text(3000));
        Assert.EndsWith(full[..^1], wait.Text(4000));
        Assert.EndsWith(full, wait.Text(5000));
        Assert.EndsWith("_", wait.Text(6000));
        Assert.True(wait.IsTyping);
        Assert.DoesNotContain(full, wait.Text(8000));
        wait.Start(9000);
        Assert.StartsWith("0:00", wait.Text(9000));
        Assert.True(wait.IsTyping);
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
