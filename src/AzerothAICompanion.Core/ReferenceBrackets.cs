using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public static class ReferenceBrackets
{
    public static string Format(string markdown, ItemCatalog items, QuestCatalog quests, DestinationCatalog? destinations = null)
    {
        var text = AdviceFormat.DisplayText(markdown);
        return MarkdownCode.TransformProse(text, prose => FormatProse(prose, items, quests, destinations));
    }

    private static string FormatProse(string text, ItemCatalog items, QuestCatalog quests, DestinationCatalog? destinations)
    {
        text = quests.ResolveProse(text);
        var spans = items.Mentions(text).Select(m => (m.Start, m.Length))
            .Concat(quests.Mentions(text).Select(m => (m.Start, m.Length)))
            .Concat((destinations ?? DestinationCatalog.Empty).Mentions(text).Select(m => (m.Start, m.Length)))
            .Where(m => m.Length > 0)
            .OrderByDescending(m => m.Length).ThenBy(m => m.Start).ToArray();
        var occupied = new bool[text.Length]; var accepted = new List<(int Start, int Length)>();
        foreach (var span in spans)
        {
            if (Enumerable.Range(span.Start, span.Length).Any(i => occupied[i])) continue;
            Array.Fill(occupied, true, span.Start, span.Length);
            if (text[span.Start] == '[' && text[span.Start + span.Length - 1] == ']') continue;
            if (span.Start > 0 && span.Start + span.Length < text.Length && text[span.Start - 1] == '[' && text[span.Start + span.Length] == ']') continue;
            accepted.Add(span);
        }
        foreach (var span in accepted.OrderByDescending(m => m.Start))
            text = text.Insert(span.Start + span.Length, "]").Insert(span.Start, "[");
        // Clean retained replies locally as well as asking providers to avoid repeated name suffixes.
        // Literal code and parenthetical explanations with additional meaning stay intact.
        return Regex.Replace(text,
            @"(?<reference>\[(?<name>[^\[\]\r\n]+)\])[ \t]*\\?\([ \t]*(?<repeat>[^()\\\r\n]+?)[ \t]*\\?\)",
            match =>
            {
                if (!match.Groups["reference"].Success) return match.Value;
                var name = Regex.Replace(match.Groups["name"].Value.Trim('*', '_', ' '), @"\s+", " ");
                var repeated = Regex.Replace(match.Groups["repeat"].Value.Trim('[', ']', '*', '_', ' '), @"\s+", " ");
                return name.Equals(repeated, StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(" " + repeated, StringComparison.OrdinalIgnoreCase)
                    ? match.Groups["reference"].Value : match.Value;
            });
    }
}
