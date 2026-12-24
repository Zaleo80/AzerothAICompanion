using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TrainerMapCategoryTests
{
    private static string Response(string category, int skill, string classToken, string url = "https://example.com/trainer") => new JsonObject
    {
        ["text"] = "The requested trainer is marked.", ["replaceMapPins"] = true,
        ["sources"] = new JsonArray(new JsonObject { ["title"] = "Fixture", ["url"] = "https://example.com/trainer" }),
        ["mapPins"] = new JsonArray(new JsonObject
        {
            ["mapId"] = 1453, ["name"] = "Fixture trainer", ["category"] = category,
            ["x"] = .3, ["y"] = .4, ["sourceUrl"] = url, ["requiredSkillId"] = skill,
            ["classToken"] = classToken, ["faction"] = "Alliance"
        })
    }.ToJsonString();

    private static CharacterState State()
    {
        var update = ContextTests.Update();
        update.Sections["character"].Data!["classToken"] = "MAGE";
        update.Sections["character"].Data!["faction"] = "Alliance";
        update.Sections["professions"] = new("partial", 1000, JsonNode.Parse("""
            {"observedSkillLines":[{"skillId":777,"rank":18,"maximumRank":75}]}
            """)!.AsObject());
        return ContextMerger.Apply(null, update) with { Advice = new(NextSteps: "1. Keep the existing plan.") };
    }

    [Theory]
    [InlineData("Profession Trainer", 777, "Any")]
    [InlineData("Class Trainer", 0, "MAGE")]
    [InlineData("Trainer", 777, "Any")]
    public async Task TrainerCategoriesReachIndependentMapAnnotationsWithoutWeakeningEligibility(string category, int skill, string classToken)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-trainer-category-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory);
            var state = State();
            await store.SaveAsync(state, default);
            var rpc = new ChatGptAdvisorTests.FakeRpc { WebSearch = true, Response = Response(category, skill, classToken) };
            var engine = new ObservationEngine(store, new ChatGptAdvisor(rpc, "fixture", "fixture"), TimeProvider.System);
            var receipt = await engine.AskAsync(state.CharacterId, "Mark the relevant trainer", null, false, default, chat: true);
            var pin = Assert.Single(receipt.MapPins!);
            Assert.Equal("Trainer", pin.Category);
            Assert.Equal(skill, pin.RequiredSkillId);
            Assert.Equal(classToken, pin.ClassToken);
            state = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.Equal(pin.Id, Assert.Single(ChatMapAnnotations.Read(state, DateTimeOffset.UtcNow.ToUnixTimeSeconds())).Location.Id);
            Assert.Contains(ResearchMapPins.Resolve(state), p => p.Id == pin.Id && MapRelevance.Includes(p, state));
            Assert.False(MapRelevance.Includes(pin with { RequiredSkillId = 778 }, state));
            Assert.False(MapRelevance.Includes(pin with { ClassToken = "WARRIOR" }, state));
            Assert.False(MapRelevance.Includes(pin with { Faction = "Horde" }, state));
            Assert.False(MapRelevance.Includes(pin with { MinimumLevel = 99 }, state));
            Assert.False(pin.NextStep);
            Assert.DoesNotContain(ResearchMapPins.ForPlan(state), p => p.Id == pin.Id);
            Assert.Equal("1. Keep the existing plan.", state.Advice.NextSteps);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(false, "https://example.com/trainer", "Profession Trainer", 0)]
    [InlineData(true, "https://example.com/uncited", "Profession Trainer", 0)]
    [InlineData(true, "https://example.com/trainer", "Invented Trainer Category", 0)]
    [InlineData(true, "https://example.com/trainer", "Profession Trainer", 1)]
    public async Task NormalizationPreservesResearchCitationAndCategoryBoundaries(bool researched, string url, string category, int count)
    {
        var fixture = JsonNode.Parse(Response(category, 777, "Any", url))!;
        if (!researched) fixture["sources"] = new JsonArray();
        var rpc = new ChatGptAdvisorTests.FakeRpc { WebSearch = researched, Response = fixture.ToJsonString() };
        var answer = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(State(), ContextTests.Update() with { Purpose = RequestPurpose.Chat }, default);
        Assert.Equal(count, answer.MapPins!.Count);
    }

    [Theory]
    [InlineData(RequestPurpose.Chat)]
    [InlineData(RequestPurpose.Assessment)]
    public async Task ProviderSchemaUsesTheSameExactCategoriesAsTheMapParser(RequestPurpose purpose)
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(State(), ContextTests.Update() with { Purpose = purpose }, default);
        var schema = rpc.Calls.Single(c => c.Method == "turn/start").Parameters["outputSchema"]!;
        var categories = schema["properties"]!["mapPins"]!["items"]!["properties"]!["category"]!["enum"]!.AsArray();
        Assert.Equal(AdviceFormat.MapCategories, categories.Select(c => c!.GetValue<string>()));
    }
}
