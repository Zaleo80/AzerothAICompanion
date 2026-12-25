using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record DisplayQuest(int QuestId, string Name, Uri Url, List<ItemDetailLine> Details,
    string Provenance, long ObservedAt);
public sealed record QuestMention(int Start, int Length, DisplayQuest Quest);

/// <summary>Quest titles and links from observed IDs and citation-backed research; no lookups on hover.</summary>
public sealed class QuestCatalog
{
    public static QuestCatalog Empty { get; } = new([]);
    public IReadOnlyList<DisplayQuest> Quests { get; }
    public string Fingerprint { get; }
    private readonly bool retail;
    private QuestCatalog(List<DisplayQuest> quests, bool retail = false)
    {
        this.retail = retail;
        Quests = quests;
        Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(quests, Protocol.Json)));
    }
    public static Uri WowheadUrl(int id, bool retail = false) => id > 0 ? new(GameProduct.Wowhead(retail) + "quest=" + id)
        : throw new ArgumentOutOfRangeException(nameof(id));
    public static QuestCatalog From(CharacterState? state, long? now = null)
    {
        if (state is null) return Empty;
        var time = now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var cited = state.Receipts.Values.Where(r => r.Receipt.WebResearchPerformed)
            .SelectMany(r => r.Receipt.Sources).Select(s => s.Url).ToHashSet(StringComparer.Ordinal);
        var cached = state.Research.Concat(ChatMapAnnotations.Read(state, time)).Where(r => r.ClientKey == SqliteKnowledgeStore.ClientKey(state)
            && r.ResearchedAt <= time && r.ExpiresAt > time).Select(r => r.Location).ToList();
        Uri Source(int id)
        {
            var pin = state.AdviceMapPins.Where(p => p.QuestId == id && cited.Contains(p.SourceUrl ?? ""))
                .Concat(cached.Where(p => p.QuestId == id))
                .FirstOrDefault(p => Uri.TryCreate(p.SourceUrl, UriKind.Absolute, out var uri)
                    && uri.Scheme == "https" && !GameProduct.ConflictingSource(uri, GameProduct.Retail(state)) && uri.AbsolutePath.Contains("quest", StringComparison.OrdinalIgnoreCase)
                    && (uri.Host is not ("wowhead.com" or "www.wowhead.com")
                        || Regex.IsMatch(uri.AbsolutePath, (GameProduct.Retail(state) ? "^/" : "^/forever/")
                            + "quest=" + id + "(?:/|$)", RegexOptions.IgnoreCase)));
            return pin is null ? WowheadUrl(id, GameProduct.Retail(state)) : new(pin.SourceUrl!);
        }
        var quests = new List<DisplayQuest>();
        var section = state.Sections.GetValueOrDefault("quests");
        if (section is { Status: "available" or "partial" or "stale", Data: { } data } && data["active"] is JsonArray rows)
            foreach (var row in rows.OfType<JsonObject>().Take(256))
            {
                if (row["id"] is not JsonValue number || !number.TryGetValue<int>(out var id) || id <= 0
                    || row["title"] is not JsonValue title || !title.TryGetValue<string>(out var name) || name.Length is 0 or > 250) continue;
                var details = new List<ItemDetailLine>();
                if (row["level"] is JsonValue level && level.TryGetValue<int>(out var rank) && rank > 0)
                    details.Add(new("Quest level " + rank));
                var ready = QuestActions.Ready(row);
                if (QuestActions.Failed(row)) details.Add(new("Failed attempt", "#FF7755"));
                else details.Add(new(ready ? "Ready to turn in" : "In the observed quest log", ready ? "#FFD66B" : null));
                if (row["requiresGroup"]?.ToString() == "true") details.Add(new("Group / elite objective"));
                if (row["objectives"] is JsonArray objectives)
                    foreach (var objective in objectives.OfType<JsonObject>().Take(12))
                        if (objective["text"] is JsonValue text && text.TryGetValue<string>(out var line) && line.Length is > 0 and <= 800)
                            details.Add(new(AdviceFormat.DisplayText(line)));
                var url = Source(id);
                var shownName = AdviceFormat.DisplayText(name);
                if (shownName.Length == 0) continue;
                quests.Add(new(id, shownName, url, details,
                    "Observed quest log" + (section.Status == "stale" ? " · last observed" : "") + " · " + url.Host, section.ObservedAt));
            }
        foreach (var step in state.Plan.Steps.Where(s => s.QuestId > 0 && !string.IsNullOrWhiteSpace(s.Title)
            && s.Title.Length <= 250 && !quests.Any(q => q.QuestId == s.QuestId)))
            quests.Add(new(step.QuestId, step.Title, Source(step.QuestId), [new("Retained quest objective")], "Retained plan", state.Plan.UpdatedAt));
        return new(quests, GameProduct.Retail(state));
    }
    public QuestCatalog WithNamedLinks(string markdown)
    {
        var quests = Quests.ToList();
        foreach (Match match in Regex.Matches(markdown, @"\[(?<name>[^\]\r\n]{1,250})\]\((?<url>https://(?:www\.)?wowhead\.com/(?<edition>forever/)?quest(?:=|%3[Dd])(?<id>\d+)[^\s)]*)\)", RegexOptions.IgnoreCase))
        {
            var name = AdviceFormat.DisplayText(match.Groups["name"].Value).Trim('*', '_', ' ');
            if (match.Groups["edition"].Success != retail && name.Length > 0 && int.TryParse(match.Groups["id"].Value, out var id) && id > 0 && !quests.Any(q => q.QuestId == id))
                quests.Add(new(id, name, WowheadUrl(id, retail), [], retail ? "Named Retail quest link" : "Named Forever quest link", 0));
        }
        return quests.Count == Quests.Count ? this : new(quests, retail);
    }
    // A number after a singular reference may instead be an item count or level.
    private static readonly Regex NumericQuest = new(
        @"(?<![\w/])(?:quests(?:[ \t]+IDs?)?|quest[ \t]*IDs)\b[ \t:=#]+(?<id>\d+)\b(?:[ \t]*(?:,[ \t]*(?:and\b|or\b)?|and\b|or\b|&)[ \t]*#?(?<id>\d+)\b)*"
        + @"|(?<![\w/])quest(?:[ \t]*ID)?\b[ \t:=#]+(?<id>\d+)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal string ResolveProse(string text) => NumericQuest.Replace(text, match =>
    {
        var result = new System.Text.StringBuilder();
        var previousEnd = -1;
        foreach (Capture number in match.Groups["id"].Captures)
        {
            if (previousEnd >= 0) result.Append(text[previousEnd..number.Index].TrimEnd('#'));
            var quest = int.TryParse(number.Value, out var id) ? Quests.FirstOrDefault(q => q.QuestId == id) : null;
            result.Append(quest is null || NumericQuest.IsMatch(quest.Name) || int.TryParse(quest.Name, out _)
                ? "an unidentified quest" : quest.Name);
            previousEnd = number.Index + number.Length;
        }
        return result.ToString();
    });

    public List<QuestMention> Mentions(string text, bool bracketedOnly = false)
    {
        var found = new List<QuestMention>(); var occupied = new bool[text.Length];
        foreach (var group in Quests.GroupBy(q => q.Name.Replace('’', '\''), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Key.Length))
        {
            if (group.Select(q => q.QuestId).Distinct().Count() != 1) continue;
            var quest = group.First();
            var pattern = @"(?<![\p{L}\p{N}])" + Regex.Escape(group.Key).Replace("'", "['’]") + @"(?![\p{L}\p{N}])";
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var start = match.Index; var length = match.Length;
                var bracketed = start > 0 && start + length < text.Length && text[start - 1] == '[' && text[start + length] == ']';
                if (bracketedOnly && !bracketed) continue;
                if (bracketed) { start--; length += 2; }
                if (Enumerable.Range(start, length).Any(i => occupied[i])) continue;
                Array.Fill(occupied, true, start, length); found.Add(new(start, length, quest));
            }
        }
        return found.OrderBy(m => m.Start).ToList();
    }
}
