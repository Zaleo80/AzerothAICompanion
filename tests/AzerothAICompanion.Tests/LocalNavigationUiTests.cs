using AzerothAICompanion.Core;
using AzerothAICompanion.Bridge;
using System.Windows.Forms;
using System.Reflection;
namespace AzerothAICompanion.Tests;

public sealed class LocalNavigationUiTests
{
    [Fact]
    public void ChecklistSquaresToggleManualConfirmationAndCharacterDialogDefaultsToSeven()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                var state=new CharacterState{CharacterId="fixture",Advice=new(NextSteps:"1. Speak to the trainer.")};
                using var panels=new AdvicePanels(true);using var host=new Form{Opacity=0,ShowInTaskbar=false,Size=new(600,700)};
                host.Controls.Add(panels);host.Show();panels.Display(state.Advice,[],state:state);Application.DoEvents();
                static IEnumerable<Control> Children(Control c)=>c.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Children(child)));
                var text=Children(panels).OfType<RichTextBox>().Single(box=>box.Name=="QuestBriefing");
                Assert.Contains("☐ 1. Speak to the trainer.",text.Text);var calls=0;
                panels.StepCompletionRequested+=(key,complete)=>{calls++;state=NextStepChecklist.Set(state,key,complete,1000);};
                var glyph=text.Text.IndexOf('☐');var point=text.GetPositionFromCharIndex(glyph);point.Offset(2,2);
                typeof(Control).GetMethod("OnMouseClick",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(text,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
                Assert.Equal(1,calls);Assert.Equal("Manual",state.NextStepChecks[0].CompletionSource);Assert.Empty(state.History);
                panels.Display(state.Advice,[],state:state);Assert.Contains("☑ 1.",text.Text);
                using var dialog=new CharacterPreferencesDialog(state);dialog.Show();
                var maximum=Children(dialog).OfType<NumericUpDown>().Single(control=>control.Name=="MaximumNextSteps");
                Assert.Equal(7,maximum.Value);maximum.Value=8;
                Children(dialog).OfType<Button>().Single(button=>button.Text=="Save").PerformClick();
                Assert.Equal(8,dialog.Value.MaximumNextSteps);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();Assert.Null(failure);
    }
}
