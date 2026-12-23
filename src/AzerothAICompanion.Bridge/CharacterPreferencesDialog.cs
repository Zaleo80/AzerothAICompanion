using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class CharacterPreferencesDialog : Form
{
    internal CharacterPreferences Value = new();
    internal CharacterPreferencesDialog(CharacterState state)
    {
        Text="Preferences — "+CharacterChoice.From(state).Label;
        Size=new(560,480); MinimumSize=Size; StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=false; MinimizeBox=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=7,Padding=new(16)};
        layout.ColumnStyles.Add(new(SizeType.Absolute,190)); layout.ColumnStyles.Add(new(SizeType.Percent,100));
        for(var i=0;i<6;i++) layout.RowStyles.Add(new(SizeType.Absolute,46));
        var pref=state.Preferences;
        ComboBox Choice(string[] values,string selected)
        {
            var box=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
            box.Items.AddRange(values.Cast<object>().ToArray()); box.SelectedItem=selected; return box;
        }
        var soloRole=Choice(["Unspecified","Healer","Tank","Damage"],pref.SoloRole);
        var groupRole=Choice(["Unspecified","Healer","Tank","Damage"],pref.GroupRole);
        var group=Choice(["Observed","Solo","Group"],pref.GroupMode);
        var risk=new CheckBox{Text="Allow +2/+3 level challenges",Checked=pref.AllowChallenging,AutoSize=true};
        var steps=new NumericUpDown{ Name="MaximumNextSteps",Minimum=1,Maximum=MainAdvice.Capacity,Value=MainAdvice.Limit(state),Width=110 };
        var llm=new CheckBox{Name="LlmRequestsEnabled",Text="Enable AI requests for this character",Checked=pref.LlmRequestsEnabled,AutoSize=true};
        var rows=new (string,Control)[]{("Preferred solo role",soloRole),("Preferred group role",groupRole),("Solo / group",group),("Risk",risk),
            ("Maximum next steps",steps),("AI assistance",llm)};
        for(var i=0;i<rows.Length;i++)
        { layout.Controls.Add(new Label{Text=rows[i].Item1,AutoSize=true,Padding=new(0,6,0,0)},0,i); layout.Controls.Add(rows[i].Item2,1,i); }
        var explanation=new Label{Text="Turning this off blocks Chat, setup assistance, advice and navigation research, and cancels running requests. Local maps and imports remain available.",
            Dock=DockStyle.Fill,AutoSize=true,MaximumSize=new(500,0)};
        layout.Controls.Add(explanation,0,6); layout.SetColumnSpan(explanation,2);
        var save=new Button{Text="Save",AutoSize=true}; var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel,AutoSize=true};
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=45,FlowDirection=FlowDirection.RightToLeft};
        buttons.Controls.Add(cancel); buttons.Controls.Add(save);
        save.Click+=(_,_)=>
        {
            try
            {
                Value=pref with {SoloRole=soloRole.Text,GroupRole=groupRole.Text,GroupMode=group.Text,
                    AllowChallenging=risk.Checked,
                    LlmRequestsEnabled=llm.Checked,
                    MaximumNextSteps=(int)steps.Value};
                Value.Validate(); this.AcceptInside();
            }
            catch(ProtocolException error) {_ = EmbeddedDialogs.NotifyAsync(this,error.Message,"Character preferences");}
        };
        Controls.Add(layout); Controls.Add(buttons); AcceptButton=save; CancelButton=cancel; WowTheme.Apply(this);
    }
}
