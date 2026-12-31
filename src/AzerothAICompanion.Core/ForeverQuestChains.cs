using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

// Optional player-supplied reference. No addon installation, network access, Lua execution
// or extraction. This release has no verified source build, so it can only seed searches.
internal static class ForeverQuestChains
{
    internal const string FileName = "ForeverQuestChains-1.1.0.zip";
    internal const string Digest = "C8D765D2177A5ED5594AE81A09FB3FD772FB68DB438900FC7418580390EE2B84";
    const string Source = "https://www.curseforge.com/wow/addons/forever-quest-chains/files/10585054";
    static readonly Regex Field = new(@"([A-Za-z]+)=(\d+|\{[0-9,]+\})", RegexOptions.CultureInvariant);

    internal static IReadOnlyList<GameDataRecord> Read(string directory, CharacterState state, long now) =>
        GameProduct.Retail(state) ? [] : QuestLeadSources.Read(directory, state, now);

    internal static IReadOnlyList<GameDataRecord> FromArchive(ZipArchive zip, JsonObject character,
        string faction, int level, HashSet<int> active)
    {
        int.TryParse(character["classId"]?.ToString(), out var classId);
        int.TryParse(character["raceId"]?.ToString(), out var raceId);
        var entry = zip.GetEntry($"ForeverQuestChains_Data_{faction}/Data.lua");
        if (entry is null || entry.Length > 800_000) return [];
        return Select(QuestChainUpdates.Text(entry,800000), faction, classId, raceId, level, active);
    }
    internal static bool Compatible(string key) => key.Split('/') is ["Forever","1.60.1",var build]
        && int.TryParse(build, out var number) && number > 0;

    // The pinned generated format has one row per line. Only numeric identifiers and
    // literal lists in the quests and zones tables are read. No localized text is imported.
    internal static IReadOnlyList<GameDataRecord> Select(string data, string faction, int classId, int raceId, int level, HashSet<int> active)
    {
        if (!data.Contains("  schema = 1,") || !data.Contains($"  faction = \"{faction}\",")) return [];
        IEnumerable<(int Id, string Row)> Table(string name)
        {
            var start = data.IndexOf("  " + name + " = {\n", StringComparison.Ordinal);
            if (start < 0) yield break;
            using var reader = new StringReader(data[start..]);
            reader.ReadLine();
            while (reader.ReadLine() is { } line && line.StartsWith("    [", StringComparison.Ordinal))
            {
                var end = line.IndexOf(']');
                if (end > 5 && int.TryParse(line.AsSpan(5, end - 5), out var id)) yield return (id, line);
            }
        }
        static Dictionary<string,int[]> Fields(string row) => Field.Matches(row)
            .GroupBy(m => m.Groups[1].Value).ToDictionary(g => g.Key, g => g.First().Groups[2].Value.Trim('{','}')
                .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray());
        var chains = new Dictionary<int,List<int>>();
        var singles = new Dictionary<int,List<int>>();
        foreach (var (zone, row) in Table("zones"))
        {
            if (!row.Contains("dungeon=true")) continue;
            var fields = Fields(row);
            foreach (var name in new[] { "chains", "passing", "singles" })
                foreach (var id in fields.GetValueOrDefault(name) ?? [])
                {
                    var index = name == "singles" ? singles : chains;
                    if (!index.TryGetValue(id, out var list)) index[id] = list = [];
                    list.Add(zone);
                }
        }
        var proof = new GameDataProvenance("Unverified Forever 1.60.1 research leads only. QuestieDB 1.1.16 and Questie 12.22.0 blacklist. Source build unknown.",
            SourceRevision: "ForeverQuestChains 1.1.0", Sources: [new(Source, Digest, 0)]) { Edition = "Forever" };
        var results = new List<(int Rank, int Distance, GameDataRecord Row)>();
        foreach (var (id, row) in Table("quests"))
        {
            var current = active.Contains(id);
            if (!current && !row.Contains("classes=") && !row.Contains("chain=") && !singles.ContainsKey(id)) continue;
            var fields = Fields(row);
            int[] Values(string key) => fields.GetValueOrDefault(key) ?? [];
            var classes = Values("classes");
            var races = Values("races");
            if (classes.Length > 0 && !classes.Contains(classId) || races.Length > 0 && !races.Contains(raceId)) continue;
            var chain = Values("chain").FirstOrDefault();
            var zones = (chains.GetValueOrDefault(chain) ?? []).Concat(singles.GetValueOrDefault(id) ?? []).Distinct().ToArray();
            var minimum = Values("minLevel").FirstOrDefault();
            if (!current && (classes.Length == 0 && zones.Length == 0 || minimum > level + 10
                || Values("maxLevel") is [var maximum] && maximum < level)) continue;
            var category = current ? "Active" : classes.Length > 0 ? "Class" : "Dungeon";
            var lead = new GameDataRecord("questLeads", "quest:" + id, "quest:" + id,
                new { faction, minimum, classes, races, possibleDungeonMaps = zones, chain,
                    preAll = Values("preAll"), preAllStrict = Values("preAllStrict"), preAny = Values("preAny"),
                    parent = Values("parent"), optionalFor = Values("breadcrumbFor"), exclusive = Values("exclusive"),
                    next = Values("nextQuest") }, proof, Category: category);
            results.Add((current ? 0 : classes.Length > 0 ? 1 : 2, Math.Abs(minimum - level), lead));
        }
        return results.OrderBy(x => x.Rank).ThenBy(x => x.Distance).ThenBy(x => x.Row.Id, StringComparer.Ordinal)
            .GroupBy(x => x.Rank).SelectMany(g => g.Take(32)).Select(x => x.Row).ToArray();
    }
}
