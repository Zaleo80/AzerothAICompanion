using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

internal static class ResearchFixture
{
    // Exercise the immutable bundled reference during its original validity window.
    // Advancing the wall clock must never require renewing public-source evidence.
    internal static long NavigationAt { get; } = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(
        TestRepository.Root,"vendor/travel/navigation-reference.json")))!["researchedAt"]!.GetValue<long>()+1;
    internal sealed class Clock(long seconds) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    // Explicit fake observed research for tests of downstream routing/presentation.
    // Tests of source admission must construct their own evidence instead.
    internal static CharacterState Ground(CharacterState state, long now = 1000)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is null)
            state = state with { Sections = new(state.Sections) { ["client"] = ContextTests.Update().Sections["client"] } };
        var pins = state.AdviceMapPins.Select(pin => pin with { SourceUrl = pin.SourceUrl ?? "https://example.com/fixture-source" }).ToList();
        var answer = new Recommendation("Fixture research", pins.Select(pin => new Citation("Fixture source", pin.SourceUrl!)).ToList(),
            "fake", WebResearchPerformed: true, MapPins: pins);
        return state with { AdviceMapPins = pins,
            Research = ResearchMapPins.Latest(state.Research.Where(entry=>pins.All(pin=>pin.Id!=entry.Location.Id))
                .Concat(ResearchMapPins.FromAnswer(state, answer, now))) };
    }
}
