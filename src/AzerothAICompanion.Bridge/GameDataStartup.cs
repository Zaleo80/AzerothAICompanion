using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class GameDataStartup
{
    internal sealed record Group(string Product, bool Supplement, string Name, bool Overview = false, bool Revealed = false, bool Caves = false)
    {
        internal GameFiles.Entry[] Files { get; } = GameFiles.Files
            .Where(item => item.Product == Product && item.Supplement == Supplement && item.Overview == Overview
                && item.Revealed == Revealed && item.CaveArt == Caves).ToArray();
        internal bool Ready => Caves ? GameFiles.ForeverCaveArt :
            Product == "Forever" ? (Supplement ? GameFiles.ZoneLevels : GameFiles.Forever) :
            Overview ? GameFiles.RetailOverviews : Revealed ? GameFiles.RetailRevealedMaps :
            Supplement ? GameFiles.RetailArtwork && GameFiles.RetailPhaseArt && GameFiles.RetailMinimapArt : GameFiles.Retail;
    }

    internal static readonly Group[] Groups =
    [
        new("Forever", false, "Forever maps and references"),
        new("Forever", true, "Forever zone levels"),
        new("Forever", true, "Forever cave minimaps", Caves: true),
        new("Retail", false, "Retail references"),
        new("Retail", true, "Revealed Retail maps", Revealed: true),
        new("Retail", true, "Retail overview maps", Overview: true),
        new("Retail", true, "Retail maps and roads")
    ];

    internal static void Restore(string root)
    {
        foreach (var group in Groups)
        {
            try { Activate(root, group); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            { /* The startup window will offer the missing data. */ }
        }
    }

    private static bool Activate(string root, Group group)
    {
        if (group.Caves)
        {
            var ready = true;
            foreach (var item in group.Files)
                ready &= GameFiles.Activate(root, [item], () => { });
            return ready;
        }
        var phases = group.Files.Where(item => item.PhaseArt).ToArray();
        var phasesReady = phases.Length == 0 || GameFiles.Activate(root, phases, () => { });
        var minimap = group.Files.Where(item => item.MinimapArt).ToArray();
        var minimapReady = minimap.Length == 0 || GameFiles.Activate(root, minimap, () => { });
        var baseReady = GameFiles.Activate(root,
            group.Files.Where(item => !item.PhaseArt && !item.MinimapArt).ToArray(), () =>
        {
            if (group.Supplement) return;
            if (group.Product == "Forever") BundledPublicReferences.Load(root);
            else RetailAtlas.Restore(root);
        });
        return baseReady && phasesReady && minimapReady;
    }

    internal static async Task Download(HttpClient http, string root, Group group, CancellationToken token, Action<long>? report = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        await Parallel.ForEachAsync(group.Files, new ParallelOptions
        {
            CancellationToken = timeout.Token, MaxDegreeOfParallelism = 4
        }, async (item, ct) =>
        {
            try { await GameFiles.Fetch(http, root, item, ct, report); }
            catch (InvalidDataException error)
            {
                // Only expose the compiled public name in manual diagnostics.
                error.Data["GameFile"] = item.Name;
                throw;
            }
        });
        timeout.Token.ThrowIfCancellationRequested();
        if (!Activate(root, group)) throw new InvalidDataException(group.Name);
    }
}

internal sealed partial class MapForm
{
    private static readonly HashSet<string> attemptedProducts = [];
    private static readonly HashSet<string> skippedProducts = [];
    private readonly Dictionary<string, string> gameDataErrors = [];
    private bool downloadingGameData;
    private string? ActiveProduct => character is null
        ? gameDirectory is null ? null : BundledAssets.Product(gameDirectory())
        : GameProduct.Retail(character) ? "Retail" : "Forever";

    private async Task<bool> EnsureGameData(bool manual)
    {
        if (downloadingGameData) return true;
        if (!manual && this.HasModalPage()) return false;
        if (ActiveProduct is not { } product) return false;
        if (!manual && skippedProducts.Contains(product)) return true;
        var pending = GameDataStartup.Groups.Where(group => group.Product == product && !group.Ready).ToArray();
        if (pending.Length == 0 || !manual && attemptedProducts.Contains(product)) return false;
        attemptedProducts.Add(product);
        if (manual)
        {
            var details = string.Join(Environment.NewLine, pending.Select(group =>
                group.Name + " · " + gameDataErrors.GetValueOrDefault(group.Name, "Not downloaded")));
            if (await EmbeddedDialogs.NotifyAsync(this, details + "\n\nDownload missing files from GitHub?",
                "External updates", MessageBoxButtons.YesNo) != DialogResult.Yes || IsDisposed || ActiveProduct != product)
                return false;
        }
        downloadingGameData = true;
        updatePublicPois.Enabled = false;
        try
        {
            using var http = PublicRevisionChecks.CreateClient();
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("AzerothAICompanion-References/1.0");
            long transferred = 0;
            long total = pending.Sum(group => group.Files.Sum(file => file.Length));
            async Task Fetch(GameDataStartup.Group group, CancellationToken token)
            {
                try
                {
                    await Task.Run(() => GameDataStartup.Download(http, publicPoiDirectory, group, token,
                        bytes => Interlocked.Add(ref transferred, bytes)), token);
                    gameDataErrors.Remove(group.Name);
                }
                catch (Exception error)
                {
                    gameDataErrors[group.Name] = error switch
                    {
                        HttpRequestException { StatusCode: { } code } => "HTTP " + (int)code,
                        HttpRequestException => "Connection failed",
                        OperationCanceledException => token.IsCancellationRequested ? "Skipped" : "Timed out",
                        InvalidDataException when error.Data["GameFile"] is string file => "Verification failed for " + file,
                        InvalidDataException => "Verification failed",
                        IOException or UnauthorizedAccessException => "Local file error",
                        _ => "Unavailable"
                    };
                    throw;
                }
            }
            var items = pending.Select(group => (group.Name, (Func<CancellationToken, Task>)(token => Fetch(group, token))))
                .ToArray();
            using var dialog = new StartupUpdatesForm(items, () => !IsDisposed && ActiveProduct == product);
            using var progress = new System.Windows.Forms.Timer { Interval = 200 };
            progress.Tick += (_, _) =>
            {
                if (ActiveProduct != product) dialog.CancelDownload();
                else dialog.ReportBytes(Interlocked.Read(ref transferred), total);
            };
            progress.Start();
            await dialog.ShowInsideAsync(this, modal:false);
            await dialog.Work;
            if (dialog.Skipped) skippedProducts.Add(product);
            if (!IsDisposed && ActiveProduct == product)
            {
                publicPoiCache = PublicNavigationData.Current?.Pois ?? publicPoiCache;
                publicResourceStatus.Text = dialog.Failed ? "Some game data could not be downloaded" :
                    dialog.Skipped ? "Game data download skipped" : product + " data ready";
                RefreshMap();
            }
        }
        finally
        {
            downloadingGameData = false;
            if (!IsDisposed) updatePublicPois.Enabled = true;
        }
        return true;
    }
}
