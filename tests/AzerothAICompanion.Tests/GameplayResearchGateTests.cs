using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using static AzerothAICompanion.Core.GameplayCoverage;

namespace AzerothAICompanion.Tests;

public sealed class GameplayResearchGateTests
{
    private const long Now = 100;
    private const long End = Now + 120;
    private static readonly Citation Consulted = new("Synthetic publication", "https://example.org/verified");

    private static CharacterState State(string client)
    {
        var state = RetailTests.State(client == Retail);
        state.Sections["client"].Data!["build"] = client.Split('/')[2];
        state.Sections["activities"] = new("available", Now, new()
        {
            ["gameplay"] = new JsonObject { ["clientKey"] = client, ["observedAt"] = Now, ["regionId"] = 3 }
        });
        Assert.Equal(client, SqliteKnowledgeStore.ClientKey(state));
        return state;
    }

    private static StrategicOpportunity Proposal(string client, string element, bool timed = false)
    {
        var key = GameplayCatalog.Elements.Single(e => e.Id == element).ReviewKey;
        var check = new GameplayCheck("target-7", "initial", "Level 15", "character", Now, "level", "15");
        return new("work", key, "Synthetic opportunity", [], [], [], [], [], "Expected outcome", 30, null,
            .9, 1, [], [], [], new("Research", "proposal", client, Now, 0, "", [Consulted]))
        {
            AdviceStep = 1, ElementId = element,
            GameplayCheck = timed ? check with { RegionId = 3, StartsAt = Now, EndsAt = End } : check
        };
    }

    private static StrategicResponse Response(StrategicOpportunity work) => new([work], [], [], [], [], []);

    private static StrategicOpportunity Bind(CharacterState state, StrategicOpportunity proposed, bool eligible)
    {
        var response = StrategicValidation.BindSources(state, Response(proposed), [Consulted], true, "assessment", Now,
            out var ranking);
        var bound = Assert.Single(response.Opportunities);
        var decision = Assert.Single(ranking);
        Assert.Equal(eligible, decision.Eligible);
        Assert.Equal(decision, Assert.Single(StrategicOpportunities.Rank(state, [bound], Now)));
        return bound;
    }

    [Theory]
    [InlineData(Forever, "Secrets", false)]
    [InlineData(Forever, "RareCreatures", false)]
    [InlineData(Forever, "Treasures", false)]
    [InlineData(Forever, "Lore", false)]
    [InlineData(Forever, "Elites", false)]
    [InlineData(Forever, "SeasonalProgress", true)]
    [InlineData(Forever, "Transmog", false)]
    [InlineData(Forever, "Holidays", true)]
    [InlineData(Forever, "DarkmoonFaire", true)]
    [InlineData(Forever, "WorldEvents", true)]
    [InlineData(Forever, "Competitions", true)]
    [InlineData(Retail, "Secrets", false)]
    [InlineData(Retail, "RareCreatures", false)]
    [InlineData(Retail, "Treasures", false)]
    [InlineData(Retail, "Elites", false)]
    [InlineData(Retail, "Transmog", false)]
    [InlineData(Retail, "DarkmoonFaire", true)]
    [InlineData(Retail, "WorldEvents", true)]
    [InlineData(Retail, "Competitions", true)]
    public void ResearchAndPrivatePrerequisiteAreIndependentlyRequired(string client, string element, bool timed)
    {
        var state = State(client);
        Assert.Equal(GameplayRoute.PublicResearch, Route(client, element));
        var work = Proposal(client, element, timed);
        var bound = Bind(state, work, true);
        Assert.True(bound.Source.SearchObserved);
        Assert.Equal(client, bound.Source.ClientKey);
        Assert.Equal(timed ? End : Now + 7 * 86400, bound.Source.ExpiresAt);
        Assert.Equal(Consulted, Assert.Single(bound.Source.Citations!));
        Bind(state, work with { GameplayCheck = null }, false);
        Bind(state, work with { Source = work.Source with { Origin = "Model" } }, false);
        if (timed) Bind(state, Proposal(client, element), false);
    }

    [Theory]
    [InlineData(Forever)]
    [InlineData(Retail)]
    public void SearchMustBeObservedAndCitationsConsultedForTheRightEdition(string client)
    {
        var state = State(client);
        var work = Proposal(client, "Treasures");
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, Response(work), [Consulted],
            false, "assessment", Now));
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, Response(work), [],
            true, "assessment", Now));
        var wrong = new Citation("Other edition", client == Retail
            ? "https://www.wowhead.com/forever/item=7" : "https://www.wowhead.com/item=7");
        var mismatched = work with { Source = work.Source with { Citations = [wrong] } };
        StrategicValidation.BindSources(state, Response(mismatched), [wrong], true, "assessment", Now, out var ranking);
        Assert.False(Assert.Single(ranking).Eligible);
    }

    [Theory]
    [InlineData(Forever)]
    [InlineData(Retail)]
    public void OccurrenceNeedsAnObservedRegionAndEnoughTimeToFinish(string client)
    {
        var state = State(client);
        var work = Proposal(client, "WorldEvents", true);
        var check = work.GameplayCheck!;
        Bind(state, work with { GameplayCheck = check with { StartsAt = Now + 1 } }, false);
        Bind(state, work with { GameplayCheck = check with { StartsAt = Now - 10, EndsAt = Now } }, false);
        Bind(state, work with { GameplayCheck = check with { RegionId = 1 } }, false);
        Bind(state, work with { DurationSeconds = End - Now }, true);
        Bind(state, work with { DurationSeconds = End - Now + 1 }, false);
        var incomplete = work with { GameplayCheck = check with { EndsAt = null } };
        Assert.Throws<ProtocolException>(() => Bind(state, incomplete, false));
        state.Sections.Remove("activities");
        Bind(state, work, false);
    }

    [Theory]
    [InlineData(Forever)]
    [InlineData(Retail)]
    public void PrerequisiteNeedsTheSameSectionFieldValueAndObservation(string client)
    {
        var state = State(client);
        var work = Proposal(client, "Secrets");
        var anchor = work.GameplayCheck! with { Section = "quests", Field = "active/0/id", Value = "7",
            Requirement = "Active quest 7" };
        var bound = Bind(state, work with { GameplayCheck = anchor }, true);
        Bind(state, work with { GameplayCheck = anchor with { ObservedAt = Now - 1 } }, false);
        Bind(state, work with { GameplayCheck = anchor with { Field = "active/1/id" } }, false);
        Bind(state, work with { GameplayCheck = anchor with { Value = "8" } }, false);
        Bind(state, work with { GameplayCheck = anchor with { Field = "active/0/title", Value = "Example" } }, false);
        Bind(state, work with { GameplayCheck = anchor with { Section = "activities",
            Field = "gameplay/regionId", Value = "3" } }, false);
        state.Sections["quests"].Data!["active"]![0]!["id"] = 8;
        Assert.False(Assert.Single(StrategicOpportunities.Rank(state, [bound], Now)).Eligible);
        state.Sections.Remove("quests");
        Bind(state, work with { GameplayCheck = anchor }, false);
    }

    [Theory]
    [InlineData(Forever)]
    [InlineData(Retail)]
    public void ExpiringEventIsRecheckedForTravelAndSessionMenu(string client)
    {
        var state = State(client);
        var work = Bind(state, Proposal(client, "DarkmoonFaire", true), true) with { AdviceStep = 2 };
        var travel = work with { Id = "travel", Domain = "Travel", ElementId = "Travel", GameplayCheck = null,
            AdviceStep = 1, DurationSeconds = 91 };
        var ranked = StrategicOpportunities.Rank(state, [travel, work], Now);
        Assert.All(ranked, decision => Assert.True(decision.Eligible));
        Assert.NotNull(StrategicOrchestrator.SelectionConflict(state, [travel, work], ranked, Now));
        Assert.Null(StrategicOrchestrator.SelectionConflict(state, [travel with { DurationSeconds = 90 }, work], ranked, Now));
        var menu = new List<AdventureChoice>
        {
            new("Visit fair", "Book") { Domain = "Events", ElementId = work.ElementId, WorkId = work.Id },
            new("Visit town", "Book") { Domain = "Travel" }
        };
        var saved = state with { Advice = new(SessionChoices: menu), Strategy = new() { Opportunities = [work] } };
        Assert.Equal(2, SessionMenu.Options(saved, Now).Count);
        Assert.Empty(SessionMenu.Options(saved, End - 29));
        Assert.Empty(SessionMenu.Options(saved, End));
        Assert.Empty(SessionMenu.Options(saved with { Strategy = new() }, Now));
    }

    [Theory]
    [InlineData(Forever)]
    [InlineData(Retail)]
    public void RetainedChecksCannotRenewAnOccurrenceOrSurviveChangedEvidence(string client)
    {
        var state = State(client);
        var bound = Bind(state, Proposal(client, "Competitions", true), true);
        var stored = state with { Strategy = state.Strategy with { Opportunities = [bound] } };
        StrategicOpportunity Restore(CharacterState current, StrategicOpportunity candidate, long at) =>
            Assert.Single(StrategicValidation.BindSources(current, Response(candidate), [], false, "assessment",
                at, out _, retainedResearch: [bound]).Opportunities);
        Assert.Equal(bound.Source, Restore(state, bound, Now + 1).Source);
        var cached = StrategicValidation.BindSources(stored, Response(bound), [], false, "later", Now + 1);
        Assert.Equal(bound.Source, Assert.Single(cached.Opportunities).Source);
        Assert.Single(StrategicOpportunities.Aggregate(stored, End - 30));
        Assert.Empty(StrategicOpportunities.Aggregate(stored, End - 29));
        Assert.False(Assert.Single(StrategicOpportunities.Rank(stored, [bound], End)).Eligible);
        Assert.Throws<ProtocolException>(() => Restore(stored, bound, End));
        var extended = bound with { GameplayCheck = bound.GameplayCheck! with { EndsAt = End + 600 } };
        Assert.Throws<ProtocolException>(() => Restore(stored, extended, Now + 1));
        var other = State(client == Forever ? Retail : Forever);
        Assert.Throws<ProtocolException>(() => Restore(other, bound, Now + 1));
        var changed = State(client);
        changed.Sections["client"].Data!["build"] = "79999";
        Assert.Throws<ProtocolException>(() => Restore(changed, bound, Now + 1));
        stored.Sections["activities"].Data!["gameplay"]!["regionId"] = 1;
        Assert.Empty(StrategicOpportunities.Aggregate(stored, Now + 1));
        Assert.False(Assert.Single(StrategicOpportunities.Rank(stored, [bound], Now + 1)).Eligible);
    }
}
