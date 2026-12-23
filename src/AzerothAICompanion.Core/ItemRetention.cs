using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Project explicit retention instructions without rewriting the saved provider response.</summary>
public static class ItemRetention
{
    // Match direct, bracketed item instructions only. Future acquisition and conditional
    // planning do not, on their own, assert current ownership.
    private static readonly Regex Directive = new(
        @"^[ \t>*•-]*(?:keep|save|hold on to|hold onto)\**[ \t]+(?:(?:the|your|carried|remaining|one|two|three|\d+)[ \t]+)*\**\[([^\]\r\n]{1,128})\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static AdviceSections Current(AdviceSections advice, CharacterState state)
    {
        HashSet<string>? owned = null;
        string Filter(string text)
        {
            if (!text.Contains('[')) return text;
            var lines = text.Split('\n');
            var changed = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var match = Directive.Match(lines[i]);
                if (!match.Success || lines[i].AsSpan(match.Length).StartsWith("(", StringComparison.Ordinal)
                    || lines[i].Contains(" if ", StringComparison.OrdinalIgnoreCase)
                    || lines[i].Contains(" when ", StringComparison.OrdinalIgnoreCase)) continue;
                owned ??= ObservedNames(state);
                if (owned.Contains(match.Groups[1].Value.Trim())) continue;
                lines[i] = "";
                changed = true;
            }
            return changed ? string.Join('\n', lines).Trim() : text;
        }
        return advice with { Professions = Filter(advice.Professions), Inventory = Filter(advice.Inventory),
            Gear = Filter(advice.Gear) };
    }

    private static HashSet<string> ObservedNames(CharacterState state)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, field) in new[] { ("inventory", "contents"), ("equipment", "slots") })
        {
            if (state.Sections.GetValueOrDefault(section) is not { Status: "available" or "partial", Data: { } data }
                || data[field] is not JsonArray rows) continue;
            foreach (var row in rows.OfType<JsonObject>())
            {
                if (!int.TryParse(row["itemId"]?.ToString(), out var id) || id <= 0
                    || row["stackCount"] is { } count && (!long.TryParse(count.ToString(), out var n) || n <= 0)) continue;
                if (row["name"] is JsonValue value && value.TryGetValue<string>(out var name)) names.Add(name.Trim());
            }
        }
        return names;
    }
}
