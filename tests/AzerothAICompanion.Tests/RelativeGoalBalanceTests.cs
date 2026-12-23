using AzerothAICompanion.Core;
namespace AzerothAICompanion.Tests;
public sealed class RelativeGoalBalanceTests
{
    [Fact]
    public void RandomDragsUsePositiveExactSharesWithinDoubleImportanceForDifferentGoalCounts()
    {
        var random = new Random(84);
        for (var n = 1; n <= 64; n++)
        {
            var goals = GoalPreferences.Normalize(Enumerable.Range(0,n).Select(i => new WeightedGoal("goal"+i,"Goal "+i,0)).ToList());
            var scores = goals.ToDictionary(g=>g.Id,_=>1d);
            for(var drag=0;drag<100;drag++)
            {
                scores[goals[random.Next(n)].Id]=1+random.NextDouble();
                goals=RelativeGoalBalance.Allocate(goals,scores);
                Assert.Equal(10000,goals.Sum(g=>g.Weight)); Assert.True(goals.Min(g=>g.Weight)>0);
                Assert.True(goals.Max(g=>g.Weight)<=2*goals.Min(g=>g.Weight));
            }
        }
    }
    [Fact]
    public void LocksStayExactAndImpossibleLocksNeedExplicitUnlocking()
    {
        var goals=new List<WeightedGoal>{new("a","A",1250,true),new("b","B",1250),new("c","C",1250),new("d","D",1250),new("e","E",1250),new("f","F",1250),new("g","G",1250),new("h","H",1250)};
        var result=RelativeGoalBalance.Allocate(goals,goals.ToDictionary(g=>g.Id,g=>g.Id=="b"?2d:1d));
        Assert.Equal(1250,result[0].Weight); Assert.Equal(10000,result.Sum(g=>g.Weight));
        Assert.Throws<ProtocolException>(()=>RelativeGoalBalance.Allocate([new("a","A",9000,true),new("b","B",1000)],new Dictionary<string,double>()));
    }
    [Fact]
    public void WheelScrollAndDraggingKeepRowsAndScrollPositionStable()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                using var editor=new AzerothAICompanion.Bridge.GoalBalanceEditor(false);
                using var form=new System.Windows.Forms.Form { ClientSize=new(580,320), Opacity=0, ShowInTaskbar=false };
                form.Controls.Add(editor);
                editor.LoadProfile(new() { Goals=GoalPreferences.Normalize(Enumerable.Range(0,20).Select(i=>new WeightedGoal("goal"+i,"Goal "+i,0)).ToList()) });
                form.Show(); form.PerformLayout();
                IEnumerable<System.Windows.Forms.Control> Children(System.Windows.Forms.Control c)=>c.Controls.Cast<System.Windows.Forms.Control>().SelectMany(x=>new[]{x}.Concat(Children(x)));
                Assert.Empty(Children(editor).OfType<System.Windows.Forms.NumericUpDown>());
                Assert.Empty(Children(editor).OfType<System.Windows.Forms.TrackBar>());
                var slider=Children(editor).OfType<AzerothAICompanion.Bridge.GoalImportanceSlider>().First();
                var rows=(System.Windows.Forms.ScrollableControl)slider.Parent!.Parent!;
                typeof(System.Windows.Forms.Control).GetMethod("OnMouseWheel",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(slider,[new System.Windows.Forms.HandledMouseEventArgs(System.Windows.Forms.MouseButtons.None,0,20,20,-120)]);
                Assert.True(rows.AutoScrollPosition.Y<0); var position=rows.AutoScrollPosition;
                typeof(System.Windows.Forms.Control).GetMethod("OnKeyDown",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(slider,[new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.End)]);
                Assert.Equal(position,rows.AutoScrollPosition); Assert.Same(slider,Children(editor).OfType<AzerothAICompanion.Bridge.GoalImportanceSlider>().First());
                typeof(System.Windows.Forms.Control).GetMethod("OnMouseWheel",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(slider,[new System.Windows.Forms.HandledMouseEventArgs(System.Windows.Forms.MouseButtons.None,0,20,20,-15)]);
                Assert.True(rows.AutoScrollPosition.Y<position.Y);
                var check=Children(editor).OfType<AzerothAICompanion.Bridge.WowCheckBox>().First();
                var lockedWeight=editor.Profile.Goals[0].Weight;
                typeof(System.Windows.Forms.CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(check,[EventArgs.Empty]);
                Assert.True(check.Checked); Assert.True(editor.Profile.Goals[0].Locked); Assert.False(slider.Enabled);
                var other=Children(editor).OfType<AzerothAICompanion.Bridge.GoalImportanceSlider>().Skip(1).First();
                typeof(System.Windows.Forms.Control).GetMethod("OnKeyDown",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(other,[new System.Windows.Forms.KeyEventArgs(System.Windows.Forms.Keys.End)]);
                Assert.Equal(lockedWeight,editor.Profile.Goals[0].Weight);
                if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_ONBOARDING_PREVIEW") is {} dir)
                {
                    Directory.CreateDirectory(dir); using var bitmap=new System.Drawing.Bitmap(form.Width,form.Height);
                    form.DrawToBitmap(bitmap,new(System.Drawing.Point.Empty,form.Size)); bitmap.Save(Path.Combine(dir,"compact-sliders.png"));
                }
            }
            catch(Exception failure){error=failure;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(error);
    }
}
