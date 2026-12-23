using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Optional local copy. Only the reviewed archive is accepted. No Lua evaluation or extraction.
internal static class RetailMaterials
{
    internal const string Source = "https://www.curseforge.com/wow/addons/matfinder/files/10215943";
    internal const string Digest = "24B814068C4FF6ADC7F7B2A681DEC708C8B6FC8F96162468BEB8E3F258D4370B";
    internal sealed record Entry(int ItemId, string Item, int MapId, string Zone, string Kind,
        string Location, int? ObjectId, string? Requirement, double? ReportedPercent);
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(100);
    private static readonly Regex Item = new("""^\[(\d+)\]=\{n="([^"]{1,160})",""", RegexOptions.CultureInvariant, Limit);
    private static readonly Regex Node = new(
        """\{"([^"]{1,160})",(\d+),\{([\d,]+)\},(?:[\d.]+|nil),(?:[\d.]+|nil),"((Mining|Herbalism) [1-9]\d* \([^";]{1,120}skill line\))(?:;[^"]*)?"\}""",
        RegexOptions.CultureInvariant, Limit);
    private static readonly Regex Fish = new("""\{"([^"]{1,160})",(\d+),(\d+(?:\.\d+)?)\}""", RegexOptions.CultureInvariant, Limit);
    private static readonly Regex Pool = new("""\{"([^"]{1,160})",(\d+),(\d+),[\d.]+,[\d.]+,(?:nil|[\d.]+),"[^"]*"\}""",
        RegexOptions.CultureInvariant, Limit);

    private static string FileName(string root) => Path.Combine(root, "RetailReferences", "MatFinder-1.1.zip");
    private static byte[] Verified(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != 856827 || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
            || info.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Expected the original MatFinder archive (file 10215943).");
        using var input = info.OpenRead();
        var bytes = new byte[856827];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != Digest)
            throw new InvalidDataException("Unrecognized MatFinder archive.");
        return bytes;
    }

    internal static void Import(string root, string source)
    {
        var bytes = Verified(source);
        var path = FileName(root);
        if (Directory.CreateDirectory(Path.GetDirectoryName(path)!).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Linked reference folder.");
        if (File.Exists(path)) { Verified(path); return; }
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    internal static List<Entry> Load(string root, RetailAtlas atlas)
    {
        if (string.IsNullOrWhiteSpace(root)) return [];
        try { return Parse(Verified(FileName(root)), atlas); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or RegexMatchTimeoutException or FormatException or OverflowException) { return []; }
    }

    private static List<Entry> Parse(byte[] bytes, RetailAtlas atlas)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var maps = atlas.World.ToDictionary(m => m.Id);
        var result = new HashSet<Entry>();
        foreach (var fishing in new[] { false, true })
        {
            var file = zip.GetEntry("MatFinder/Data/" + (fishing ? "Fishing/FishingData.lua" : "Materials/MaterialData.lua"));
            if (file is null || file.Length is <= 0 or > 2000000) throw new InvalidDataException();
            using var reader = new StreamReader(file.Open(), Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                var item = Item.Match(line);
                if (!item.Success) continue;
                int id = int.Parse(item.Groups[1].Value, CultureInfo.InvariantCulture);
                var name = item.Groups[2].Value;
                if (fishing)
                {
                    foreach (Match spot in Fish.Matches(line))
                    {
                        var g = spot.Groups;
                        if (maps.TryGetValue(int.Parse(g[2].Value), out var map)
                            && double.Parse(g[3].Value, CultureInfo.InvariantCulture) is >= 0 and <= 100 and var percent)
                            result.Add(new(id, name, map.Id, map.Name, "Fishing", g[1].Value, null, null, percent));
                    }
                    foreach (Match pool in Pool.Matches(line))
                    {
                        var g = pool.Groups;
                        if (maps.TryGetValue(int.Parse(g[3].Value), out var map))
                            result.Add(new(id, name, map.Id, map.Name, "Fishing", g[1].Value, int.Parse(g[2].Value), null, null));
                    }
                    continue;
                }
                // Coordinates are shared across multiple zones in the input. Preserve only zone membership.
                foreach (Match node in Node.Matches(line))
                {
                    var g = node.Groups;
                    foreach (var zone in g[3].Value.Split(','))
                        if (maps.TryGetValue(int.Parse(zone), out var map))
                            result.Add(new(id, name, map.Id, map.Name, g[5].Value, g[1].Value, int.Parse(g[2].Value), g[4].Value, null));
                }
            }
        }
        return result.ToList();
    }

    internal static IEnumerable<GameDataRecord> Records(string root, CharacterState state, RetailAtlas atlas)
    {
        if (!GameProduct.Retail(state)) yield break;
        var source = new GameDataProvenance("MatFinder Retail 12.1.7, Dec 2026, Wowhead zone associations. Exact build and sample sizes unknown. Check expansion skill and availability.",
            SourceRevision: Source + "#" + Digest) { Edition = "Retail" };
        var mining = MapRelevance.HasProfession(state, 186);
        var herbalism = MapRelevance.HasProfession(state, 182);
        foreach (var e in Load(root, atlas))
        {
            if (e.Kind == "Mining" && !mining || e.Kind == "Herbalism" && !herbalism) continue;
            yield return new(e.Kind == "Fishing" ? "fishing" : "pois",
                $"matfinder:{e.ItemId}:{e.MapId}:{e.ObjectId}:{e.Location}", e.Item + " · " + e.Location, e, source, e.MapId, Category:e.Kind);
        }
    }
}
