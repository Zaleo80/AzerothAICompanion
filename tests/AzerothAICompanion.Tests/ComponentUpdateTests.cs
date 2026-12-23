using System.Net;
using System.Text;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ComponentUpdateTests
{
    private sealed class Source:HttpMessageHandler
    {
        internal readonly List<string> Requests=[];
        internal bool Fail;
        internal string Commit=LocalTerrain.Source.Split('/').Last();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            var body=request.RequestUri.Host=="api.github.com"?"{\"sha\":\""+Commit+"\"}":
                request.RequestUri.Host=="wago.tools"?"ID,Name\n1,fixture\n":"source fixture";
            return Task.FromResult(new HttpResponseMessage(Fail?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK)
                {Content=new ByteArrayContent(Encoding.UTF8.GetBytes(body)),RequestMessage=request});
        }
    }
    [Fact]
    public async Task ComponentChecksAreScopedPersistedAndDoNotActivateDataOrRenewCharacterEvidence()
    {
        using var scope=PublicNavigationData.Use(null);
        var directory=Path.Combine(Path.GetTempPath(),"component-checks-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());var before=System.Text.Json.JsonSerializer.Serialize(state,Protocol.Json);
            var source=new Source();using var client=new HttpClient(source);var updater=new PublicMapUpdates(client);
            var check=await updater.CheckComponentAsync(directory,state,PublicResourceComponent.TerrainTransport,[]);
            Assert.Equal(PublicComponentState.Current,check.State);Assert.Single(source.Requests);Assert.Null(PublicNavigationData.Current);
            source.Commit=new string('a',40);source.Requests.Clear();
            check=await updater.CheckComponentAsync(directory,state,PublicResourceComponent.TerrainTransport,[]);
            Assert.Equal(PublicComponentState.UpdateAvailable,check.State);Assert.Single(source.Requests);
            Assert.False(Directory.Exists(Path.Combine(directory,"PublicMapReferences")));
            source.Requests.Clear();
            check=await updater.CheckComponentAsync(directory,state,PublicResourceComponent.MapTables,[]);
            Assert.Equal(PublicComponentState.UpdateAvailable,check.State);Assert.Equal(4,source.Requests.Count);
            Assert.All(source.Requests,url=>Assert.StartsWith("https://wago.tools/",url));
            source.Requests.Clear();
            check=await updater.CheckComponentAsync(directory,state,PublicResourceComponent.ZonePois,[new(1439,"https://undying.app/zones/darkshore")]);
            Assert.Equal(PublicComponentState.FetchAvailable,check.State);Assert.Single(source.Requests);
            Assert.Equal(before,System.Text.Json.JsonSerializer.Serialize(state,Protocol.Json));
            var store=new PublicComponentChecks(directory);var info=PublicComponentUpdates.Describe(PublicResourceComponent.ZonePois,state);
            Assert.NotNull(store.Find(info,state));
            Assert.Null(store.Find(info with{InstalledRevision="replacement-generation"},state));
            state.Sections["client"].Data!["build"]="71309";Assert.Null(store.Find(info,state));
            Assert.Contains("Same major/minor",PublicComponentUpdates.Describe(PublicResourceComponent.TerrainTransport,state).Compatibility);
            Assert.Equal("Publisher build unspecified",PublicComponentUpdates.Describe(PublicResourceComponent.ZonePois,state).Compatibility);
            state.Sections["client"].Data!["version"]="1.61.0";
            Assert.Contains("Version differs",PublicComponentUpdates.Describe(PublicResourceComponent.TerrainTransport,state).Compatibility);
            source.Fail=true;await Assert.ThrowsAsync<HttpRequestException>(()=>updater.CheckComponentAsync(directory,state,PublicResourceComponent.TerrainTransport,[]));
            Assert.Null(PublicNavigationData.Current);
            store.RecordFailure(PublicResourceComponent.TerrainTransport,state,"offline fixture");
            Assert.Equal(PublicComponentState.Failed,store.Find(PublicComponentUpdates.Describe(PublicResourceComponent.TerrainTransport,state),state)!.State);
            File.WriteAllText(Path.Combine(directory,"PublicComponentChecks.json"),"[null]");Assert.Empty(store.Read());
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public void AboutOpensUpdatesAndRowButtonsCheckThenFetchWithoutAnAutomaticNetworkCall()
    {
        RunDesktop((directory)=>
        {
            using var scope=PublicNavigationData.Use(null);
            using var about=new AboutForm();
            about.Show();Application.DoEvents();
            ((Button)about.Controls.Find("OpenComponentUpdates",true).Single()).PerformClick();Assert.True(about.UpdatesRequested);
            var state=ContextMerger.Apply(null,ContextTests.Update());state.Sections["client"].Data!["build"]="71309";
            var calls=0;var busy=false;var pending=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var uiThread=Environment.CurrentManagedThreadId;
            CancellationToken observedToken=default;
            async Task Act(PublicResourceComponent component,bool fetch,IProgress<string> progress,CancellationToken token)
            {
                calls++;Assert.Equal(PublicResourceComponent.TerrainTransport,component);observedToken=token;
                if(calls==1){Assert.False(fetch);progress.Report("Checking fixture source");await pending.Task.WaitAsync(token);}
                else Assert.True(fetch);
                Assert.Equal(uiThread,Environment.CurrentManagedThreadId);
                var info=PublicComponentUpdates.Describe(component,state);
                new PublicComponentChecks(directory).Save(new(component,SqliteKnowledgeStore.ClientKey(state)!,info.InstalledRevision,
                    "fixture-source",1000,fetch?PublicComponentState.Current:PublicComponentState.UpdateAvailable,"fixture result"));
            }
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>busy,Act){ShowInTaskbar=false};
            form.Show();Application.DoEvents();Assert.Equal(0,calls);
            Assert.Contains("71309",form.Controls.Find("ObservedGameBuild",true).Single().Text);
            foreach(var component in new[]{PublicResourceComponent.WorldArtwork,PublicResourceComponent.InstanceAtlas,PublicResourceComponent.FlightCatalogue})
                Assert.True(((Button)form.Controls.Find("ComponentAction"+component,true).Single()).Enabled);
            var button=(Button)form.Controls.Find("ComponentActionTerrainTransport",true).Single();button.PerformClick();
            Assert.Equal(1,calls);Assert.False(button.Enabled);
            Assert.False(((Button)form.Controls.Find("ComponentActionMapTables",true).Single()).Enabled);
            pending.SetResult();Pump(()=>button.Enabled);
            Assert.Equal("Fetch update",button.Text);button.PerformClick();Pump(()=>button.Enabled);
            Assert.Equal(2,calls);Assert.Contains("Up to date",form.Controls.Find("ComponentStatusTerrainTransport",true).Single().Text);
            Assert.False(((Button)form.Controls.Find("ComponentActionCodexRuntime",true).Single()).Enabled);
            busy=true;form.RefreshStatus();Assert.False(button.Enabled);busy=false;form.RefreshStatus();
            form.Close();Assert.True(observedToken.IsCancellationRequested);
        });
    }
    [Fact]
    public void MissingGameBuildDisablesFetchAndClosingTheWindowCancelsItsPendingAction()
    {
        RunDesktop(directory=>
        {
            CharacterState? state=null;CancellationToken actionToken=default;var finished=false;
            async Task Act(PublicResourceComponent component,bool fetch,IProgress<string> progress,CancellationToken token)
            {
                actionToken=token;try{await Task.Delay(Timeout.Infinite,token);}finally{finished=true;}
            }
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>false,Act){ShowInTaskbar=false};
            form.Show();Application.DoEvents();var button=(Button)form.Controls.Find("ComponentActionMapTables",true).Single();Assert.False(button.Enabled);
            state=ContextMerger.Apply(null,ContextTests.Update());form.RefreshStatus();Assert.True(button.Enabled);
            button.PerformClick();Assert.True(actionToken.CanBeCanceled);form.Close();Pump(()=>finished);Assert.True(actionToken.IsCancellationRequested);
        });
    }
    [Theory]
    [InlineData(PublicResourceComponent.WorldArtwork)]
    [InlineData(PublicResourceComponent.InstanceAtlas)]
    [InlineData(PublicResourceComponent.FlightCatalogue)]
    [InlineData(PublicResourceComponent.FishingCatalogue)]
    public void LaterComponentButtonsIndependentlyCheckThenFetchAndIdleRefreshNeverRepeatsWork(PublicResourceComponent selected)
    {
        RunDesktop(directory=>
        {
            using var scope=PublicNavigationData.Use(null);using var assets=PublicReferenceAssets.Isolate();
            var state=ContextMerger.Apply(null,ContextTests.Update());var checks=new PublicComponentChecks(directory);checks.RecordAllCurrent(state);
            var original=File.ReadAllText(Path.Combine(directory,"PublicComponentChecks.json"));var calls=new List<bool>();
            Task Act(PublicResourceComponent component,bool fetch,IProgress<string> progress,CancellationToken token)
            {
                Assert.Equal(selected,component);calls.Add(fetch);var info=PublicComponentUpdates.Describe(component,state);
                checks.Save(new(component,SqliteKnowledgeStore.ClientKey(state)!,info.InstalledRevision,"fixture",1000,
                    fetch?PublicComponentState.Current:PublicComponentState.FetchAvailable,"fixture source"));return Task.CompletedTask;
            }
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>false,Act){ShowInTaskbar=false};form.Show();Application.DoEvents();
            for(var i=0;i<5;i++)form.RefreshStatus();Assert.Empty(calls);Assert.Equal(original,File.ReadAllText(Path.Combine(directory,"PublicComponentChecks.json")));
            var button=(Button)form.Controls.Find("ComponentAction"+selected,true).Single();Assert.Equal("Check",button.Text);button.PerformClick();
            Assert.Equal(new[]{false},calls);Assert.Equal("Fetch update",button.Text);button.PerformClick();Assert.Equal(new[]{false,true},calls);
            for(var i=0;i<5;i++)form.RefreshStatus();Assert.Equal(2,calls.Count);Assert.Equal("Check",button.Text);form.Close();
        });
    }
    [Fact]
    public void UpdateAllFetchesOnlyNewerRowsAndSkipsAlreadyRefreshedMapSiblings()
    {
        RunDesktop(directory=>
        {
            using var scope=PublicNavigationData.Use(null);using var assets=PublicReferenceAssets.Isolate();
            var state=ContextMerger.Apply(null,ContextTests.Update());var checks=new PublicComponentChecks(directory);
            var calls=new List<PublicResourceComponent>();
            void Save(PublicResourceComponent component,PublicComponentState status)=>checks.Save(new(component,SqliteKnowledgeStore.ClientKey(state)!,
                PublicComponentUpdates.Describe(component,state).InstalledRevision,"fixture",1000,status,"fixture"));
            Task Act(PublicResourceComponent component,bool fetch,IProgress<string> progress,CancellationToken token)
            {
                Assert.True(fetch);calls.Add(component);
                if(component==PublicResourceComponent.TerrainTransport)checks.RecordAllCurrent(state);
                else Save(component,PublicComponentState.Current);
                return Task.CompletedTask;
            }
            Save(PublicResourceComponent.WorldArtwork,PublicComponentState.Unverified);
            Save(PublicResourceComponent.InstanceAtlas,PublicComponentState.Failed);
            Save(PublicResourceComponent.FlightCatalogue,PublicComponentState.FetchAvailable);
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>false,Act){ShowInTaskbar=false};form.Show();Application.DoEvents();
            var button=(Button)form.Controls.Find("UpdateAllNewer",true).Single();Assert.False(button.Enabled);
            foreach(var component in new[]{PublicResourceComponent.TerrainTransport,PublicResourceComponent.ZonePois,PublicResourceComponent.FishingCatalogue})
                Save(component,PublicComponentState.UpdateAvailable);
            form.RefreshStatus();button.PerformClick();Assert.False(form.Visible);
            Assert.Equal(new[]{PublicResourceComponent.TerrainTransport,PublicResourceComponent.FishingCatalogue},calls);
        });
    }
    [Fact]
    public void FinishedBatchClosesEmbeddedPanelAndReportsTheFailedResource()
    {
        RunDesktop(directory=>
        {
            using var scope=PublicNavigationData.Use(null);
            var state=ContextMerger.Apply(null,ContextTests.Update());var component=PublicResourceComponent.TerrainTransport;
            new PublicComponentChecks(directory).Save(new(component,SqliteKnowledgeStore.ClientKey(state)!,
                PublicComponentUpdates.Describe(component,state).InstalledRevision,"fixture",1000,PublicComponentState.UpdateAvailable,"fixture"));
            using var shell=new Form{ShowInTaskbar=false,Size=new(1280,900)};shell.Show();
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>false,(_,_,_,_)=>throw new InvalidDataException("Invalid terrain fixture"));
            string? detail=null;form.BatchFinished+=message=>detail=message;
            var closed=form.ShowInsideAsync(shell,false);Application.DoEvents();
            ((Button)form.Controls.Find("UpdateAllNewer",true).Single()).PerformClick();
            Pump(()=>closed.IsCompleted);Assert.Empty(shell.Dialogs());Assert.Contains("Invalid terrain fixture",detail);
        });
    }
    [Fact]
    public void UpdateAllContinuesIndependentDownloadsAfterFailureAndStopsOnBuildChange()
    {
        RunDesktop(directory=>
        {
            using var assets=PublicReferenceAssets.Isolate();
            var state=ContextMerger.Apply(null,ContextTests.Update());var checks=new PublicComponentChecks(directory);
            var calls=new List<PublicResourceComponent>();
            foreach(var component in new[]{PublicResourceComponent.WorldArtwork,PublicResourceComponent.InstanceAtlas,PublicResourceComponent.FishingCatalogue})
                checks.Save(new(component,SqliteKnowledgeStore.ClientKey(state)!,PublicComponentUpdates.Describe(component,state).InstalledRevision,
                    "fixture",1000,PublicComponentState.UpdateAvailable,"fixture"));
            Task Act(PublicResourceComponent component,bool fetch,IProgress<string> progress,CancellationToken token)
            {
                calls.Add(component);
                if(component==PublicResourceComponent.WorldArtwork)throw new IOException("Fixture failure");
                state.Sections["client"].Data!["build"]="99999";
                return Task.CompletedTask;
            }
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>false,Act){ShowInTaskbar=false};form.Show();Application.DoEvents();
            var button=(Button)form.Controls.Find("UpdateAllNewer",true).Single();button.PerformClick();
            Assert.Equal(new[]{PublicResourceComponent.WorldArtwork,PublicResourceComponent.InstanceAtlas},calls);
            Assert.False(button.Enabled);Assert.Contains("stopped",form.Controls.Find("ComponentUpdateActivity",true).Single().Text);
        });
    }
    private static void Pump(Func<bool> done)
    {
        var deadline=DateTime.UtcNow.AddSeconds(5);while(!done()&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(5);}Assert.True(done());
    }
    [Fact]
    public void UnchangedCheckedRowsNeverCollapseRepaintOrMoveTheScrollPosition()
    {
        RunDesktop(directory=>
        {
            using var scope=PublicNavigationData.Use(null);
            var state=ContextMerger.Apply(null,ContextTests.Update());new PublicComponentChecks(directory).RecordAllCurrent(state);
            using var form=new ComponentUpdatesForm(()=>state,directory,()=>false,(_,_,_,_)=>throw new InvalidOperationException("Idle refresh must stay local."))
                {ShowInTaskbar=false,Size=new(1180,560)};
            form.Show();Application.DoEvents();
            var statuses=new[]{PublicResourceComponent.TerrainTransport,PublicResourceComponent.MapTables,PublicResourceComponent.ZonePois}
                .Select(component=>(Label)form.Controls.Find("ComponentStatus"+component,true).Single()).ToList();
            Assert.All(statuses,label=>Assert.Contains("Checked",label.Text));
            var scroll=(Panel)statuses[0].Parent!.Parent!;Assert.True(scroll.AutoScroll);
            scroll.AutoScrollPosition=new(0,200);Application.DoEvents();var position=scroll.AutoScrollPosition;
            var bounds=statuses.Select(label=>label.Bounds).ToList();var textChanges=0;var sizeChanges=0;
            foreach(var label in statuses){label.TextChanged+=(_,_)=>textChanges++;label.SizeChanged+=(_,_)=>sizeChanges++;}
            for(var i=0;i<8;i++){form.RefreshStatus();Application.DoEvents();}
            Assert.Equal(0,textChanges);Assert.Equal(0,sizeChanges);Assert.Equal(position,scroll.AutoScrollPosition);
            Assert.Equal(bounds,statuses.Select(label=>label.Bounds));
            form.Close();
        });
    }
    private static void RunDesktop(Action<string> test)
    {
        var directory=Path.Combine(Path.GetTempPath(),"component-update-ui-"+Guid.NewGuid().ToString("N"));Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                // Keep a WinForms message loop active between DoEvents calls so awaited
                // button handlers resume on the thread that owns the controls.
                using var context=new WindowsFormsSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(context);
                context.Post(_=>
                {
                    try{test(directory);}
                    catch(Exception error){failure=error;}
                    finally{Application.ExitThread();}
                },null);
                Application.Run();
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        try{Assert.Null(failure);}finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
