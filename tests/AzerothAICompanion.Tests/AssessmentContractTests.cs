using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AssessmentContractTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CurrentQuestTypesAndDraftPhasesSurviveTheBoundedRevision(bool retail)
    {
        var state=RetailTests.State(retail);
        state.Sections["quests"]=new("partial",1000,JsonNode.Parse("""
            {"active":[
                {"id":41,"title":"Report","logHeader":"The Vault","tag":{"tagName":"Dungeon","tagID":12},"level":24,"requiresGroup":true,"readyToTurnIn":true},
                {"id":42,"title":"Collect","logHeader":123,"tag":{"tagName":"Elite","tagID":13},"level":20,"requiresGroup":true,"suggestedGroup":3},
                {"id":43,"title":"Unknown","requiresGroup":true}
            ]}
            """)!.AsObject());
        var payload=new JsonObject { ["questPlanning"]=JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state),Protocol.Json) };
        var first=new ItineraryAction("report",1,"Return to the archivist.",[new(41,"TurnIn")],true,[],[],"",[]);
        var action=new ItineraryAction("prepare",2,"Form a party.",[],true,[],[],"",[],false);
        var draft=new Recommendation("Plan",[],"first",Advice:new(Itinerary:new([first,action]))) { ReviewGaps=["Verify"] };
        var revision=AdviceCoverage.Revision(state,draft);
        var update=new ContextUpdate(1,"snapshot",state.CharacterId,"session","batch",0,1,1000,[],[],
            ConversationHistory.UpdateAdviceQuestion) { RevisionRequest=revision };
        payload["revisionRequest"]=JsonSerializer.SerializeToNode(revision,Protocol.Json);
        AdviceCoverage.Project(payload,state,update,1000);
        var group=payload["sessionBrief"]!["groupCandidatesToIdentify"]!;
        Assert.Equal("Dungeon",group[0]!["observedType"]!.ToString());
        Assert.Equal("The Vault",group[0]!["logHeader"]!.ToString());
        Assert.Null(group[1]!["logHeader"]);
        Assert.Null(group[2]!["logHeader"]);
        Assert.Equal("Elite",group[1]!["observedType"]!.ToString());
        Assert.Null(group[2]!["observedType"]);
        Assert.Equal(3,payload["questPlanning"]!["quests"]![1]!["suggestedGroup"]!.GetValue<int>());
        var actions=payload["revisionRequest"]!["draftActions"]!;
        Assert.Equal("TurnIn",actions[0]!["requirements"]![0]!["phase"]!.ToString());
        Assert.True(actions[0]!["missingDestination"]!.GetValue<bool>());
        Assert.False(actions[1]!["missingDestination"]!.GetValue<bool>());
        Assert.Null(actions[0]!["destinationKeys"]);
        Assert.Same(draft,AdviceCoverage.Prefer(draft,new("Less",[],"second",Advice:new(Itinerary:new([action])))));
    }

    [Fact]
    public void QuestLinksReferOnlyToActualActionsAndRejectCompetingRoles()
    {
        var answer = JsonNode.Parse("""
            {"itinerary":[{"number":1,"planQuestIds":[7],"opportunisticQuestIds":[9]},
                          {"number":2,"planQuestIds":[7],"opportunisticQuestIds":[]}],
             "journeyReview":{"quests":{"7":{},"8":{},"9":{},"10":{}}},"abandonQuestIds":[10]}
            """)!.AsObject();
        var conflict = answer.DeepClone().AsObject();
        conflict["abandonQuestIds"]!.AsArray().Add(7);
        Assert.Throws<ProtocolException>(() => SessionQuestLinks.Expand(conflict));
        SessionQuestLinks.Expand(answer);
        var rows = answer["journeyReview"]!["quests"]!;
        Assert.Equal("[1,2]", rows["7"]!["adviceSteps"]!.ToJsonString());
        Assert.Equal("Deferred", rows["8"]!["role"]!.ToString());
        Assert.Equal("Opportunity", rows["9"]!["role"]!.ToString());
        Assert.Equal("Abandon", rows["10"]!["role"]!.ToString());
        Assert.Equal("[7]", answer["planQuestIds"]!.ToJsonString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FreshReviewSeparatesObservedProgressFromStaleModelDecisions(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Journey", 10000), new("ignored", "Ignored", 0, Rejected:true)]
        } } };
        var update = new ContextUpdate(1, "snapshot", state.CharacterId, "session", "batch", 0, 1, 1000, [], [],
            ConversationHistory.UpdateAdviceQuestion);
        var input = JsonNode.Parse("""
            {"currentAdvice":{"nextSteps":"stale"},"strategicContext":{"ranking":[],"resources":{"gold":1}},
             "acceptedPlanLinks":[{"destinationKeys":["expired"],"questId":5}],"nextStepChecklist":[{"number":1}],
             "development":{"choices":[{"spell":123}]}}
            """)!.AsObject();
        AdviceCoverage.Project(input, state, update, 1000);
        Assert.Null(input["currentAdvice"]);
        Assert.Null(input["strategicContext"]!["ranking"]);
        Assert.NotNull(input["strategicContext"]!["resources"]);
        Assert.Empty(input["acceptedPlanLinks"]![0]!["destinationKeys"]!.AsArray());
        Assert.Equal(5, input["acceptedPlanLinks"]![0]!["questId"]!.GetValue<int>());
        Assert.Single(input["nextStepChecklist"]!.AsArray());
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        AdviceCoverage.BindOptions(schema, input);
        ResearchCheck.AddSchema(schema);
        Assert.Equal("sources",schema["properties"]!.AsObject().First().Key);
        Assert.Equal("sources",schema["required"]![0]!.ToString());
        Assert.Equal(new[] { "journey", "pointChoice" },
            schema["properties"]!["optionsByGoal"]!["required"]!.AsArray().Select(v => v!.ToString()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExclusionsAreCheapAndUnresolvedPublicFactsAreDistinctFromPrivateState(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Journey", 10000)], HardConstraints = ["Avoid PvP."]
        } } };
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var fields = schema["properties"]!;
        var excluded = fields["sessionReview"]!["properties"]!["PvP"]!;
        Assert.Equal("Excluded", excluded["enum"]![0]!.ToString());
        Assert.Null(excluded["anyOf"]);
        Assert.NotNull(fields["independentReview"]!["properties"]!["goalCoverage"]!["properties"]!["journey"]);
        var answer = JsonNode.Parse("""
            {"sessionReview":{"PvP":"Excluded","Travel":"Excluded","Dungeons":{"decision":"MissingObservation"}},
            "independentReview":{"continuation":"Constraint","goalCoverage":{"journey":"Wait for group readiness."}},
            "itinerary":[]}
            """)!.AsObject();
        Assert.Empty(AdviceCoverage.Inspect(answer, state, false));
        var row = answer["sessionReview"]!["Dungeons"]!;
        row["decision"] = "PublicGap";
        Assert.Contains("Dungeons", Assert.Single(AdviceCoverage.Inspect(answer, state, false)));
        row["decision"] = "Preparation";
        Assert.Single(AdviceCoverage.Inspect(answer, state, false));
        row["decision"] = "Inconclusive";
        row["decisionSource"] = -1;
        Assert.Single(AdviceCoverage.Inspect(answer, state, false));
        Assert.Empty(AdviceCoverage.Inspect(answer, state, true));
        answer["independentReview"]!["continuation"] = "Limit";
        Assert.Single(AdviceCoverage.Inspect(answer, state, true));
        answer["itinerary"]!.AsArray().Add(JsonNode.Parse("""{"selectedOpportunity":{"domain":"PvP"}}"""));
        Assert.Throws<ProtocolException>(() => AdviceCoverage.Inspect(answer, state, true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RevisionOrdersUnresolvedChoicesByActiveGoalsWithoutResearchingExclusionsOrPrivateFacts(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Journey", 4000), new("group", "Group", 6000)],
            HardConstraints = ["Avoid PvP."]
        } } };
        var answer = JsonNode.Parse("""
            {"sessionReview":{
              "Quests":{"decision":"Ready","benefits":{"journey":3,"group":0}},
              "Dungeons":{"decision":"Preparation","benefits":{"journey":1,"group":2}},
              "Gear":{"decision":"MissingObservation","benefits":{"journey":9,"group":9}},
              "PvP":{"decision":"PublicGap","benefits":{"journey":9,"group":9}}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{"journey":"Quest","group":"Prepare"}},
             "itinerary":[]}
            """)!.AsObject();
        var gaps = AdviceCoverage.Inspect(answer, state, true);
        Assert.Equal(2, gaps.Length);
        Assert.Contains("Dungeons for group, journey", gaps[0]);
        Assert.Contains("Quests for journey", gaps[1]);
        answer["sessionReview"]!["Quests"]!["benefits"]!["journey"] = 5;
        Assert.Contains("Quests for journey", AdviceCoverage.Inspect(answer, state, true)[0]);
    }

    [Fact]
    public void SeparateQuestStopsKeepTheirOwnGoalScoresAndRespectThePlayersLimit()
    {
        var profile = new GoalPreferenceProfile { Goals = [new("journey", "Journey", 6000), new("story", "Story", 4000)] };
        var quests = JsonNode.Parse("""
            {"10":{"role":"Deferred","timing":"Shared","benefits":{"journey":0,"story":60}},
             "11":{"role":"Deferred","timing":"Separate","benefits":{"journey":50,"story":0}},
             "12":{"role":"Deferred","timing":"Excluded","benefits":"Excluded"},
             "13":{"role":"Deferred","timing":"Prerequisite","benefits":{"journey":95,"story":40}}}
            """)!.AsObject();
        Assert.EndsWith("11, 10", Assert.Single(AdviceCoverage.QuestGaps(quests, profile, true, false)));
        Assert.Empty(AdviceCoverage.QuestGaps(quests, profile, false, false));
        quests["13"]!["timing"] = "PublicGap";
        Assert.EndsWith("13", Assert.Single(AdviceCoverage.QuestGaps(quests, profile, false, false)));
        quests["13"]!["timing"] = "Inconclusive";
        Assert.Empty(AdviceCoverage.QuestGaps(quests, profile, false, true));
    }

    [Fact]
    public void AdaptationRequiresCurrentEvidenceAndExactNonRejectedGoalSet()
    {
        var state = RetailTests.State();
        var profile = new GoalPreferenceProfile { Version = 3, Adaptation = PreferenceAdaptation.Suggest,
            Goals = [new("first", "First", 5000, true), new("second", "Second", 5000), new("excluded", "Excluded", 0, Rejected: true)] };
        state = state with { Preferences = new() { GoalPreferences = profile } };
        JsonNode Proposal()
        {
            var schema = AdviceFormat.Schema(false);
            AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
            return schema["properties"]!["strategy"]!["properties"]!["preferenceProposal"]!;
        }
        Assert.Equal("null", Proposal()["type"]!.ToString());
        state = state with { Strategy = state.Strategy with
            { Evidence = [new("e1", "OutcomeReview", "first", "fixture", "s1", 900, "one", true, false)] } };
        var fields = Proposal()["anyOf"]![0]!["properties"]!;
        Assert.Equal("3", fields["profileVersion"]!["enum"]![0]!.ToString());
        Assert.Equal(1, fields["evidenceIds"]!["minItems"]!.GetValue<int>());
        Assert.Equal(new[] { "first", "second" }, fields["weights"]!["items"]!["properties"]!["goalId"]!["enum"]!
            .AsArray().Select(id => id!.ToString()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryDomainUsesTheCurrentCharactersActiveGoalIds(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { GoalPreferences = new() { Goals =
                [new("journey", "Journey", 6000), new("craft", "Craft", 4000), new("excluded", "Excluded", 0, Rejected:true)] } }
        };
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var fields = schema["properties"]!;
        Assert.Equal(new[]{"craft", "journey"}, schema["$defs"]!["activeGoal"]!["enum"]!.AsArray().Select(v=>v!.ToString()));
        Assert.Null(fields["independentReview"]!["properties"]!["available"]);
        var quest = schema["$defs"]!["quests"]!;
        Assert.Contains(quest["required"]!.AsArray(), item => item!.ToString() == "benefits");
        Assert.Contains(quest["required"]!.AsArray(), item => item!.ToString() == "timing");
        Assert.Equal(new[] { "craft", "journey" }, quest["properties"]!["benefits"]!["anyOf"]![0]!["required"]!
            .AsArray().Select(v => v!.ToString()));
        var answer = Reply(state, 1000);
        foreach (var domain in StrategicOpportunities.Domains)
        {
            Assert.Equal("#/$defs/domainReview", fields["sessionReview"]!["properties"]![domain]!["anyOf"]![1]!["$ref"]!.ToString());
            answer["sessionReview"]![domain] = domain == "Quests" ? JsonValue.Create("Excluded") : new JsonObject { ["decision"]="Tradeoff", ["basis"]="Current eligibility checked.", ["candidate"]="Use available supplies.",
                ["benefits"]=domain=="Professions" ? JsonNode.Parse("""{"craft":35,"journey":0}""") : JsonNode.Parse("""{"craft":0,"journey":0}""") };
        }
        Assert.Equal(19, fields["sessionReview"]!["required"]!.AsArray().Count);
        var scores = schema["$defs"]!["domainReview"]!["properties"]!["benefits"]!;
        Assert.Equal(new[] { "craft", "journey" }, scores["required"]!.AsArray().Select(v => v!.ToString()));
        foreach (var bad in new[] { """{"craft":35}""", """{"craft":35,"excluded":10}""",
            """{"craft":35,"journey":-1}""", """{"craft":35,"journey":10001}""" })
        {
            var invalid = answer.DeepClone().AsObject();
            invalid["sessionReview"]!["Professions"]!["benefits"] = JsonNode.Parse(bad);
            Assert.Throws<ProtocolException>(() => AssessmentContract.Expand(invalid, schema));
        }
        var incomplete = answer.DeepClone().AsObject();
        incomplete["sessionReview"]!["Gear"]!.AsObject().Remove("basis");
        Assert.Throws<ProtocolException>(()=>AssessmentContract.Expand(incomplete,schema));
        AssessmentContract.Expand(answer, schema);
        Assert.Equal("craft", answer["sessionReview"]!["Professions"]![0]!["goalId"]!.ToString());
        Assert.Null(answer["sessionReview"]!["Quests"]);
    }

    [Fact]
    public void LegacyComparisonDoesNotInventAnActionOrOverrideAnExplicitEmptyItinerary()
    {
        var state = RetailTests.State();
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var answer = Reply(state, 1000);
        answer["independentReview"] = new JsonObject { ["available"] = true, ["reason"] = "One choice needs verification." };
        answer["itinerary"] = new JsonArray();
        answer["nextSteps"] = "[clear]";
        answer["journeyReview"]!["horizon"] = new JsonArray();
        answer["strategicReview"]!["goals"] = new JsonObject();
        AssessmentContract.Expand(answer, schema);
        Assert.Empty(answer["itinerary"]!.AsArray());
        Assert.Equal("[clear]", answer["nextSteps"]!.ToString());
    }

    private static JsonObject Reply(CharacterState state, long now)
    {
        var intent = StrategicPlanning.Capture(state, now);
        var domains = new JsonObject();
        foreach (var domain in StrategicOpportunities.Domains) domains[domain] = new JsonArray();
        var goals = new JsonObject();
        foreach (var item in intent.Intentions)
            goals[item.Id] = new JsonObject
            {
                ["disposition"] = "Advancing", ["adviceSteps"] = new JsonArray(1),
                ["reason"] = "Prepare the materials.", ["nextMilestone"] = "Finish preparation.", ["reconsiderWhen"] = ""
            };
        var answer = JsonNode.Parse("""
            {"text":"Reviewed.","nextSteps":"[itinerary]","questAdvice":"","professionAdvice":"","gearAdvice":"",
             "inventoryAdvice":"","navigationAdvice":"","sources":[],"replaceMapPins":false,
             "journeyReview":{"priorities":"Prepare first.","lookAhead":"Check access.","stopReason":"Verify readiness.",
             "quests":{"7":{"role":"Deferred","reason":"Requires preparation.","adviceSteps":[]}},
             "horizon":[{"stage":"Materials","disposition":"Included","adviceSteps":[1],"condition":"","reason":"Stock check.","sourceUrls":[]}]},
             "itinerary":[{"id":"materials","number":1,"text":"Check materials.","tip":"","outlook":"","manualOnly":true,
                "requirements":[],"destinationKeys":[],"dependsOn":[],"condition":"","opportunities":[],"requiresDestination":false}]}
            """)!.AsObject();
        answer["strategicReview"] = new JsonObject { ["intentRevision"] = intent.Revision, ["goals"] = goals };
        answer["sessionReview"] = domains;
        var selected = new StrategicOpportunity("materials", "Professions", "Check materials.", [], [], [], [], [],
            "Prepared", 30, 55, .8, 1, [], [], [], new("Model", "fixture", "", now, 0, new('A', 64)));
        var row = JsonSerializer.SerializeToNode(selected, Protocol.Json)!.AsObject();
        row.Remove("adviceStep");
        row["requiredItems"] = JsonNode.Parse("""[{"itemId":42,"amount":3}]""");
        answer["itinerary"]![0]!["selectedOpportunity"] = row;
        answer["strategy"] = JsonSerializer.SerializeToNode(new StrategicResponse(
            [selected with { Id = "alternative", Domain = "Dungeons" }], [], [], [], [], []), Protocol.Json);
        return answer;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneTurnPreservesAllDomainsAccountingAndUnselectedAlternatives(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { Playstyle = new(Goals: "Prepare for group play.") { SavedAt = 900 } } };
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var response = Reply(state, update.ObservedAt);
        var echo = response["itinerary"]![0]!["selectedOpportunity"]!.DeepClone();
        echo["adviceStep"] = 0;
        response["strategy"]!["opportunities"]!.AsArray().Add(echo);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = response.ToJsonString() };
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        var fields = Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters["outputSchema"]!["properties"]!;
        var pair = fields["independentReview"]!["properties"]!["pairs"]!["items"]!["properties"]!;
        foreach (var role in new[] { "primary", "other" })
            Assert.Equal(StrategicOpportunities.Domains, pair[role]!["enum"]!.AsArray().Select(d => d!.ToString()));
        Assert.Equal(19, fields["sessionReview"]!["required"]!.AsArray().Count);
        Assert.Equal(StrategicOpportunities.Domains, fields["sessionReview"]!["properties"]!.AsObject().Select(pair => pair.Key));
        Assert.Equal("1. Check materials.", result.Advice!.NextSteps);
        Assert.True(Assert.Single(result.Advice.StepCompletion!).ManualOnly);
        Assert.Equal(7, Assert.Single(result.Advice.JourneyReview!.Quests).QuestId);
        Assert.NotEmpty(result.Advice.StrategicReview!.Goals);
        var choices = result.StrategyResponse!.Opportunities;
        Assert.Equal(new[] { 1, 0 }, choices.Select(o => o.AdviceStep));
        Assert.Equal(55L, choices[0].CostCopper);
        Assert.Equal(3, choices[0].RequiredItems[42]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompactSelectionUsesOnlyAdvancingObjectivesAndPreservesLegacyConflicts(bool retail)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var now = update.ObservedAt;
        const string active = "objective:prepare", later = "objective:later";
        foreach (var id in new[] { active, later })
        {
            state = PlayerObjectives.Apply(state, new("Create", id, new("Prepare for " + id)), now);
            state = PlayerObjectives.Apply(state, new("Accept", id), now);
        }
        var reply = Reply(state, now);
        reply["strategicReview"]!["goals"]![later] = JsonNode.Parse("""
            {"disposition":"Deferred","adviceSteps":[],"reason":"Requires supplies.",
             "nextMilestone":"Collect supplies.","reconsiderWhen":"Supplies are available."}
            """);
        var member = reply["itinerary"]![0]!["selectedOpportunity"]!.AsObject();
        member.Remove("objectiveIds");
        member["requiredItems"] = new JsonArray();
        member["costCopper"] = 0;
        reply["strategy"]!["opportunities"]![0]!["objectiveIds"] = new JsonArray(later);

        async Task<Recommendation> Receive()
        {
            var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
            var result = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
            var schema = Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters["outputSchema"]!;
            var selected = schema["$defs"]!["selected"]!;
            Assert.Null(selected["properties"]!["objectiveIds"]);
            Assert.Null(selected["properties"]!["constraintTags"]);
            Assert.Contains("VIOLATE", selected["properties"]!["violatedHardConstraints"]!["description"]!.ToString());
            Assert.DoesNotContain(selected["required"]!.AsArray(), item => item!.ToString() == "objectiveIds");
            return result with { StrategyResponse = StrategicValidation.BindSources(state,
                result.StrategyResponse!, [], false, "fixture", now) };
        }

        CharacterState Commit(Recommendation result) => StrategicOrchestrator.Commit(state,
            state with { Advice = result.Advice! }, state, result, "fixture", now, false, true);
        var answer = await Receive();
        Assert.Equal([active], answer.StrategyResponse!.Opportunities[0].ObjectiveIds);
        Assert.Equal([later], answer.StrategyResponse.Opportunities[1].ObjectiveIds);
        Assert.Equal([active], Assert.Single(Commit(answer).Strategy.Plan!.Steps).ObjectiveIds);

        member.Remove("constraintTags");
        member["violatedHardConstraints"] = new JsonArray("A declared conflict");
        var explicitConflict = await Receive();
        Assert.Equal(["A declared conflict"], explicitConflict.StrategyResponse!.Opportunities[0].ConstraintTags);
        member["constraintTags"] = new JsonArray();
        Assert.Contains("Conflicting selected activity constraints", (await Assert.ThrowsAsync<RecommendationRejectedException>(Receive)).Message);
        member.Remove("constraintTags");
        member["violatedHardConstraints"] = new JsonArray();
        Assert.Equal([active], Assert.Single(Commit(await Receive()).Strategy.Plan!.Steps).ObjectiveIds);

        member["objectiveIds"] = new JsonArray(later);
        Assert.Contains("Advancing strategicReview", (await Assert.ThrowsAsync<RecommendationRejectedException>(Receive)).Message);
        answer.StrategyResponse.Opportunities[0].ObjectiveIds.Add(later);
        Assert.Contains("Advancing strategicReview", Assert.Throws<ProtocolException>(() => Commit(answer)).Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SharedStepProjectsOnlyTheIndividualPositiveContributions(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("learn", "Learn", 5000), new("stock", "Stock", 5000)]
        } } };
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        state = PlayerObjectives.Reconcile(state, update.ObservedAt);
        foreach (var objective in state.Objectives.Items.ToList())
            state = PlayerObjectives.Apply(state, new("Accept", objective.Id), update.ObservedAt);
        var reply = Reply(state, update.ObservedAt);
        var action = reply["itinerary"]![0]!;
        var primary = action["selectedOpportunity"]!.AsObject();
        primary.Remove("objectiveIds");
        var support = primary.DeepClone();
        primary["contributions"] = JsonNode.Parse("""[{"goalId":"learn","value":2},{"goalId":"stock","value":0}]""");
        support["id"] = "count";
        support["domain"] = "Inventory";
        support["contributions"] = JsonNode.Parse("""[{"goalId":"stock","value":1}]""");
        support["requiredItems"] = new JsonArray();
        support["costCopper"] = 0;
        action["supportingOpportunities"] = new JsonArray(support);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        var result = await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        var members = result.StrategyResponse!.Opportunities;
        Assert.Equal(2, Assert.Single(result.Advice!.Itinerary!.Actions).ObjectiveIds!.Count);
        string Objective(string goal) => state.Objectives.Items.Single(o => PlayerObjectives.SourceReference(o) == "weighted:" + goal).Id;
        Assert.Equal([Objective("learn")], members[0].ObjectiveIds);
        Assert.Equal([Objective("stock")], members[1].ObjectiveIds);
    }

    [Fact]
    public async Task RecoversOnlyAnUnambiguousProjectionAndKeepsEvidenceInOneTurn()
    {
        var state = RetailTests.State();
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var reply = Reply(state, update.ObservedAt);
        reply.Remove("nextSteps");
        var action = reply["itinerary"]![0]!.AsObject();
        action.Remove("number");
        action.Remove("selectedOpportunity", out var selected);
        selected!["adviceStep"] = 1;
        reply["strategy"]!["opportunities"]!.AsArray().Add(selected);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        var logs = new List<LlmCommunication>();
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: logs.Add)
            .RecommendAsync(state, update, default);
        Assert.Single(rpc.Calls, c => c.Method == "turn/start");
        Assert.Equal("1. Check materials.", result.Advice!.NextSteps);
        Assert.Equal(55L, result.StrategyResponse!.Opportunities[0].CostCopper);
        Assert.Equal(3, result.StrategyResponse.Opportunities[0].RequiredItems[42]);
        var metrics = JsonSerializer.Deserialize<TurnMetrics>(Assert.Single(logs, l => l.Stage == "Model metrics").Detail, Protocol.Json)!;
        Assert.Equal(3, metrics.Restored.Count);
        Assert.Equal(19, metrics.Links!.Reviewed.Count);
        Assert.Equal(["Professions"], metrics.Links.Selected);
        Assert.Empty(metrics.Links.Shared);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SharedWorkUsesOneStepAndOnlyRestoresForcedEmptyReferences(bool retail)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var reply = Reply(state, update.ObservedAt);
        var action = reply["itinerary"]![0]!;
        var support = action["selectedOpportunity"]!.DeepClone();
        support["id"] = "stock";
        support["domain"] = "Inventory";
        support["costCopper"] = 0;
        support["requiredItems"] = new JsonArray();
        action["supportingOpportunities"] = new JsonArray(support);
        reply["journeyReview"]!["quests"]!["7"]!.AsObject().Remove("adviceSteps");
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        var logs = new List<LlmCommunication>();
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: logs.Add)
            .RecommendAsync(state, update, default);
        Assert.Single(rpc.Calls, c => c.Method == "turn/start");
        var members = result.StrategyResponse!.Opportunities;
        Assert.Equal([1, 1, 0], members.Select(m => m.AdviceStep));
        Assert.Equal(55L, members.Where(m => m.AdviceStep == 1).Sum(m => m.CostCopper));
        var metrics = JsonSerializer.Deserialize<TurnMetrics>(Assert.Single(logs, l => l.Stage == "Model metrics").Detail, Protocol.Json)!;
        Assert.Equal(["quests.adviceSteps"], metrics.Restored);
        Assert.Equal(["Inventory", "Professions"], metrics.Links!.Shared);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyCorroboratedBenefitsSurviveAndCannotAddActions(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { GoalPreferences = new() { Goals = [new("goal", "Goal", 10000)] } }
        };
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var answer = Reply(state, update.ObservedAt);
        var action = answer["itinerary"]![0]!;
        action["selectedOpportunity"]!["contributions"] = JsonNode.Parse("""[{"goalId":"goal","value":100}]""");
        answer["sessionReview"]!["Economy"] = JsonNode.Parse("""[{"goalId":"goal","value":200}]""");
        // A claimed combination is never enough to create a second action or spend resources.
        answer["independentReview"] = JsonNode.Parse("""
            {"pairs":[{"primary":"Professions","other":"Economy","decision":"SameStep","basis":"Shared stop."}],
             "available":true,"reason":"Check materials."}
            """);
        action["relatedDomains"] = JsonNode.Parse("""
            [{"domain":"Economy","goalId":"goal"},{"domain":"Economy","goalId":"goal"},
             {"domain":"Gear","goalId":"goal"},{"domain":"Outdoor","goalId":"absent"}]
            """);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() };
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.Single(rpc.Calls, c => c.Method == "turn/start");
        Assert.Equal(new PlanBenefit("Economy", "goal"), Assert.Single(result.RelatedBenefits[1]));
        Assert.Single(result.Advice!.Itinerary!.Actions);
        Assert.Equal(55L, Assert.Single(result.StrategyResponse!.Opportunities, o => o.AdviceStep == 1).CostCopper);
        Assert.Empty(PlanLinks.Benefits(answer.AsObject(), result.StrategyResponse, []));
    }

    [Theory]
    [InlineData("support")]
    [InlineData("independent")]
    [InlineData("domain")]
    [InlineData("quest")]
    [InlineData("cost")]
    [InlineData("step")]
    [InlineData("clear")]
    [InlineData("ambiguous")]
    [InlineData("missingClear")]
    public void MissingOrConflictingDecisionsNeverBecomeDefaults(string issue)
    {
        var state = RetailTests.State();
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var answer = Reply(state, 1000);
        switch (issue)
        {
            case "independent":
                answer["independentReview"] = new JsonObject { ["available"] = false, ["reason"] = "Blocked." };
                break;
            case "support":
                answer["itinerary"]![0]!["supportingOpportunities"] = new JsonArray(new JsonObject());
                break;
            case "ambiguous":
                var action = answer["itinerary"]![0]!.AsObject();
                action.Remove("selectedOpportunity", out var row);
                row!["adviceStep"] = 1;
                answer["strategy"]!["opportunities"]!.AsArray().Add(row);
                answer["strategy"]!["opportunities"]!.AsArray().Add(row.DeepClone());
                break;
            case "missingClear":
                answer["itinerary"] = new JsonArray();
                answer.Remove("nextSteps");
                break;
            case "domain": answer["sessionReview"]!.AsObject().Remove("Economy"); break;
            case "quest": answer["journeyReview"]!["quests"]!["7"] = null; break;
            case "cost": answer["itinerary"]![0]!.AsObject().Remove("selectedOpportunity"); break;
            case "step": answer["itinerary"]![0]!["selectedOpportunity"]!["adviceStep"] = 2; break;
            case "clear": answer["nextSteps"] = "[clear]"; break;
        }
        Assert.Throws<ProtocolException>(() => AssessmentContract.Expand(answer, schema));
    }
}
