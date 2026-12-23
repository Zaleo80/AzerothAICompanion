using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Logging.Abstractions;
using System.Windows.Forms;

namespace AzerothAICompanion.Tests;

[CollectionDefinition("Desktop lifecycle", DisableParallelization = true)]
public sealed class DesktopLifecycleCollection;

// Real desktop ownership and message-loop handoffs must not compete with other WinForms fixtures.
[Collection("Desktop lifecycle")]
public sealed class SingleInstanceActivationTests
{
    private sealed class NoRequests : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
            => throw new InvalidOperationException("Desktop replacement must not request AI.");
    }

    [Fact]
    public void NewLaunchClosesThePreviousProductionWindowBeforeTakingOwnership()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-activation-" + Guid.NewGuid());
        var name = "Local\\AzerothAICompanion.ActivationTest." + Guid.NewGuid();
        using var ready = new ManualResetEventSlim();
        var exited = false;
        Form? oldWindow = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var primary = new SingleInstanceActivation(name);
                Assert.True(primary.IsPrimary);
                var settings = new RuntimeSettings(new BridgeSettings { StateDirectory = directory });
                var store = new SqliteCharacterStore(directory);
                var engine = new ObservationEngine(store, new NoRequests(), TimeProvider.System);
                using var worker = new BridgeWorker(settings, store, engine, NullLogger<BridgeWorker>.Instance);
                using var desktop = new DesktopContext(worker, settings, Path.Combine(directory, "Settings.json"), activation: primary);
                var window = desktop.Window!;
                oldWindow = window;
                window.Opacity = 0; window.ShowInTaskbar = false;
                desktop.ThreadExit += (_, _) => exited = true;
                window.WindowState = FormWindowState.Minimized;
                ready.Set();
                Application.Run(desktop);
                Assert.True(exited); Assert.True(window.IsDisposed);
                Assert.False(File.Exists(Path.Combine(directory, "Settings.json")));
            }
            catch (Exception error) { failure = error; ready.Set(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
            Assert.Null(failure);
            using var replacement = new SingleInstanceActivation(name, TimeSpan.FromSeconds(5));
            Assert.True(replacement.ShutdownRequested);
            Assert.True(replacement.IsPrimary);
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
            Assert.Null(failure); Assert.True(exited); Assert.True(oldWindow!.IsDisposed);
        }
        finally
        {
            if (thread.IsAlive && oldWindow is { IsDisposed: false }) oldWindow.BeginInvoke(() => oldWindow.Close());
            thread.Join(TimeSpan.FromSeconds(5));
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task UnresponsiveOwnerPreventsASecondPrimaryAndDoesNotForceKillIt()
    {
        var name = "Local\\AzerothAICompanion.ActivationTest." + Guid.NewGuid();
        using var ready = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var owner = Task.Run(() =>
        {
            using var first = new SingleInstanceActivation(name);
            ready.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
        });
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
            using var failed = new SingleInstanceActivation(name, TimeSpan.FromMilliseconds(200));
            Assert.True(failed.ShutdownRequested); Assert.False(failed.IsPrimary);
            Assert.False(owner.IsCompleted);
        }
        finally { release.Set(); await owner; }
        using var restarted = new SingleInstanceActivation(name);
        Assert.True(restarted.IsPrimary);
    }

    [Fact]
    public async Task LegacyOwnerMustReleaseOwnershipAfterItsWindowCloseIsRequested()
    {
        var name = "Local\\AzerothAICompanion.ActivationTest." + Guid.NewGuid();
        using var ready = new ManualResetEventSlim();
        using var close = new ManualResetEventSlim();
        var owner = Task.Run(() =>
        {
            using var legacyMutex = new Mutex(false, name);
            Assert.True(legacyMutex.WaitOne(0));
            try { ready.Set(); Assert.True(close.Wait(TimeSpan.FromSeconds(5))); }
            finally { legacyMutex.ReleaseMutex(); }
        });
        try
        {
            Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));
            var calls = 0;
            using var replacement = new SingleInstanceActivation(name, TimeSpan.FromSeconds(3), () =>
            {
                calls++; close.Set(); return true;
            });
            Assert.Equal(1, calls); Assert.True(replacement.ShutdownRequested); Assert.True(replacement.IsPrimary);
        }
        finally { close.Set(); await owner; }
    }

    private sealed class InterruptedRequest : IAdvisor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("The fake request must be canceled.");
        }
    }

    [Fact]
    public async Task ShutdownCancelsManualRequestsAndPersistsUncertaintyAndPendingChanges()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-shutdown-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory);
            await store.SaveAsync(new CharacterState
            {
                CharacterId = "fixture", SessionId = "session",
                PendingEvents = [new("session", new(1, "level_changed", "level", 1000))]
            }, CancellationToken.None);
            var advisor = new InterruptedRequest();
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            using var worker = new BridgeWorker(new RuntimeSettings(new BridgeSettings { StateDirectory = directory }),
                store, engine, NullLogger<BridgeWorker>.Instance);
            var request = worker.AskAsync("fixture", "Update advice", null, false, CancellationToken.None);
            await advisor.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await worker.StopAsync(timeout.Token);
            await Assert.ThrowsAsync<ProviderRejectedException>(() => request);
            Assert.False(worker.Busy);
            var saved = await store.LoadAsync("fixture", CancellationToken.None);
            Assert.NotNull(saved!.UncertainBatchId); Assert.Single(saved.PendingEvents);
            Assert.Empty(saved.Conversation);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.AskAsync("fixture", "Again", null, false, CancellationToken.None));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void PrimaryOwnershipCanBeReacquiredAfterShutdown()
    {
        var name = "Local\\AzerothAICompanion.ActivationTest." + Guid.NewGuid();
        using (var first = new SingleInstanceActivation(name)) Assert.True(first.IsPrimary);
        using var restarted = new SingleInstanceActivation(name);
        Assert.True(restarted.IsPrimary);
    }
}
