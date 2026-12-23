using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class PlayerMemoryReviewForm : Form
{
    private readonly CharacterState state;
    private readonly long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private readonly ListBox entries=new(){Dock=DockStyle.Fill,DisplayMember="Text"};
    private readonly TextBox details=new(){Dock=DockStyle.Top,Multiline=true,ReadOnly=true,Height=120,ScrollBars=ScrollBars.Vertical};
    internal readonly TextBox Correction=new(){Dock=DockStyle.Top,Multiline=true,Height=70,PlaceholderText="Correct the selected intention in your own words"};
    internal readonly ComboBox Scope=new(){Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList};
    internal readonly CheckBox Retire=new(){Text="Retire selected intention",Dock=DockStyle.Top,Height=28};
    private readonly TextBox preview=new(){Name="EffectiveMemoryPreview",Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both};
    internal readonly Button PreviewButton=new(){Text="Preview effective context",AutoSize=true};
    internal readonly Button SaveButton=new(){Text="Save local change",AutoSize=true,Enabled=false};
    internal PlayerMemoryChange? Change {get;private set;}
    internal string Expected=>PlayerMemory.Fingerprint(state);
    internal PlayerMemoryReviewForm(CharacterState state)
    {
        this.state=state;Text="Player memory review";Size=new(1000,700);StartPosition=FormStartPosition.CenterParent;
        Scope.Items.AddRange(["durable","goal","session"]);Scope.SelectedIndex=0;
        entries.DataSource=PlayerMemoryReview.Rows(state,now);
        var split=new SplitContainer{Dock=DockStyle.Fill,SplitterDistance=340,Size=new(980,600)};split.Panel1.Controls.Add(entries);
        split.Panel2.Controls.Add(preview);split.Panel2.Controls.Add(Retire);split.Panel2.Controls.Add(Scope);split.Panel2.Controls.Add(Correction);split.Panel2.Controls.Add(details);
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=40,FlowDirection=FlowDirection.RightToLeft};
        var cancel=new Button{Text="Cancel",DialogResult=DialogResult.Cancel};footer.Controls.Add(cancel);footer.Controls.Add(SaveButton);footer.Controls.Add(PreviewButton);
        var note=new Label{Dock=DockStyle.Top,Height=45,Padding=new(8),Text="Review active and historical intentions, original wording and expiry. Corrections stay local and apply to future requests. Preferences edits the saved profile; explicit controls are in Advanced settings → Character limits."};
        entries.SelectedIndexChanged+=(_,_)=>SelectEntry();
        void InvalidatePreview(){Change=null;SaveButton.Enabled=false;preview.Clear();}
        Correction.TextChanged+=(_,_)=>InvalidatePreview();Scope.SelectedIndexChanged+=(_,_)=>InvalidatePreview();Retire.CheckedChanged+=(_,_)=>InvalidatePreview();
        PreviewButton.Click+=(_,_)=>
        {
            try
            {
                if(entries.SelectedItem is not PlayerMemoryReviewRow {Status:"active"} row)throw new ProtocolException("Select an active intention to correct or retire.");
                var wording=Retire.Checked?"Retire intention: "+row.Text:Correction.Text.Trim();
                var change=new PlayerMemoryChange(Retire.Checked?"retire":"remember",Retire.Checked?"durable":Scope.Text,"Local correction",
                    Retire.Checked?"":wording,wording,Retire.Checked?"":row.ProfileField,[row.Id]);
                var updated=PlayerMemoryReview.Preview(state,Expected,change,now,"local-preview");
                var effective=PlayerMemory.Project(updated,now);
                var profile=PlayerMemory.ProfileFields.Select(field=>(Field:field,Text:PlayerMemory.Field(effective.Preferences.Playstyle??new(),field)))
                    .Where(field=>field.Text.Length>0).Select(field=>System.Text.RegularExpressions.Regex.Replace(field.Field,"([a-z])([A-Z])","$1 $2")+": "+field.Text);
                var intentions=PlayerMemory.Current(updated,now).Where(entry=>entry.ProfileField.Length==0)
                    .Select(entry=>entry.Scope+": "+entry.Text+(entry.Scope=="session"?$" (expires {DateTimeOffset.FromUnixTimeSeconds(entry.ExpiresAt).ToLocalTime():g})":""));
                preview.Text="Effective character profile\r\n\r\n"+string.Join("\r\n\r\n",profile)
                    +"\r\n\r\nSaved notes\r\n"+string.Join("\r\n",effective.PlayerNotes.Select(note=>"• "+note.Text))
                    +"\r\n\r\nCurrent wishes and goals\r\n"+string.Join("\r\n\r\n",intentions);
                Change=change;SaveButton.Enabled=true;
            }
            catch(ProtocolException error){_ = EmbeddedDialogs.NotifyAsync(this,error.Message,"Player memory");}
        };
        SaveButton.Click+=(_,_)=>{if(Change is not null){DialogResult=DialogResult.OK;Close();}};
        Controls.Add(split);Controls.Add(note);Controls.Add(footer);CancelButton=cancel;WowTheme.Apply(this);SelectEntry();
    }
    private void SelectEntry()
    {
        Change=null;SaveButton.Enabled=false;preview.Clear();Correction.Clear();Retire.Checked=false;
        if(entries.SelectedItem is not PlayerMemoryReviewRow row)return;
        var source=row.Id.StartsWith("profile:",StringComparison.Ordinal)?"Saved character profile":row.Id.StartsWith("note:",StringComparison.Ordinal)?"Saved character note"
            :row.Id.Contains("local-review:",StringComparison.Ordinal)?"Local memory review":"Player statement in Chat";
        details.Text=$"Scope: {row.Scope} · {row.Status}\r\nRecorded: {DateTimeOffset.FromUnixTimeSeconds(row.CreatedAt).ToLocalTime():g} · Expires: {(row.ExpiresAt==0?"No fixed expiry":DateTimeOffset.FromUnixTimeSeconds(row.ExpiresAt).ToLocalTime().ToString("g"))}\r\nSource: {source}\r\nOriginal wording: {row.Original}";
        Scope.SelectedItem=row.Scope is "goal" or "session"?row.Scope:"durable";Correction.Text=row.Text;
    }
}
