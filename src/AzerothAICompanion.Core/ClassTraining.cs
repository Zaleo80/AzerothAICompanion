using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record TrainingIdentity(int SpellId, string Name, int Rank);
public sealed record TrainingOption(int SpellId, string Name, int Rank, string SourceUrl);

internal static class ClassTraining
{
    internal static bool Valid(JsonNode? value) => value is JsonArray { Count: <= 8 } rows &&
        rows.All(row => row is JsonObject { Count: 4 } item &&
            item["spellId"] is JsonValue id && id.TryGetValue<int>(out var number) && number > 0 &&
            item["rank"] is JsonValue rank && rank.TryGetValue<int>(out var level) && level is >= 0 and <= 100 &&
            item["name"] is JsonValue name && name.TryGetValue<string>(out var text) &&
            !string.IsNullOrWhiteSpace(text) && text.Length <= 120 && !text.Any(char.IsControl) &&
            item["sourceUrl"] is JsonValue url && url.TryGetValue<string>(out var source) && source.Length is > 0 and <= 2048);

    private static bool Same(string? left, string right) =>
        string.Equals(left?.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    // An ambiguous learned rank cannot safely justify a suggestion for the same spell.
    private static bool Covered(JsonArray known, TrainingOption option)
    {
        foreach (var row in known.OfType<JsonObject>())
        {
            if (int.TryParse(row["spellId"]?.ToString(), out var id) && id == option.SpellId) return true;
            if (!Same(row["name"]?.ToString(), option.Name)) continue;
            var match = Regex.Match(row["rank"]?.ToString() ?? "", @"^\D*(\d+)\s*$");
            if (!int.TryParse(match.Groups[1].Value, out var rank) || rank >= option.Rank) return true;
        }
        return false;
    }

    private static JsonArray? Book(CharacterState state) =>
        state.Sections.GetValueOrDefault("spells") is { Status: "partial", Data: { } data }
            ? data["known"] as JsonArray : null;

    private static bool SameClient(CharacterState state) =>
        SqliteKnowledgeStore.ClientKey(state) is { } client &&
        client == SqliteKnowledgeStore.ClientKey(state with { Sections = state.AssessedSections });

    internal static AdviceSections Screen(AdviceSections panels, CharacterState captured, Recommendation answer)
    {
        if (panels.PreparationReview is not { ConditionalTraining.Count: > 0 } review) return panels;
        var accepted = new List<TrainingOption>();
        if (answer.WebResearchPerformed && Book(captured) is { } known)
        {
            foreach (var option in review.ConditionalTraining.OrderByDescending(row => row.Rank))
            {
                if (!answer.Sources.Any(source => source.Url == option.SourceUrl) ||
                    Covered(known, option) ||
                    captured.ShownTraining.Any(old => old.SpellId == option.SpellId ||
                        Same(old.Name, option.Name) && old.Rank >= option.Rank) ||
                    accepted.Any(old => old.SpellId == option.SpellId || Same(old.Name, option.Name))) continue;
                accepted.Add(option with { Name = option.Name.Trim() });
            }
        }
        return panels with { PreparationReview = review with { ConditionalTraining = accepted } };
    }

    // Only published plans consume a reminder. Learning during research or deferral takes precedence.
    internal static CharacterState Publish(CharacterState state)
    {
        if (state.Advice.PreparationReview is not { ConditionalTraining.Count: > 0 } review) return state;
        var options = SameClient(state) && Book(state) is { } known
            ? review.ConditionalTraining.Where(option => !Covered(known, option)).ToList() : [];
        return state with
        {
            Advice = state.Advice with { PreparationReview = review with { ConditionalTraining = options } },
            ShownTraining = [.. state.ShownTraining, .. options.Select(row => new TrainingIdentity(row.SpellId, row.Name, row.Rank))]
        };
    }

    internal static AdviceSections Present(AdviceSections advice, CharacterState state)
    {
        if (advice.PreparationReview is not { ConditionalTraining.Count: > 0 } review || !SameClient(state) || Book(state) is not { } known)
            return advice;
        var names = review.ConditionalTraining.Where(row => !Covered(known, row))
            .Select(row => row.Rank > 0 ? $"{row.Name} (Rank {row.Rank})" : row.Name).ToList();
        if (names.Count == 0) return advice;
        var note = $"Next time you’re near your class trainer, check for {string.Join(", ", names)} if you haven’t learned {(names.Count == 1 ? "it" : "them")} yet.";
        return advice with { Quests = string.IsNullOrWhiteSpace(advice.Quests) ? note : $"{advice.Quests}\n\n{note}" };
    }
}
