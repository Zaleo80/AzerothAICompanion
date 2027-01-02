using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameplayAssessmentTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorkUsesOneEditionBoundCatalogSelection(bool retail)
    {
        var state = RetailTests.State(retail);
        var schema = Schema(state, 1000);
        var choices = schema["$defs"]!["gameplayWork"]!["enum"]!.AsArray()
            .Select(v => v!.GetValue<string>()).ToArray();
        Assert.Equal(retail, choices.Contains("Housing/DecorateHouse"));
        Assert.DoesNotContain("Specializations/ChooseTalent", choices);
        Assert.Contains("Talents/ChooseTalent", choices);
        var fields = schema["$defs"]!["selected"]!["properties"]!.AsObject();
        Assert.False(fields.ContainsKey("domain"));
        Assert.Equal("#/$defs/gameplayWork", fields["gameplay"]!["$ref"]!.ToString());
        var answer = Review(schema);
        answer["itinerary"] = JsonNode.Parse("""
            [{"selectedOpportunity":{"gameplay":"Talents/ChooseTalent","contributions":[{"goalId":"practice","value":70}]},
              "supportingOpportunities":[{"gameplay":"Quests/TurnInQuest"}]}]
            """);
        answer["strategy"] = JsonNode.Parse("""{"opportunities":[{"gameplay":"Specializations"}]}""");
        answer["sessionChoices"] = JsonNode.Parse("""[{"gameplay":"Talents/ChooseTalent"}]""");
        var forged = answer.DeepClone().AsObject();
        forged["itinerary"]![0]!["selectedOpportunity"]!["domain"] = "Talents";
        Assert.Throws<ProtocolException>(() => GameplayAssessment.Unpack(forged, schema));
        foreach (var invalid in new[] { "Specializations/ChooseTalent", "unknown", retail ? "SupplyCrates" : "Housing" })
        {
            var bad = answer.DeepClone().AsObject();
            bad["itinerary"]![0]!["selectedOpportunity"]!["gameplay"] = invalid;
            var error = Assert.Throws<ProtocolException>(() => GameplayAssessment.Unpack(bad, schema));
            Assert.Contains("itinerary[0].selectedOpportunity.gameplay", error.Message);
        }
        GameplayAssessment.Unpack(answer, schema);
        var action = answer["itinerary"]![0]!;
        var selected = action["selectedOpportunity"]!;
        Assert.Equal("Talents", selected["domain"]!.ToString());
        Assert.Equal("Talents", selected["elementId"]!.ToString());
        Assert.Equal("ChooseTalent", selected["activityId"]!.ToString());
        Assert.Equal("practice", selected["contributions"]![0]!["goalId"]!.ToString());
        Assert.Equal("TurnInQuest", action["supportingOpportunities"]![0]!["activityId"]!.ToString());
        Assert.Equal("CharacterDevelopment", answer["strategy"]!["opportunities"]![0]!["domain"]!.ToString());
        Assert.Equal("Talents", answer["sessionChoices"]![0]!["elementId"]!.ToString());
    }

    private static JsonObject Schema(CharacterState state, long now)
    {
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, now));
        GameplayAssessment.Bind(schema, state, now, new() { ["strategicContext"] = CompactAdviceContext.Strategy(state, now) });
        return schema;
    }

    internal static JsonObject Review(JsonObject schema)
    {
        var result = new JsonObject { ["version"] = 2 };
        foreach (var (group, definition) in schema["properties"]!["sessionReview"]!["properties"]!.AsObject())
        {
            if (group == "version") continue;
            var rows = new JsonObject();
            foreach (var (key, spec) in definition!["properties"]!.AsObject())
            {
                if (key == "elements")
                {
                    var elements = new JsonObject();
                    foreach (var (id, element) in spec!["properties"]!.AsObject())
                        elements[id] = element!["enum"]?[0]?.ToString() ?? "Tradeoff";
                    rows[key] = elements;
                }
                else if (spec!["anyOf"] is null) rows[key] = "Excluded";
                else
                {
                    rows[key] = new JsonObject
                    {
                        ["candidate"] = "Review current options", ["basis"] = "The session is short.",
                        ["decision"] = "Tradeoff", ["benefits"] = new JsonArray(), ["decisionSource"] = 0
                    };
                    if (key == "Gear") rows[key]!["playerAdvice"] = "";
                }
            }
            result[group] = rows;
        }
        return new() { ["sessionReview"] = result };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GroupedReviewRequiresAllCapturedElementsAndIndependentSupport(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Interests = [new("G06", 3, "Fishing") { ElementId = "Fishing" },
                new("G12", 2, "Housing") { ElementId = "Housing" }],
            HardConstraints = ["Avoid Raids."]
        } } };
        var schema = Schema(state, 1000);
        var answer = Review(schema);
        var review = answer["sessionReview"]!.AsObject();
        Assert.Equal(16, review.Count);
        Assert.Equal("Tradeoff", review["G04"]!["Dungeons"]!["decision"]!.ToString());
        Assert.Equal("Excluded", review["G04"]!["Raids"]!.ToString());
        Assert.Equal("Tradeoff", review["G06"]!["elements"]!["Fishing"]!.ToString());
        Assert.Equal(retail ? "Tradeoff" : "Unavailable", review["G12"]!["elements"]!["Housing"]!.ToString());
        foreach (var path in new[] { "version", "G04.Dungeons", "G01", "support.Inventory", "G06.elements.Fishing", "G13.Events" })
        {
            var broken = answer.DeepClone().AsObject();
            var parts = path.Split('.');
            var parent = parts.SkipLast(1).Aggregate(broken["sessionReview"]!.AsObject(), (p, key) => p[key]!.AsObject());
            Assert.True(parent.Remove(parts.Last()));
            Assert.Throws<ProtocolException>(() => GameplayAssessment.Unpack(broken, schema));
        }
        var extra = answer.DeepClone().AsObject();
        extra["sessionReview"]!["G04"]!["Raids"] = review["G04"]!["Dungeons"]!.DeepClone();
        Assert.Throws<ProtocolException>(() => GameplayAssessment.Unpack(extra, schema));
        GameplayAssessment.Unpack(answer, schema);
        Assert.Equal(GameplayCatalog.ReviewKeys.Order(), answer["sessionReview"]!.AsObject().Select(p => p.Key).Order());
        Assert.Equal("Excluded", answer["sessionReview"]!["Raids"]!.ToString());
    }

    [Fact]
    public async Task MenuBindsDistinctWorkToItsOwnBenefitsAndPreservesItAcrossRestart()
    {
        var state = RetailTests.State() with { Preferences = new() { GoalPreferences = new()
            { Goals = [new("role", "Practise healing", 10000)] } } };
        var review = JsonNode.Parse("""{"Dungeons":[{"goalId":"role","value":750}]}""")!.AsObject();
        var rows = JsonNode.Parse("""
            [{"label":"First run","icon":"Book","workId":"run:1","domain":"Dungeons","goalIds":["role"],"benefits":[400]},
             {"label":"Second run","icon":"Book","workId":"run:2","domain":"Dungeons","goalIds":["role"],"benefits":[120]},
             {"label":"Second run again","icon":"Book","workId":"run:2","domain":"Dungeons","goalIds":["role"],"benefits":[900]}]
            """)!;
        var choices = AdventureChoice.Read(rows)!;
        Assert.Equal(2, choices.Count);
        var ranked = await AdventureChoice.RankAlternativesAsync(state, choices, review);
        state = state with { Advice = new(SessionChoices: ranked) };
        var saved = JsonSerializer.Serialize(state, Protocol.Json);
        var menu = SessionMenu.Options(JsonSerializer.Deserialize<CharacterState>(saved, Protocol.Json)!);
        Assert.Equal(["run:1", "run:2"], menu.Select(c => c.WorkId));
        Assert.Equal([400, 120], menu.Select(c => Assert.Single(c.GoalBenefits!).Value));
        var excluded = state with { Preferences = new() { GoalPreferences = state.Preferences.GoalPreferences with
            { HardConstraints = ["Avoid PvE"] } } };
        Assert.Empty(SessionMenu.Options(excluded));
        rows[0]!["benefits"] = new JsonArray(400, 100);
        Assert.Empty(AdventureChoice.Read(rows)!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedObjectiveSurvivesInactiveFirstGoalWithoutCopyingEvidence(bool retail)
    {
        var state = RetailTests.State(retail);
        const string work = "objective:shared";
        state = PlayerObjectives.Apply(state, new("Create", work, new("Shared work")), 200);
        state = PlayerObjectives.Apply(state, new("Accept", work), 201);
        var objective = state.Objectives.Items.Single(o => o.Id == work);
        state = state with { Preferences = new() { GoalPreferences = new() { Goals =
            [new("retired", "Old goal", 0, Rejected: true, ObjectiveId: work),
             new("one", "First goal", 5000, ObjectiveId: work),
             new("two", "Second goal", 5000, ObjectiveId: work)] } } };
        state = PlayerObjectives.Reconcile(state, 202);
        Assert.True(GameplayProgression.Applicable(state, objective));
        var goals = JsonSerializer.SerializeToNode(GoalPreferences.Context(state, 202), Protocol.Json)!["goals"]!.AsArray();
        Assert.All(goals.Skip(1), goal => Assert.Equal(work, goal!["objectiveId"]!.ToString()));
        Assert.Equal(["one", "two"], GameplayProgression.Planning(state).Goals.Select(g => g.Id));
        Assert.Single(state.Objectives.Items);
        Assert.Empty(objective.Evidence);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CatalogIdentityDoesNotAuthorizeIncompatibleContent(bool retail)
    {
        var state = RetailTests.State(retail);
        var work = new StrategicOpportunity("creative", "Lifestyle", "Creative activity", [], [], [], [], [],
            "Personal milestone", null, null, .8, 0, [], [], [], new("Model", "proposal",
            SqliteKnowledgeStore.ClientKey(state)!, 100, 0, new('A', 64))) { ElementId = retail ? "Camping" : "Housing" };
        StrategicValidation.Opportunity(work);
        Assert.False(Assert.Single(StrategicOpportunities.Rank(state, [work], 123)).Eligible);
        Assert.Throws<ProtocolException>(() => StrategicValidation.Opportunity(work with { ActivityId = "CompleteRaid" }));
        Assert.Throws<ProtocolException>(() => StrategicValidation.Opportunity(work with { Domain = "Raids" }));
    }
}
