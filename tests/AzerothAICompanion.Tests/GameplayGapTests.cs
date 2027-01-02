using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using Microsoft.VisualBasic.FileIO;

namespace AzerothAICompanion.Tests;

public sealed class GameplayGapTests
{
    private const long Now = 1798761600;

    private static CharacterState State(bool retail)
    {
        var state = RetailTests.State(retail);
        if (!retail) state.Sections["client"].Data!["build"] = "71619";
        return state;
    }

    private static StrategicOpportunity Work(string element, string client)
    {
        var domain = GameplayCatalog.Elements.Single(e => e.Id == element).ReviewKey;
        return new("work", domain, "Proposal", [], [], [], [], [], "Practice", null, null, .8, 0, [], [], [],
            new("Model", "proposal", client, Now, 0, new('A', 64))) { ElementId = element, AdviceStep = 1 };
    }

    public static IEnumerable<object[]> Audit()
    {
        using var csv = new TextFieldParser(Path.Combine(TestRepository.Root, "docs", "gameplay-gap-audit.csv"));
        csv.SetDelimiters(",");
        var header = csv.ReadFields()!;
        while (!csv.EndOfData)
        {
            var row = header.Zip(csv.ReadFields()!).ToDictionary(p => p.First, p => p.Second);
            yield return [row["FixtureId"], row["DomainId"], row["ElementId"], row["ActivityId"],
                Enum.Parse<GameplayRoute>(row["ProposedFirstStep"].Replace(" ", ""), true)];
        }
    }

    [Theory]
    [MemberData(nameof(Audit))]
    public void EveryAuditedCaseHasItsOwnRouteAndNoAutomaticCredit(string fixture, string domain, string id,
        string activity, GameplayRoute route)
    {
        var client = fixture[..fixture.LastIndexOf('/')];
        var row = Assert.Single(GameplayCoverage.Register(client, Now), r => r.FixtureId == fixture);
        Assert.Equal(route, row.Route);
        Assert.Equal(domain, row.DomainId);
        Assert.Equal(id, row.ElementId);
        Assert.Contains(row.Activities, a => a.Id == activity);
        Assert.Equal(route switch
        {
            GameplayRoute.Hold => "Unverified", GameplayRoute.Exclude => "Blocked", _ => "Conditional"
        }, row.Verification);
        var state = State(client == GameplayCoverage.Retail);
        Assert.Equal(client, SqliteKnowledgeStore.ClientKey(state));
        var empty = JsonSerializer.SerializeToNode(GameplayEvidence.Outcomes(state, Now), Protocol.Json)!.AsArray();
        var summary = Assert.Single(empty, e => e!["elementId"]!.ToString() == id)!;
        Assert.False(summary["observedCredit"]!.GetValue<bool>());
        Assert.False(summary["manualCredit"]!.GetValue<bool>());
        Assert.Equal("Unknown", summary["eligibility"]!.ToString());
        if (route is GameplayRoute.Hold or GameplayRoute.Exclude or GameplayRoute.PublicResearch)
            Assert.False(Assert.Single(StrategicOpportunities.Rank(state, [Work(id, client)], Now)).Eligible);
        if (route is GameplayRoute.Hold or GameplayRoute.Exclude)
        {
            Assert.Null(row.Lookup);
            Assert.False(GameplayCoverage.FocusTopic(client, id, Now));
            Assert.Equal(route == GameplayRoute.Hold ? "OnHold" : "Unavailable", row.Availability);
        }
    }

    [Theory]
    [InlineData(false, 41, 96, 16, 2)]
    [InlineData(true, 37, 106, 7, 1)]
    public void ReconcileWithOriginalRegister(bool retail, int cases, int conditional, int blocked, int pending)
    {
        var client = retail ? GameplayCoverage.Retail : GameplayCoverage.Forever;
        var rows = GameplayCoverage.Register(client, Now).ToList();
        Assert.Equal(cases, rows.Count(r => r.Route != GameplayRoute.Standard));
        Assert.Equal(conditional, rows.Count(r => r.Verification == "Conditional"));
        Assert.Equal(blocked, rows.Count(r => r.Verification == "Blocked"));
        Assert.Equal(pending, rows.Count(r => r.Verification == "Unverified"));
        var actual = rows.Where(r => r.Route != GameplayRoute.Standard).Select(r => r.FixtureId).Order();
        Assert.Equal(Audit().Select(a => (string)a[0]).Where(f => f.StartsWith(client + "/", StringComparison.Ordinal)).Order(), actual);

        var state = State(retail);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, Now));
        GameplayAssessment.Bind(schema, state, Now, new());
        var choices = schema["$defs"]!["gameplayWork"]!["enum"]!.AsArray()
            .Select(v => v!.GetValue<string>()).ToArray();
        Assert.Distinct(choices);
        foreach (var row in rows)
        {
            var selectable = row.Availability is not ("Unavailable" or "OnHold" or "Planned");
            Assert.Equal(selectable, choices.Contains(row.ElementId));
            foreach (var activity in row.Activities)
                Assert.Equal(selectable, choices.Contains($"{row.ElementId}/{activity.Id}"));
        }
    }

    [Theory]
    [InlineData("RatedArenas", false)]
    [InlineData("RatedBattlegrounds", false)]
    [InlineData("SupplyCrates", true)]
    [InlineData("Campaigns", false)]
    [InlineData("PetBattles", false)]
    public async Task SameIntentCanSurviveWithoutMakingIncompatibleWorkSelectable(string id, bool restrictedRetail)
    {
        var item = GameplayCatalog.Elements.Single(e => e.Id == id);
        var profile = new GoalPreferenceProfile { Interests = [new(item.DomainId, 3, "Goal") { ElementId = id }] };
        foreach (var retail in new[] { restrictedRetail, !restrictedRetail, restrictedRetail })
        {
            var state = State(retail) with { Preferences = new() { GoalPreferences = profile } };
            var client = SqliteKnowledgeStore.ClientKey(state)!;
            var work = Work(id, client);
            var expected = retail != restrictedRetail;
            var schema = AdviceFormat.Schema(false);
            AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, Now));
            var payload = new JsonObject();
            GameplayAssessment.Bind(schema, state, Now, payload);
            Assert.Single(GameplayInterests.Current(state, Now));
            var grouped = GameplayAssessmentTests.Review(schema);
            var decisions = grouped["sessionReview"]![item.DomainId]!["elements"]!;
            if (!expected)
            {
                Assert.Equal(GameplayCoverage.Availability(client, id, Now), decisions[id]!.ToString());
                decisions[id] = "Ready";
                Assert.Throws<ProtocolException>(() => GameplayAssessment.Unpack(grouped, schema));
            }
            var options = new List<AdventureChoice>
            {
                new("Main", "Book") { Domain = work.Domain, ElementId = id, WorkId = work.Id },
                new("Other topic", "Book") { Domain = "Dungeons" }
            };
            var review = new JsonObject { [work.Domain] = new JsonArray(), ["Dungeons"] = new JsonArray() };
            Assert.Equal(expected, (await AdventureChoice.RankAlternativesAsync(state, options, review, capturedAt: Now)).Count == 2);
            state = state with { Advice = new(SessionChoices: options), Strategy = state.Strategy with { Opportunities = [work] } };
            Assert.Equal(expected, SessionMenu.Options(state, Now).Count == 2);
            Assert.Equal(expected, StrategicOpportunities.Aggregate(state, Now).Count == 1);
            Assert.Equal(expected, Assert.Single(StrategicOpportunities.Rank(state, [work], Now)).Eligible);
            Assert.Empty(state.Objectives.Items);
        }
    }

    [Fact]
    public void ReleaseChangeQuarantinesRatedRulesAndPreservesOrdinaryBattlegrounds()
    {
        const string changed = "Forever/1.60.1/71620";
        foreach (var id in new[] { "RatedArenas", "RatedBattlegrounds" })
        {
            var row = Assert.Single(GameplayCoverage.Register(changed, Now), r => r.ElementId == id);
            Assert.Equal("OnHold", row.Availability);
            Assert.Null(row.Reference);
            Assert.True(GameplayCoverage.Restricted(changed, id, Now));
        }
        foreach (var id in new[] { "PvP", "Battlegrounds", "PvPRanks" })
            Assert.False(GameplayCoverage.Restricted(GameplayCoverage.Forever, id, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PersonalActivitiesRequireIntentAndInvitationsExpire(bool retail)
    {
        var state = State(retail);
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        state.Sections["party"] = new("available", Now, new() { ["grouped"] = true, ["memberCount"] = 4 });
        foreach (var row in GameplayCoverage.Register(client, Now).Where(r => r.Route == GameplayRoute.PlayerIntent))
        {
            var work = Work(row.ElementId, client);
            Assert.False(Assert.Single(StrategicOpportunities.Rank(state, [work], Now)).Eligible);
            state.Preferences.GoalPreferences.Interests.Add(new(row.DomainId, 2, "Player statement") { ElementId = row.ElementId });
            Assert.Equal(row.ElementId != "CommunityEvents", Assert.Single(StrategicOpportunities.Rank(state, [work], Now)).Eligible);
            state.Preferences.GoalPreferences.Interests.Clear();
        }
        var invitation = new PlayerObjective("personal", state.CharacterId, new("Personal event", Category: "CommunityEvents")
            { Activity = new() { StartsAt = Now, EndsAt = Now + 300 } }, new("Player", "", "Event", Now - 10),
            ObjectiveStatus.Active, Now - 10, Now - 10);
        state.Objectives.Items.Add(invitation);
        var proposal = Work("CommunityEvents", client) with { ObjectiveIds = [invitation.Id], DurationSeconds = 120 };
        Assert.True(Assert.Single(StrategicOpportunities.Rank(state, [proposal], Now)).Eligible);
        Assert.False(Assert.Single(StrategicOpportunities.Rank(state, [proposal], Now + 181)).Eligible);
        Assert.False(Assert.Single(StrategicOpportunities.Rank(state, [proposal], Now + 300)).Eligible);
    }
}
