using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class PublicResourceStartupTests
{
    private sealed class ConditionalSource:HttpMessageHandler
    {
        internal int Calls,ConditionalCalls;
        internal bool Fail;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            if(Fail)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if(request.Headers.IfNoneMatch.Any(tag=>tag.Tag=="\"revision-one\""))
            {ConditionalCalls++;return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified){RequestMessage=request});}
            var response=new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new ByteArrayContent(Encoding.UTF8.GetBytes("verified public body"))};
            response.Headers.ETag=new EntityTagHeaderValue("\"revision-one\"");response.Content.Headers.LastModified=DateTimeOffset.FromUnixTimeSeconds(1000);return Task.FromResult(response);
        }
    }
    [Fact]
    public async Task RepeatedChecksUseConditionalResponsesAndImmutableArchivesAndRejectCorruptCacheBodies()
    {
        var directory=Path.Combine(Path.GetTempPath(),"resource-downloads-"+Guid.NewGuid().ToString("N"));
        const string page="https://undying.app/zones/darkshore";
        const string archive="https://codeload.github.com/cjber/shortest-path-forever/zip/06c540a994c72d355e9caf27f7054fb67c7e37fa";
        try
        {
            var first=new ConditionalSource();using(var http=new HttpClient(new PublicResourceDownloads(directory,first)))
            {Assert.Equal("verified public body",await http.GetStringAsync(page));Assert.Equal("verified public body",await http.GetStringAsync(page));await http.GetByteArrayAsync(archive);Assert.Equal(2,first.Calls);}
            var second=new ConditionalSource();using(var http=new HttpClient(new PublicResourceDownloads(directory,second)))
            {Assert.Equal("verified public body",await http.GetStringAsync(page));await http.GetByteArrayAsync(archive);Assert.Equal(1,second.Calls);Assert.Equal(1,second.ConditionalCalls);}
            foreach(var body in Directory.GetFiles(Path.Combine(directory,"PublicResourceDownloads"),"*.bin"))File.WriteAllText(body,"tampered");
            var third=new ConditionalSource();using(var http=new HttpClient(new PublicResourceDownloads(directory,third)))
            {Assert.Equal("verified public body",await http.GetStringAsync(page));Assert.Equal(0,third.ConditionalCalls);}
            var offline=new ConditionalSource{Fail=true};using(var http=new HttpClient(new PublicResourceDownloads(directory,offline)))
                await Assert.ThrowsAsync<HttpRequestException>(()=>http.GetByteArrayAsync(page)); // Stale downloads never establish a successful availability check.
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public async Task StartupWaitsForClientContextAndRunsOnlyOnceAcrossConcurrentCallsAndCharacterSwitches()
    {
        var startup=new PublicResourceStartup();var calls=0;var pending=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Check(){calls++;await pending.Task;}
        Assert.False(await startup.RunWhenReadyAsync(null,Check));Assert.Equal(0,calls);
        var state=ContextMerger.Apply(null,ContextTests.Update());var run=startup.RunWhenReadyAsync(state,Check);
        Assert.False(run.IsCompleted);Assert.Equal(1,calls);Assert.False(await startup.RunWhenReadyAsync(state,Check));
        pending.SetResult();Assert.True(await run);Assert.False(await startup.RunWhenReadyAsync(state with{CharacterId="another-character"},Check));
        Assert.Equal(1,calls);
        var failed=new PublicResourceStartup();await Assert.ThrowsAsync<IOException>(()=>failed.RunWhenReadyAsync(state,()=>throw new IOException("offline")));
        Assert.False(await failed.RunWhenReadyAsync(state,Check)); // Manual retry remains separate; polling does not create a retry loop.
    }
    [Fact]
    public void MapOpensWhileTheStartupCheckIsPendingAndOfflineFailureIsNonmodal()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"resource-startup-ui-"+Guid.NewGuid().ToString("N"));
        var thread=new Thread(()=>
        {
            try
            {
                var state=ContextMerger.Apply(null,ContextTests.Update()) with{Telemetry=new("available",1000,new(){["mapId"]=1439,["x"]=.5,["y"]=.5})};
                var pending=new TaskCompletionSource<List<PublicComponentCheck>>(TaskCreationOptions.RunContinuationsAsynchronously);var checks=0;
                using var form=new MapForm(()=>[state],directory,state.CharacterId,useLocalRouting:false,startupPublicResources:new(),
                    checkPublicRevisions:(_,_,_,progress,_)=>{checks++;progress.Report("Checking fixture revisions");return pending.Task;}){Opacity=0,ShowInTaskbar=false};
                form.Show();Application.DoEvents();Assert.True(form.Visible);Assert.Equal(1,checks);
                var menu=form.ViewItem("Map");
                var status=menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item=>item.Name=="PublicResourceStatus");
                var update=menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item=>item.Name=="UpdatePublicResources");
                Assert.False(update.Enabled);var points=form.Canvas.Points.ToList();
                pending.SetException(new HttpRequestException("Fixture offline"));
                var deadline=DateTime.UtcNow.AddSeconds(5);while(!update.Enabled&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}
                Assert.True(update.Enabled);Assert.Contains("using saved data",status.Text);Assert.Equal(points,form.Canvas.Points);Assert.Equal(1,checks);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Theory]
    [InlineData(PublicComponentState.Current,false)]
    [InlineData(PublicComponentState.Unverified,false)]
    [InlineData(PublicComponentState.UpdateAvailable,true)]
    [InlineData(PublicComponentState.FetchAvailable,false)]
    [InlineData(PublicComponentState.Failed,false)]
    public void StartupDownloadsOnlyUpdatesAndSkipCancelsWithoutRetry(PublicComponentState status,bool opens)
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"revision-notice-ui-"+Guid.NewGuid().ToString("N"));
        var thread=new Thread(()=>
        {
            try
            {
                var state=ContextMerger.Apply(null,ContextTests.Update());var calls=0;
                Task<List<PublicComponentCheck>> Check(HttpClient http,CharacterState captured,IReadOnlyList<PublicPoiPage> pages,IProgress<string> progress,CancellationToken token)
                {
                    calls++;return Task.FromResult(new List<PublicComponentCheck>{new(PublicResourceComponent.FishingCatalogue,SqliteKnowledgeStore.ClientKey(state)!,"fixture","revision",1000,status,"fixture revision")});
                }
                var downloads=0;CancellationToken active=default;
                Task Fetch(PublicResourceComponent component,CancellationToken token)
                {
                    downloads++;active=token;return Task.Delay(Timeout.Infinite,token);
                }
                using var form=new MapForm(()=>[state],directory,state.CharacterId,useLocalRouting:false,startupPublicResources:new(),checkPublicRevisions:Check,fetchStartupUpdate:Fetch){Opacity=0,ShowInTaskbar=false};
                form.Show();Application.DoEvents();Assert.Equal(1,calls);
                Assert.Empty(form.Dialogs().OfType<ComponentUpdatesForm>());
                var notice=form.Dialogs().OfType<StartupUpdatesForm>().SingleOrDefault();Assert.Equal(opens,notice is not null);
                if(notice is not null)((Button)notice.Controls.Find("SkipStartupUpdates",true).Single()).PerformClick();
                var deadline=DateTime.UtcNow.AddMilliseconds(1200);while(DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}
                Assert.Empty(form.Dialogs().OfType<StartupUpdatesForm>());Assert.Equal(1,calls);
                Assert.Equal(opens?1:0,downloads);Assert.Equal(opens,active.IsCancellationRequested);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        try{Assert.Null(failure);}finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void QuestDownloadRunsAloneOrAfterAFailedResource(bool onlyQuest)
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=new(900,600)};shell.Show();
                List<PublicComponentInfo> pending=onlyQuest ? [] : [new(PublicResourceComponent.MapTables,"Maps","","",[],"")];
                var calls=0;
                using var dialog=new StartupUpdatesForm(pending,(_,_)=>throw new IOException("diagnostic"),()=>true,
                    "Everything Quests",async token=>{await Task.Yield();token.ThrowIfCancellationRequested();calls++;});
                var closed=dialog.ShowInsideAsync(shell,false);
                var deadline=DateTime.UtcNow.AddSeconds(5);
                while(!closed.IsCompleted&&!dialog.Failed&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}
                Assert.Equal(1,calls);
                if(!onlyQuest)
                {
                    var names=dialog.Controls.Find("StartupUpdateSummary",true).Single().Text;
                    Assert.Contains("Maps",names);
                    Assert.DoesNotContain("Everything Quests",names);
                    ((Button)dialog.Controls.Find("CloseStartupUpdates",true).Single()).PerformClick();
                }
                Assert.True(closed.IsCompleted);
            }
            catch(Exception e){failure=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(15)));Assert.Null(failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StartupFinishesUnattendedOrListsOnlyFailedNamesAfterAllDownloads(bool fail)
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                using var shell=new Form{ShowInTaskbar=false,Opacity=0,Size=new(900,600)};shell.Show();
                var state=ContextMerger.Apply(null,ContextTests.Update());
                var pending=new[]{PublicResourceComponent.TerrainTransport,PublicResourceComponent.InstanceAtlas,PublicResourceComponent.FishingCatalogue}
                    .Select(c=>PublicComponentUpdates.Describe(c,state)).ToList();
                var calls=new List<PublicResourceComponent>();
                async Task Fetch(PublicResourceComponent component,CancellationToken token)
                {
                    await Task.Yield();calls.Add(component);
                    if(fail&&component!=PublicResourceComponent.InstanceAtlas)throw new IOException("technical diagnostic");
                }
                using var dialog=new StartupUpdatesForm(pending,Fetch,()=>true);
                var closed=dialog.ShowInsideAsync(shell,false);
                var deadline=DateTime.UtcNow.AddSeconds(5);
                while(!closed.IsCompleted&&!dialog.Failed&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}
                Assert.Equal(pending.Select(p=>p.Component),calls);
                if(fail)
                {
                    Assert.False(closed.IsCompleted);
                    var names=dialog.Controls.Find("StartupUpdateSummary",true).Single().Text;
                    Assert.Contains(pending[0].Name,names);Assert.Contains(pending[2].Name,names);
                    Assert.DoesNotContain(pending[1].Name,names);Assert.DoesNotContain("technical diagnostic",names);
                    Assert.Contains("About → External updates",dialog.Controls.Find("StartupUpdateDetail",true).Single().Text);
                    ((Button)dialog.Controls.Find("CloseStartupUpdates",true).Single()).PerformClick();
                }
                Assert.True(closed.IsCompleted);Assert.Empty(shell.Dialogs());
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(15)));Assert.Null(failure);
    }
}
