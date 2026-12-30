using System.Net;
using System.Security.Cryptography;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameFilesTests
{
    // Tests run serially. Restore the exact immutable file set that the test received.
    internal sealed class IsolatedCache : IDisposable
    {
        private static readonly System.Reflection.FieldInfo field = typeof(GameFiles).GetField("active",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        private readonly object? previous = field.GetValue(null);

        public IsolatedCache(bool keepBaseline = false)
        {
            var empty = System.Collections.Immutable.ImmutableDictionary<string, string>.Empty;
            field.SetValue(null, keepBaseline
                ? ((System.Collections.Immutable.ImmutableDictionary<string, string>)previous!)
                    .RemoveRange(GameFiles.Files.Where(f => f.Supplement).Select(f => f.Name))
                : empty);
        }
        public void Dispose() => field.SetValue(null, previous);
    }

    private sealed class Service(byte[] bytes) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    [Fact]
    public void AssembliesContainOnlyTheIndexAndGroupsNeverShareFiles()
    {
        foreach (var assembly in new[] { typeof(MapForm).Assembly, typeof(GameFiles).Assembly })
        {
            var names = assembly.GetManifestResourceNames();
            Assert.DoesNotContain(GameFiles.Files, item => names.Contains(item.Name));
        }
        Assert.Equal(GameFiles.Files.Length, GameFiles.Files.Select(item => item.Name).Distinct().Count());
        Assert.All(GameFiles.Files, item =>
        {
            var group = Assert.Single(GameDataStartup.Groups, group => group.Files.Contains(item));
            Assert.Equal(item.Source.StartsWith("retail/") ? "Retail" : "Forever", group.Product);
            Assert.True(item.Length > 0);
            Assert.StartsWith("https://", item.Url);
        });
    }

    [Fact]
    public async Task OlderAndNewerReleasesCanShareACacheInEitherOrder()
    {
        var root = Directory.CreateTempSubdirectory();
        using var isolated = new IsolatedCache();
        try
        {
            static GameFiles.Entry Manifest(char revision, byte[] bytes) =>
                new("PublicReferences.manifest.json", "public-references/manifest.json",
                    new string(revision, 40), bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
            byte[] previous = [1, 2, 3], current = [1, 2, 4];
            var old = Manifest('a', previous);
            var latest = Manifest('b', current);
            var oldServer = new Service(previous);
            var newServer = new Service(current);
            using var oldClient = new HttpClient(oldServer);
            using var newClient = new HttpClient(newServer);
            foreach (var item in new[] { latest, old, latest, old })
            {
                await GameFiles.Fetch(item == old ? oldClient : newClient, root.FullName, item, default);
                Assert.True(GameFiles.Activate(root.FullName, [item], () => { }));
                using var input = GameFiles.Open(item.Name)!;
                Assert.Equal(item.Hash, Convert.ToHexString(SHA256.HashData(input)));
            }
            Assert.Equal(1, oldServer.Calls);
            Assert.Equal(1, newServer.Calls);
            Assert.NotEqual(old.Url, latest.Url);
            Assert.True(GameFiles.Valid(GameFiles.Location(root.FullName, latest), latest));
            Assert.True(GameFiles.Valid(GameFiles.Location(root.FullName, old), old));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ForeverRestoresAfterReplacingOnlyTheRejectedManifest()
    {
        using var assets = PublicReferenceAssets.Isolate();
        using var navigation = PublicNavigationData.Use(null);
        var root = Directory.CreateTempSubdirectory();
        var group = GameDataStartup.Groups.Single(g => g.Product == "Forever" && !g.Supplement);
        var manifest = group.Files.Single(f => f.Name == "LocalNavigation.manifest.json");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GameFiles.Location(root.FullName, manifest))!);
            foreach (var file in group.Files)
            {
                using var input = GameFiles.Open(file.Name)!;
                using var output = File.Create(GameFiles.Location(root.FullName, file));
                input.CopyTo(output);
            }
            var path = GameFiles.Location(root.FullName, manifest);
            var data = File.ReadAllBytes(path);
            var wrong = data.ToArray();
            wrong[0] ^= 1;
            File.WriteAllBytes(path, wrong);
            using var isolated = new IsolatedCache();
            GameDataStartup.Restore(root.FullName);
            Assert.False(GameFiles.Forever);
            var service = new Service(data);
            using var http = new HttpClient(service);
            await GameDataStartup.Download(http, root.FullName, group, default);
            Assert.Equal(1, service.Calls);
            Assert.True(GameFiles.Forever);
            Assert.False(GameFiles.Retail);
            foreach (var id in new[] { 1431, 1455 })
            {
                using var image = MapCatalog.Image(MapCatalog.WorldMaps.Single(map => map.Id == id));
                Assert.NotNull(image);
            }
        }
        finally
        {
            PublicNavigationData.Current?.Terrain.Dispose();
            root.Delete(true);
        }
    }

    [Fact]
    public async Task RetailBaselineDownloadsAloneAndReopensWithoutNetwork()
    {
        var root = Directory.CreateTempSubdirectory();
        var group = Assert.Single(GameDataStartup.Groups, group => group.Product == "Retail" && !group.Supplement);
        var entry = Assert.Single(group.Files);
        using var source = GameFiles.Open(entry.Name)!;
        using var data = new MemoryStream();
        source.CopyTo(data);
        var service = new Service(data.ToArray());
        using var http = new HttpClient(service);
        try
        {
            using var isolated = new IsolatedCache();
            Assert.False(GameFiles.Retail);
            await GameDataStartup.Download(http, root.FullName, group, default);
            Assert.True(GameFiles.Retail);
            Assert.False(GameFiles.Forever);
            Assert.False(GameFiles.RetailArtwork);
            Assert.Equal(1, service.Calls);
            Assert.True(GameFiles.Valid(GameFiles.Location(root.FullName, entry), entry));
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "References", "Forever")));
            Assert.Single(root.GetFiles("*", SearchOption.AllDirectories));
            using var restart = new IsolatedCache();
            GameDataStartup.Restore(root.FullName);
            Assert.True(GameFiles.Retail);
            Assert.False(GameFiles.Forever);
            await GameDataStartup.Download(http, root.FullName, group, default);
            Assert.Equal(1, service.Calls);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task RetailRevealDownloadShowsBastionWithoutOtherArtworkOrTerrain()
    {
        var group = Assert.Single(GameDataStartup.Groups, item => item.Revealed);
        var bodies = group.Files.ToDictionary(item => item.Url, item =>
        {
            using var input = GameFiles.Open(item.Name)!;
            using var output = new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        });
        var root = Directory.CreateTempSubdirectory("retail-revealed-download-");
        try
        {
            using var isolated = new IsolatedCache(keepBaseline: true);
            using var service = new IndexedService(bodies);
            using var http = new HttpClient(service);
            var atlas = RetailAtlas.For(null);
            var bastion = Assert.Single(atlas.BrowseMaps, map => map.Id == 1533);
            Assert.False(group.Ready);
            Assert.Null(RetailMapImage.IndexedBackground(atlas, bastion));

            await GameDataStartup.Download(http, root.FullName, group, default);
            Assert.True(group.Ready);
            Assert.False(GameFiles.RetailArtwork);
            using var restart = new IsolatedCache(keepBaseline: true);
            Assert.False(group.Ready);
            GameDataStartup.Restore(root.FullName);
            Assert.True(group.Ready);
            using var image = RetailMapImage.Create(bastion, root.FullName, out var build, out var minimap);
            Assert.NotNull(image);
            Assert.Equal(atlas.Build, build);
            Assert.False(minimap);
            using var pack = GameFiles.Open("Retail.RevealedMaps.1.zip")!;
            using var archive = new System.IO.Compression.ZipArchive(pack);
            using var jpeg = archive.GetEntry("1533.jpg")!.Open();
            using var expected = new System.Drawing.Bitmap(jpeg);
            Assert.Equal(expected.Size, image.Size);
            Assert.Equal(expected.GetPixel(image.Width / 2, image.Height / 2),
                image.GetPixel(image.Width / 2, image.Height / 2));
            Assert.Equal(group.Files.Length, root.GetFiles("*", SearchOption.AllDirectories).Length);
        }
        finally { root.Delete(true); }
    }

    private sealed class IndexedService(IReadOnlyDictionary<string, byte[]> bodies) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(bodies[request.RequestUri!.AbsoluteUri]) });
    }

    [Fact]
    public void ForeverCaveArchivesRestoreIndependently()
    {
        var group = Assert.Single(GameDataStartup.Groups, item => item.Caves);
        var cave = Assert.Single(group.Files, item => item.Name == GameFiles.ForeverCaveArchive);
        var sections = Assert.Single(group.Files, item => item.Name == GameFiles.ForeverDungeonSectionsArchive);
        var approaches = Assert.Single(group.Files, item => item.Name == GameFiles.ForeverApproachArchive);
        var regions = Assert.Single(group.Files, item => item.Name == GameFiles.ForeverTerrainArchive);
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var baseMap = maps.Single(map => map.Id == 1151863261);
        var extraMap = maps.Single(map => map.Id == 1531724481);
        using var baseContent = GameFiles.Open(cave.Name)!;
        using var extraContent = GameFiles.Open(sections.Name)!;
        using var approachContent = GameFiles.Open(approaches.Name)!;
        using var regionalContent = GameFiles.Open(regions.Name)!;
        using var isolated = new IsolatedCache(keepBaseline: true);
        var root = Directory.CreateTempSubdirectory("forever-cave-archive-restore-");
        try
        {
            void Stage(GameFiles.Entry item, Stream content)
            {
                var path = GameFiles.Location(root.FullName, item);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var output = File.Create(path);
                content.CopyTo(output);
            }

            Stage(cave, baseContent);
            GameDataStartup.Restore(root.FullName);
            Assert.False(group.Ready);
            Assert.Contains(ForeverCaveArtwork.Find(state, baseMap), chart => chart.Name == "Lower chambers");
            Assert.DoesNotContain(ForeverCaveArtwork.Find(state, extraMap),
                chart => chart.Resource == GameFiles.ForeverDungeonSectionsArchive);

            Stage(sections, extraContent);
            GameDataStartup.Restore(root.FullName);
            Assert.False(group.Ready);
            Assert.DoesNotContain(ForeverCaveArtwork.Find(state, 1413), chart => chart.Resource == approaches.Name);
            var view = Assert.Single(ForeverCaveArtwork.Find(state, extraMap),
                chart => chart.Resource == GameFiles.ForeverDungeonSectionsArchive);
            using var picture = ForeverCaveArtwork.Open(state, extraMap, view);
            Assert.NotNull(picture);

            Stage(approaches, approachContent);
            GameDataStartup.Restore(root.FullName);
            Assert.False(group.Ready);
            Assert.DoesNotContain(ForeverCaveArtwork.Find(state, 1423), chart => chart.Resource == regions.Name);
            var terrain = Assert.Single(ForeverCaveArtwork.Find(state, 1413),
                chart => chart.Resource == approaches.Name && chart.TerrainMinimap && chart.AreaId == 1316);
            using var approachPicture = ForeverCaveArtwork.Open(state, 1413, terrain);
            Assert.NotNull(approachPicture);

            Stage(regions, regionalContent);
            GameDataStartup.Restore(root.FullName);
            Assert.True(group.Ready);
            var plaguelands = Assert.Single(ForeverCaveArtwork.Find(state, 1423),
                chart => chart.Resource == regions.Name && chart.AreaId == 2268);
            using var regionalPicture = ForeverCaveArtwork.Open(state, 1423, plaguelands);
            Assert.NotNull(regionalPicture);
            Assert.Null(ForeverCaveArtwork.Open(state, 1447, plaguelands));
            Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), 1423, plaguelands));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ReuseValidatedFilesAndRejectTruncationCorruptionAndCancellation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            byte[] data = [1, 2, 3];
            var item = new GameFiles.Entry("Retail.references.zip", "retail/references.zip", "main",
                data.Length, Convert.ToHexString(SHA256.HashData(data)));
            var path = GameFiles.Location(root.FullName, item);
            var service = new Service(data);
            using var http = new HttpClient(service);
            await GameFiles.Fetch(http, root.FullName, item, default);
            await GameFiles.Fetch(http, root.FullName, item, default);
            Assert.Equal(1, service.Calls);
            Assert.Equal(data, File.ReadAllBytes(path));
            using var before = GameFiles.Open(item.Name)!;
            Assert.Throws<InvalidDataException>(() => GameFiles.Activate(root.FullName, [item], () =>
            {
                using var staged = GameFiles.Open(item.Name)!;
                Assert.Equal(data.Length, staged.Length);
                throw new InvalidDataException("Invalid catalogue");
            }));
            using var after = GameFiles.Open(item.Name)!;
            Assert.Equal(before.Length, after.Length);
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "References", "Forever")));
            File.WriteAllBytes(path, [9, 9, 9]);
            foreach (byte[] bytes in new byte[][] { [3, 2, 1], [1], [1, 2, 3, 4] })
            {
                using var bad = new HttpClient(new Service(bytes));
                await Assert.ThrowsAsync<InvalidDataException>(() => GameFiles.Fetch(bad, root.FullName, item, default));
                Assert.False(GameFiles.Valid(path, item));
            }
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                GameFiles.Fetch(http, root.FullName, item, new CancellationToken(true)));
            Assert.Empty(root.EnumerateFiles("*.part", SearchOption.AllDirectories));
            await GameFiles.Fetch(http, root.FullName, item, default);
            Assert.True(GameFiles.Valid(path, item));
        }
        finally { root.Delete(true); }
    }
}
