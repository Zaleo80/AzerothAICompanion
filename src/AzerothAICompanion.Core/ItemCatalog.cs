using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record ItemDetailLine(string Text, string? Color = null);
public sealed record DisplayItem(int ItemId, string Name, int? Quality, List<ItemDetailLine> Details,
    string Provenance, long ObservedAt, string Status, string? InstanceLink = null, long? ReferenceAt = null)
{
    public bool Retail { get; init; }
    public Uri Url => ItemReferences.Url(ItemId, Retail);
}
public sealed record ItemMention(int Start, int Length, DisplayItem Item);

/// <summary>Local item presentation only. No network, game access, inference or changes to saved advice.</summary>
public sealed class ItemCatalog
{
    private static readonly Regex GameLink = new(@"\|Hitem:(?<id>\d+)[^|]*\|h\[?(?<name>.*?)\]?\|h", RegexOptions.Compiled);
    private static readonly Regex NumericItem = new(@"\b(?:(?<count>\d+)\s+of\s+)?(?<kind>reagent|item)(?:\s*(?:ID|#))?\s*[:=#]?\s*(?<id>\d{1,9})\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    public static ItemCatalog Empty { get; } = new([]);
    public IReadOnlyList<DisplayItem> Items { get; }
    public string Fingerprint { get; }
    private readonly bool retail;
    private ItemCatalog(List<DisplayItem> items, bool retail = false)
    {
        this.retail = retail;
        if (retail) items = items.Select(item => item with { Retail = true,
            Provenance = item.Provenance.Replace("Wowhead Forever", "Wowhead Retail").Replace("Named Forever", "Named Retail") }).ToList();
        Items = items;
        Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(items, Protocol.Json)));
    }
    public static ItemCatalog From(CharacterState? state, long? now = null)
    {
        if (state is null) return Empty;
        var time = now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var candidates = new List<(DisplayItem Item, int Priority)>();
        var key = SqliteKnowledgeStore.ClientKey(state);
        foreach (var entry in state.ItemReferences
            .Where(r => key != null && r.ClientKey == key && ItemReferences.TryId(r.SourceUrl, out var itemId, GameProduct.Retail(state))
                && itemId == r.ItemId && r.ResearchedAt <= time && r.ExpiresAt > time && r.ItemId > 0
                && !string.IsNullOrWhiteSpace(r.Name) && r.Name.Length <= 250))
            candidates.Add((new(entry.ItemId, entry.Name, entry.Quality, entry.Details ?? [],
                "Wowhead Forever reference", entry.ResearchedAt, "reference", ReferenceAt: entry.ResearchedAt), 0));
        foreach (var sectionName in new[] { "recipes", "equipmentSets", "bank", "inventory", "equipment" })
        {
            if (state.Sections.GetValueOrDefault(sectionName) is not { Status: "available" or "partial" or "stale", Data: { } data } section) continue;
            var visited = 0;
            void Visit(JsonNode? node, int depth)
            {
                if (depth > 24 || ++visited > 20000) return;
                if (node is JsonObject row)
                {
                    var id = Number(row["itemId"] ?? row["itemID"]);
                    var output = false;
                    if (id is null) { id = Number(row["outputItemId"]); output = id is not null; }
                    var link = Text(output ? row["outputItemLink"] : row["link"]);
                    var name = Text(output ? row["outputItemName"] : row["name"]);
                    var match = GameLink.Match(link ?? "");
                    if (match.Success && int.TryParse(match.Groups["id"].Value, out var linkedId) && (id is null || id == linkedId))
                    { id ??= linkedId; name ??= match.Groups["name"].Value.Trim('[', ']'); }
                    if (id is > 0 && !string.IsNullOrWhiteSpace(name) && name.Length <= 250 && AdviceFormat.DisplayText(name).Length > 0)
                    {
                        var details = new List<ItemDetailLine>();
                        if (row["tooltip"] is JsonArray tooltip)
                            foreach (var line in tooltip.OfType<JsonObject>().Take(80))
                            {
                                var left = AdviceFormat.DisplayText(Text(line["left"]));
                                var right = AdviceFormat.DisplayText(Text(line["right"]));
                                var text = left + (right.Length > 0 ? "    " + right : "");
                                if (text.Trim().Length > 0 && !left.Equals(name, StringComparison.OrdinalIgnoreCase))
                                    details.Add(new(text.Trim(), Tint(line["leftColor"])));
                            }
                        if (details.Count == 0)
                        {
                            if (Text(row["subType"]) is { Length: > 0 } type) details.Add(new(type));
                            if (Number(row["itemLevel"]) is > 0 and var level) details.Add(new("Item level " + level));
                            if (Number(row["requiredLevel"]) is > 0 and var required) details.Add(new("Requires level " + required));
                        }
                        var quality = Number(row["quality"]);
                        if (quality is null && Regex.Match(link ?? "", @"\|cnIQ(\d):") is { Success: true } color)
                            quality = int.Parse(color.Groups[1].Value, CultureInfo.InvariantCulture);
                        var priority = (sectionName == "equipment" ? 40 : sectionName == "inventory" ? 30 : sectionName == "bank" ? 20 : 10)
                            + (row["tooltip"] is JsonArray { Count: > 0 } ? 5 : 0);
                        candidates.Add((new(id.Value, AdviceFormat.DisplayText(name), quality, details, sectionName switch {
                            "equipment" => "Equipped item observation", "inventory" => "Carried item observation",
                            "bank" => "Bank item observation", "equipmentSets" => "Equipment Manager assignment; current possession not established",
                            _ => "Recipe item reference" }, section.ObservedAt, section.Status, link), priority));
                    }
                    foreach (var child in row) Visit(child.Value, depth + 1);
                }
                else if (node is JsonArray array) foreach (var child in array) Visit(child, depth + 1);
            }
            Visit(data, 0);
        }
        var items = candidates.OrderByDescending(c => c.Priority).ThenByDescending(c => c.Item.Details.Count)
            .DistinctBy(c => (c.Item.ItemId, c.Item.Name.ToUpperInvariant())).Select(c =>
            {
                var item = c.Item;
                var reference = candidates.FirstOrDefault(r => r.Priority == 0 && r.Item.ItemId == item.ItemId).Item;
                return c.Priority > 0 && c.Priority % 10 != 5 && reference?.Details.Count > 0
                    && reference.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase)
                    ? item with { Details = reference.Details, Provenance = item.Provenance + "; Wowhead Forever base-item details", ReferenceAt = reference.ObservedAt } : item;
            }).Take(2048).ToList();
        return new(items, GameProduct.Retail(state));
    }
    public static IEnumerable<int> NumericIds(string text) => NumericItem.Matches(text).Select(m =>
        int.TryParse(m.Groups["id"].Value, out var id) ? id : 0).Where(id => id > 0);
    public ItemCatalog WithNamedLinks(string markdown)
    {
        var items = Items.ToList();
        foreach (var (id, name) in ItemReferences.NamedLinks(markdown, retail))
            if (!items.Any(i => i.ItemId == id && i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                items.Add(new(id, name, null, [], "Named Forever item link; instance details unavailable", 0, "reference-link"));
        return items.Count == Items.Count ? this : new(items, retail);
    }
    public DisplayItem? ById(int id)
    {
        var matches = Items.Where(i => i.ItemId == id).ToArray();
        // A bare ID may use a sourced base name, but must not select an arbitrary random-suffix instance.
        return matches.Length == 1 ? matches[0] : matches.FirstOrDefault(i => i.Status == "reference");
    }
    public string ResolveNames(string text)
    {
        return MarkdownCode.TransformProse(text, part => NumericItem.Replace(part, m =>
            {
                var name = int.TryParse(m.Groups["id"].Value, out var id) && ById(id) is { } item ? item.Name
                    : m.Groups["kind"].Value.Equals("reagent", StringComparison.OrdinalIgnoreCase) ? "unidentified crafting material" : "unidentified item";
                return (m.Groups["count"].Success ? m.Groups["count"].Value + " " : "") + name;
            }));
    }
    public List<ItemMention> Mentions(string text)
    {
        var mentions = new List<ItemMention>();
        var occupied = new bool[text.Length];
        foreach (var group in Items.GroupBy(i => i.Name.Replace('’', '\''), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Key.Length))
        {
            if (group.Select(i => i.ItemId).Distinct().Count() != 1) continue;
            var item = group.First();
            var plural = Regex.IsMatch(group.Key, "(?:s|x|z|ch|sh)$", RegexOptions.IgnoreCase) ? "(?:es)?" : "(?:s)?";
            var pattern = @"(?<![\p{L}\p{N}])" + Regex.Escape(group.Key).Replace("'", "['’]") + plural + @"(?![\p{L}\p{N}])";
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                if (Enumerable.Range(match.Index, match.Length).Any(i => occupied[i])) continue;
                var start = match.Index; var length = match.Length;
                if (start > 0 && start + length < text.Length && text[start - 1] == '[' && text[start + length] == ']')
                { start--; length += 2; }
                mentions.Add(new(start, length, item));
                Array.Fill(occupied, true, match.Index, match.Length);
            }
        }
        return mentions.OrderBy(m => m.Start).ToList();
    }
    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static int? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
    private static string? Tint(JsonNode? node)
    {
        if (node is not JsonObject color) return null;
        int Part(string name) => color[name] is JsonValue value && value.TryGetValue<double>(out var n) && double.IsFinite(n)
            ? (int)Math.Round(Math.Clamp(n, 0, 1) * 255) : 255;
        return $"#{Part("r"):X2}{Part("g"):X2}{Part("b"):X2}";
    }
}
