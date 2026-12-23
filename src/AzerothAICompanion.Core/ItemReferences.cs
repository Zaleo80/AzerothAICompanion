using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record ItemReference(string ClientKey, int ItemId, string Name, string SourceUrl,
    long ResearchedAt, long ExpiresAt, List<ItemDetailLine>? Details = null, int? Quality = null,
    string Evidence = "Observed web research and matching citation", string? EvidenceUrl = null);

public static class ItemReferences
{
    private static readonly Regex ItemPath = new(@"^/(?<edition>forever/)?item=(\d+)(?:/|$)", RegexOptions.Compiled);
    private static readonly Regex MarkdownItem = new(@"\[(?<name>[^\]\r\n]{1,250})\]\((?<url>https://(?:www\.)?wowhead\.com/(?:forever/)?item(?:=|%3[Dd])\d+[^\s)]*)\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    public static Uri Url(int itemId, bool retail = false) => itemId > 0
        ? new(GameProduct.Wowhead(retail) + "item=" + itemId)
        : throw new ArgumentOutOfRangeException(nameof(itemId));
    public static bool TryId(string? url, out int itemId, bool retail = false)
    {
        itemId = 0;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.Host is not ("www.wowhead.com" or "wowhead.com") || GameProduct.ConflictingSource(uri, retail)) return false;
        var match = ItemPath.Match(Uri.UnescapeDataString(uri.AbsolutePath));
        return match.Success && match.Groups["edition"].Success != retail && int.TryParse(match.Groups[1].Value, out itemId) && itemId > 0;
    }
    public static IEnumerable<(int Id, string Name)> NamedLinks(string text, bool retail = false)
    {
        foreach (Match match in MarkdownItem.Matches(text).Take(128))
        {
            var name = AdviceFormat.DisplayText(match.Groups["name"].Value).Trim('*', '_', ' ');
            if (name.Length > 0 && !int.TryParse(name, out _) && TryId(match.Groups["url"].Value, out var id, retail)) yield return (id, name);
        }
    }
    // Only consulted same-edition item pages with observed research and matching citation provenance enter the cache.
    public static IEnumerable<ItemReference> FromResearch(CharacterState state, Recommendation answer, long now)
    {
        var key = SqliteKnowledgeStore.ClientKey(state);
        if (key is null || !answer.WebResearchPerformed) yield break;
        var sources = answer.Sources.Select(s => s.Url).ToHashSet(StringComparer.Ordinal);
        var content = string.Join("\n", answer.Text, answer.Advice?.NextSteps, answer.Advice?.Quests,
            answer.Advice?.Professions, answer.Advice?.Gear, answer.Advice?.Inventory, answer.Advice?.Navigation);
        foreach (Match match in MarkdownItem.Matches(content).Take(128))
        {
            var url = match.Groups["url"].Value;
            var name = AdviceFormat.DisplayText(match.Groups["name"].Value).Trim('*', '_', ' ');
            if (sources.Contains(url) && name.Length > 0 && !int.TryParse(name, out _) && TryId(url, out var id, GameProduct.Retail(state)))
                yield return new(key, id, name, url, now, now + 7 * 86400);
        }
    }
}
