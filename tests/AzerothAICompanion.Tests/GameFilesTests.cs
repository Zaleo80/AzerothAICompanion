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

        public IsolatedCache() => field.SetValue(null, System.Collections.Immutable.ImmutableDictionary<string, string>.Empty);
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
