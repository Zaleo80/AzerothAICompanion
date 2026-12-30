using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace AzerothAICompanion.Core;

// Only names, byte counts and digests are compiled into the companion.
internal static class GameFiles
{
    internal sealed record Entry(string Name, string Source, string Revision, long Length, string Hash)
    {
        internal string Product => Name.StartsWith("Retail.", StringComparison.Ordinal) ? "Retail" : "Forever";
        internal bool Supplement => Product == "Retail" ? Name != "Retail.references.zip" : Name == "Maps.zone-levels.json" || CaveArt;
        internal bool Overview => Name.StartsWith("Retail.FlightMaps.", StringComparison.Ordinal);
        internal bool Revealed => Name.StartsWith("Retail.RevealedMaps.", StringComparison.Ordinal);
        internal bool PhaseArt => Name == "Retail.phase-art.zip";
        internal bool MinimapArt => Name == "Retail.minimap-frames.zip";
        internal bool CaveArt => Name is ForeverCaveArchive or ForeverDungeonSectionsArchive or ForeverApproachArchive or ForeverTerrainArchive;
        internal string Url => (Source == "public-references/bundle.zip"
            ? "https://media.githubusercontent.com/media/" : "https://raw.githubusercontent.com/")
            + $"Zaleo80/AzerothAICompanion/{Revision}/vendor/{Source}";
    }

    private static Entry[] Index()
    {
        using var stream = typeof(GameFiles).Assembly.GetManifestResourceStream("GameFiles.json")!;
        return JsonSerializer.Deserialize<Entry[]>(stream)!;
    }

    internal static readonly Entry[] Files = Index();
    private static volatile ImmutableDictionary<string, string> active = ImmutableDictionary<string, string>.Empty;
    // Activation is synchronous. Only the validating thread may read a staged group.
    [ThreadStatic] private static ImmutableDictionary<string, string>? staging;
    internal static bool Forever => active.ContainsKey("Maps.catalog.json");
    internal static bool Retail => active.ContainsKey("Retail.references.zip");
    internal static bool ZoneLevels => active.ContainsKey("Maps.zone-levels.json");
    internal const string ForeverCaveArchive = "Maps.cave-art.zip";
    internal const string ForeverDungeonSectionsArchive = "Maps.dungeon-sections.zip";
    internal const string ForeverApproachArchive = "Maps.approach-art.zip";
    internal const string ForeverTerrainArchive = "Maps.regional-terrain.zip";
    internal const string RetailTaleboundArchive = "Retail.talebound-art.zip";
    internal static bool ForeverCaveArt => Files.Where(item => item.CaveArt).All(item => active.ContainsKey(item.Name));
    internal static bool CitySurfaces => active.ContainsKey("Retail.cities.zip");
    internal static bool RetailArtwork => active.ContainsKey("Retail.terrain.zip");
    internal static bool RetailOverviews => Files.Any(item => item.Overview && active.ContainsKey(item.Name));
    internal static bool RetailRevealedMaps => Files.Any(item => item.Revealed && active.ContainsKey(item.Name));
    internal static bool RetailPhaseArt => active.ContainsKey("Retail.phase-art.zip");
    internal static bool RetailMinimapArt => active.ContainsKey("Retail.minimap-frames.zip");
    internal static bool RetailTaleboundArt => active.ContainsKey(RetailTaleboundArchive);
    internal static bool Ready(CharacterState? state) => GameProduct.Retail(state) ? Retail : Forever;

    internal static Stream? Open(string name)
    {
        if (name == "Travel.map-hierarchy.json") name = "Maps.hierarchy.json";
        return (staging ?? active).TryGetValue(name, out var path) ? File.OpenRead(path) : null;
    }

    internal static void UseFixtures(string vendor)
    {
        var paths = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (var item in Files)
        {
            var path = Path.Combine(vendor, item.Source);
            if (!Valid(path, item)) throw new InvalidDataException("Invalid fixture " + item.Name);
            paths[item.Name] = path;
        }
        active = paths.ToImmutable();
    }

    internal static bool Valid(string path, Entry item)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != item.Length || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        using var input = file.OpenRead();
        return Convert.ToHexString(SHA256.HashData(input)) == item.Hash;
    }

    internal static string Location(string root, Entry item) =>
        Path.Combine(root, "References", item.Product, item.Hash);

    internal static async Task Fetch(HttpClient http, string root, Entry item, CancellationToken token, Action<long>? report = null)
    {
        var path = Location(root, item);
        if (Valid(path, item)) { report?.Invoke(item.Length); return; }
        foreach (var directory in new[] { Path.Combine(root, "References"), Path.GetDirectoryName(path)! })
            if (Directory.CreateDirectory(directory).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Invalid reference directory.");
        using var response = await http.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != item.Length)
            throw new InvalidDataException("Unexpected file size for " + item.Name);
        var stage = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            await using var source = await response.Content.ReadAsStreamAsync(token);
            await using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long remaining = item.Length;
                int count;
                while ((count = await source.ReadAsync(buffer, token)) > 0)
                {
                    if ((remaining -= count) < 0) throw new InvalidDataException("Oversized " + item.Name);
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                    report?.Invoke(count);
                }
            }
            if (!Valid(stage, item)) throw new InvalidDataException("Integrity check failed for " + item.Name);
            token.ThrowIfCancellationRequested();
            File.Move(stage, path, true);
        }
        finally { File.Delete(stage); }
    }

    internal static bool Activate(string root, Entry[] group, Action initialize)
    {
        if (group.Length == 0 || !group.All(item => Valid(Location(root, item), item))) return false;
        var candidate = active.SetItems(group.Select(item => KeyValuePair.Create(item.Name, Location(root, item))));
        staging = candidate;
        try
        {
            initialize();
            active = candidate;
            return true;
        }
        finally { staging = null; }
    }
}
