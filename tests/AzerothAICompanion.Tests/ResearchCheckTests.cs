using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ResearchCheckTests
{
    [Fact]
    public void SearchPreflightDistinguishesObservedFromEditionCompatible()
    {
        var check = new ResearchCheck();
        var input = JsonNode.Parse("""{"urls":["https://www.wowhead.com/forever-ptr/quest=1","https://www.wowhead.com/forever/quest=1"]}""")!.AsObject();
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://www.wowhead.com/forever-ptr/quest=1"},{"url":"https://www.wowhead.com/forever/quest=1"}]}""")!);
        string Verify(string key) => System.Text.Json.JsonSerializer.Serialize(check.CheckUrls(input, key));
        Assert.Contains("\"observed\":[true,true]", Verify("Forever/1/1"));
        Assert.Contains("\"usableEdition\":[false,true]", Verify("Forever/1/1"));
        Assert.Contains("\"usableEdition\":[false,false]", Verify("Retail/1/1"));
        Assert.Equal("https://www.wowhead.com/forever/quest=1",
            Assert.Single(JsonNode.Parse(Verify("Forever/1/1"))!["eligibleUrls"]!.AsArray())!.ToString());
        Assert.Empty(JsonNode.Parse(Verify("Retail/1/1"))!["eligibleUrls"]!.AsArray());
    }

    [Fact]
    public void CleanupRequiresLiveCitationForEachSuggestedQuestAndPlayerFacingAdvice()
    {
        var check = new ResearchCheck();
        var answer = JsonNode.Parse("""
            {"sessionReview":{},"questAdvice":"Standalone quest with no remaining benefit.",
             "abandonQuestIds":[81],"independentReview":{"cleanupSources":[{"questId":81,"sourceNumber":1}]},
             "sources":[{"url":"https://example.com/standalone"}]}
            """)!.AsObject();
        Assert.Throws<ProtocolException>(() => check.CheckActivities(answer, false));
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/standalone"}]}""")!);
        check.CheckActivities(answer, false);
        answer["abandonQuestIds"]!.AsArray().Add(82);
        Assert.Throws<ProtocolException>(() => check.CheckActivities(answer, false));
        answer["abandonQuestIds"]!.AsArray().RemoveAt(1);
        answer["questAdvice"] = "[clear]";
        Assert.Throws<ProtocolException>(() => check.CheckActivities(answer, false));
    }

    [Fact]
    public void DomainChecksAllowLocalDecisionsAndRequireReceiptsForExternalEvidence()
    {
        var check = new ResearchCheck();
        var answer = JsonNode.Parse("""{"sessionReview":{"Travel":{"decisionSource":0}},"sources":[]}""")!.AsObject();
        var row = answer["sessionReview"]!["Travel"]!;
        check.CheckActivities(answer, false);
        check.Validate("Local", [], _ => false, false);
        row["decisionSource"] = -1;
        Assert.Throws<ProtocolException>(() => check.CheckActivities(answer, false));
        check.Observe(JsonNode.Parse("""{"results":[]}""")!);
        check.CheckActivities(answer, false);
        row["decisionSource"] = 1;
        Assert.Throws<ProtocolException>(() => check.CheckActivities(answer, false));
        const string url = "https://example.com/place";
        answer["sources"]!.AsArray().Add(new JsonObject { ["url"] = url });
        check.CheckActivities(answer, false);
        check.Validate("Cached", [new("place", url)], u => u == url, false);
        Assert.Throws<ProtocolException>(() => check.Validate("Live", [new("place", url)], _ => false, false));
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/place"}]}""")!);
        check.Validate("Live", [new("place", url)], _ => false, false);
    }

    [Fact]
    public void MissingDestinationsCannotClearThePlanAfterLocalLookupsAlone()
    {
        var check = new ResearchCheck();
        var answer = JsonNode.Parse("""
            {"independentReview":{"blockedByMissingDestination":true},"itinerary":[],"sources":[]}
            """)!.AsObject();
        Assert.Throws<ProtocolException>(() => check.CheckActivities(answer, false));
        answer["independentReview"]!["blockedByMissingDestination"] = false;
        check.CheckActivities(answer, false);
        answer["independentReview"]!["blockedByMissingDestination"] = true;
        check.Observe(JsonNode.Parse("""{"results":[]}""")!);
        check.CheckActivities(answer, false);
    }

    [Fact]
    public void PreflightMatchesExactCompletedResultsOnlyAndNeverCreatesEvidence()
    {
        var check = new ResearchCheck();
        var tools = new GameDataToolSession(new([], null, 0)) { SearchReceipts = check };
        JsonObject Verify() => tools.Invoke("check_search_sources", JsonNode.Parse("""
            {"urls":["https://example.com/a?x=1","https://example.com/a"]}
            """)!.AsObject());
        string Observed() => Verify()["contentItems"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("[false,false]", Observed());
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/a?x=1"}]}""")!);
        Assert.Contains("[true,false]", Observed());
        Assert.False(check.Contains("https://example.com/a"));
        Assert.False(new ResearchCheck().Contains("https://example.com/a?x=1"));
        Assert.False(tools.Invoke("check_search_sources", new() { ["urls"] = new JsonArray() })["success"]!.GetValue<bool>());
        Assert.False(new GameDataToolSession(new([], null, 0)).Invoke("check_search_sources",
            new() { ["urls"] = new JsonArray("https://example.com/a") })["success"]!.GetValue<bool>());
    }

    [Fact]
    public void OnlyIndependentSearchPinsCanBeProjectedBeforeGlobalEvidenceValidation()
    {
        var check = new ResearchCheck();
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/a"}]}""")!);
        var answer = JsonNode.Parse("""
            {"researchCheck":"Live","sources":[{"url":"https://example.com/a"},{"url":"https://example.com/b"}],
             "mapPins":[{"sourceUrl":"https://example.com/a"},{"sourceUrl":"https://example.com/b"}]}
            """)!.AsObject();
        check.CheckActivities(answer, false);
        Assert.Equal(2, answer["sources"]!.AsArray().Count);
        check.CheckActivities(answer, true);
        Assert.Equal("https://example.com/a", Assert.Single(answer["mapPins"]!.AsArray())!["sourceUrl"]!.ToString());
        Assert.Single(answer["sources"]!.AsArray());
        Assert.Throws<ProtocolException>(() => new ResearchCheck().CheckActivities(answer, true));
    }

    [Theory]
    [InlineData("[0]")]
    [InlineData("[2]")]
    [InlineData("[1,1]")]
    [InlineData("[null]")]
    public void UnboundSupportingWorkCannotBorrowThePrimaryCitation(string numbers)
    {
        var answer = JsonNode.Parse("""
            {"sources":[{"url":"https://example.com/a"}],"itinerary":[{"selectedOpportunity":{"sourceNumbers":[1]},
             "supportingOpportunities":[{}]}]}
            """)!.AsObject();
        answer["itinerary"]![0]!["supportingOpportunities"]![0]!["sourceNumbers"] = JsonNode.Parse(numbers);
        Assert.Throws<ProtocolException>(() => new ResearchCheck().CheckActivities(answer, false));
    }


    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task UnobservedClaimsCannotPassAsResearch(bool chat, bool mismatched)
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc
        {
            WebSearch = mismatched,
            SearchResultUrl = "https://example.com/unrelated",
            Response = """
                {"text":"Synthetic claim","researchCheck":"Live","sources":[{"title":"Page","url":"https://example.com/reference"}],
                 "questAdvice":"Synthetic claim","professionAdvice":"","gearAdvice":"","replaceMapPins":false,"mapPins":[]}
                """
        };
        var update = ContextTests.Update();
        var state = ContextMerger.Apply(null, update);
        if (chat) update = update with { Purpose = RequestPurpose.Chat, Question = "Verify my correction." };
        var error = await Assert.ThrowsAsync<RecommendationRejectedException>(() =>
            new ChatGptAdvisor(rpc, "fixture", "workspace").RecommendAsync(state, update, default));
        Assert.Contains("matching research evidence", error.Message);
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task VerifiedResultWorksForBothClients(bool retail, bool chat)
    {
        var state = RetailTests.State(retail);
        var url = GameProduct.Wowhead(retail) + "quest=7";
        var rpc = new ChatGptAdvisorTests.FakeRpc
        {
            WebSearch = true, SearchResultUrl = url,
            Response = new ChatGptAdvisorTests.FakeRpc { WebSearch = true }.Response.Replace("https://example.com", url)
        };
        var update = new ContextUpdate(1, "snapshot", state.CharacterId, state.SessionId, "first", 0, 1, 100,
            state.Sections, [], chat ? "Verify this game rule." : null, chat ? RequestPurpose.Chat : RequestPurpose.Assessment);
        var result = await new ChatGptAdvisor(rpc, "fixture", "workspace").RecommendAsync(state, update, default);
        Assert.True(result.WebResearchPerformed);
        Assert.Equal(url, Assert.Single(result.Sources).Url);
    }

    [Fact]
    public async Task ChatWithoutSearchReportsOnlyConfirmedRanksAndRejectsClaims()
    {
        var rpc = new ChatGptAdvisorTests.FakeRpc
        {
            WebSearch = false,
            Response = """
                {"text":"Synthetic 87/150. Unsupported 123/150. An unverified rule.","researchCheck":"Inconclusive",
                 "sources":[],"replaceMapPins":false,"mapPins":[]}
                """
        };
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "What rank is needed?" };
        var state = ContextMerger.Apply(null, update);
        state.Sections["professions"] = new("available", 100, JsonNode.Parse("""
            {"observedSkillLines":[{"skillId":42,"name":"Synthetic","rank":87,"maximumRank":150}]}
            """)!.AsObject());
        var error = await Assert.ThrowsAsync<RecommendationRejectedException>(() =>
            new ChatGptAdvisor(rpc, "fixture", "workspace").RecommendAsync(state, update, default));
        Assert.Contains("Synthetic 87/150", error.Message);
        Assert.DoesNotContain("Unsupported", error.Message);
        Assert.DoesNotContain("unverified rule", error.Message);
        Assert.DoesNotContain("Previous guidance", error.Message);
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
    }

    [Fact]
    public void ReceiptsAreBoundToOneTurnAndCacheRequiresCurrentSupport()
    {
        var check = new ResearchCheck();
        List<Citation> citations = [new("Page", "https://example.com/page")];
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/page"}]}""")!);
        check.Validate("Live", citations, _ => false, false);
        check.Validate("Inconclusive", [], _ => false, true);
        check.Validate("Inconclusive", citations, _ => false, false);
        Assert.Throws<ProtocolException>(() => check.Validate("Inconclusive",
            [.. citations, new("Unseen", "https://example.com/unseen")], _ => false, false));
        Assert.Throws<ProtocolException>(() => check.Validate("Live", [], _ => false, false));
        var next = new ResearchCheck();
        next.Validate("Cached", citations, _ => true, false);
        next.Validate("Local", [], _ => false, false);
        foreach (var mode in new[] { "Live", "Cached", "Local", "Inconclusive", null })
            Assert.Throws<ProtocolException>(() => next.Validate(mode, citations, _ => false, false));
        Assert.Throws<ProtocolException>(() => next.Validate("Local", [], _ => false, true));
    }
}
