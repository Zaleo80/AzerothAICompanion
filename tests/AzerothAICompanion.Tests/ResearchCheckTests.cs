using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ResearchCheckTests
{
    [Fact]
    public void AdviceModeUsesReceiptsAndStillRequiresEveryCitedSourceToMatch()
    {
        var check = new ResearchCheck();
        const string url = "https://example.com/place";
        var citations = new JsonArray(new JsonObject { ["url"] = url });
        var sources = new List<Citation> { new("Place", url) };
        Assert.Equal("Local", check.AdviceMode([]));
        Assert.Equal("Cached", check.AdviceMode(citations));
        Assert.Throws<ProtocolException>(() => check.Validate(check.AdviceMode(citations), sources, _ => false, false));
        check.Validate(check.AdviceMode(citations), sources, value => value == url, false);
        check.Observe(JsonNode.Parse("""{"results":[{"url":"https://example.com/place"}]}""")!);
        Assert.Equal("Inconclusive", check.AdviceMode([]));
        Assert.Equal("Live", check.AdviceMode(citations));
        sources.Add(new("Unobserved", "https://example.com/unobserved"));
        Assert.Throws<ProtocolException>(() => check.Validate(check.AdviceMode(citations), sources, _ => false, false));
    }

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdviceReferencesResolveToExactEvidenceAndDoNotSurviveTheRequest(bool retail)
    {
        var edition = retail ? "Retail/1/1" : "Forever/1/1";
        var check = new ResearchCheck();
        const string live = "https://example.com/the-heroes-journey";
        const string cached = "https://example.com/retained";
        const string typo = "https://example.com/the-hero-es-journey";
        check.Observe(new JsonObject { ["results"] = new JsonArray(new JsonObject { ["url"] = live }) });
        var verification = System.Text.Json.JsonSerializer.SerializeToNode(check.CheckUrls(new JsonObject
        {
            ["urls"] = new JsonArray(live, cached, typo)
        }, edition, url => url == cached, issueReferences: true), Protocol.Json)!;
        Assert.Equal(new[] { live, cached }, verification["eligibleUrls"]!.AsArray().Select(value => value!.ToString()));
        var references = verification["eligibleSourceReferences"]!.AsArray().Select(value => value!.ToString()).ToArray();
        var answer = new JsonObject
        {
            ["sources"] = new JsonArray(new JsonObject { ["url"] = references[0] }, new JsonObject { ["url"] = references[1] }),
            ["sourceUrl"] = references[0], ["sourceUrls"] = new JsonArray(references[0], references[1]),
            ["text"] = references[0]
        };
        var otherRequest = new ResearchCheck();
        otherRequest.CheckUrls(new JsonObject { ["urls"] = new JsonArray(cached) },
            edition, url => url == cached, issueReferences: true);
        Assert.Throws<ProtocolException>(() => otherRequest.ResolveAdviceSourceReferences(answer.DeepClone().AsObject()));
        check.ResolveAdviceSourceReferences(answer);
        Assert.Equal(live, answer["sources"]![0]!["url"]!.ToString());
        Assert.Equal(cached, answer["sources"]![1]!["url"]!.ToString());
        Assert.Equal(live, answer["sourceUrl"]!.ToString());
        Assert.Equal(cached, answer["sourceUrls"]![1]!.ToString());
        Assert.Equal(references[0], answer["text"]!.ToString());
        var sources = new List<Citation> { new("Live", live), new("Saved", cached) };
        var mode = check.AdviceMode(answer["sources"]!.AsArray());
        check.Validate(mode, sources, url => url == cached, false);
        Assert.Throws<ProtocolException>(() => check.Validate(mode, sources, _ => false, false));
        Assert.Throws<ProtocolException>(() => check.Validate(mode, [new("Typo", typo)], _ => false, false));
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdvicePreflightUsesOnlyApplicableConsultedFactsWithoutRecordingResearch(bool retail)
    {
        const string consulted = "https://example.com/consulted?version=1";
        const string expired = "https://example.com/expired";
        const string restricted = "https://example.com/restricted";
        const string otherClient = "https://example.com/other-client";
        var state = retail ? RetailTests.State() : ContextMerger.Apply(null, ContextTests.Update());
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        const long lifetime = 180 * 86400;
        const long checkedAt = 900 + lifetime - 1;
        WorldFact Fact(string url, long researchedAt = 900) =>
            new(new("quest:42", "requires", "item:123", "A test requirement", url, client, true), researchedAt, researchedAt + lifetime);
        var mismatch = Fact(otherClient) with
        {
            Finding = Fact(otherClient).Finding with { ClientKey = retail ? "Forever/1/1" : "Retail/1/1" }
        };
        var unmet = Fact(restricted) with
        {
            Finding = Fact(restricted).Finding with
            {
                Universal = false,
                Requirements = new("", "", 200, 0, 0)
            }
        };
        state = state with { WorldFacts = [Fact(consulted), Fact(expired, 899), unmet, mismatch] };
        var request = new KnowledgeRequest(state, ContextTests.Update(), checkedAt);
        long now = checkedAt;
        var tools = new GameDataToolSession(new(request.Records, client, now))
        {
            Advice = true,
            SearchReceipts = request.Receipts,
            SupportsCachedAdviceSource = (url, retrieved) => request.Supports(url, retrieved, now)
        };

        JsonNode Check() => JsonNode.Parse(tools.Invoke("check_search_sources", new()
        {
            ["urls"] = new JsonArray(consulted, "https://example.com/consulted", expired, restricted, otherClient)
        })["contentItems"]![0]!["text"]!.GetValue<string>())!;

        Assert.Empty(Check()["eligibleUrls"]!.AsArray());
        var page = tools.Invoke("game_data_query", new() { ["dataset"] = "knowledge" });
        Assert.True(page["success"]!.GetValue<bool>());
        var verified = Check();
        Assert.Equal(consulted, Assert.Single(verified["eligibleUrls"]!.AsArray())!.ToString());
        Assert.False(verified["searchCompleted"]!.GetValue<bool>());
        Assert.False(verified["observed"]![0]!.GetValue<bool>());
        Assert.True(verified["cached"]![0]!.GetValue<bool>());
        var citations = new List<Citation> { new("Requirement", consulted) };
        bool Supports(string url) => request.Supports(url, tools.RetrievedFacts, now);
        request.Receipts.Validate("Cached", citations, Supports, false);
        Assert.Throws<ProtocolException>(() => request.Receipts.Validate("Live", citations, Supports, false));
        now = checkedAt + 1;
        Assert.Empty(Check()["eligibleUrls"]!.AsArray());
        Assert.Throws<ProtocolException>(() => request.Receipts.Validate("Cached", citations, Supports, false));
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
