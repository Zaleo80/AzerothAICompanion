using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using AzerothAICompanion.Core;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Bridge;

internal static class PortableUpdate
{
    private static string Target => Path.Combine(AppContext.BaseDirectory, SoftwareRelease.FileName);
    private static string Stage(Guid id) => Target + "." + id.ToString("N") + ".update.exe";
    private sealed record Request(int Parent, Guid Id, string Version, string BackupDirectory,
        BundledAssets.Installation[] Games, bool RequireWorker);

    internal static bool Offer(BridgeSettings settings)
    {
#pragma warning disable IL3000 // Only single-file bundles have an empty assembly location.
        if (typeof(Program).Assembly.Location.Length != 0 ||
            !Target.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return false;
#pragma warning restore IL3000
        using var client = new HttpClient { MaxResponseContentBufferSize = 1024 * 1024, Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AzerothAICompanion/" + SoftwareRelease.Current);
        SoftwareRelease? release;
        try { release = SoftwareRelease.CheckAsync(client).GetAwaiter().GetResult(); }
        catch (Exception error) { Trace.TraceWarning(error.Message); release = null; }
        try
        {
            var games = BundledAssets.Installed(settings, BundledAssets.FindGames());
            if (release == null)
            {
                if (OfferCollectors(games, settings.StateDirectory, message =>
                    MessageBox.Show(message, "Update Collector?", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes))
                    ShowReloadReminder();
                return false;
            }
            games = games.Where(game => BundledAssets.CollectorVersion(game) is not Version installed ||
                installed <= release.Version).ToArray();
            using var dialog = new SoftwareUpdateForm(release, games, (progress, token) =>
                PrepareAsync(client, release, settings.StateDirectory, games, progress, token));
            return dialog.ShowDialog() == DialogResult.OK;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Unable to prepare update");
            return false;
        }
    }

    internal static bool OfferCollectors(BundledAssets.Installation[] games, string backup, Func<string, bool> confirm)
    {
        var outdated = games.Select(game => (Game: game, Version: BundledAssets.CollectorVersion(game)))
            .Where(item => item.Version != null && item.Version < SoftwareRelease.Current).ToArray();
        if (outdated.Length == 0) return false;
        var targets = string.Join(Environment.NewLine, outdated.Select(item =>
            $"{item.Game.Product} {item.Version} — {item.Game.Root}"));
        if (!confirm($"Your add-on is older than AzerothAICompanion {SoftwareRelease.Current}. " +
            $"Update it to match the companion?\n\n{targets}")) return false;
        if (outdated.Any(item => BundledAssets.CollectorVersion(item.Game) != item.Version))
            throw new IOException("The installed Collector changed. Restart the companion to check again.");
        var changed = false;
        BundledAssets.UpdateInstalled(outdated.Select(item => item.Game).ToArray(), backup, result => changed = result);
        return changed;
    }

    internal static void ShowReloadReminder() =>
        MessageBox.Show($"Collector updated to {SoftwareRelease.Current}.\n\n" +
            "If WoW is open, type /ai update in chat. If the interface does not reload, type /reload or restart WoW.",
            "Collector updated", MessageBoxButtons.OK, MessageBoxIcon.Information);

    private static async Task PrepareAsync(HttpClient client, SoftwareRelease release, string backup,
        BundledAssets.Installation[] games, IProgress<int> progress, CancellationToken token)
    {
        var id = Guid.NewGuid();
        var path = Stage(id);
        bool handedOff = false;
        try
        {
            await release.DownloadAsync(client, path, progress, token).ConfigureAwait(false);
            using var lease = ExecutableLease.Acquire(path);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(lease, token).ConfigureAwait(false))
                .Equals(release.Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Staged executable changed.");
            await HandoffAsync(new(Environment.ProcessId, id, release.Version.ToString(), backup, games, IntelligenceClient.Available), true, token)
                .ConfigureAwait(false);
            handedOff = true;
        }
        finally { if (!handedOff) await CleanupAsync(id).ConfigureAwait(false); }
    }

    internal static async Task SmokeHandoffAsync()
    {
        var id = Guid.NewGuid();
        File.Copy(Target, Stage(id));
        try
        {
            using var lease = ExecutableLease.Acquire(Stage(id));
            await HandoffAsync(new(Environment.ProcessId, id, SoftwareRelease.Current.ToString(), "", [], IntelligenceClient.Available),
                false, CancellationToken.None).ConfigureAwait(false);
        }
        finally { await CleanupAsync(id).ConfigureAwait(false); }
    }

    private static async Task HandoffAsync(Request request, bool apply, CancellationToken token)
    {
        using var child = Process.Start(new ProcessStartInfo(Stage(request.Id))
        {
            UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true,
            ArgumentList = { "--apply-update" }
        }) ?? throw new IOException("Could not start the update check.");
        using var input = child.StandardInput;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(90));
        await input.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), limit.Token).ConfigureAwait(false);
        if (await child.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) != "ready")
            throw new IOException("The new version failed its startup check.");
        limit.Token.ThrowIfCancellationRequested();
        input.WriteLine(apply ? "apply" : "cancel");
        if (!apply)
        {
            await child.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            if (child.ExitCode != 0) throw new IOException("Updater cancellation failed.");
        }
    }

    internal static async Task CleanupAsync(Guid id)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            try { File.Delete(Stage(id)); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(100); }
        }
    }

    // The verified new bundle is its own temporary updater. Keep its lease through restart.
    internal static int Apply()
    {
        Request? request = null;
        byte[]? expected = null;
        bool applying = false;
        try
        {
            request = JsonSerializer.Deserialize<Request>(Console.ReadLine()!)!;
            if (!Stage(request.Id).Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
                request.Version != SoftwareRelease.Current.ToString() || request.RequireWorker && !IntelligenceClient.Available) return 1;
            using var parent = Process.GetProcessById(request.Parent);
            if (!Target.Equals(parent.MainModule?.FileName, StringComparison.OrdinalIgnoreCase)) return 1;
            using (var old = ExecutableLease.Acquire(Target))
                expected = SHA256.HashData(old);
            Smoke();
            Console.WriteLine("ready");
            var decision = Console.ReadLine();
            if (decision == "cancel") return 0;
            if (decision != "apply") return 1;
            if (!parent.WaitForExit(30000))
            {
                MessageBox.Show("The previous process is still open. No files were replaced.", "Update cancelled");
                return 1;
            }
            applying = true;
            Replace(Target, Stage(request.Id), expected, request.Games, request.BackupDirectory, changed => Restart(request.Id, changed));
            return 0;
        }
        catch (Exception error)
        {
            Trace.TraceError(error.ToString());
            if (applying && request != null)
            {
                MessageBox.Show(error.Message, "Update failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                try
                {
                    using var lease = ExecutableLease.Acquire(Target);
                    if (SHA256.HashData(lease).SequenceEqual(expected!)) Restart(request.Id);
                }
                catch (Exception restartError) { MessageBox.Show(restartError.Message, "Unable to reopen the companion"); }
            }
            return 1;
        }
    }

    private static void Smoke()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var bitmap = new SkiaSharp.SKBitmap(1, 1);
        foreach (var resource in BundledAssets.AddonFiles.Select(f => "Addon." + Path.GetFileName(f))
                     .Append("Runtime.Codex.exe").Append("Runtime.CodeModeHost.exe"))
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream(resource);
            if (stream == null || stream.Length == 0) throw new InvalidDataException(resource);
        }
        if (IntelligenceClient.Available)
            IntelligenceClient.PrepareAsync(new(1, Guid.NewGuid(), "chat", true, false, false,
                false, false, false, false, 5, false), CancellationToken.None).GetAwaiter().GetResult();
    }

    internal static void Replace(string target, string stage, byte[] expected, BundledAssets.Installation[] games,
        string backupDirectory, Action<bool> restart)
    {
        var pending = stage + ".new";
        var previous = stage + ".previous";
        try
        {
            File.Copy(stage, pending);
            using (var closed = File.Open(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                if (!SHA256.HashData(closed).SequenceEqual(expected)) throw new IOException("The installed version changed.");
            File.Replace(pending, target, previous);
            try
            {
                using var installed = ExecutableLease.Acquire(target);
                using var verified = ExecutableLease.Acquire(stage);
                if (!SHA256.HashData(installed).SequenceEqual(SHA256.HashData(verified)))
                    throw new IOException("The installed copy differs from the verified update.");
                BundledAssets.UpdateInstalled(games, backupDirectory, restart);
            }
            catch
            {
                File.Replace(previous, target, null);
                throw;
            }
            try { File.Delete(previous); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Trace.TraceWarning(error.Message); }
        }
        finally { File.Delete(pending); }
    }

    private static void Restart(Guid id, bool collectorUpdated = false)
    {
        using var process = Process.Start(new ProcessStartInfo(Target)
        {
            UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory,
            ArgumentList = { collectorUpdated ? "--after-collector-update" : "--after-update", id.ToString("N") }
        }) ?? throw new IOException("Could not restart AzerothAICompanion.");
    }
}
