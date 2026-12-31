using System.Diagnostics;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class ComponentUpdatesForm : Form
{
    private sealed class BufferedTable : TableLayoutPanel {internal BufferedTable()=>DoubleBuffered=true;}
    private sealed class BufferedPanel : Panel {internal BufferedPanel()=>DoubleBuffered=true;}
    private sealed record BundledComponent(string Key,string Name,string Version,string? Client,List<Citation> Sources);
    private sealed record Row(PublicResourceComponent Component,Label Installed,Label Compatibility,Label Status,Button Action);
    private readonly Func<CharacterState?> readCharacter;
    private readonly Func<bool> readBusy;
    private readonly Func<PublicResourceComponent,bool,IProgress<string>,CancellationToken,Task> run;
    private readonly PublicComponentChecks checks;
    private readonly Label game=new(){Name="ObservedGameBuild",AutoSize=true,Dock=DockStyle.Fill,Padding=new(16,14,16,8),Font=new("Segoe UI",11,FontStyle.Bold)};
    private readonly Label activity=new(){Name="ComponentUpdateActivity",AutoSize=true,Dock=DockStyle.Fill,Padding=new(16,6,16,10)};
    private readonly System.Windows.Forms.Timer timer=new(){Interval=500};
    private readonly CancellationTokenSource cancellation=new();
    private readonly List<Row> rows=[];
    private readonly Button updateAll=new(){Name="UpdateAllNewer",Text="Update all newer resources",AutoSize=true};
    private string? outcome;
    internal event Action<string?>? BatchFinished;
    private bool acting;
    private readonly QuestChainUpdates chains;
    private readonly Label chainStatus=Label("");
    private readonly Button chainAction=new(){Name="QuestChainsAction",AutoSize=true,Margin=new(8,12,8,12),Anchor=AnchorStyles.Top};
    private bool disposed;
    private static readonly Lazy<List<BundledComponent>> bundled=new(CreateBundled);

    internal ComponentUpdatesForm(Func<CharacterState?> readCharacter,string directory,Func<bool> readBusy,
        Func<PublicResourceComponent,bool,IProgress<string>,CancellationToken,Task> run,QuestChainUpdates? questUpdates=null)
    {
        chains=questUpdates??new(directory);
        this.readCharacter=readCharacter;this.readBusy=readBusy;this.run=run;checks=new(directory);
        Name="ComponentUpdates";Text="External updates";Size=new(1180,800);MinimumSize=new(950,520);DoubleBuffered=true;
        StartPosition=FormStartPosition.CenterParent;
        var root=new BufferedTable{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5};
        root.RowStyles.Add(new(SizeType.AutoSize));root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));Controls.Add(root);
        root.RowStyles.Add(new(SizeType.AutoSize));
        root.Controls.Add(game,0,0);
        root.Controls.Add(new Label{AutoSize=true,Dock=DockStyle.Fill,Padding=new(16,0,16,12),
            Text="Available resource updates download at startup unless skipped. Review the results below or fetch individual resources manually."},0,1);
        var scroll=new BufferedPanel{Name="ComponentScroll",Dock=DockStyle.Fill,AutoScroll=true,Padding=new(16,0,16,0)};root.Controls.Add(scroll,0,2);
        var table=new BufferedTable{Dock=DockStyle.Top,AutoSize=true,ColumnCount=5,CellBorderStyle=TableLayoutPanelCellBorderStyle.Single};
        foreach(var width in new[]{24f,23f,19f,22f})table.ColumnStyles.Add(new(SizeType.Percent,width));
        table.ColumnStyles.Add(new(SizeType.Absolute,128));scroll.Controls.Add(table);
        string[] headers=["Component / source","Installed version / build","Game compatibility","Update availability","Action"];
        for(var i=0;i<headers.Length;i++)table.Controls.Add(Label(headers[i],true),i,0);
        var state=readCharacter();var index=1;
        foreach(var component in Enum.GetValues<PublicResourceComponent>())
        {
            var info=PublicComponentUpdates.Describe(component,state);
            table.RowStyles.Add(new(SizeType.AutoSize));
            table.Controls.Add(SourceCell(info.Name,()=>PublicComponentUpdates.Describe(component,readCharacter()).Sources),0,index);
            var installed=Label(info.InstalledVersion);var compatibility=Label(info.Compatibility);var status=Label("");
            compatibility.Name="Compatibility"+component;status.Name="ComponentStatus"+component;
            var action=new Button{Name="ComponentAction"+component,Text="Check",AutoSize=true,MinimumSize=new(104,34),Margin=new(8,12,8,12),Anchor=AnchorStyles.Top};
            table.Controls.Add(installed,1,index);table.Controls.Add(compatibility,2,index);table.Controls.Add(status,3,index);table.Controls.Add(action,4,index++);
            rows.Add(new(component,installed,compatibility,status,action));
            action.Click+=async(_,_)=>await Act(component);
        }
        table.RowStyles.Add(new(SizeType.AutoSize));
        table.Controls.Add(SourceCell("Forever Quest Chains",()=>[new("CurseForge",QuestChainUpdates.Publisher("Forever"))]),0,index);
        table.Controls.Add(Label("Source build unknown"),1,index);
        table.Controls.Add(Label("Forever 1.60.1 · research leads"),2,index);
        table.Controls.Add(chainStatus,3,index);
        table.Controls.Add(chainAction,4,index++);
        chainAction.Click+=async(_,_)=>await Act(null,chainsOnly:true);
        foreach(var component in bundled.Value)
        {
            table.Controls.Add(SourceCell(component.Name,()=>component.Sources),0,index);
            table.Controls.Add(Label(component.Version),1,index);
            var compatibility=Label(component.Client is null?"No game build dependency":PublicComponentUpdates.Compatibility(state,component.Client));
            compatibility.Name="Compatibility"+component.Key;table.Controls.Add(compatibility,2,index);
            table.Controls.Add(Label("Bundled with the application\nAvailability not checked"),3,index);
            table.Controls.Add(new Button{Name="ComponentAction"+component.Key,Text="App release",Enabled=false,AutoSize=true,
                MinimumSize=new(104,34),Margin=new(8,12,8,12),Anchor=AnchorStyles.Top},4,index++);
        }
        root.Controls.Add(activity,0,3);
        var dismissal=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new(8)};
        var ignore=new Button{Name="IgnorePublicUpdates",Text="Close",AutoSize=true};ignore.Click+=(_,_)=>Close();
        updateAll.Click+=async(_,_)=>await Act(null);
        dismissal.Controls.Add(ignore);dismissal.Controls.Add(updateAll);root.Controls.Add(dismissal,0,4);
        int[] lastColumnWidths=[];
        void Wrap()
        {
            var widths=table.GetColumnWidths();if(widths.SequenceEqual(lastColumnWidths))return;
            lastColumnWidths=widths;table.SuspendLayout();
            try
            {
                foreach(Control child in table.Controls)
                {
                    var cell=table.GetPositionFromControl(child);
                    var width=Math.Max(100,widths.ElementAtOrDefault(cell.Column)-child.Margin.Horizontal-8);
                    if(child is Label&&child.MaximumSize!=new Size(width,0))child.MaximumSize=new(width,0);
                    else if(child is FlowLayoutPanel panel)
                    {
                        if(panel.MaximumSize!=new Size(width,0))panel.MaximumSize=new(width,0);
                        foreach(Control item in panel.Controls)if(item.MaximumSize!=new Size(width-12,0))item.MaximumSize=new(width-12,0);
                    }
                }
            }
            finally{table.ResumeLayout(true);}
        }
        table.SizeChanged+=(_,_)=>Wrap();
        timer.Tick+=(_,_)=>RefreshStatus();Shown+=(_,_)=>{Wrap();RefreshStatus();timer.Start();};
        FormClosed+=(_,_)=>cancellation.Cancel();
        WowTheme.Apply(this);RefreshStatus();
    }
    private static Label Label(string text,bool heading=false)=>new(){Text=text,UseMnemonic=false,AutoSize=true,Margin=new(10,12,10,12),
        Font=new("Segoe UI",9,heading?FontStyle.Bold:FontStyle.Regular)};
    private Control SourceCell(string name,Func<List<Citation>> readSources)
    {
        var panel=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new(8,10,8,10)};
        panel.Controls.Add(Label(name,true));
        var source=readSources().FirstOrDefault();
        var link=new LinkLabel{Text=(source is null?"View":new Uri(source.Url).Host)+" · sources…",UseMnemonic=false,AutoSize=true,Margin=new(10,0,10,8)};
        link.LinkClicked+=(_,_)=>ShowSources(name,readSources());panel.Controls.Add(link);return panel;
    }
    private async void ShowSources(string name,List<Citation> sources)
    {
        using var dialog=new Form{Text=name+" — sources",Size=new(760,560),StartPosition=FormStartPosition.CenterParent};
        var content=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new(18)};
        foreach(var source in sources)
        {
            var link=new LinkLabel{UseMnemonic=false,AutoSize=true,MaximumSize=new(660,0),Text=source.Title+"\n"+source.Url,Margin=new(3,8,3,12)};
            link.LinkClicked+=(_,_)=>Process.Start(new ProcessStartInfo(source.Url){UseShellExecute=true});content.Controls.Add(link);
        }
        dialog.Controls.Add(content);WowTheme.Apply(dialog);await dialog.ShowInsideAsync(this);
    }
    internal void RefreshStatus()
    {
        if(disposed||Disposing||IsDisposed||cancellation.IsCancellationRequested)return;
        var state=readCharacter();var key=state is null?null:SqliteKnowledgeStore.ClientKey(state);
        var receipts=checks.Read();var busy=readBusy();
        static void SetText(Control control,string value){if(control.Text!=value)control.Text=value;}
        var collector=state?.Sections.GetValueOrDefault("client")?.Data?["collectorVersion"]?.ToString();
        SetText(game,key is null?"Game build unavailable — select a character with imported client information":
            "Observed game: "+key+(collector is null?"":"  ·  Collector "+collector));
        var newer=false;
        foreach(var row in rows)
        {
            var info=PublicComponentUpdates.Describe(row.Component,state);
            var check=receipts.FirstOrDefault(receipt=>receipt.Component==row.Component&&receipt.ClientKey==key&&receipt.InstalledRevision==info.InstalledRevision);
            newer|=check?.State==PublicComponentState.UpdateAvailable;
            SetText(row.Installed,info.InstalledVersion);SetText(row.Compatibility,info.Compatibility);
            var status=check is null?"Not checked · choose Check":check.State switch
            {
                PublicComponentState.Current=>"Up to date",
                PublicComponentState.UpdateAvailable=>"Update available",
                PublicComponentState.FetchAvailable=>"Public data available to fetch",
                PublicComponentState.Unverified=>"Publisher revision unavailable",
                _=>"Check unavailable · saved data retained"
            };
            if(check is not null)status+="\nChecked "+DateTimeOffset.FromUnixTimeSeconds(check.CheckedAt).ToLocalTime().ToString("g")+"\n"+check.Detail;
            // Assign the complete value once. Temporarily shortening checked rows collapses
            // the scrolling table on every timer tick, then expands it again.
            SetText(row.Status,status);
            SetText(row.Action,check?.State is PublicComponentState.Unverified or PublicComponentState.Failed?"Fetch data":check?.State is PublicComponentState.UpdateAvailable or PublicComponentState.FetchAvailable?"Fetch update":"Check");
            var enabled=key is not null&&!acting&&!busy;if(row.Action.Enabled!=enabled)row.Action.Enabled=enabled;
        }
        foreach(var component in bundled.Value)
            if(Controls.Find("Compatibility"+component.Key,true).FirstOrDefault() is Label label)
                SetText(label,component.Client is null?"No game build dependency":PublicComponentUpdates.Compatibility(state,component.Client));
        var supported=QuestChainUpdates.Supports(key)&&!GameProduct.RetailKey(key);
        var available=supported&&chains.Available(key!);
        SetText(chainStatus,supported?chains.Status(key!):"Select a supported Forever character");
        SetText(chainAction,available?"Fetch update":"Check");
        chainAction.Enabled=supported&&!acting&&!busy;
        updateAll.Enabled=(newer||available)&&!acting&&!busy&&key is not null;
        if(!acting)SetText(activity,busy?"A public revision check is running…":outcome??"Update all newer resources includes only rows marked Update available. Software components update with an application release.");
    }
    private async Task Act(PublicResourceComponent? selected,bool chainsOnly=false)
    {
        if(acting||readBusy())return;var state=readCharacter();if(state is null)return;
        var key=SqliteKnowledgeStore.ClientKey(state);if(key is null)return;
        PublicComponentState? Status(PublicResourceComponent component)=>checks.Find(PublicComponentUpdates.Describe(component,state),state)?.State;
        var pending=rows.Select(row=>row.Component).Where(c=>selected is null?Status(c)==PublicComponentState.UpdateAvailable:c==selected).ToList();
        var token=cancellation.Token;
        acting=true;outcome=null;RefreshStatus();
        var progress=new Progress<string>(message=>{if(acting&&!token.IsCancellationRequested&&!Disposing&&!IsDisposed)activity.Text=message;});
        try
        {
            var failures=new List<string>();
            var mapFailed=false;
            if(chainsOnly)pending.Clear();
            foreach(var component in pending)
            {
                token.ThrowIfCancellationRequested();
                if(readBusy()||readCharacter() is not {} current||SqliteKnowledgeStore.ClientKey(current)!=key)
                {outcome="Update stopped. Check the remaining rows.";return;}
                // A coherent map refresh can also finish the other two map rows.
                var status=Status(component);
                if(selected is null&&(status!=PublicComponentState.UpdateAvailable||mapFailed&&!PublicReferenceAssets.Supports(component)))continue;
                var fetch=status is PublicComponentState.UpdateAvailable or PublicComponentState.FetchAvailable or PublicComponentState.Unverified or PublicComponentState.Failed;
                try{await run(component,fetch,progress,token);}
                catch(Exception error) when(selected is null&&!token.IsCancellationRequested)
                {
                    failures.Add(PublicComponentUpdates.Describe(component,state).Name+" — "+error.Message);
                    if(!PublicReferenceAssets.Supports(component))mapFailed=true;
                }
            }
            bool SameClient()=>!token.IsCancellationRequested&&readCharacter() is {} current&&SqliteKnowledgeStore.ClientKey(current)==key;
            if(selected is null&&!GameProduct.RetailKey(key)&&SameClient())
            {
                if(chains.Available(key))
                {
                    try{await chains.FetchAsync(key,SameClient,token);}
                    catch(Exception error) when(!chainsOnly&&!token.IsCancellationRequested){failures.Add("Forever Quest Chains — "+error.Message);}
                }
                else if(chainsOnly)await chains.CheckAsync(key,token);
            }
            if(selected is null&&!chainsOnly&&!token.IsCancellationRequested)
            {
                Close();
                BatchFinished?.Invoke(failures.Count==0?null:string.Join(Environment.NewLine,failures));
            }
        }
        catch(OperationCanceledException){outcome="Cancelled. Saved public data retained.";}
        catch(Exception error){outcome=error.Message;}
        finally{acting=false;if(!token.IsCancellationRequested)RefreshStatus();}
    }
    private static List<BundledComponent> CreateBundled()
    {
        return [
            new("CodexRuntime","ChatGPT connection runtime","Official Codex rust-v0.172.0\nApp-server + code-mode-host",null,
                [new("Official Codex helper release","https://github.com/openai/codex/releases/tag/rust-v0.172.0")]),
            new("Compression","Addon compression library","Private LibDeflate\nRevision afc3b78d12fb",null,
                [new("Pinned LibDeflate source","https://github.com/SafeteeWoW/LibDeflate/tree/afc3b78d12fb3bcfa6b21e5332031ad3d7572e19")]),
            new("ImageCodec","Map image decoder","SkiaSharp 4.159.0\nBundled WebP / PNG / JPEG decoder",null,
                [new("SkiaSharp source and licenses","https://github.com/mono/SkiaSharp")]),
            new("Runtime","Windows runtime & local storage",".NET "+Environment.Version+"\nMicrosoft.Data.Sqlite "+typeof(Microsoft.Data.Sqlite.SqliteConnection).Assembly.GetName().Version,null,
                [new(".NET runtime","https://github.com/dotnet/runtime"),new("Microsoft.Data.Sqlite","https://github.com/dotnet/efcore")])
        ];
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&!disposed){disposed=true;timer.Dispose();cancellation.Cancel();cancellation.Dispose();}base.Dispose(disposing);
    }
}
