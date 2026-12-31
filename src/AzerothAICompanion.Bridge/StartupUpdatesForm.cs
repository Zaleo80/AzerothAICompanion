using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class StartupUpdatesForm : Form
{
    private readonly CancellationTokenSource stop=new();
    private readonly Label summary=new(){Name="StartupUpdateSummary",Dock=DockStyle.Fill,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
    private readonly Label detail=new(){Name="StartupUpdateDetail",Dock=DockStyle.Fill,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
    private readonly Button action=new(){Name="SkipStartupUpdates",Text="Skip",Anchor=AnchorStyles.Right,Size=new(94,32)};
    private readonly ProgressBar progress=new(){Dock=DockStyle.Fill,Minimum=0,Margin=new(3,5,3,5)};
    private bool finished,disposed;
    internal bool Skipped {get;private set;}
    internal bool Failed {get;private set;}
    internal Task Work {get;private set;}=Task.CompletedTask;

    internal StartupUpdatesForm(IReadOnlyList<PublicComponentInfo> pending,
        Func<PublicResourceComponent,CancellationToken,Task> fetch,Func<bool> sameClient,
        string? extraName=null,Func<CancellationToken,Task>? extraFetch=null)
        : this(pending.Select(item => (item.Name, (Func<CancellationToken, Task>)(token => fetch(item.Component, token))))
            .Concat(extraFetch is null ? [] : [(extraName!, extraFetch)]).ToArray(), sameClient)
    {
    }

    internal StartupUpdatesForm(IReadOnlyList<(string Name, Func<CancellationToken, Task> Fetch)> pending,
        Func<bool> sameClient)
    {
        var count = pending.Count;
        Name="StartupUpdates";Text="External updates";ClientSize=new(420,158+23*(count-1));ShowInTaskbar=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(14,8,14,10),RowCount=4,ColumnCount=1};
        layout.RowStyles.Add(new(SizeType.Percent,100));
        layout.RowStyles.Add(new(SizeType.Absolute,24));
        layout.RowStyles.Add(new(SizeType.Absolute,32));
        layout.RowStyles.Add(new(SizeType.Absolute,40));
        layout.Controls.Add(summary,0,0);layout.Controls.Add(progress,0,1);
        layout.Controls.Add(detail,0,2);layout.Controls.Add(action,0,3);Controls.Add(layout);
        progress.Maximum=count;
        action.Click+=(_,_)=>{
            if(finished){Close();return;}
            CancelDownload();
        };
        FormClosed+=(_,_)=>{if(!finished&&!disposed){Skipped=true;stop.Cancel();}};
        Shown+=(_,_)=>Work=Download();
        WowTheme.Apply(this);

        async Task Download()
        {
            var token=stop.Token;
            var failures=new List<string>();
            for (var index = 0; index < count; index++)
            {
                if(token.IsCancellationRequested||!sameClient()){Skipped=true;break;}
                var (name, fetch) = pending[index];
                summary.Text="Updating "+name;
                detail.Text=$"Resource {index+1} of {count}";
                try{await fetch(token);}
                catch(OperationCanceledException) when(token.IsCancellationRequested){break;}
                catch(Exception){failures.Add(name);}
                if(disposed||IsDisposed||Disposing)return;
                if (progress.Maximum == count) progress.Value++;
            }
            if(disposed||IsDisposed||Disposing)return;
            finished=true;Failed=failures.Count>0;
            if(!Failed){Close();return;}
            progress.Visible=false;
            layout.RowStyles[1].Height=0;
            summary.Text="Could not update"+Environment.NewLine+string.Join(Environment.NewLine,failures.Select(name=>"• "+name));
            detail.Text="For details, see About → External updates.";
            action.Name="CloseStartupUpdates";action.Text="Close";action.Enabled=true;
        }
    }

    internal void CancelDownload()
    {
        if (finished || Skipped || disposed) return;
        action.Enabled = false;
        detail.Text = "Skipping…";
        Skipped = true;
        stop.Cancel();
    }

    internal void ReportBytes(long completed, long total)
    {
        if (finished || Skipped || IsDisposed || total <= 0) return;
        progress.Maximum = 1000;
        progress.Value = (int)Math.Min(999, completed * 1000 / total);
        detail.Text = $"{completed / 1048576d:F1} of {total / 1048576d:F1} MiB";
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing&&!disposed){disposed=true;stop.Cancel();stop.Dispose();}
        base.Dispose(disposing);
    }
}
