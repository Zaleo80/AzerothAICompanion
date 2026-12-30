using System.IO.Compression;
using System.Security.Cryptography;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Reviewed diagrams read from locally selected add-on releases for display only.</summary>
internal static class ForeverDungeonArtwork
{
    internal const string ReviewedSources = "Leatrix Maps 1.60.44 through 1.60.48 ZIP or atlas, or a ZIP with the reviewed Dungeon Maps Navigation tiles (1.11.0 and 2.9.8).";
    private const string LeatrixLabel = "Leatrix Maps · Dungeon diagram";
    private const string DungeonNavLabel = "Dungeon Maps Navigation · Dungeon diagram";
    private const int DungeonNavTileLength = 175948;
    private static readonly string[] DungeonNavFolders = ["DungeonNav/Media/Art", "DungeonNav/Art"];

    internal sealed record Diagram(Bitmap Image, string Label);
    private sealed record Source(string TilePrefix, string GridHash, bool HasLeatrixAtlas = false);

    private static readonly Source prismaticTalus = new("PrismaticTalus",
        "8F49F8E2C7029E8115669DA772459A8F33CADB94C84B3178CBEF9D722713A1C8", HasLeatrixAtlas: true);
    private static readonly Source vordanaarPrison = new("VordanaarPrison",
        "4CAC8E45C24002A735862FEFD26E91B7D7261235BF7D23B95168CE5191B95D4F");
    private static readonly Source shadowExpanse = new("ShadowExpanse",
        "8AF4054FC405D54C3EAD2DA888B91B9DB65A07CBA25950578050EB61B5B7334F");

    private const string AtlasName = "Leatrix_Maps_Dungeon_Art5.blp";
    private const int AtlasLength = 2797388;
    private const string AtlasHash16044To47 = "FE4F47A40CB86ADB8F1640CD4957B7D3ADC3B3D8F51872CDF9CC8D1DE58DA005";
    private const string AtlasHash16048 = "8B183EE98B6ABB275B0ADEBA578373FBBADD4E75CD5A25A69CFE790BF64B4D6A";
    private const string Client = "Forever/1.60.1/71619";

    internal static bool Supports(CharacterState? state, MapDefinition map) => ReviewedSource(state, map) is not null;

    private static Source? ReviewedSource(CharacterState? state, MapDefinition map)
    {
        if (state is null || GameProduct.Retail(state) || SqliteKnowledgeStore.ClientKey(state) != Client ||
            map.Instance is not { ClientKey: Client } instance)
            return null;

        var source = (instance.GameMapId, instance.Floor, instance.FloorName) switch
        {
            (3001, 2, "Prismatic Talus") => prismaticTalus,
            (3052, 2, "Vor'danaar Prison") => vordanaarPrison,
            (3052, 3, "The Shadow Expanse") => shadowExpanse,
            _ => null
        };
        return source is not null && InstanceMapCatalog.NativeFloorSources(map) is not null ? source : null;
    }

    internal static Diagram? Open(CharacterState? state, MapDefinition map, string path)
    {
        if (ReviewedSource(state, map) is not { } source) return null;
        using var file = File.OpenRead(path);
        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            if (file.Length is < 1 or > 40 * 1024 * 1024) throw UnverifiedArtwork();
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            if (archive.Entries.Count > 1024) throw UnverifiedArtwork();
            var entries = archive.Entries.ToLookup(entry => entry.FullName, StringComparer.Ordinal);
            if (source.HasLeatrixAtlas && entries[$"Leatrix_Maps/{AtlasName}"].ToArray() is { Length: > 0 } leatrix)
            {
                using var atlas = OpenEntry(leatrix, AtlasLength);
                return new(ReadLeatrixDiagram(atlas), LeatrixLabel);
            }
            var folder = DungeonNavFolders.FirstOrDefault(folder => entries.Contains(DungeonNavTile(source, folder, 1)))
                ?? throw UnverifiedArtwork();
            return ReadDungeonNavDiagram(source,
                index => OpenEntry(entries[DungeonNavTile(source, folder, index)].ToArray(), DungeonNavTileLength));
        }
        if (!source.HasLeatrixAtlas || !Path.GetExtension(path).Equals(".blp", StringComparison.OrdinalIgnoreCase) ||
            file.Length != AtlasLength)
            throw UnverifiedArtwork();
        return new(ReadLeatrixDiagram(file), LeatrixLabel);
    }

    internal static Diagram? OpenInstalled(CharacterState? state, MapDefinition map, string? directory)
    {
        if (directory is null || ReviewedSource(state, map) is not { } source || !BundledAssets.IsForever(directory))
            return null;
        var addons = Path.Combine(directory, "Interface", "AddOns");
        if (source.HasLeatrixAtlas && TryOpen(state, map, Path.Combine(addons, "Leatrix_Maps", AtlasName)) is { } leatrix)
            return leatrix;
        foreach (var folder in DungeonNavFolders)
        {
            if (!File.Exists(Path.Combine(addons, DungeonNavTile(source, folder, 1)))) continue;
            try
            {
                return ReadDungeonNavDiagram(source,
                    index => File.OpenRead(Path.Combine(addons, DungeonNavTile(source, folder, index))));
            }
            catch (Exception error) when (IsUnreadable(error)) { }
        }
        return null;
    }

    internal static Diagram? TryOpen(CharacterState? state, MapDefinition map, string path)
    {
        try { return Open(state, map, path); }
        catch (Exception error) when (IsUnreadable(error)) { return null; }
    }

    private static bool IsUnreadable(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException;

    private static string DungeonNavTile(Source source, string folder, int index) => $"{folder}/{source.TilePrefix}{index}.blp";

    private static Stream OpenEntry(ZipArchiveEntry[] entries, int size) =>
        entries.Length == 1 && entries[0].Length == size ? entries[0].Open() : throw UnverifiedArtwork();

    private static Diagram ReadDungeonNavDiagram(Source source, Func<int, Stream> openTile)
    {
        const int size = 512, columns = 3, rows = 2;
        var tiles = new byte[columns * rows * DungeonNavTileLength];
        for (var index = 0; index < columns * rows; index++)
        {
            using var input = openTile(index + 1);
            input.ReadExactly(tiles.AsSpan(index * DungeonNavTileLength, DungeonNavTileLength));
            if (input.ReadByte() != -1) throw UnverifiedArtwork();
        }
        if (Convert.ToHexString(SHA256.HashData(tiles)) != source.GridHash) throw UnverifiedArtwork();

        var image = new Bitmap(columns * size, rows * size);
        try
        {
            using var graphics = Graphics.FromImage(image);
            for (var index = 0; index < columns * rows; index++)
            {
                using var tile = BlpMapTexture.Decode(tiles.AsSpan(index * DungeonNavTileLength, DungeonNavTileLength),
                    new(0, 0, size, size));
                graphics.DrawImageUnscaled(tile, index % columns * size, index / columns * size);
            }
            return new(image, DungeonNavLabel);
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private static Bitmap ReadLeatrixDiagram(Stream input)
    {
        var atlas = new byte[AtlasLength];
        input.ReadExactly(atlas);
        if (input.ReadByte() != -1 ||
            Convert.ToHexString(SHA256.HashData(atlas)) is not (AtlasHash16044To47 or AtlasHash16048))
            throw UnverifiedArtwork();
        // The reviewed atlases use this rectangle and have identical Prismatic Talus pixels.
        return BlpMapTexture.Decode(atlas, new(1024, 0, 1024, 683));
    }

    private static InvalidDataException UnverifiedArtwork() => new(ReviewedSources);
}
