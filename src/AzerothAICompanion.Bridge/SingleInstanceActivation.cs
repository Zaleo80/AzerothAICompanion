using System.Diagnostics;

namespace AzerothAICompanion.Bridge;

/// <summary>A new desktop launch waits for the previous desktop to shut down before starting workers.</summary>
internal sealed class SingleInstanceActivation : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle? openWindow;
    private readonly EventWaitHandle? closeWindow;
    private System.Windows.Forms.Timer? timer;
    private bool disposed;
    internal bool IsPrimary { get; }
    internal bool ShutdownRequested { get; }

    internal SingleInstanceActivation(string name = "Local\\AIAssistant.Portable", TimeSpan? handoffTimeout = null,
        Func<bool>? requestLegacyClose = null)
    {
        mutex = new Mutex(false, name);
        try { IsPrimary = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsPrimary = true; }
        if (!IsPrimary)
        {
            var elapsed = Stopwatch.StartNew();
            var timeout = handoffTimeout ?? TimeSpan.FromSeconds(30);
            var legacyRequested = false;
            while (!IsPrimary && elapsed.Elapsed < timeout)
            {
                if (EventWaitHandle.TryOpenExisting(name + ".CloseWindow", out var existing))
                {
                    using (existing) existing.Set();
                    ShutdownRequested = true;
                }
                else if (!legacyRequested && requestLegacyClose?.Invoke() == true)
                    ShutdownRequested = legacyRequested = true;
                try { IsPrimary = mutex.WaitOne(TimeSpan.FromMilliseconds(100)); }
                catch (AbandonedMutexException) { IsPrimary = true; }
            }
        }
        if (IsPrimary)
        {
            openWindow = new(false, EventResetMode.AutoReset, name + ".OpenWindow");
            closeWindow = new(false, EventResetMode.AutoReset, name + ".CloseWindow");
        }
    }

    internal void Listen(Action showWindow, Action closeDesktop)
    {
        if (!IsPrimary || openWindow is null || closeWindow is null) throw new InvalidOperationException("Only the primary instance can receive desktop lifecycle requests.");
        timer = new() { Interval = 200 };
        timer.Tick += (_, _) =>
        {
            if (closeWindow.WaitOne(0)) closeDesktop();
            else if (openWindow.WaitOne(0)) showWindow();
        };
        timer.Start();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer?.Dispose(); openWindow?.Dispose(); closeWindow?.Dispose();
        if (IsPrimary) mutex.ReleaseMutex();
        mutex.Dispose();
    }

    internal static bool CloseLegacyWindow()
    {
        // Compatibility for older builds that own the same mutex but only support showing their window.
        // Close only this application's desktop in this Windows session; never kill an unrelated process.
        var requested = false;
        using var current = Process.GetCurrentProcess();
        foreach (var candidate in Process.GetProcessesByName("AIAssistant"))
        {
            using (candidate)
            {
                try
                {
                    if (candidate.Id != current.Id && candidate.SessionId == current.SessionId
                        && (candidate.MainWindowTitle.StartsWith("AI Assistant", StringComparison.Ordinal)
                            || candidate.MainWindowTitle.StartsWith("WoW:Forever AI Agent", StringComparison.Ordinal)
                            || candidate.MainWindowTitle.StartsWith("WoW:Forever AI Adventurer", StringComparison.Ordinal)))
                        requested |= candidate.CloseMainWindow();
                }
                catch (InvalidOperationException) { }
            }
        }
        return requested;
    }
}
