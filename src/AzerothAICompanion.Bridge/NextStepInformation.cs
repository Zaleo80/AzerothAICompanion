using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Local information shortcuts; a search link is never research evidence.</summary>
internal static class NextStepInformation
{
    internal const string Icon = "\uE8A7"; // Segoe MDL2 Assets: OpenInNewWindow.
    internal const string AiIcon = "AI✦";

    internal static ExternalTextLink Resolve(int start, string text, ItemCatalog items, QuestCatalog quests,
        DestinationCatalog destinations, IReadOnlyList<Citation> sources, bool retail = false)
    {
        var title = Regex.Replace(AdviceFormat.DisplayText(text), @"[*_`\[\]]", "").Trim();
        foreach (Match match in Regex.Matches(text, @"\[[^\]\r\n]+\]\((https?://[^\s)]+)\)"))
            if (sources.Any(source => source.Url == match.Groups[1].Value)
                && Uri.TryCreate(match.Groups[1].Value, UriKind.Absolute, out var url)
                && !GameProduct.ConflictingSource(url, retail) && url.Scheme is "https" or "http" && url.UserInfo.Length == 0)
                return new(start, Icon.Length, "More information: " + title, url);

        var reference = quests.Mentions(title).Select(mention => (mention.Start, mention.Quest.Url))
            .Concat(destinations.Mentions(title).Select(mention => (mention.Start, mention.Destination.Url)))
            .Concat(items.Mentions(title).Select(mention => (mention.Start, mention.Item.Url)))
            .OrderBy(mention => mention.Start).FirstOrDefault();
        return reference.Url is not null
            ? new(start, Icon.Length, "More information: " + title, reference.Url)
            : new(start, Icon.Length, "Search for: " + title,
                new Uri("https://www.bing.com/search?q=" + Uri.EscapeDataString((retail ? "WoW Retail " + GameProduct.RetailVersion + " " : "WoW Forever ") + title)), Search: true);
    }
}
