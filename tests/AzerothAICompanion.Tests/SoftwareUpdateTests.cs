using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class SoftwareUpdateTests
{
    [Fact]
    public void OneClickStartsPreparationAndLaterDoesNoWork()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var calls = 0;
                foreach (var accept in new[] { false, true })
                {
                    using var dialog = new SoftwareUpdateForm(Next, [], async (_, _) => { calls++; await Task.Yield(); });
                    dialog.Shown += (_, _) => (accept ? dialog.AcceptButton : dialog.CancelButton)!.PerformClick();
                    Assert.Equal(accept ? DialogResult.OK : DialogResult.Cancel, dialog.ShowDialog());
                    Assert.Equal(accept ? 1 : 0, calls);
                }
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(failure);
    }

    private static readonly SoftwareRelease Next = new(new(0, 9, 5), 3, Convert.ToHexString(SHA256.HashData("new"u8)));

    [Fact]
    public void OnlyNewerCompleteOfficialDesktopReleasesAreOffered()
    {
        var asset = new { name = SoftwareRelease.FileName, size = 3, digest = "sha256:" + Next.Digest,
            browser_download_url = Next.Url, state = "uploaded" };
        var release = new { tag_name = "v0.9.5", prerelease = false, draft = false, assets = new[] { asset } };
        SoftwareRelease? Select(object value) => SoftwareRelease.Select(JsonSerializer.SerializeToElement(value), new(0, 9, 4));
        Assert.Equal(Next, Select(release));
        Assert.Null(SoftwareRelease.Select(JsonSerializer.SerializeToElement(release), Next.Version));
        Assert.Null(SoftwareRelease.Select(JsonSerializer.SerializeToElement(release), new(0, 10, 0)));
        Assert.Null(Select(release with { prerelease = true }));
        Assert.Null(Select(release with { draft = true }));
        Assert.Null(Select(release with { tag_name = "v0.9.5-rc" }));
        Assert.Null(Select(release with { assets = [asset, asset] }));
        Assert.Null(Select(release with { assets = [asset with { name = "AzerothAICompanion-Intelligence.exe" }] }));
        Assert.Null(Select(release with { assets = [asset with { digest = "" }] }));
        Assert.Null(Select(release with { assets = [asset with { browser_download_url = "https://example.org/" }] }));
    }

    [Fact]
    public async Task DownloadRejectsCorruptTruncatedOversizedAndCancelledInput()
    {
        async Task Copy(string data, CancellationToken token = default)
        {
            using var input = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(data));
            using var output = new MemoryStream();
            await Next.CopyVerifiedAsync(input, output, new Progress<int>(), token);
            Assert.Equal(input.ToArray(), output.ToArray());
        }
        await Copy("new");
        foreach (var bad in new[] { "old", "ne", "news" })
            await Assert.ThrowsAsync<InvalidDataException>(() => Copy(bad));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Copy("new", new(true)));
    }

    [Theory]
    [InlineData("_forever_", "wowf", "Forever")]
    [InlineData("_retail_", "wow", "Retail")]
    public void OnlyOlderCollectorsPromptAndRequireConsent(string folder, string flavor, string product)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var game = root.CreateSubdirectory(folder).FullName;
            File.WriteAllText(Path.Combine(game, ".flavor.info"), flavor);
            File.WriteAllText(Path.Combine(game, "Wow.exe"), "");
            var target = BundledAssets.InstallAddon(game, root.FullName);
            var toc = Path.Combine(target, "AzerothAICompanion_Collector.toc");
            var games = BundledAssets.Installed(new BridgeSettings().WithGame(game, ""), []);
            Assert.Single(games);
            bool Offer(Func<string, bool> confirm) => PortableUpdate.OfferCollectors(games, root.FullName, confirm);
            foreach (var version in new[] { SoftwareRelease.Current.ToString(), "9999.0.0", "unknown", "0.0.1\n## Version: 0.0.2" })
            {
                File.WriteAllText(toc, "## Version: " + version);
                Assert.False(Offer(_ => throw new Exception("Unexpected prompt")));
            }
            File.WriteAllText(toc, "## Version: 0.0.1");
            Assert.False(Offer(_ => false));
            Assert.Equal("## Version: 0.0.1", File.ReadAllText(toc));
            Assert.Throws<IOException>(() => Offer(_ =>
            {
                File.WriteAllText(toc, "## Version: 9999.0.0");
                return true;
            }));
            Assert.Equal("## Version: 9999.0.0", File.ReadAllText(toc));
            File.WriteAllText(toc, "## Version: 0.0.1");
            Assert.True(Offer(message => message.Contains(product) && message.Contains("0.0.1")
                && message.Contains(SoftwareRelease.Current.ToString())));
            Assert.Equal(SoftwareRelease.Current, BundledAssets.CollectorVersion(games[0]));
            Assert.False(Offer(_ => throw new Exception("Repeated prompt")));
            BundledAssets.UpdateInstalled(games, root.FullName, changed => Assert.False(changed));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void BothEditionsKeepTheirOwnManifestAndRollBackTogether()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string Game(string folder, string flavor)
            {
                var game = root.CreateSubdirectory(folder).FullName;
                File.WriteAllText(Path.Combine(game, ".flavor.info"), flavor);
                File.WriteAllText(Path.Combine(game, "Wow.exe"), "");
                return game;
            }
            string Legacy(string game)
            {
                var dir = Directory.CreateDirectory(Path.Combine(game, "Interface", "AddOns", "AIAssistant"));
                var toc = Path.Combine(dir.FullName, "AIAssistant.toc");
                File.WriteAllText(toc, "old");
                return toc;
            }
            var forever = Game("_forever_", "wowf");
            var retail = Game("_retail_", "wow");
            var test = Game("_ptr_", "wowt");
            var ptr = Legacy(test);
            var first = Legacy(forever);
            var settings = new BridgeSettings().WithGame(forever, "").WithGame(retail, "");
            Assert.Single(BundledAssets.Installed(settings, [test]));
            var second = Legacy(retail);
            var games = BundledAssets.Installed(settings.WithGame(forever, ""), [retail, test]);
            Assert.Equal(2, games.Length);
            var target = Path.Combine(root.FullName, "target");
            var stage = Path.Combine(root.FullName, "stage");
            File.WriteAllText(target, "old");
            File.WriteAllText(stage, "new");
            var digest = SHA256.HashData(File.ReadAllBytes(target));
            void Apply(Action restart) => PortableUpdate.Replace(target, stage, digest, games, root.FullName,
                changed => { Assert.True(changed); restart(); });
            using (ExecutableLease.Acquire(target)) Assert.Throws<IOException>(() => Apply(() => Assert.Fail()));
            Assert.Throws<IOException>(() => Apply(() => throw new IOException("restart failed")));
            Assert.Equal("old", File.ReadAllText(target));
            Assert.Equal("old", File.ReadAllText(first));
            Assert.Equal("old", File.ReadAllText(second));
            File.WriteAllText(Path.Combine(retail, ".flavor.info"), "wowt");
            Assert.Throws<IOException>(() => Apply(() => Assert.Fail()));
            Assert.Equal("old", File.ReadAllText(target));
            File.WriteAllText(Path.Combine(retail, ".flavor.info"), "wow");
            var restarted = false;
            Apply(() => restarted = true);
            Assert.True(restarted);
            Assert.Equal("new", File.ReadAllText(target));
            Assert.Contains("camelot", File.ReadAllText(first));
            Assert.Contains("mainline", File.ReadAllText(second));
            Assert.Contains("AIAssistantDB", File.ReadAllText(second));
            Assert.Equal("old", File.ReadAllText(ptr));
        }
        finally { root.Delete(true); }
    }
}
