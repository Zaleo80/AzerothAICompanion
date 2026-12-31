using System.IO.Compression;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

// Everything Quests publishes Midnight diagrams separately from its Classic and
// Forever databases. Only diagram IDs and explicit links are research leads.
internal static class RetailQuestChains
{
    internal const string FileName = "EverythingQuests-v2.39.0.zip";
    internal const long Size = 10435282;
    internal const string Digest = "8B4A5FC3CF1CF66BCDF46BD7DC9BD08B8B62D11D187800E9A3625E901D2F40CA";
    const string Source = "https://github.com/wheelbarrel00/EverythingQuests/releases/download/v2.39.0/" + FileName;
    internal static bool Compatible(string key) => key.Split('/') is ["Retail", "12.1.7", var build]
        && int.TryParse(build, out var number) && number > 0;

    static readonly Regex Header = new(@"^ns\.CHAINGUIDE_OVERLAYS\[(\d+)\] = \{$");
    static readonly Regex Node = new(@"^\[(\d+)\] = \{ x = [-.\d]+, y = [-.\d]+(?:, (breadcrumb|optional) = true)?\s*\},$");
    static readonly Regex Link = new(@"^\[(\d+)\] = \{([\d, ]*)\},$");
    sealed record Diagram(int Id, Dictionary<int,string> Nodes, List<(int From, int To)> Edges);
    sealed record Membership(int LineId, string Hint, int[] Incoming, int[] Outgoing);

    internal static IReadOnlyList<GameDataRecord> FromArchive(ZipArchive zip, HashSet<int> active)
    {
        var tables = new List<string>();
        foreach (var suffix in new[] { "", "_Campaign", "_Eversong", "_Zulaman", "_Harandar", "_Voidstorm", "_Revelations" })
        {
            var entry = zip.GetEntry("EverythingQuests/Data/QuestChains/_Overlays" + suffix + ".lua");
            if (entry == null || entry.Length > 32_768) return [];
            tables.Add(QuestChainUpdates.Text(entry,32768));
        }
        return Select(tables, active, validate:true);
    }

    internal static IReadOnlyList<GameDataRecord> Select(IEnumerable<string> tables, HashSet<int> active, bool validate=false)
    {
        var diagrams = new List<Diagram>();
        foreach (var table in tables)
        {
            var before = diagrams.Count;
            Diagram? current = null;
            var section = "";
            using var lines = new StringReader(table);
            while (lines.ReadLine() is { } raw)
            {
                var line = raw.Trim();
                if (Header.Match(line) is { Success: true } header)
                {
                    current = new(int.Parse(header.Groups[1].Value), [], []);
                    diagrams.Add(current);
                    section = "";
                }
                else if (current != null)
                {
                    if (line == "}") current = null;
                    else if (line == "},") section = "";
                    else if (line is "layout = {" or "connections = {") section = line;
                    else if (section == "layout = {" && Node.Match(line) is { Success: true } node)
                        current.Nodes[int.Parse(node.Groups[1].Value)] = node.Groups[2].Value;
                    else if (section == "connections = {" && Link.Match(line) is { Success: true } link)
                    {
                        var to = int.Parse(link.Groups[1].Value);
                        foreach (var part in link.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            if (int.TryParse(part, out var from) && from != to) current.Edges.Add((from, to));
                    }
                }
            }
            if (validate && (current != null || diagrams.Count == before))
                throw new InvalidDataException("Missing or incomplete quest diagram.");
        }

        if (validate && (diagrams.DistinctBy(d => d.Id).Count() != diagrams.Count || diagrams.Sum(d => d.Edges.Count) < 400))
            throw new InvalidDataException("Conflicting or incomplete quest links.");
        var index = new Dictionary<int, List<Membership>>();
        foreach (var diagram in diagrams)
        {
            var edges = diagram.Edges.Where(e => diagram.Nodes.ContainsKey(e.From) && diagram.Nodes.ContainsKey(e.To)).Distinct().ToArray();
            if (validate && (diagram.Id <= 0 || diagram.Nodes.Count == 0 || diagram.Nodes.Keys.Any(id => id <= 0) || edges.Length != diagram.Edges.Count))
                throw new InvalidDataException("Invalid quest diagram membership.");
            foreach (var (id, hint) in diagram.Nodes)
            {
                if (!index.TryGetValue(id, out var memberships)) index[id] = memberships = [];
                memberships.Add(new(diagram.Id, hint, edges.Where(e => e.To == id).Select(e => e.From).ToArray(),
                    edges.Where(e => e.From == id).Select(e => e.To).ToArray()));
            }
        }
        var proof = new GameDataProvenance("Retail Midnight diagram links only. Source build unknown. Verify every dependency on the observed build.",
            SourceRevision: "Everything Quests v2.39.0", Sources: [new(Source, Digest, 0)]) { Edition = "Retail" };
        return index.OrderBy(pair => pair.Key).Select(pair =>
        {
            var key = "quest:" + pair.Key;
            var adjacent = pair.Value.Any(m => m.Incoming.Any(active.Contains) || m.Outgoing.Any(active.Contains));
            return new GameDataRecord("questLeads", key, key, new { diagrams = pair.Value }, proof,
                Category: active.Contains(pair.Key) ? "Active" : adjacent ? "Related" : "Chain");
        }).ToArray();
    }
}
