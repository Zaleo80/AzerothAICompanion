using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AssessmentContractTests
{
    [Fact]
    public void KeyedQuestDecisionsProjectOneRoleAndPreserveAllLinkedSteps()
    {
        var answer = JsonNode.Parse("""
            {"itinerary":[{"number":1},{"number":2}],"journeyReview":{"quests":{
                "7":{"role":"Primary","adviceSteps":[1,2]},
                "9":{"role":"Opportunity","adviceSteps":[2]},
                "10":{"role":"Abandon","adviceSteps":[]},"11":{"role":"Deferred","adviceSteps":[]}}}}
            """)!.AsObject();
        SessionQuestLinks.Expand(answer);
        SessionQuestLinks.ProjectSelections(answer);
        Assert.Equal("[7]", answer["planQuestIds"]!.ToJsonString());
        Assert.Equal("[9]", answer["opportunisticQuestIds"]!.ToJsonString());
        Assert.Equal("[10]", answer["abandonQuestIds"]!.ToJsonString());
        Assert.Equal("[1,2]", answer["journeyReview"]!["quests"]!["7"]!["adviceSteps"]!.ToJsonString());
    }

    [Theory]
    [InlineData("Opportunity", "Separate", false, "[]", "Deferred")]
    [InlineData("Opportunity", "Tradeoff", false, "[1]", "Deferred")]
    [InlineData("Opportunity", "Tradeoff", false, "[2]", "Opportunity")]
    [InlineData("Opportunity", "Tradeoff", false, "[1,1]", "Opportunity")]
    [InlineData("Primary", "Separate", false, "[]", "Deferred")]
    [InlineData("Primary", "Separate", true, "[]", "Primary")]
    [InlineData("Opportunity", "Shared", false, "[]", "Opportunity")]
    [InlineData("Primary", "Shared", false, "[]", "Deferred")]
    [InlineData("Primary", "Shared", true, "[]", "Primary")]
    [InlineData("Primary", "Shared", false, "[2]", "Primary")]
    [InlineData("Opportunity", "Separate", true, "[]", "Opportunity")]
    [InlineData("Primary", "MissingObservation", false, "[]", "Deferred")]
    [InlineData("Opportunity", "PublicGap", false, "[]", "Deferred")]
    [InlineData("Primary", "Inconclusive", false, "[]", "Deferred")]
    [InlineData("Primary", "MissingObservation", true, "[]", "Primary")]
    [InlineData("Primary", "MissingObservation", false, "[2]", "Primary")]
    public void QuestConsideredForLaterRemainsUnselectedWithoutChangingConflictingLinks(string role, string timing,
        bool actionLinked, string steps, string expected)
    {
        var answer = JsonNode.Parse("""
            {"itinerary":[{"number":1,"requirements":[],"opportunities":[]}],"journeyReview":{"quests":{
                "7":{"role":"Opportunity","reason":"A different stop takes a separate trip.","adviceSteps":[]}}}}
            """)!.AsObject();
        var review = answer["journeyReview"]!["quests"]!["7"]!;
        review["role"] = role;
        review["timing"] = timing;
        review["adviceSteps"] = JsonNode.Parse(steps);
        if (actionLinked) answer["itinerary"]![0]!["requirements"]!.AsArray()
            .Add(new JsonObject { ["questId"] = 7, ["phase"] = "Objective" });
        var restored = new List<string>();
        SessionQuestLinks.ProjectSelections(answer, restored);
        Assert.Equal(expected, review["role"]!.ToString());
        Assert.Equal(expected == "Opportunity" ? "[7]" : "[]", answer["opportunisticQuestIds"]!.ToJsonString());
        Assert.Equal(expected == "Primary" ? "[7]" : "[]", answer["planQuestIds"]!.ToJsonString());
        Assert.Equal(expected == "Deferred", restored.Contains("journeyReview.quests[7].role"));
        Assert.Equal(expected == "Deferred" ? "[]" : steps, review["adviceSteps"]!.ToJsonString());
    }

    [Theory]
    [InlineData("OptionalFollowUp", true)]
    [InlineData("NoHorizon", false)]
    [InlineData("MixedSteps", false)]
    [InlineData("Primary", false)]
    [InlineData("AccountedWork", false)]
    [InlineData("Noncontiguous", false)]
    [InlineData("OtherMissingStep", false)]
    [InlineData("MalformedQuest", false)]
    public void DefersOnlyAnOmittedOptionalFollowUpReferredToByTheJourney(string shape, bool deferred)
    {
        var answer = JsonNode.Parse("""
            {"itinerary":[{"number":1,"text":"Check your equipment.","requirements":[],"opportunities":[]}],
             "journeyReview":{
               "quests":{
                 "7":{"role":"Opportunity","timing":"Separate","reason":"Consider this on the next visit.",
                      "adviceSteps":[2],"benefits":{"journey":5}},
                 "9":{"role":"Deferred","timing":"Tradeoff","reason":"Keep this for later.","adviceSteps":[]}},
               "horizon":[{"disposition":"Included","adviceSteps":[1]},
                          {"disposition":"Included","adviceSteps":[2],"reason":"A separate follow-up."}]}}
            """)!.AsObject();
        var quest = answer["journeyReview"]!["quests"]!["7"]!.AsObject();
        var horizon = answer["journeyReview"]!["horizon"]!.AsArray();
        if (shape == "NoHorizon") horizon.RemoveAt(1);
        if (shape == "MixedSteps") quest["adviceSteps"] = new JsonArray(1, 2);
        if (shape == "Primary") quest["role"] = "Primary";
        if (shape == "AccountedWork") answer["itinerary"]![0]!["requirements"]!.AsArray()
            .Add(new JsonObject { ["questId"] = 7, ["phase"] = "Objective" });
        if (shape == "Noncontiguous") answer["itinerary"]![0]!["number"] = 3;
        if (shape == "OtherMissingStep") quest["adviceSteps"] = new JsonArray(3);
        if (shape == "MalformedQuest") answer["journeyReview"]!["quests"]!["9"] = true;
        var original = answer.DeepClone();
        var restored = new List<string>();
        Assert.Equal(deferred, SessionQuestLinks.DeferOmittedFollowUp(answer, restored));
        if (!deferred)
        {
            Assert.Empty(restored);
            Assert.True(JsonNode.DeepEquals(original, answer));
            return;
        }

        SessionQuestLinks.ProjectSelections(answer);
        Assert.Empty(answer["opportunisticQuestIds"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(original["itinerary"], answer["itinerary"]));
        Assert.Equal("Deferred", quest["role"]!.GetValue<string>());
        Assert.Equal("Consider this on the next visit.", quest["reason"]!.GetValue<string>());
        Assert.Equal(5, quest["benefits"]!["journey"]!.GetValue<int>());
        Assert.Empty(quest["adviceSteps"]!.AsArray());
        Assert.Equal("Deferred", horizon[1]!["disposition"]!.GetValue<string>());
        Assert.Empty(horizon[1]!["adviceSteps"]!.AsArray());
        Assert.Equal("[1]", horizon[0]!["adviceSteps"]!.ToJsonString());
    }

    [Theory]
    [InlineData("Preparation", true)]
    [InlineData("NoCheckpoint", false)]
    [InlineData("DifferentQuest", false)]
    [InlineData("Travel", false)]
    [InlineData("AccountedWork", false)]
    [InlineData("MultipleSteps", false)]
    [InlineData("UnrelatedDomain", false)]
    [InlineData("SupportingPreparation", true)]
    [InlineData("SupportingGearPreparation", true)]
    [InlineData("SupportingEquipmentOutcome", true)]
    [InlineData("SupportingGearDestination", false)]
    [InlineData("SupportingQuestWork", false)]
    [InlineData("SupportingDestination", false)]
    [InlineData("SupportingOutcome", false)]
    [InlineData("UnrelatedSupport", false)]
    [InlineData("SeparatePreparation", true)]
    [InlineData("SeparateUnknownQuest", false)]
    [InlineData("SeparateMissingLead", false)]
    [InlineData("SeparateTravel", false)]
    [InlineData("SeparateAccountedWork", false)]
    public void FocusedGroupPreparationDoesNotSelectFutureQuestWork(string shape, bool deferred)
    {
        var answer = JsonNode.Parse(
            """
            {"itinerary":[{"number":1,"text":"Arrange a group before leaving.","requiresDestination":false,
                "manualOnly":true,"requirements":[],"destinationKeys":[],"opportunities":[],"supportingOpportunities":[],
                "selectedOpportunity":{"domain":"Social","successCriteria":[],"destinationKeys":[]}}],
             "journeyReview":{"quests":{"7":{"role":"Opportunity","timing":"Shared","adviceSteps":[1]}}}}
            """)!.AsObject();
        var action = answer["itinerary"]![0]!;
        var quest = answer["journeyReview"]!["quests"]!["7"]!;
        var separate = shape.StartsWith("Separate", StringComparison.Ordinal);
        var lead = new AdviceCoverage.GroupInstanceLead("The example instance", "example/1",
            [shape is "DifferentQuest" or "SeparateUnknownQuest" ? 9 : 7], true);
        var checkpoint = separate || shape == "NoCheckpoint" ? null : lead;
        if (separate) quest["timing"] = "Separate";
        if (shape is "Travel" or "SeparateTravel") action["requiresDestination"] = true;
        if (shape is "AccountedWork" or "SeparateAccountedWork") action["selectedOpportunity"]!["successCriteria"]!.AsArray().Add(
            new JsonObject { ["questId"] = 7, ["phase"] = "Objective" });
        if (shape == "MultipleSteps") quest["adviceSteps"] = new JsonArray(1, 2);
        if (shape == "UnrelatedDomain") action["selectedOpportunity"]!["domain"] = "Quests";
        if (shape.StartsWith("Supporting", StringComparison.Ordinal) || shape == "UnrelatedSupport")
        {
            var support = JsonNode.Parse("""
                {"domain":"Dungeons","successCriteria":[],"destinationKeys":[],"outcomeCriteria":[]}
                """)!.AsObject();
            if (shape == "SupportingQuestWork")
                support["successCriteria"] = JsonNode.Parse("""[{"questId":8,"phase":"Objective"}]""");
            if (shape == "SupportingDestination") support["destinationKeys"] = new JsonArray("verified:1");
            if (shape == "SupportingOutcome") support["outcomeCriteria"] = new JsonArray(new JsonObject());
            if (shape is "SupportingGearPreparation" or "SupportingEquipmentOutcome" or "SupportingGearDestination")
                support["domain"] = "Gear";
            if (shape == "SupportingEquipmentOutcome") support["outcomeCriteria"] = JsonNode.Parse("""
                [{"id":"swap","kind":"Equipment","target":"42","amount":1,"description":"Equip the carried item."}]
                """);
            if (shape == "SupportingGearDestination") support["destinationKeys"] = new JsonArray("verified:1");
            if (shape == "UnrelatedSupport") support["domain"] = "Quests";
            action["supportingOpportunities"]!.AsArray().Add(support);
        }
        var originalAction = action.DeepClone();

        SessionQuestLinks.ProjectSelections(answer, groupCheckpoint: checkpoint,
            groupLeads: separate && shape != "SeparateMissingLead" ? [lead] : []);

        Assert.Equal(deferred ? "Deferred" : "Opportunity", quest["role"]!.GetValue<string>());
        Assert.Equal(deferred ? "[]" : "[7]", answer["opportunisticQuestIds"]!.ToJsonString());
        if (deferred) Assert.Empty(quest["adviceSteps"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(originalAction, action));
    }

    [Theory]
    [InlineData(true, "available", false, true)]
    [InlineData(false, "available", false, true)]
    [InlineData(false, "stale", false, false)]
    [InlineData(false, "available", true, false)]
    public void ObservedGroupPreparationDefersOnlyTheKnownGroupQuest(
        bool retail, string status, bool requiresDestination, bool deferred)
    {
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new(status, 1000, JsonNode.Parse("""
            {"active":[{"id":7,"requiresGroup":true},{"id":9,"requiresGroup":false}]}
            """)!.AsObject());
        var answer = JsonNode.Parse("""
            {"itinerary":[{"number":1,"text":"Arrange a group before leaving.","requiresDestination":false,
                "manualOnly":true,"requirements":[],"destinationKeys":[],"opportunities":[],"supportingOpportunities":[],
                "selectedOpportunity":{"domain":"Dungeons","successCriteria":[],"destinationKeys":[]}}],
             "journeyReview":{"quests":{
                "7":{"role":"Opportunity","timing":"Shared","adviceSteps":[1]},
                "9":{"role":"Opportunity","timing":"Shared","adviceSteps":[1]}}}}
            """)!.AsObject();
        var action = answer["itinerary"]![0]!;
        action["requiresDestination"] = requiresDestination;
        var originalAction = action.DeepClone();

        SessionQuestLinks.ProjectSelections(answer, observedGroupQuests: QuestDifficulty.ObservedGroupQuestIds(state));

        Assert.Equal(deferred ? "Deferred" : "Opportunity", answer["journeyReview"]!["quests"]!["7"]!["role"]!.ToString());
        Assert.Equal(deferred ? "[]" : "[1]", answer["journeyReview"]!["quests"]!["7"]!["adviceSteps"]!.ToJsonString());
        Assert.Equal("Opportunity", answer["journeyReview"]!["quests"]!["9"]!["role"]!.ToString());
        Assert.Equal(deferred ? "[9]" : "[7,9]", answer["opportunisticQuestIds"]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(originalAction, action));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DirectObservationReferencesUseOnlyTheSelectedEditionSnapshot(bool retail)
    {
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new("partial", 987, JsonNode.Parse("""{"active":[]}""")!.AsObject());
        var wire = JsonNode.Parse("""
            {"opportunities":[{"id":"observed","source":{"origin":"Observation","sourceId":"quests"}}]}
            """)!.AsObject();
        var proof = StrategicResponseFormat.Read(wire, state)!.Opportunities.Single().Source;
        Assert.Equal(SqliteKnowledgeStore.ClientKey(state), proof.ClientKey);
        Assert.Equal(987, proof.ObservedAt);
        Assert.Equal(RecommendationLifecycle.SectionHash(state, "quests"), proof.ContentHash);
        var source = wire["opportunities"]![0]!["source"]!;
        source["sourceId"] = "quests/active/0";
        Assert.Throws<ProtocolException>(() => StrategicResponseFormat.Read(wire, state));
        source["sourceId"] = "quests";
        state.Sections["quests"] = state.Sections["quests"] with { Status = "stale" };
        Assert.Throws<ProtocolException>(() => StrategicResponseFormat.Read(wire, state));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CurrentQuestTypesAndDraftPhasesSurviveTheBoundedRevision(bool retail)
    {
        var state=RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Journey", 10000), new("retired", "Retired", 0, Rejected: true)]
        } } };
        state.Sections["quests"]=new("partial",1000,JsonNode.Parse("""
            {"active":[
                {"id":41,"title":"Report","logHeader":"The Vault","tag":{"tagName":"Dungeon","tagID":12},"level":24,"requiresGroup":true,"readyToTurnIn":true},
                {"id":42,"title":"Collect","logHeader":123,"tag":{"tagName":"Elite","tagID":13},"level":20,"requiresGroup":true,"suggestedGroup":3},
                {"id":43,"title":"Unknown","requiresGroup":true}
            ]}
            """)!.AsObject());
        var payload=new JsonObject { ["questPlanning"]=JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state),Protocol.Json) };
        var first=new ItineraryAction("report",1,"Return to the archivist.",[new(41,"TurnIn")],true,[],[],"",[]);
        var action=new ItineraryAction("prepare",2,"Form a party.",[],true,[],["report"],"When ready",[],false);
        var member = new StrategicOpportunity("form_group", "Social", action.Text, [], [], [],
            [new("journey", 10), new("retired", 10)], [], "A group plan", null, null, 1, 0, [], [], [],
            new("Observation", "quests", SqliteKnowledgeStore.ClientKey(state)!, 1000, 0, new('0', 64)))
            { AdviceStep = 2, OutcomeCriteria = [new("bag_space", "Inventory", "free", 2, "Two free slots.")] };
        var draft=new Recommendation("Plan",[],"first",Advice:new(Itinerary:new([first,action])))
        {
            ReviewGaps = ["Verify"],
            RelatedBenefits = new() { [2] = [new("Economy", "journey")] },
            StrategyResponse = new([member, member with { Id = "group_preparation", Domain = "Dungeons" }],
                [], [], [], [], [])
        };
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
        Assert.Equal("prepare", actions[1]!["id"]!.ToString());
        Assert.Equal("When ready", actions[1]!["condition"]!.ToString());
        Assert.Equal("report", Assert.Single(actions[1]!["dependsOn"]!.AsArray())!.ToString());
        Assert.True(actions[1]!["manualOnly"]!.GetValue<bool>());
        Assert.True(actions[0]!["missingDestination"]!.GetValue<bool>());
        Assert.False(actions[1]!["missingDestination"]!.GetValue<bool>());
        Assert.Null(actions[0]!["destinationKeys"]);
        Assert.Empty(actions[0]!["benefits"]!.AsArray());
        var benefits = actions[1]!["benefits"]!.AsArray();
        Assert.Equal(new[] { "Social", "Dungeons" }, benefits.Select(benefit => benefit!["domain"]!.ToString()));
        Assert.All(benefits, benefit =>
        {
            var contribution = Assert.Single(benefit!["contributions"]!.AsArray())!;
            Assert.Equal("journey", contribution["goalId"]!.ToString());
            Assert.Equal(10, contribution["value"]!.GetValue<int>());
            Assert.Equal("free", Assert.Single(benefit["outcomes"]!.AsArray())!["target"]!.ToString());
        });
        Assert.Equal("Economy", Assert.Single(actions[1]!["relatedBenefits"]!.AsArray())!["domain"]!.ToString());
        Assert.Same(draft,AdviceCoverage.Prefer(state,draft,new("Less",[],"second",Advice:new(Itinerary:new([action])))));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CorrectionKeepsAGroundedQuestWhenItsDomainChangesAndAddsObservedWork(bool retail)
    {
        var state = RetailTests.State(retail);
        var mapId = retail ? 84 : 1453;
        var firstStep = new ItineraryAction("current", 1, "Complete the current objective.",
            [new(7, "Objective")], false, [], [], "", []);
        var nextStep = new ItineraryAction("next", 2, "Visit the next objective.",
            [new(8, "Objective")], false, [], ["current"], "", []);
        state.Sections["quests"] = new("available", 100, new()
        {
            ["active"] = new JsonArray(new JsonObject { ["id"] = 7 }, new JsonObject { ["id"] = 8 })
        });
        var observed = new MapPoi("quest:7", mapId, "First objective", "Quest", .4, .5, "Game quest map API", QuestId: 7);
        var secondPoint = observed with { Id = "quest:8", Name = "Next objective", QuestId = 8, X = .5 };
        CharacterState WithPoints(params MapPoi[] points) => state with
        {
            MapObservation = new("available", 100, new() { ["mapId"] = mapId,
                ["points"] = JsonSerializer.SerializeToNode(points, Protocol.Json) })
        };
        var opportunity = new StrategicOpportunity("first", "Quests", firstStep.Text, ["objective"],
            [], [], [new("goal", 4)], [], "Advance the quest", null, 0, 1, 0, [], firstStep.Requirements,
            new() { [77] = 1 }, new("Observation", "quests", SqliteKnowledgeStore.ClientKey(state)!, 100, 0, new('0', 64)))
            { AdviceStep = 1 };
        var relabeled = opportunity with { Id = "retained", Domain = "Outdoor" };
        var followUp = opportunity with { Id = "next", Domain = "Outdoor", AdviceStep = 2,
            SuccessCriteria = nextStep.Requirements, Dependencies = [relabeled.Id] };
        var draft = new Recommendation("Initial advice", [], "first", Advice: new(Itinerary: new([firstStep])))
        {
            ReviewGaps = ["Check availability", "Add the follow-up"],
            StrategyResponse = new([opportunity], [], [], [], [], [])
        };
        var corrected = new Recommendation("Corrected advice", [], "second", Advice: new(Itinerary: new([firstStep, nextStep])))
        {
            ReviewGaps = ["Check availability"],
            StrategyResponse = new([relabeled, followUp], [], [], [], [], [])
        };
        var captured = WithPoints(observed, secondPoint);
        Assert.Same(corrected, AdviceCoverage.Prefer(captured, draft, corrected));
        Assert.Same(draft, AdviceCoverage.Prefer(WithPoints(observed), draft, corrected));
        Assert.Same(draft, AdviceCoverage.Prefer(WithPoints(observed, secondPoint, secondPoint with { Id = "quest:8:other", X = .7 }), draft, corrected));
        Assert.Same(draft, AdviceCoverage.Prefer(captured, draft, corrected with { SelectionConflict = true }));
        Assert.Same(draft, AdviceCoverage.Prefer(captured, draft, corrected with
        {
            Advice = corrected.Advice! with { Itinerary = new([firstStep with { Condition = "Only after another objective" }, nextStep]) }
        }));
        foreach (var weakened in new[]
        {
            relabeled with { ObjectiveIds = [] },
            relabeled with { Contributions = [new("goal", 3)] },
            relabeled with { RequiredItems = new() { [77] = 2 } },
            relabeled with { SuccessCriteria = [new(7, "TurnIn")] }
        })
            Assert.Same(draft, AdviceCoverage.Prefer(captured, draft, corrected with
            {
                StrategyResponse = corrected.StrategyResponse! with { Opportunities = [weakened, followUp] }
            }));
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
    public void ExpandedCorrectionCanRetainAnObservedBenefitWithoutDuplicatingTheAction(bool retail)
    {
        var state = RetailTests.State(retail);
        var skill = new ItineraryAction("skill", 1, "Learn the observed skill.", [], true, [], [], "", [], false);
        var prepare = new ItineraryAction("prepare", 2, "Arrange the researched activity.", [], true, [], ["skill"], "", [], false);
        var proof = new StrategyProvenance("Observation", "skills", SqliteKnowledgeStore.ClientKey(state)!, 100, 0, new('A', 64));
        var main = new StrategicOpportunity("skill", "Professions", skill.Text, [], [], [], [new("goal", 2)],
            [], "Learn the skill", 60, 0, 1, 0, [], [], [], proof)
            { AdviceStep = 1, OutcomeCriteria = [new("skill", "Recipe", "7", 1, skill.Text)] };
        var supporting = main with { Id = "development", Domain = "CharacterDevelopment",
            Contributions = [new("goal", 1)] };
        var citation = new Citation("Activity", "https://example.test/activity");
        var followUp = main with { Id = "prepare", Domain = "Social", AdviceStep = 2,
            OutcomeCriteria = [], Source = proof with { Origin = "Research", Citations = [citation], SearchObserved = true } };
        var initial = new Recommendation("Initial advice", [], "first", Advice: new(Itinerary: new([skill])))
        {
            ReviewGaps = ["Check a follow-up"],
            StrategyResponse = new([main, supporting], [], [], [], [], [])
        };
        var revised = new Recommendation("Revised advice", [citation], "second", WebResearchPerformed: true,
            Advice: new(Itinerary: new([skill, prepare])))
        {
            ReviewGaps = ["Check another follow-up"],
            RelatedBenefits = new() { [1] = [new("CharacterDevelopment", "goal")] },
            StrategyResponse = new([main, followUp], [], [], [], [], [])
        };

        Assert.Same(revised, AdviceCoverage.Prefer(state, initial, revised));
        var sameDomains = revised with
        {
            StrategyResponse = new([main, supporting, followUp], [], [], [], [], [])
        };
        Assert.Same(sameDomains, AdviceCoverage.Prefer(state, initial, sameDomains));
        Assert.Same(initial, AdviceCoverage.Prefer(state, initial, sameDomains with
        {
            Advice = new(Itinerary: new([skill with { Condition = "Different prerequisite" }, prepare]))
        }));
        Assert.Same(initial, AdviceCoverage.Prefer(state, initial, revised with { RelatedBenefits = [] }));
        Assert.Same(initial, AdviceCoverage.Prefer(state, initial, revised with { Sources = [] }));
        Assert.Same(initial, AdviceCoverage.Prefer(state, initial, revised with { SelectionConflict = true }));
        Assert.Same(initial, AdviceCoverage.Prefer(state, initial, revised with
        {
            StrategyResponse = new([main with { OutcomeCriteria = [new("skill", "Recipe", "8", 1, skill.Text)] }, followUp],
                [], [], [], [], [])
        }));
        Assert.Same(initial, AdviceCoverage.Prefer(state, initial, revised with
        {
            StrategyResponse = new([main with { CostCopper = 100 }, followUp], [], [], [], [], [])
        }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ShorterCorrectionCanDropAnUnlocatedStopWithoutLosingIndependentWork(bool retail)
    {
        var state = RetailTests.State(retail);
        state.Sections["equipment"] = new("available", 1000, new() { ["itemLevel"] = 20 });
        var proof = new StrategyProvenance("Observation", "equipment", SqliteKnowledgeStore.ClientKey(state)!,
            1000, 0, RecommendationLifecycle.SectionHash(state, "equipment"));
        var check = new ItineraryAction("prepare", 1, "Check the carried spare gear.", [], true, [], [], "", [], false);
        var stop = new ItineraryAction("report", 2, "Visit the contact when in town.", [new(17, "TurnIn")], true,
            [], [], "When in town.", [], true);
        var member = new StrategicOpportunity("gear", "Gear", check.Text, [], [], [], [new("journey", 5)],
            [], "Confirm carried gear.", null, 0, 1, 0, [], [], [], proof) { AdviceStep = 1 };
        var first = new Recommendation("Initial", [], "first", Advice: new(Itinerary: new([check, stop])))
        {
            ReviewGaps = ["Verify the selected destination", "Review the next trip"],
            StrategyResponse = new([member], [], [], [], [], [])
        };
        var revised = new Recommendation("Corrected", [], "second",
            Advice: new(Itinerary: new([check with { Text = "Check your carried spare gear." }])))
        {
            ReviewGaps = ["Review the next trip"],
            StrategyResponse = first.StrategyResponse
        };
        Assert.Same(revised, AdviceCoverage.Prefer(state, first, revised, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, revised with { SelectionConflict = true }, 1001));

        var dangling = first with { Advice = new(Itinerary: new([check, stop with { DestinationKeys = ["contact"] }])) };
        Assert.Same(revised, AdviceCoverage.Prefer(state, dangling, revised, 1001));
        Assert.Contains(stop.Text, Assert.Single(TravelAdvice.RetainDeferred(state, dangling, revised, 1001)
            .Advice!.Itinerary!.DeferredTravel!));
        state.Sections["quests"] = new("available", 1000, JsonNode.Parse("""{"active":[{"id":17,"complete":true}]}""")!.AsObject());
        var groundedFirst = dangling with
        {
            WebResearchPerformed = true, Sources = [new("Contact", "https://example.test/contact")],
            MapPins = [new("contact", retail ? 84 : 1453, "Fixture contact", "Quest", .31, .54, "Fixture",
                "https://example.test/contact", QuestId: 17, QuestPhase: "TurnIn", NextStep: true)]
        };
        Assert.Same(groundedFirst, AdviceCoverage.Prefer(state, groundedFirst, revised, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, revised with
        {
            Advice = new(Itinerary: new([check with { Condition = "Only after the trip." }]))
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, revised with
        {
            StrategyResponse = new([member with { CostCopper = 100 }], [], [], [], [], [])
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, revised with
        {
            StrategyResponse = new([member with { Contributions = [new("journey", 1)] }], [], [], [], [], [])
        }, 1001));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CorrectionKeepsCapturedEvidenceAndCanAddAnIndependentGroundedStop(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Journey", 10000)]
        } } };
        var map = retail ? 84 : 1453;
        const string url = "https://example.test/locations";
        state.Sections["equipment"] = new("available", 1000, new() { ["itemLevel"] = 20 });
        var proof = new StrategyProvenance("Observation", "equipment", SqliteKnowledgeStore.ClientKey(state)!,
            1000, 0, RecommendationLifecycle.SectionHash(state, "equipment"));
        var firstStep = new ItineraryAction("practice", 1, "Practise at the targeting dummy.", [], true,
            ["dummy"], [], "", []);
        var secondStep = new ItineraryAction("visit", 2, "Visit the confirmed meeting point.", [], true,
            ["contact"], [], "", []);
        var initial = new StrategicOpportunity("initial", "Mastery", firstStep.Text, [], [], [], [new("journey", 5)],
            [], "Practise with the equipped item", 60, 0, 1, 0, ["dummy"], [], [], proof) { AdviceStep = 1 };
        var addition = initial with { Id = "visit", AdviceStep = 2, Domain = "Exploration", DestinationKeys = ["contact"] };
        state = ResearchFixture.Ground(state with
        {
            AdviceMapPins =
            [
                new("dummy", map, "Dummy", "Landmark", .3, .4, "Fixture", url, NextStep:true),
                new("contact", map, "Contact", "Landmark", .5, .6, "Fixture", url, NextStep:true)
            ]
        });
        var first = new Recommendation("Initial", [], "first", Advice: new(Itinerary: new([firstStep])))
        {
            ReviewGaps = ["Check a follow-up"],
            StrategyResponse = new([initial], [], [], [], [], [])
        };
        var replacement = new Recommendation("Expanded", [], "second", Advice: new(Itinerary: new([firstStep, secondStep])))
        {
            ReviewGaps = ["Separate unresolved fact"],
            StrategyResponse = new([initial, addition], [], [], [], [], [])
        };
        var revision = Assert.Single(AdviceCoverage.Revision(state, first, 1001).DraftActions);
        Assert.Equal("equipment", Assert.Single(revision.Benefits).ObservationSection);
        Assert.Equal("dummy", Assert.Single(revision.CapturedDestinationKeys));
        Assert.Same(replacement, AdviceCoverage.Prefer(state, first, replacement, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state with { Research = [] }, first, replacement, 1001));
        var uncached = state with { Research = [] };
        var capturedFirst = first with { CapturedResearch = state.Research };
        var capturedSecond = replacement with { CapturedResearch = state.Research };
        Assert.Equal("dummy", Assert.Single(Assert.Single(
            AdviceCoverage.Revision(uncached, capturedFirst, 1001).DraftActions).CapturedDestinationKeys));
        Assert.Same(capturedSecond, AdviceCoverage.Prefer(uncached, capturedFirst, capturedSecond, 1001));
        Assert.Same(capturedFirst, AdviceCoverage.Prefer(uncached, capturedFirst, replacement, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, replacement with
        {
            Advice = new(Itinerary: new([firstStep, secondStep with { DependsOn = [firstStep.Id] }]))
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, replacement with
        {
            StrategyResponse = new([initial with { Source = proof with { Origin = "Model" } }, addition], [], [], [], [], [])
        }, 1001));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LargerReviewDoesNotDisplaceAnIndependentVerifiedStopForAnUncoveredPriority(bool retail)
    {
        var state = WithActiveReport(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Advance the active quest", 6000), new("gear", "Use the carried gear", 4000)]
        } } };
        state.Sections["equipment"] = new("available", 1000, new() { ["itemLevel"] = 20 });
        var proof = new StrategyProvenance("Observation", "equipment", SqliteKnowledgeStore.ClientKey(state)!,
            1000, 0, RecommendationLifecycle.SectionHash(state, "equipment"));
        var prepare = new ItineraryAction("prepare", 1, "Check the carried spare gear.", [], true, [], [], "", [], false);
        var gear = new StrategicOpportunity("gear", "Gear", prepare.Text, [], [], [], [new("gear", 3000)], [],
            "Confirm carried gear.", null, 0, 1, 0, [], [], [], proof) { AdviceStep = 1 };
        var first = new Recommendation("Initial", [], "first", Advice: new(Itinerary: new([prepare])))
        {
            ReviewGaps = ["Check a follow-up"],
            StrategyResponse = new([gear], [], [], [], [], [])
        };
        var stop = new ItineraryAction("report", 2, "Visit the contact when in town.", [new(17, "Objective")], true,
            ["contact"], [], "The quest is active.", [], true);
        var pin = new MapPoi("contact", retail ? 84 : 1453, "Fixture contact", "Quest", .5, .6, "Fixture",
            "https://example.test/locations", QuestId: 17, QuestPhase: "Objective", NextStep: true);
        var source = new Citation("Fixture", pin.SourceUrl!);
        var followUp = gear with
        {
            Id = "reported", Domain = "Quests", Description = stop.Text, AdviceStep = 2,
            Contributions = [new("journey", 3000)], SuccessCriteria = stop.Requirements,
            DestinationKeys = ["contact"], Source = new("Research", "fixture", proof.ClientKey, 1000, 1100, new('A', 64), [source], true)
        };
        var second = new Recommendation("Expanded", [source], "second", WebResearchPerformed: true,
            Advice: new(Itinerary: new([prepare, stop])), MapPins: [pin])
        {
            ReviewGaps = ["Check a later follow-up", "Review another opportunity"],
            StrategyResponse = new([gear, followUp], [], [], [], [], [])
        };
        Assert.Same(second, AdviceCoverage.Prefer(state, first, second, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, second with { Sources = [] }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, second with
        {
            Advice = new(Itinerary: new([prepare, stop with { DependsOn = [prepare.Id] }]))
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, second with
        {
            StrategyResponse = new([gear, followUp with { Contributions = [new("gear", 3000)] }], [], [], [], [], [])
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, second with
        {
            StrategyResponse = new([gear with { CostCopper = 100 }, followUp], [], [], [], [], [])
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, second with
        {
            MapPins = [pin with { QuestPhase = "TurnIn" }]
        }, 1001));
    }

    private static CharacterState WithActiveReport(bool retail)
    {
        var state = RetailTests.State(retail);
        state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject { ["id"] = 17, ["title"] = "Fixture quest" });
        return state;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FocusedCorrectionKeepsObservedWorkAndAppliesVerifiedEndpointDespiteOtherReviewGaps(bool retail)
    {
        var state = WithActiveReport(retail);
        state.Sections["equipment"] = new("available", 1000, new() { ["itemLevel"] = 20 });
        var proof = new StrategyProvenance("Observation", "equipment", SqliteKnowledgeStore.ClientKey(state)!,
            1000, 0, RecommendationLifecycle.SectionHash(state, "equipment"));
        var preparation = new ItineraryAction("prepare", 1, "Check the carried spare gear.", [], true, [], [], "", [], false);
        var member = new StrategicOpportunity("gear", "Gear", preparation.Text, [], [], [], [new("journey", 5)],
            [], "Confirm carried gear.", null, 0, 1, 0, [], [], [], proof) { AdviceStep = 1 };
        var focus = new QuestAreas.DestinationLead(17, "TurnIn", "Fixture quest");
        var first = new Recommendation("Initial", [], "first", Advice: new(Itinerary: new([preparation])))
        {
            ReviewGaps = ["Check a follow-up"],
            DestinationCheckpoint = focus,
            StrategyResponse = new([member], [], [], [], [], [])
        };
        var stop = new ItineraryAction("report", 1, "Report to the contact when in town.", [new(17, "TurnIn")], true,
            ["contact"], [], "When in town.", [], true);
        var pin = new MapPoi("contact", retail ? 84 : 1453, "Fixture contact", "Quest", .5, .6, "Fixture",
            "https://example.test/locations", QuestId: 17, QuestPhase: "TurnIn", NextStep: true);
        var replacement = new Recommendation("Expanded", [new("Fixture", pin.SourceUrl!)], "second", WebResearchPerformed: true,
            Advice: new(Itinerary: new([stop, preparation with { Number = 2 }])), MapPins: [pin])
        {
            ReviewGaps = ["Review a later follow-up", "Review another opportunity"],
            StrategyResponse = new([member with { AdviceStep = 2 }], [], [], [], [], [])
        };
        Assert.Same(replacement, AdviceCoverage.Prefer(state, first, replacement, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, replacement with { Sources = [] }, 1001));
        var unlocated = stop with { Id = "unlocated", Number = 2, Requirements = [new(7, "TurnIn")], DestinationKeys = [] };
        var pending = first with
        {
            Advice = new(Itinerary: new([preparation, unlocated])),
            UnresolvedBindings = true,
            UnresolvedDestinationSteps = [2],
            DestinationCheckpoint = new(18, "TurnIn", "Another captured quest"),
            DestinationAlternative = focus
        };
        var focused = AdviceCoverage.Revision(state, pending, 1001);
        Assert.Equal(preparation.Id, Assert.Single(focused.DraftActions).Id);
        Assert.Equal(focus, focused.DestinationAlternative);
        Assert.Same(replacement, AdviceCoverage.Prefer(state, pending, replacement, 1001));
        Assert.Same(pending, AdviceCoverage.Prefer(state, pending, replacement with { Sources = [] }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, replacement with
        {
            MapPins = [pin with { QuestPhase = "Objective" }]
        }, 1001));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, replacement with
        {
            StrategyResponse = new([member with { AdviceStep = 2, CostCopper = 100 }], [], [], [], [], [])
        }, 1001));
        var withoutFocus = first with { DestinationCheckpoint = null };
        Assert.Same(withoutFocus, AdviceCoverage.Prefer(state, withoutFocus, replacement, 1001));
        var withAlternative = first with
        {
            DestinationCheckpoint = new(18, "TurnIn", "Another captured quest"),
            DestinationAlternative = focus
        };
        Assert.Same(replacement, AdviceCoverage.Prefer(state, withAlternative, replacement, 1001));
        Assert.Same(withAlternative, AdviceCoverage.Prefer(state, withAlternative, replacement with { Sources = [] }, 1001));
        Assert.Same(withAlternative, AdviceCoverage.Prefer(state, withAlternative, replacement with
        {
            MapPins = [pin with { QuestPhase = "Objective" }]
        }, 1001));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FocusedCorrectionRechecksRetainedResearchBeforeAddingDestination(bool retail)
    {
        var state = WithActiveReport(retail);
        var originalSource = new Citation("Fixture group", "https://example.test/fixture-group");
        var newSource = new Citation("Fixture contact", "https://example.test/fixture-contact");
        var proof = new StrategyProvenance("Research", "group", SqliteKnowledgeStore.ClientKey(state)!,
            1000, 0, new string('A', 64), [originalSource], true);
        var prepare = new ItineraryAction("prepare", 1, "Arrange the group before departure.", [], true, [], [], "", [], false);
        var member = new StrategicOpportunity("recruit", "Social", prepare.Text, ["objective:group"], [], [], [new("journey", 5)],
            [], "Find prospective group members.", null, 0, 1, 0, [], [], [], proof) { AdviceStep = 1 };
        var first = new Recommendation("Initial", [originalSource], "first", WebResearchPerformed: true,
            Advice: new(Itinerary: new([prepare])))
        {
            ReviewGaps = ["Check a follow-up"],
            DestinationCheckpoint = new(17, "TurnIn", "Fixture quest"),
            StrategyResponse = new([member], [], [], [], [], [])
        };
        var benefit = Assert.Single(Assert.Single(AdviceCoverage.Revision(state, first, 1001).DraftActions).Benefits);
        Assert.Equal(originalSource.Url, Assert.Single(Assert.IsType<string[]>(benefit.ResearchSourceUrls)));
        Assert.Equal("objective:group", Assert.Single(Assert.IsType<string[]>(benefit.ObjectiveIds)));
        var unverified = first with { WebResearchPerformed = false };
        Assert.Null(Assert.Single(Assert.Single(AdviceCoverage.Revision(state, unverified, 1001).DraftActions).Benefits).ResearchSourceUrls);

        var stop = new ItineraryAction("report", 2, "Report to the contact when in town.", [new(17, "TurnIn")], true,
            ["contact"], [], "When in town.", [], true);
        var pin = new MapPoi("contact", retail ? 84 : 1453, "Fixture contact", "Quest", .5, .6, "Fixture",
            newSource.Url, QuestId: 17, QuestPhase: "TurnIn", NextStep: true);
        var correction = new Recommendation("Expanded", [originalSource, newSource], "second", WebResearchPerformed: true,
            Advice: new(Itinerary: new([prepare, stop])), MapPins: [pin])
        {
            ReviewGaps = ["Review a later follow-up", "Review another opportunity"],
            StrategyResponse = new([member with { Source = proof with { ObservedAt = 1001 } }], [], [], [], [], [])
        };
        Assert.Same(correction, AdviceCoverage.Prefer(state, first, correction, 1002));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, correction with { Sources = [newSource] }, 1002));
        var expired = first with
        {
            StrategyResponse = new([member with { Source = proof with { ExpiresAt = 1001 } }], [], [], [], [], [])
        };
        Assert.Null(Assert.Single(Assert.Single(AdviceCoverage.Revision(state, expired, 1002).DraftActions).Benefits).ResearchSourceUrls);
        Assert.Same(expired, AdviceCoverage.Prefer(state, expired, correction, 1002));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, correction with
        {
            StrategyResponse = new([member with { Source = proof with { SearchObserved = false } }], [], [], [], [], [])
        }, 1002));
        Assert.Same(first, AdviceCoverage.Prefer(state, first, correction with
        {
            StrategyResponse = new([member with { ObjectiveIds = [] }], [], [], [], [], [])
        }, 1002));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CorrectionKeepsVerifiedResearchOnlyForTheUnchangedActionAndBatch(bool retail)
    {
        const string batch = "fixture";
        var state = WithActiveReport(retail);
        var originalSource = new Citation("Fixture group", "https://example.test/fixture-group");
        var newSource = new Citation("Fixture contact", "https://example.test/fixture-contact");
        var source = new StrategyProvenance("Research", "group", SqliteKnowledgeStore.ClientKey(state)!,
            1000, 0, new string('0', 64), [originalSource], true);
        var prepare = new ItineraryAction("prepare", 1, "Arrange the group before departure.", [], true, [], [], "", [], false);
        var member = new StrategicOpportunity("recruit", "Social", prepare.Text, [], [], [], [],
            [], "Find prospective group members.", null, 0, 1, 0, [], [], [], source) { AdviceStep = 1 };
        var strategy = new StrategicResponse([member], [], [], [], [], []);
        var verified = Assert.Single(StrategicValidation.BindSources(state, strategy, [originalSource], true, batch, 1000).Opportunities);
        var first = new Recommendation("Initial", [originalSource], "first", WebResearchPerformed: true,
            Advice: new(Itinerary: new([prepare])))
        {
            ReviewGaps = ["Check a follow-up."],
            DestinationCheckpoint = new(17, "TurnIn", "Fixture quest"),
            StrategyResponse = strategy,
            RevisionResearch = [verified]
        };
        var revision = AdviceCoverage.Revision(state, first, 1001);
        Assert.True(Assert.Single(Assert.Single(revision.DraftActions).Benefits).RetainVerifiedResearch);
        Assert.DoesNotContain("contentHash", JsonSerializer.Serialize(revision, Protocol.Json));
        var update = ContextTests.Update() with { BatchId = batch, RevisionRequest = revision };
        var stop = new ItineraryAction("report", 2, "Report to the contact when in town.", [new(17, "TurnIn")], true,
            ["contact"], [], "When in town.", [], true);
        var pin = new MapPoi("contact", retail ? 84 : 1453, "Fixture contact", "Quest", .5, .6, "Fixture",
            newSource.Url, QuestId: 17, QuestPhase: "TurnIn", NextStep: true);
        var incoming = new Recommendation("Expanded", [newSource], "second", WebResearchPerformed: true,
            Advice: new(Itinerary: new([prepare, stop])), MapPins: [pin])
        {
            ReviewGaps = ["Review a later follow-up", "Review another opportunity"],
            StrategyResponse = strategy with { Opportunities = [member with
                { Source = source with { Origin = "Model", SearchObserved = false, Citations = [] } }] }
        };

        Assert.Same(first, AdviceCoverage.Prefer(state, first, incoming, 1002));
        var restored = AdviceCoverage.RestoreRetainedResearch(state, update, incoming, 1002);
        Assert.Equal(verified.Source, Assert.Single(restored.StrategyResponse!.Opportunities).Source);
        Assert.Equal(newSource, Assert.Single(restored.Sources));
        Assert.Same(restored, AdviceCoverage.Prefer(state, first, restored, 1002));
        var rebound = StrategicValidation.BindSources(state, restored.StrategyResponse, restored.Sources,
            true, batch, 1002, out _, retainedResearch: restored.RevisionResearch);
        Assert.Equal(verified.Source, Assert.Single(rebound.Opportunities).Source);
        var changed = restored.StrategyResponse with { Opportunities = [verified with { CostCopper = 100 }] };
        Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state, changed, restored.Sources,
            true, batch, 1002, out _, retainedResearch: restored.RevisionResearch));

        Assert.Same(incoming, AdviceCoverage.RestoreRetainedResearch(state, update with { BatchId = "other" }, incoming, 1002));
        Assert.Same(incoming, AdviceCoverage.RestoreRetainedResearch(state, update, incoming, verified.Source.ExpiresAt));
        var differentAction = incoming with { Advice = new(Itinerary: new([prepare with { Text = "Travel now." }, stop])) };
        Assert.Same(differentAction, AdviceCoverage.RestoreRetainedResearch(state, update, differentAction, 1002));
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
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void StrategicAdviceSchemaUsesOnlyCapturedObjectiveReferences(bool retail, bool hasObjective)
    {
        const string id = "objective:starter";
        var state = RetailTests.State(retail);
        if (hasObjective) state = PlayerObjectives.Apply(state, new("Create", id, new("Finish training")), 1000);

        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));

        var strategy = schema["properties"]!["strategy"]!["properties"]!;
        var alternativeIds = strategy["opportunities"]!["items"]!["properties"]!["objectiveIds"]!;
        if (hasObjective)
            Assert.Equal(id, Assert.Single(alternativeIds["items"]!["enum"]!.AsArray())!.ToString());
        else
            Assert.Equal(0, alternativeIds["maxItems"]!.GetValue<int>());
        string[] optional = hasObjective ? ["", id] : [""];
        Assert.Equal(optional, schema["$defs"]!["optionalObjectiveReference"]!["enum"]!.AsArray()
            .Select(value => value!.GetValue<string>()));
        Assert.Equal("#/$defs/optionalObjectiveReference",
            strategy["horizons"]!["items"]!["properties"]!["objectiveId"]!["$ref"]!.ToString());
        Assert.Null(schema["$defs"]!["selected"]!["properties"]!["objectiveIds"]);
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
        var gear = fields["sessionReview"]!["properties"]!["Gear"]!["anyOf"]!.AsArray();
        Assert.Equal("#/$defs/gearReview", gear[0]!["$ref"]!.ToString());
        Assert.Equal("Excluded", gear[1]!["enum"]![0]!.ToString());
        Assert.Contains("explicitly ruled out", gear[1]!["description"]!.ToString());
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
    public void AContradictoryDomainReviewOnlyCarriesIndependentActionsIntoCorrection(bool retail)
    {
        var state = RetailTests.State(retail);
        var reply = JsonNode.Parse("""
            {"sessionReview":{"Mastery":"Excluded"},
             "independentReview":{"continuation":"Constraint"},
             "itinerary":[{"selectedOpportunity":{"domain":"Mastery"}},
                          {"selectedOpportunity":{"domain":"Gear"}}]}
            """)!.AsObject();
        var gaps = AdviceCoverage.Inspect(reply, state, true, null, 1002, out _, out _, null, out var conflicts);
        Assert.Equal(["Mastery"], conflicts);
        Assert.Contains("The draft selects Mastery work but its review excludes it.", Assert.Single(gaps));

        var actions = new List<ItineraryAction>
        {
            new("practice", 1, "Practise.", [], true, [], [], "", [], false),
            new("equip", 2, "Equip a carried accessory.", [], true, [], [], "", [], false),
            new("review", 3, "Review the practice result.", [], true, [], ["practice"], "", [], false)
        };
        StrategicOpportunity Member(string id, string domain, int step) =>
            new(id, domain, id, [], [], [], [], [], "Prepared", 0, 0, .8, 1, [], [], [],
                new("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, 1000, 0, new('A', 64))) { AdviceStep = step };
        var draft = new Recommendation("Reviewed", [], "fixture", Advice: new(Itinerary: new(actions)))
        {
            ReviewGaps = gaps, SelectionConflict = true, ConflictingReviewDomains = conflicts,
            StrategyResponse = new([Member("practice", "Mastery", 1), Member("equip", "Gear", 2),
                Member("review", "CharacterDevelopment", 3)], [], [], [], [], [])
        };
        var revision = AdviceCoverage.Revision(state, draft, 1002);
        Assert.Equal("equip", Assert.Single(revision.DraftActions).Id);
        Assert.Equal(gaps, revision.Gaps);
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

    [Theory]
    [InlineData(true, "SameStep", 2, false, true)]
    [InlineData(false, "SameStep", 2, false, true)]
    [InlineData(false, "Sequence", 3, false, true)]
    [InlineData(false, "Sequence", 2, false, false)]
    [InlineData(true, "Prerequisite", 3, false, true)]
    [InlineData(false, "Prerequisite", 2, false, false)]
    [InlineData(false, "Defer", 3, false, false)]
    [InlineData(false, "SameStep", 3, true, false)]
    public void MissingPlayablePairPrecedesOptionalHandIn(
        bool retail, string decision, int capacity, bool alreadyRepresented, bool prioritizesPair)
    {
        var state = RetailTests.State(retail) with { Preferences = new()
        {
            MaximumNextSteps = capacity,
            GoalPreferences = new() { Goals = [new("journey", "Journey", 10000)] }
        } };
        var answer = JsonNode.Parse("""
            {"sessionReview":{
               "Professions":{"decision":"Preparation","benefits":{"journey":4}},
               "Gear":{"decision":"Ready","benefits":{"journey":2}}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{"journey":"Prepare"},
               "pairs":[{"primary":"Professions","other":"Gear","decision":"SameStep"}]},
             "itinerary":[{"selectedOpportunity":{"domain":"Mastery"},"requiresDestination":false}],
             "journeyReview":{"quests":{
               "7":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":5}}}}}
            """)!.AsObject();
        answer["independentReview"]!["pairs"]![0]!["decision"] = decision;
        if (alreadyRepresented) answer["itinerary"]![0]!["selectedOpportunity"]!["domain"] = "Gear";

        var gaps = AdviceCoverage.Inspect(answer, state, true, new HashSet<int> { 7 });

        Assert.StartsWith(prioritizesPair ? "Put the chosen Professions and Gear work" : "Missing TurnIn endpoint for quest 7", gaps[0]);
        Assert.Equal(prioritizesPair, gaps.Any(gap => gap.Contains("the chosen Professions and Gear", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GroupQuestHeadersFindEditionMatchedInstanceLookupLeadsWithoutSupplyingPositions(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Prepare for dungeon content", 6000), new("gear", "Improve carried gear", 4000)]
        } } };
        var update = ContextTests.Update() with { Question = ConversationHistory.UpdateAdviceQuestion };
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var otherClient = SqliteKnowledgeStore.ClientKey(RetailTests.State(!retail))!;
        var floor = new InstanceFloorReference("fixture-run", "Fixture Run", "Dungeon", 5, 6, 1, "Lower", client);
        object Data(InstanceFloorReference reference) => retail
            ? new { instance = reference, displayMapId = 700, x = .75 }
            : new { floor = reference, displayMapId = 700, x = .75 };
        GameDataRecord Entry(string id, InstanceFloorReference reference, string sourceClient, long? expiry = null) =>
            new("instances", id, reference.Name, Data(reference), new("Fixture catalogue", sourceClient, ExpiresAt: expiry),
                700, reference.Slug, "Dungeon");
        var records = new[]
        {
            Entry("exact", floor, client),
            Entry("other-edition", floor with { Slug = "other", ClientKey = otherClient }, otherClient),
            Entry("expired", floor with { Slug = "expired" }, client, 900),
            Entry("other-floor", floor with { Floor = 2 }, client)
        };
        var payload = JsonNode.Parse("""
            {"questPlanning":{"quests":[
              {"id":10,"title":"Fixture Run: The first room","requiresGroup":true,"tag":{"tagName":"Dungeon"},"logHeader":"Dungeon"},
              {"id":11,"title":"Already ready","requiresGroup":true,"tag":{"tagName":"Dungeon"},"logHeader":"fixture run","readyToTurnIn":true},
              {"id":12,"requiresGroup":true,"tag":{"tagName":"Dungeon"},"logHeader":"Fixture Run","failed":true},
              {"id":13,"requiresGroup":true,"tag":{"tagName":"Elite"},"logHeader":"Fixture Run"},
              {"id":14,"title":"Fixture Run Annex: Optional item","requiresGroup":true,"tag":{"tagName":"Dungeon"},"logHeader":"Dungeon"}
            ]}}
            """)!.AsObject();

        AdviceCoverage.Project(payload, state, update, 1000, new(records, client, 1000));

        var lead = Assert.Single(payload["sessionBrief"]!["groupInstanceLeads"]!.AsArray())!;
        Assert.Equal("exact", lead["lookupId"]!.ToString());
        Assert.Equal(new[] { 10, 11 }, lead["questIds"]!.AsArray().Select(id => id!.GetValue<int>()));
        Assert.False(lead["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.Null(lead["displayMapId"]);
        Assert.Null(lead["x"]);

        var opening = payload["sessionBrief"]!["openingGroupResearch"]!.AsArray();
        var edition = retail ? "World of Warcraft Retail" : "WoW Forever";
        Assert.Collection(opening,
            named =>
            {
                Assert.Equal("exact", named!["instanceLookupId"]!.ToString());
                Assert.Equal($"{edition} quest 10 Fixture Run: The first room dungeon minimum level entry and group options",
                    named["searchQuery"]!.ToString());
                Assert.Null(named["displayMapId"]);
            },
            unresolved => Assert.Equal(14, unresolved!["questId"]!.GetValue<int>()));
        var excluded = state with { Preferences = state.Preferences with
        {
            GoalPreferences = state.Preferences.GoalPreferences with { HardConstraints = ["Avoid Dungeons."] }
        } };
        AdviceCoverage.Project(payload, excluded, update, 1000, new(records, client, 1000));
        Assert.Null(payload["sessionBrief"]!["openingGroupResearch"]);
        AdviceCoverage.Project(payload, state, update with { RevisionRequest = new([], []) }, 1000,
            new(records, client, 1000));
        Assert.Null(payload["sessionBrief"]!["openingGroupResearch"]);

        var ambiguous = Entry("different-instance", floor with { Slug = "different-instance" }, client);
        AdviceCoverage.Project(payload, state, update, 1000, new([.. records, ambiguous], client, 1000));
        Assert.Null(payload["sessionBrief"]!["groupInstanceLeads"]);
        Assert.Null(payload["sessionBrief"]!["openingGroupResearch"]![0]!["instanceLookupId"]);

        var compatibleLabel = Entry("unverified-build", floor, client[..client.LastIndexOf('/')] + "/1");
        AdviceCoverage.Project(payload, state, update, 1000, new([compatibleLabel], client, 1000));
        Assert.True(Assert.Single(payload["sessionBrief"]!["groupInstanceLeads"]!.AsArray())!
            ["requiresCurrentBuildVerification"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CoverageRevisionGroupsOneUnresolvedCheckpointAndKeepsValidationFailuresFirst(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
            { Goals = [new("journey", "Explore dungeons with other players", 10000)] } } };
        var answer = JsonNode.Parse("""
            {"sessionReview":{"Dungeons":{"decision":"Preparation"}},
             "journeyReview":{"quests":{
                "10":{"role":"Deferred","timing":"PublicGap","benefits":{"journey":4}},
                "11":{"role":"Deferred","timing":"PublicGap","benefits":{"journey":7}},
                "12":{"role":"Deferred","timing":"Inconclusive","benefits":{"journey":15}}
             }},
             "itinerary":[{"selectedOpportunity":{"domain":"Talents"}}]}
            """)!.AsObject();
        AdviceCoverage.GroupInstanceLead[] leads =
        [
            new("First", "first", [10], false),
            new("Second", "second", [11], true),
            new("Already investigated", "investigated", [12], false)
        ];

        var checkpoint = AdviceCoverage.GroupCheckpoint(state, answer, leads);
        Assert.Equal(leads[1], checkpoint);
        var action = new ItineraryAction("prepare", 1, "Review the talent pane.", [], false, [], [], "", [], false);
        var draft = new Recommendation("Prepare", [], "fixture", Advice: new(Itinerary: new([action])))
        {
            GroupCheckpoint = checkpoint,
            ReviewGaps = ["Check an unrelated cost.", "Verify the best follow-up."]
        };
        var revision = AdviceCoverage.Revision(state, draft);
        Assert.Equal(checkpoint, revision.GroupCheckpoint);
        Assert.Single(revision.Gaps);
        Assert.Equal(action.Text, Assert.Single(revision.DraftActions).Action);

        var validationFirst = AdviceCoverage.Revision(state, draft with { SelectionConflict = true });
        Assert.Null(validationFirst.GroupCheckpoint);
        Assert.Equal(draft.ReviewGaps, validationFirst.Gaps);

        var handIn = action with { Id = "report", Number = 2, RequiresDestination = true,
            Requirements = [new(10, "TurnIn")] };
        var laterStop = handIn with { Id = "later", Number = 3, Requirements = [new(11, "Objective")] };
        var withTravel = draft with { Advice = new(Itinerary: new([action, handIn, laterStop])) };
        var locationFirst = AdviceCoverage.Revision(state, withTravel);
        Assert.Null(locationFirst.GroupCheckpoint);
        Assert.Contains("selected step 2", Assert.Single(locationFirst.Gaps));
        Assert.Equal([1, 2, 3], locationFirst.DraftActions.Select(step => step.Number));
        Assert.Equal(handIn.Requirements, locationFirst.DraftActions[1].Requirements);
        Assert.Equal(locationFirst.Gaps, AdviceCoverage.Revision(state, withTravel with { UnresolvedBindings = true }).Gaps);
        Assert.Equal(draft.ReviewGaps, AdviceCoverage.Revision(state, withTravel with { SelectionConflict = true }).Gaps);
        Assert.Equal(draft.ReviewGaps, AdviceCoverage.Revision(state, draft with { UnresolvedBindings = true }).Gaps);

        answer["itinerary"]![0]!["selectedOpportunity"]!["domain"] = "Dungeons";
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));
        answer["itinerary"]![0]!["selectedOpportunity"]!["domain"] = "Talents";
        answer["sessionReview"]!["Dungeons"] = "Excluded";
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));

        var review = answer["sessionReview"]!.AsObject();
        review["Social"] = new JsonObject { ["decision"] = "PublicGap" };
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));
        review["Dungeons"] = new JsonObject { ["decision"] = "Tradeoff" };
        Assert.Equal(leads[1], AdviceCoverage.GroupCheckpoint(state, answer, leads));
        review["Social"]!["decision"] = "MissingObservation";
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));
        review["Social"] = "Excluded";
        review["Dungeons"]!["decision"] = "Preparation";
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));

        review["Social"] = new JsonObject { ["decision"] = "PublicGap" };
        var quests = answer["journeyReview"]!["quests"]!;
        quests["10"]!["timing"] = "MissingObservation";
        quests["11"]!["timing"] = "Tradeoff";
        Assert.Equal(leads[1], AdviceCoverage.GroupCheckpoint(state, answer, leads));
        review["Social"]!["decision"] = "Tradeoff";
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));

        review["Social"]!["decision"] = "PublicGap";
        answer["itinerary"] = new JsonArray();
        Assert.Equal(leads[1], AdviceCoverage.GroupCheckpoint(state, answer, leads));
        answer.Remove("itinerary");
        Assert.Null(AdviceCoverage.GroupCheckpoint(state, answer, leads));
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void ExistingRepairCanFocusOnAnEligibleUnlocatedObjectiveOrTurnIn(bool retail, int mapId)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { GoalPreferences = new() { Goals = [new("journey", "Journey", 10000)] } },
            Plan = new([
                new(17, "Fixture objective", "Objective", null, null, "", "", []),
                new(18, "Fixture hand-in", "TurnIn", null, null, "", "", []),
                new(19, "Failed quest", "Objective", null, null, "", "", []),
                new(20, "Premature hand-in", "TurnIn", null, null, "", "", [])
            ], 1000)
        };
        state.Sections["quests"] = new("available", 1000, JsonNode.Parse("""
            {"active":[{"id":17,"readyToTurnIn":false},{"id":18,"readyToTurnIn":true},
                       {"id":19,"failed":true},{"id":20,"readyToTurnIn":false}]}
            """)!.AsObject());
        var answer = JsonNode.Parse("""
            {"sessionReview":{"Mastery":{"decision":"Preparation","benefits":{"journey":1}}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{"journey":"Prepare"}},
             "itinerary":[{"text":"Inspect carried supplies.","requiresDestination":false}],
             "journeyReview":{"quests":{
                "17":{"role":"Deferred","timing":"PublicGap","benefits":{"journey":8}},
                "18":{"role":"Deferred","timing":"Separate","benefits":{"journey":4}},
                "19":{"role":"Deferred","timing":"PublicGap","benefits":{"journey":100}},
                "20":{"role":"Deferred","timing":"PublicGap","benefits":{"journey":100}}
             }}}
            """)!.AsObject();
        QuestAreas.DestinationLead? Focus(CharacterState current)
        {
            AdviceCoverage.Inspect(answer, current, true, null, 1002, out var checkpoint);
            return checkpoint;
        }

        var objective = new QuestAreas.DestinationLead(17, "Objective", "Fixture objective");
        Assert.Equal(objective, Focus(state));
        answer["sessionReview"]!["Gear"] = JsonNode.Parse("""
            {"decision":"Ready","benefits":{"journey":1}}
            """);
        answer["independentReview"]!["pairs"] = JsonNode.Parse("""
            [{"primary":"Mastery","other":"Gear","decision":"SameStep"}]
            """);
        var pairedGaps = AdviceCoverage.Inspect(answer, state, true, null, 1002, out var pairedCheckpoint);
        Assert.Contains("Put the chosen Mastery and Gear work", pairedGaps[0]);
        Assert.Equal(objective, pairedCheckpoint);
        answer["independentReview"]!.AsObject().Remove("pairs");
        var marker = new MapPoi("marker", mapId, "Observed fixture", "Quest", .4, .5,
            "AI research", "https://example.com/objective", QuestId: 17, QuestPhase: "Objective");
        var supported = ResearchFixture.Ground(state with { AdviceMapPins = [marker] });
        Assert.Equal(new QuestAreas.DestinationLead(18, "TurnIn", "Fixture hand-in"), Focus(supported));
        Assert.Equal(objective, Focus(supported with { Research = [] }));
        var action = new ItineraryAction("supplies", 1, "Inspect carried supplies.", [], false, [], [], "", [], false);
        var draft = new Recommendation(action.Text, [], "fixture", Advice: new(Itinerary: new([action])))
            { ReviewGaps = ["Check preparation"], DestinationCheckpoint = objective };
        var revision = AdviceCoverage.Revision(state, draft, 1002);
        Assert.Equal(objective, revision.DestinationCheckpoint);
        var edition = retail ? "World of Warcraft Retail" : "WoW Forever";
        Assert.Equal($"{edition} quest 17 Fixture objective objective location coordinates", revision.DestinationSearchQuery);
        var handIn = AdviceCoverage.Revision(state, draft with { DestinationCheckpoint = Focus(supported) }, 1002);
        Assert.Equal($"{edition} quest 18 Fixture hand-in turn-in NPC coordinates", handIn.DestinationSearchQuery);
        Assert.Single(revision.Gaps);
        Assert.Null(AdviceCoverage.Revision(state, draft with { SelectionConflict = true }, 1002).DestinationCheckpoint);

        var group = new AdviceCoverage.GroupInstanceLead("Fixture group", "fixture", [21], false);
        var withGroup = draft with { GroupCheckpoint = group };
        var combined = AdviceCoverage.Revision(state, withGroup, 1002);
        Assert.Equal(group, combined.GroupCheckpoint);
        Assert.Equal(objective, combined.DestinationCheckpoint);
        Assert.Equal(revision.DestinationSearchQuery, combined.DestinationSearchQuery);
        Assert.Contains("independent leads", combined.Gaps[^1]);
        Assert.Equal(action.Text, Assert.Single(combined.DraftActions).Action);

        var sharedGroup = group with { QuestIds = [objective.QuestId] };
        var shared = AdviceCoverage.Revision(state, withGroup with { GroupCheckpoint = sharedGroup }, 1002);
        Assert.Equal(sharedGroup, shared.GroupCheckpoint);
        Assert.Equal(objective, shared.DestinationCheckpoint);
        Assert.Contains("group conditions", shared.Gaps[^1]);

        var oneSlot = state with { Preferences = state.Preferences with { MaximumNextSteps = 2 } };
        var groupOnly = AdviceCoverage.Revision(oneSlot, withGroup, 1002);
        Assert.Equal(group, groupOnly.GroupCheckpoint);
        Assert.Null(groupOnly.DestinationCheckpoint);
        Assert.Null(groupOnly.DestinationSearchQuery);
        Assert.Single(groupOnly.Gaps);

        var unresolved = AdviceCoverage.Revision(state, withGroup with { UnresolvedBindings = true }, 1002);
        Assert.Null(unresolved.GroupCheckpoint);
        Assert.Null(unresolved.DestinationCheckpoint);
        Assert.Equal(draft.ReviewGaps, unresolved.Gaps);

        answer["sessionReview"]!["Quests"] = "Excluded";
        Assert.Null(Focus(state));
        answer["sessionReview"]!.AsObject().Remove("Quests");
        answer["itinerary"]![0]!["requiresDestination"] = true;
        Assert.Null(Focus(state));
        answer["itinerary"] = new JsonArray();
        Assert.Equal(objective, Focus(state));
        answer.Remove("itinerary");
        Assert.Null(Focus(state));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingRepairCanCheckASecondLocalObjectiveWithoutSearchingForPrivateProgress(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { GoalPreferences = new() { Goals = [new("journey", "Local quest progress", 10000)] } },
            Plan = new([new(17, "Progressed objective", "Objective", null, null, "", "", []),
                new(18, "Second objective", "Objective", null, null, "", "", []),
                new(19, "Unknown objective", "Objective", null, null, "", "", []),
                new(20, "Other eligible objective", "Objective", null, null, "", "", [])], 1000)
        };
        state.Sections["quests"] = new("available", 1000, JsonNode.Parse("""
            {"active":[{"id":17,"objectives":[{"type":"monster","numFulfilled":2,"numRequired":5}]},
                       {"id":18,"objectives":[{"type":"monster","numFulfilled":1,"numRequired":4}]},
                       {"id":19},{"id":20}]}
            """)!.AsObject());
        var answer = JsonNode.Parse("""
            {"sessionReview":{"Mastery":{"decision":"Preparation","benefits":{"journey":1}}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{"journey":"Prepare"}},
             "itinerary":[{"text":"Inspect carried supplies.","requiresDestination":false}],
             "journeyReview":{"quests":{
                "17":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":8}},
                "18":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":7}},
                "19":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":100}},
                "20":{"role":"Deferred","timing":"Separate","benefits":{"journey":6}}}}}
            """)!.AsObject();
        var locality = JsonNode.Parse("""
            [{"candidates":[{"id":17,"phase":"Objective"},{"id":18,"phase":"Objective"},{"id":19,"phase":"Objective"}]}]
            """)!.AsArray();
        var gaps = AdviceCoverage.Inspect(answer, state, true, null, 1002, out var first, out var alternative, locality);
        Assert.Equal(17, first?.QuestId);
        Assert.Equal(18, alternative?.QuestId);
        var draft = new Recommendation("Reviewed", [], "fixture")
            { ReviewGaps = gaps, DestinationCheckpoint = first, DestinationAlternative = alternative };
        var revision = AdviceCoverage.Revision(state, draft, 1002);
        Assert.Equal(first, revision.DestinationCheckpoint);
        Assert.Equal(alternative, revision.DestinationAlternative);
        Assert.Contains("quest 18 Second objective objective location", revision.DestinationAlternativeSearchQuery);
        var combined = AdviceCoverage.Revision(state, draft with
        {
            GroupCheckpoint = new("Fixture group", "fixture", [21], false)
        }, 1002);
        Assert.Null(combined.DestinationAlternative);
        answer["itinerary"]![0]!["requiresDestination"] = true;
        answer["itinerary"]![0]!["destinationKeys"] = new JsonArray();
        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var fromUnbound, out var backupFromUnbound, locality);
        Assert.Equal(first, fromUnbound);
        Assert.Equal(alternative, backupFromUnbound);
        answer["sessionReview"]!["Quests"] = new JsonObject { ["decision"] = "MissingObservation" };
        answer["journeyReview"]!["quests"]!["17"]!["timing"] = "Tradeoff";
        answer["journeyReview"]!["quests"]!["18"]!["timing"] = "Tradeoff";
        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var fromTradeoff, out var backupFromTradeoff, locality);
        Assert.Equal(first, fromTradeoff);
        Assert.Equal(alternative, backupFromTradeoff);
        answer["itinerary"]![0]!["requiresDestination"] = false;

        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var withoutLocality, out var noAlternative);
        Assert.Equal(20, withoutLocality?.QuestId);
        Assert.Null(noAlternative);

        // Only a captured goal can promote a nearby lead, and the lead must match the quest phase.
        answer["independentReview"]!["localQuestPriority"] = "journey";
        answer["journeyReview"]!["quests"]!["20"]!["benefits"]!["journey"] = 100;
        locality[0]!["candidates"]![1]!["phase"] = "TurnIn";
        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var preferred, out var distantFallback, locality);
        Assert.Equal(17, preferred?.QuestId);
        Assert.Equal(20, distantFallback?.QuestId);

        answer["independentReview"]!["localQuestPriority"] = "uncaptured";
        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var ordinary, out var ordinaryBackup, locality);
        Assert.Equal(20, ordinary?.QuestId);
        Assert.Null(ordinaryBackup);

        var cappedLocalPlan = state with { Plan = state.Plan with
        {
            Steps = state.Plan.Steps.Where(step => step.QuestId != 18).ToList()
        } };
        var namedLocality = locality.DeepClone().AsArray();
        namedLocality[0]!["candidates"]![0]!["title"] = "Progressed objective";
        namedLocality[0]!["candidates"]![1]!["title"] = "Second objective";
        namedLocality[0]!["candidates"]![1]!["phase"] = "Objective";
        AdviceCoverage.Inspect(answer, cappedLocalPlan, true, null, 1002, out var fromObservedWork,
            out var alternativeOutsidePlan, namedLocality);
        Assert.Equal(17, fromObservedWork?.QuestId);
        Assert.Equal(18, alternativeOutsidePlan?.QuestId);

        answer["independentReview"]!["localQuestPriority"] = "";
        answer["sessionReview"]!["Quests"]!["decision"] = "Tradeoff";
        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var missedGoal, out var secondary, locality);
        Assert.Equal(17, missedGoal?.QuestId);
        Assert.Equal(20, secondary?.QuestId);

        answer["itinerary"]![0]!["selectedOpportunity"] = JsonNode.Parse("""
            {"domain":"Gear","contributions":[{"goalId":"journey","value":10}],"source":{"origin":"Observation"}}
            """);
        AdviceCoverage.Inspect(answer, state, true, null, 1002, out var coveredGoal, out var coveredAlternate, locality);
        Assert.Equal(20, coveredGoal?.QuestId);
        Assert.Null(coveredAlternate);

        answer["itinerary"]![0]!.AsObject().Remove("selectedOpportunity");
        answer["sessionReview"]!.AsObject().Remove("Mastery");
        answer["journeyReview"]!["quests"]!["20"]!["timing"] = "Tradeoff";
        Assert.Empty(AdviceCoverage.Inspect(answer, state, true, null, 1002, out var noCorrection, out _, locality));
        Assert.Null(noCorrection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingRevisionPrioritizesOnlyOneConfirmedReadyHandInWithoutAMarker(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("journey", "Journey", 10000)]
        } } };
        state.Sections["quests"] = new("available", 1000, JsonNode.Parse("""
            {"active":[{"id":10,"readyToTurnIn":true},{"id":11,"complete":true},
                       {"id":12,"readyToTurnIn":false},{"id":13,"readyToTurnIn":true}]}
            """)!.AsObject());
        var areas = JsonSerializer.SerializeToNode(QuestAreas.Context(state, 1000), Protocol.Json)!;
        var ready = areas["handInsWithoutMarker"]!.AsArray().Select(id => id!.GetValue<int>()).ToHashSet();
        Assert.Equal([10, 11, 13], ready.Order());
        var answer = JsonNode.Parse("""
            {"sessionReview":{"Mastery":{"decision":"Preparation","benefits":{"journey":1}}},
             "independentReview":{"continuation":"Constraint","goalCoverage":{"journey":"Prepare"}},
             "itinerary":[{"text":"Inspect carried supplies.","requiresDestination":false}],
             "journeyReview":{"quests":{
                "10":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":2}},
                "11":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":5}},
                "12":{"role":"Deferred","timing":"MissingObservation","benefits":{"journey":9}},
                "13":{"role":"Deferred","timing":"Inconclusive","benefits":{"journey":10}}
             }}}
            """)!.AsObject();

        var gaps = AdviceCoverage.Inspect(answer, state, true, ready);
        Assert.Equal(2, gaps.Length);
        Assert.Contains("Missing TurnIn endpoint for quest 11", gaps[0]);
        Assert.Contains("map, coordinates and access are unverified", gaps[0]);
        Assert.Contains("Mastery", gaps[1]);

        answer["itinerary"]![0]!["requiresDestination"] = true;
        Assert.Contains("Mastery", Assert.Single(AdviceCoverage.Inspect(answer, state, true, ready)));
        answer["itinerary"]![0]!["requiresDestination"] = false;
        answer["sessionReview"]!.AsObject().Clear();
        Assert.Empty(AdviceCoverage.Inspect(answer, state, true, ready));
        answer["sessionReview"]!["Mastery"] = JsonNode.Parse("""{"decision":"Preparation"}""");
        answer["sessionReview"]!["Quests"] = "Excluded";
        Assert.Contains("Mastery", Assert.Single(AdviceCoverage.Inspect(answer, state, true, ready)));
    }

    [Fact]
    public void SeparateQuestStopsKeepTheirOwnGoalScoresAndRespectThePlayersLimit()
    {
        var profile = new GoalPreferenceProfile { Goals = [new("journey", "Journey", 6000), new("story", "Story", 4000)] };
        var quests = JsonNode.Parse("""
            {"10":{"role":"Deferred","timing":"Shared","benefits":{"journey":0,"story":60}},
             "11":{"role":"Deferred","timing":"Separate","benefits":{"journey":50,"story":0}},
             "12":{"role":"Deferred","timing":"Excluded","benefits":"Excluded"},
             "13":{"role":"Deferred","timing":"Prerequisite","benefits":{"journey":95,"story":40}},
             "14":{"role":"Deferred","timing":"Separate","benefits":{"journey":0,"story":0}}}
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
        foreach (var variant in schema["$defs"]!["goals"]!["anyOf"]!.AsArray())
        {
            var decision = variant!["properties"]!;
            var disposition = decision["disposition"]!["enum"]![0]!.GetValue<string>();
            Assert.DoesNotMatch(decision["reason"]!["pattern"]!.GetValue<string>(), " ");
            Assert.DoesNotMatch(decision["nextMilestone"]!["pattern"]!.GetValue<string>(), " ");
            var condition = decision["reconsiderWhen"]!["pattern"]?.GetValue<string>();
            if (disposition is "Deferred" or "Blocked")
            {
                Assert.NotNull(condition);
                Assert.DoesNotMatch(condition, " ");
                Assert.Matches(condition, "When the quest log confirms readiness.");
            }
            else Assert.Null(condition);
        }
        Assert.Null(fields["independentReview"]!["properties"]!["available"]);
        var quest = schema["$defs"]!["quests"]!;
        Assert.Contains(quest["required"]!.AsArray(), item => item!.ToString() == "benefits");
        Assert.Contains(quest["required"]!.AsArray(), item => item!.ToString() == "timing");
        Assert.Equal(new[] { "craft", "journey" }, quest["properties"]!["benefits"]!["anyOf"]![0]!["required"]!
            .AsArray().Select(v => v!.ToString()));
        var answer = Reply(state, 1000);
        foreach (var domain in StrategicOpportunities.Domains)
        {
            var definition = domain == "Gear" ? "#/$defs/gearReview" : "#/$defs/domainReview";
            Assert.Equal(definition, fields["sessionReview"]!["properties"]![domain]!["anyOf"]![0]!["$ref"]!.ToString());
            answer["sessionReview"]![domain] = domain == "Quests" ? JsonValue.Create("Excluded") : new JsonObject { ["decision"]="Tradeoff", ["basis"]="Current eligibility checked.", ["candidate"]="Use available supplies.",
                ["benefits"]=domain=="Professions" ? JsonNode.Parse("""{"craft":35,"journey":0}""") : JsonNode.Parse("""{"craft":0,"journey":0}""") };
        }
        Assert.Equal(GameplayCatalog.ReviewKeys.Count, fields["sessionReview"]!["required"]!.AsArray().Count);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GearDecisionPublishesOnlyItsPlayerAdviceWithoutCreatingAnAction(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { GoalPreferences = new() { Goals =
                [new("journey", "Local progress", 6000), new("gear", "Choose from carried gear", 4000)] } }
        };
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        ResearchCheck.AddSchema(schema, deriveAdviceMode: true);
        Assert.Null(schema["properties"]!["gearAdvice"]);
        var required = schema["$defs"]!["gearReview"]!["required"]!.AsArray();
        Assert.Contains(required, key => key!.ToString() == "playerAdvice");
        Assert.Contains(required, key => key!.ToString() == "decisionSource");

        var answer = Reply(state, 1000);
        answer.Remove("gearAdvice");
        answer["nextSteps"] = "[clear]";
        answer["itinerary"] = new JsonArray();
        answer["journeyReview"]!["horizon"] = new JsonArray();
        foreach (var (_, row) in answer["strategicReview"]!["goals"]!.AsObject())
        {
            row!["disposition"] = "Deferred";
            row["adviceSteps"] = new JsonArray();
            row["reconsiderWhen"] = "When another alternative becomes available.";
        }
        const string note = "Keep the equipped shield for now. The carried off-hand gives spell power but no armour.";
        foreach (var domain in StrategicOpportunities.Domains)
            answer["sessionReview"]![domain] = new JsonObject
            {
                ["decision"] = "Tradeoff", ["decisionSource"] = 0, ["basis"] = "Do not show this internal comparison.",
                ["candidate"] = "Compare observed gear.", ["benefits"] = new JsonObject { ["gear"] = 0, ["journey"] = 0 }
            };
        answer["sessionReview"]!["Gear"]!["playerAdvice"] = note;

        var missingNote = answer.DeepClone().AsObject();
        missingNote["sessionReview"]!["Gear"]!["playerAdvice"] = true;
        AssessmentContract.Expand(missingNote, schema);
        Assert.Equal("", missingNote["gearAdvice"]!.ToString());

        var excludedGear = answer.DeepClone().AsObject();
        excludedGear["sessionReview"]!["Gear"] = "Excluded";
        AssessmentContract.Expand(excludedGear, schema);
        Assert.Equal("[clear]", excludedGear["gearAdvice"]!.ToString());

        AssessmentContract.Expand(answer, schema);
        var (_, advice) = AdviceFormat.Parse(answer);
        Assert.Equal(note, advice.Gear);
        Assert.Equal("[clear]", advice.NextSteps);
        Assert.Empty(answer["itinerary"]!.AsArray());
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GameplayWireReviewPreservesSelectedWorkAndOriginalEvidence(bool retail)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var reply = Reply(state, update.ObservedAt);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, update.ObservedAt));
        GameplayAssessment.Bind(schema, state, update.ObservedAt, new());
        var review = GameplayAssessmentTests.Review(schema)["sessionReview"]!.DeepClone();
        review["G06"]!["Professions"]!["decision"] = "Ready";
        review["G07"]!["Gear"]!["playerAdvice"] = "Keep your current equipment.";
        reply["sessionReview"] = review;
        var selected = reply["itinerary"]![0]!["selectedOpportunity"]!;
        selected["elementId"] = "Professions";
        selected["activityId"] = null;
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        var logs = new List<LlmCommunication>();
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: logs.Add)
            .RecommendAsync(state, update, default);
        Assert.Single(rpc.Calls, c => c.Method == "turn/start");
        Assert.Equal("Keep your current equipment.", result.Advice!.Gear);
        var work = Assert.Single(result.StrategyResponse!.Opportunities, o => o.AdviceStep == 1);
        Assert.Equal("Professions", work.ElementId);
        Assert.Equal(55L, work.CostCopper);
        Assert.Equal(3, work.RequiredItems[42]);
        var metrics = JsonSerializer.Deserialize<TurnMetrics>(Assert.Single(logs, l => l.Stage == "Model metrics").Detail, Protocol.Json)!;
        Assert.Equal(GameplayCatalog.ReviewKeys.Count, metrics.Links!.Reviewed.Count);
    }

    [Fact]
    public void OriginalNineteenKeyReviewRequiresItsOriginalSchema()
    {
        var state = RetailTests.State();
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var old = Reply(state, 1000);
        foreach (var key in GameplayCatalog.ReviewKeys.Except(GameplayCatalog.LegacyKeys))
            old["sessionReview"]!.AsObject().Remove(key);
        Assert.Throws<ProtocolException>(() => AssessmentContract.Expand(old.DeepClone().AsObject(), schema));
        var review = schema["properties"]!["sessionReview"]!;
        foreach (var key in GameplayCatalog.ReviewKeys.Except(GameplayCatalog.LegacyKeys))
            review["properties"]!.AsObject().Remove(key);
        review["required"] = JsonSerializer.SerializeToNode(GameplayCatalog.LegacyKeys);
        AssessmentContract.Expand(old, schema);
        Assert.Equal(19, old["sessionReview"]!.AsObject().Count);
        Assert.Equal("1. Check materials.", old["nextSteps"]!.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GameplayGapsUseOneExistingTurnWithEditionSpecificProof(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Interests = [new("G05", 3, "Rated arena") { ElementId = "RatedArenas" },
                new("G13", 2, "Visit the faire") { ElementId = "DarkmoonFaire" },
                new("G06", 1, "Deliver crates") { ElementId = "SupplyCrates" }]
        } } };
        if (!retail) state.Sections["client"].Data!["build"] = "71619";
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var facts = new JsonObject
        {
            ["clientKey"] = client, ["observedAt"] = 100, ["regionId"] = 3,
            ["achievements"] = JsonNode.Parse("""[{"id":85,"completed":true,"earnedByMe":false}]"""),
            ["unused"] = "PRIVATE_PAYLOAD"
        };
        state.Sections["activities"] = new("partial", 100, new() { ["gameplay"] = facts });
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId,
            Sections = state.Sections };
        var reply = Reply(state, update.ObservedAt);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, update.ObservedAt));
        GameplayAssessment.Bind(schema, state, update.ObservedAt, new());
        var review = GameplayAssessmentTests.Review(schema)["sessionReview"]!.DeepClone();
        review["G06"]!["Professions"]!["decision"] = "Ready";
        review["G07"]!["Gear"]!["playerAdvice"] = "Keep your current equipment.";
        reply["sessionReview"] = review;
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        await new ChatGptAdvisor(rpc, "fixture", "fixture", clock: new ResearchFixture.Clock(1001))
            .RecommendAsync(state, update, default);
        var turn = Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters;
        var input = turn["input"]![0]!["text"]!.GetValue<string>();
        Assert.DoesNotContain("PRIVATE_PAYLOAD", input);
        var evidence = JsonNode.Parse(input)!["gameplayEvidence"]!;
        Assert.Equal(client, evidence["client"]!.ToString());
        Assert.NotNull(evidence["publicLeads"]!["urls"]![retail ? "R9" : "F11"]);
        Assert.Equal(retail, evidence["signals"]!.AsArray().Any(s => s!["evidence"]!.ToString() == "Account credit only"));
        Assert.DoesNotContain(evidence["signals"]!.AsArray(), s => s!["kind"]!.ToString() == "Completion");
        var groups = turn["outputSchema"]!["properties"]!["sessionReview"]!["properties"]!;
        var restricted = groups[retail ? "G06" : "G05"]!["properties"]!["elements"]!["properties"]!;
        Assert.Equal(retail ? "OnHold" : "Unavailable", restricted[retail ? "SupplyCrates" : "RatedArenas"]!["enum"]![0]!.ToString());
        Assert.NotNull(turn["outputSchema"]!["$defs"]!["selected"]!["properties"]!["gameplayCheck"]);
    }

    [Theory]
    [InlineData(true, "candidate")]
    [InlineData(false, "basis")]
    public void DomainLimitsCountUnicodeScalarsAndIdentifyTheInvalidField(bool retail, string field)
    {
        var state = RetailTests.State(retail);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        GameplayAssessment.Bind(schema, state, 1000, new());
        var answer = Reply(state, 1000);
        answer["sessionReview"] = GameplayAssessmentTests.Review(schema)["sessionReview"]!.DeepClone();
        var boundary = new string('a', 159) + "\U0001D7E3";
        Assert.Equal(161, boundary.Length);
        answer["sessionReview"]!["G01"]!["Talents"]![field] = boundary;
        GameplayAssessment.Unpack(answer, schema);
        AssessmentContract.Expand(answer.DeepClone().AsObject(), schema);
        foreach (var invalid in new[] { boundary + "b", "   " })
        {
            var broken = answer.DeepClone().AsObject();
            broken["sessionReview"]!["Talents"]![field] = invalid;
            var error = Assert.Throws<ProtocolException>(() => AssessmentContract.Expand(broken, schema));
            Assert.Contains($"sessionReview.Talents.{field}", error.Message);
        }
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
    [InlineData(true, "focused", true)]
    [InlineData(false, "focused", true)]
    [InlineData(false, "general", false)]
    [InlineData(true, "initial", false)]
    public async Task DestinationCorrectionWritesTheRetainedItineraryBeforeReviews(bool retail, string request, bool first)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var action = new ItineraryAction("materials", 1, "Check materials.", [], true, [], [], "", [], false);
        var draft = new Recommendation(action.Text, [], "fixture", Advice: new(Itinerary: new([action])))
        {
            ReviewGaps = ["Check a follow-up."],
            DestinationCheckpoint = request == "focused" ? new(7, "TurnIn", "Fixture") : null
        };
        if (request != "initial")
            update = update with { RevisionRequest = AdviceCoverage.Revision(state, draft, update.ObservedAt) };
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = Reply(state, update.ObservedAt).ToJsonString() };
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        var schema = Assert.Single(rpc.Calls, call => call.Method == "turn/start").Parameters["outputSchema"]!;
        var fields = schema["properties"]!.AsObject();
        Assert.Equal(first, fields.First(field => field.Key != "sources").Key == "itinerary");
        if (first)
        {
            Assert.Equal(1, fields["itinerary"]!["minItems"]!.GetValue<int>());
            Assert.Equal("itinerary", schema["required"]!.AsArray().First(field => field!.ToString() != "sources")!.ToString());
            Assert.Contains("Keep each benefit on its existing action", fields["itinerary"]!["description"]!.ToString());
        }
        Assert.Equal(action.Text, Assert.Single(result.Advice!.Itinerary!.Actions).Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdvisorKeepsTheEmittedStepAndFlagsTheOmittedOptionalFollowUp(bool retail)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var answer = Reply(state, update.ObservedAt);
        var preparation = answer["itinerary"]![0]!["selectedOpportunity"]!;
        preparation["costCopper"] = 0;
        preparation["requiredItems"] = new JsonArray();
        var quest = answer["journeyReview"]!["quests"]!["7"]!;
        quest["role"] = "Opportunity";
        quest["timing"] = "Separate";
        quest["adviceSteps"] = new JsonArray(2);
        answer["journeyReview"]!["horizon"]!.AsArray().Add(JsonNode.Parse("""
            {"stage":"Separate follow-up","disposition":"Included","adviceSteps":[2],
             "condition":"Check access.","reason":"Consider this later.","sourceUrls":[]}
            """));
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() };
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
        Assert.Contains(result.ReviewGaps, gap => gap.Contains("optional follow-up", StringComparison.Ordinal));
        Assert.False(result.SelectionConflict);
        Assert.Equal("1. Check materials.", result.Advice!.NextSteps);
        Assert.Equal("Deferred", Assert.Single(result.Advice.JourneyReview!.Quests).Role);
        Assert.Equal("Deferred", result.Advice.JourneyReview.Horizon[1].Disposition);
        Assert.Empty(result.OpportunisticQuestIds ?? []);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdvisorDefersAnUnissuedGoalLinkWhileRetainingIssuedWork(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("preparation", "Prepare for a session", 5000), new("story", "Advance the story", 5000)]
        } } };
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var answer = Reply(state, update.ObservedAt);
        var goals = answer["strategicReview"]!["goals"]!;
        goals["weighted:preparation"]!["adviceSteps"] = new JsonArray(1, 2);
        goals["weighted:story"]!["adviceSteps"] = new JsonArray(2);
        var advisor = new ChatGptAdvisor(new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() }, "fixture", "fixture");
        var result = await advisor.RecommendAsync(state, update, default);
        Assert.Equal("1. Check materials.", result.Advice!.NextSteps);
        var review = result.Advice.StrategicReview!;
        Assert.Equal([1], review.Goals.Single(goal => goal.IntentionId == "weighted:preparation").AdviceSteps);
        var deferred = review.Goals.Single(goal => goal.IntentionId == "weighted:story");
        Assert.Equal("Deferred", deferred.Disposition);
        Assert.Empty(deferred.AdviceSteps);
        Assert.Contains("evidenced follow-up", deferred.ReconsiderWhen);

        goals["weighted:story"]!["adviceSteps"] = new JsonArray(3);
        var invalid = new ChatGptAdvisor(new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() }, "fixture", "fixture");
        await Assert.ThrowsAsync<RecommendationRejectedException>(() => invalid.RecommendAsync(state, update, default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdvisorDefersAnUnissuedFirstGoalLinkInAnExplicitlyEmptyPlan(bool retail)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("preparation", "Prepare for a session", 10000)]
        } } };
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var answer = Reply(state, update.ObservedAt);
        answer["nextSteps"] = "[clear]";
        answer["itinerary"] = new JsonArray();
        answer["strategy"]!["opportunities"] = new JsonArray();
        answer["journeyReview"]!["horizon"]![0]!["disposition"] = "Deferred";
        answer["journeyReview"]!["horizon"]![0]!["adviceSteps"] = new JsonArray();
        var goal = answer["strategicReview"]!["goals"]!["weighted:preparation"]!;
        goal["adviceSteps"] = new JsonArray(1);
        var advisor = new ChatGptAdvisor(new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() }, "fixture", "fixture");
        var result = await advisor.RecommendAsync(state, update, default);
        Assert.Empty(result.Advice!.Itinerary!.Actions);
        var deferred = Assert.Single(result.Advice.StrategicReview!.Goals);
        Assert.Equal("Deferred", deferred.Disposition);
        Assert.Empty(deferred.AdviceSteps);
        Assert.Equal("The response did not include an evidenced action for this goal.", deferred.Reason);

        goal["adviceSteps"] = new JsonArray(2);
        var invalid = new ChatGptAdvisor(new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() }, "fixture", "fixture");
        await Assert.ThrowsAsync<RecommendationRejectedException>(() => invalid.RecommendAsync(state, update, default));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ADeclaredPrerequisiteStepIgnoresAnEchoOfTheSameDependency(bool retail, bool actionOnly)
    {
        var state = RetailTests.State(retail);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var response = Reply(state, 1000);
        var actions = response["itinerary"]!.AsArray();
        var first = actions[0]!;
        first["id"] = "gather-materials";
        first["selectedOpportunity"]!.AsObject().Remove("objectiveIds");
        var next = first.DeepClone();
        next["id"] = "report";
        next["number"] = 2;
        next["text"] = "Report after checking materials and bag space.";
        next["dependsOn"] = new JsonArray("gather-materials");
        var selected = next["selectedOpportunity"]!;
        selected["id"] = "report-activity";
        selected["dependencies"] = actionOnly ? new JsonArray() : new JsonArray("gather-materials");
        actions.Add(next);
        var support = first["selectedOpportunity"]!.DeepClone();
        support["id"] = "bag-check";
        support["domain"] = "Inventory";
        first["supportingOpportunities"] = new JsonArray(support);
        var echo = selected.DeepClone();
        echo["dependencies"] = new JsonArray("materials");
        echo["objectiveIds"] = new JsonArray();
        echo["adviceStep"] = 0;
        echo["source"]!["origin"] = "Research";
        response["strategy"]!["opportunities"]!.AsArray().Add(echo);

        AssessmentContract.Expand(response, schema);
        var (_, advice) = AdviceFormat.Parse(response);
        var answer = new Recommendation("Reviewed", [], "fixture", Advice: advice)
            { StrategyResponse = StrategicResponseFormat.Read(response["strategy"], state) };
        var validated = ReplyEvidence.Reconcile(state, answer, response, 1000, (_, _) => { },
            compactActivities: new HashSet<string> { "report-activity" });
        var report = Assert.Single(validated.StrategyResponse!.Opportunities, row => row.Id == "report-activity");
        Assert.Equal(actionOnly ? [] : new[] { "materials", "bag-check" }, report.Dependencies);
        Assert.Equal("Model", report.Source.Origin);
        Assert.Equal(new[] { "gather-materials" }, validated.Advice!.Itinerary!.Actions[1].DependsOn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QuestReadinessCheckCanKeepItsAdviceWithoutClaimingQuestWork(bool retail)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var answer = Reply(state, update.ObservedAt);
        var quest = answer["journeyReview"]!["quests"]!["7"]!;
        quest["role"] = "Opportunity";
        quest["adviceSteps"] = new JsonArray(1);
        var step = answer["itinerary"]![0]!;
        step["text"] = "Read the quest log before spending any gold.";
        var selected = step["selectedOpportunity"]!;
        selected["description"] = step["text"]!.ToString();
        selected["costCopper"] = 0;
        selected["requiredItems"] = new JsonArray();
        answer["strategy"]!["opportunities"] = new JsonArray();

        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var draft = await advisor.RecommendAsync(state, update, default);

        Assert.True(draft.SelectionConflict);
        var correction = AdviceCoverage.Revision(state, draft);
        Assert.Contains(correction.Gaps, gap => gap.Contains("Quest 7 has no accounted quest work in draft step 1",
            StringComparison.Ordinal));
        Assert.Equal(step["text"]!.ToString(), Assert.Single(correction.DraftActions).Action);
        Assert.Throws<ProtocolException>(() => JourneyPlanning.Validate(state, draft));

        quest["role"] = "Deferred";
        quest["adviceSteps"] = new JsonArray();
        var correctedRpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() };
        var correctedAdvisor = new ChatGptAdvisor(correctedRpc, "fixture", "fixture");
        var replacement = await correctedAdvisor.RecommendAsync(state, update with { RevisionRequest = correction }, default);
        JourneyPlanning.Validate(state, replacement);
        Assert.False(replacement.SelectionConflict);
        Assert.Same(replacement, AdviceCoverage.Prefer(state, draft, replacement));
        Assert.Empty(Assert.Single(replacement.Advice!.Itinerary!.Actions).Requirements);
    }

    [Fact]
    public void CorrectionOmitsActionsThatDependOnUnverifiedResearch()
    {
        var state = RetailTests.State(true);
        var unsupported = new ItineraryAction("unsupported", 1, "Unsupported", [], false, [], [], "", [], false);
        var dependent = unsupported with { Id = "dependent", Number = 2, DependsOn = [unsupported.Id] };
        var indirect = unsupported with { Id = "indirect", Number = 3, DependsOn = [dependent.Id] };
        var independent = unsupported with { Id = "independent", Number = 4, Text = "Check your bags" };
        var draft = new Recommendation("Draft", [], "fixture",
            Advice: new(Itinerary: new([unsupported, dependent, indirect, independent])))
            { UnverifiedResearchStep = unsupported.Number, SelectionConflict = true };

        var revision = AdviceCoverage.Revision(state, draft);
        Assert.Equal(independent.Text, Assert.Single(revision.DraftActions).Action);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    public async Task UnverifiedResearchCorrectionPreservesOnlyIndependentDraftActions(
        bool retail, bool selectedResearch, bool independent)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var answer = Reply(state, update.ObservedAt);
        var primary = answer["itinerary"]![0]!["selectedOpportunity"]!;
        primary["requiredItems"] = new JsonArray();
        primary["costCopper"] = 0;
        var opportunity = selectedResearch
            ? answer["itinerary"]![0]!["selectedOpportunity"]!
            : answer["strategy"]!["opportunities"]![0]!;
        opportunity["source"] = JsonSerializer.SerializeToNode(new StrategyProvenance(
            "Research", "fixture", "", update.ObservedAt, 0, new('A', 64),
            [new("Unconsulted source", "https://example.com/unconsulted")]), Protocol.Json);
        if (independent)
        {
            var actions = answer["itinerary"]!.AsArray();
            var step = Reply(state, update.ObservedAt)["itinerary"]![0]!.DeepClone();
            step["id"] = "bank-check";
            step["number"] = 2;
            step["text"] = "Check your bank space.";
            step["selectedOpportunity"]!["id"] = "bank-space";
            actions.Add(step);
        }
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = answer.ToJsonString() };
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");

        var draft = await advisor.RecommendAsync(state, update, default);
        Assert.Equal(selectedResearch, draft.SelectionConflict);
        var correction = AdviceCoverage.Revision(state, draft);
        if (!selectedResearch)
        {
            Assert.DoesNotContain(correction.Gaps, gap => gap.Contains("lacks verified research citations", StringComparison.Ordinal));
            var committed = StrategicValidation.BindSources(state, draft.StrategyResponse!, draft.Sources,
                draft.WebResearchPerformed, update.BatchId, update.ObservedAt, out _, omitUnverifiedAlternatives: true);
            Assert.Equal(1, Assert.Single(committed.Opportunities).AdviceStep);
            return;
        }

        Assert.Contains(correction.Gaps, gap => gap.Contains("lacks verified research citations", StringComparison.Ordinal));
        if (independent)
            Assert.Equal(2, Assert.Single(correction.DraftActions).Number);
        else
            Assert.Empty(correction.DraftActions);
        var rejection = Assert.Throws<ProtocolException>(() => StrategicValidation.BindSources(state,
            draft.StrategyResponse!, draft.Sources, draft.WebResearchPerformed, update.BatchId, update.ObservedAt,
            out _, omitUnverifiedAlternatives: true));
        Assert.Equal(1, rejection.UnverifiedResearchStep);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MatchingSelectedGoalScoresCollapseAnUnselectedEcho(bool retail)
    {
        var state = RetailTests.State(retail);
        var schema = AdviceFormat.Schema(false);
        AdviceFormat.ConstrainAssessment(schema, state, StrategicPlanning.Capture(state, 1000));
        var answer = Reply(state, 1000);
        var selected = answer["itinerary"]![0]!["selectedOpportunity"]!.AsObject();
        selected.Remove("objectiveIds");
        selected["contributions"] = JsonNode.Parse(
            """[{"goalId":"story","value":0},{"goalId":"pace","value":100},{"goalId":"group","value":250}]""");
        var expected = selected["contributions"]!.DeepClone();
        var echo = selected.DeepClone();
        echo["adviceStep"] = 0;
        echo["objectiveIds"] = new JsonArray();
        echo["contributions"] = JsonNode.Parse(
            """[{"goalId":"group","value":250},{"goalId":"pace","value":100},{"goalId":"crafting","value":40}]""");
        answer["strategy"]!["opportunities"]!.AsArray().Add(echo);
        var changed = answer.DeepClone().AsObject();
        changed["strategy"]!["opportunities"]![1]!["contributions"]![0]!["value"] = 251;
        var omitted = answer.DeepClone().AsObject();
        omitted["strategy"]!["opportunities"]![1]!["contributions"]!.AsArray().RemoveAt(0);
        var changedZero = answer.DeepClone().AsObject();
        changedZero["strategy"]!["opportunities"]![1]!["contributions"]!.AsArray().Add(
            JsonNode.Parse("""{"goalId":"story","value":10}"""));
        var duplicate = answer.DeepClone().AsObject();
        var scores = duplicate["strategy"]!["opportunities"]![1]!["contributions"]!.AsArray();
        scores.Add(scores[0]!.DeepClone());

        AssessmentContract.Expand(answer, schema);
        var choices = answer["strategy"]!["opportunities"]!.AsArray();
        Assert.Equal(2, choices.Count);
        Assert.True(JsonNode.DeepEquals(expected, choices[0]!["contributions"]));

        foreach (var conflict in new[] { changed, omitted, changedZero, duplicate })
        {
            AssessmentContract.Expand(conflict, schema);
            var alternatives = conflict["strategy"]!["opportunities"]!.AsArray();
            Assert.Equal(3, alternatives.Count);
            Assert.Equal(alternatives[0]!["id"]!.ToString(), alternatives[2]!["id"]!.ToString());
        }
    }

    [Theory]
    [InlineData(true, false, "Known")]
    [InlineData(false, false, "Known")]
    [InlineData(true, true, "Known")]
    [InlineData(false, true, "Known")]
    [InlineData(true, true, "UnknownOrZero")]
    [InlineData(false, true, "UnknownOrZero")]
    [InlineData(true, false, "KnownSubtotal")]
    [InlineData(false, true, "Omitted")]
    public async Task OneTurnPreservesAllDomainsAccountingAndUnselectedAlternatives(bool retail, bool observedSelection,
        string costCase)
    {
        var state = RetailTests.State(retail) with { Preferences = new() { Playstyle = new(Goals: "Prepare for group play.") { SavedAt = 900 } } };
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var response = Reply(state, update.ObservedAt);
        var selected = response["itinerary"]![0]!["selectedOpportunity"]!.AsObject();
        selected.Remove("objectiveIds");
        var echo = selected.DeepClone();
        echo["adviceStep"] = 0;
        echo["objectiveIds"] = new JsonArray("objective:redundant");
        echo["description"] = "Inspect the materials on hand.";
        echo["expectedOutcome"] = "Ready for preparation.";
        selected["outcomeCriteria"] = JsonSerializer.SerializeToNode(new[]
        {
            new ExpectedOutcomeCriterion("bag-capacity", "Bags", "free", 1, "One available slot.")
        }, Protocol.Json);
        echo["outcomeCriteria"] = costCase == "Known" ? selected["outcomeCriteria"]!.DeepClone() : new JsonArray();
        if (costCase == "Known")
            echo["outcomeCriteria"]![0]!["description"] = "At least one slot remains free.";
        if (observedSelection)
        {
            state.Sections["inventory"] = new("available", update.ObservedAt, new() { ["freeSlots"] = 3 });
            selected["source"] = new JsonObject { ["origin"] = "Observation", ["sourceId"] = "inventory" };
            echo["source"]!["citations"] = new JsonArray();
            echo["source"]!["searchObserved"] = false;
        }
        else if (costCase == "Known")
        {
            state.Sections["inventory"] = new("available", update.ObservedAt, new() { ["freeSlots"] = 3 });
            echo["source"] = new JsonObject { ["origin"] = "Observation", ["sourceId"] = "inventory" };
        }
        if (costCase == "UnknownOrZero") selected["costCopper"] = 0;
        if (costCase is "UnknownOrZero" or "KnownSubtotal") echo["costCopper"] = null;
        if (costCase == "Omitted") selected.Remove("costCopper");
        response["strategy"]!["opportunities"]!.AsArray().Add(echo);
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = response.ToJsonString() };
        var result = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        var fields = Assert.Single(rpc.Calls, c => c.Method == "turn/start").Parameters["outputSchema"]!["properties"]!;
        var pair = fields["independentReview"]!["properties"]!["pairs"]!["items"]!["properties"]!;
        foreach (var role in new[] { "primary", "other" })
            Assert.Equal(StrategicOpportunities.Domains, pair[role]!["enum"]!.AsArray().Select(d => d!.ToString()));
        var grouped = fields["sessionReview"]!["properties"]!.AsObject();
        Assert.Equal(14, GameplayCatalog.Domains.Count(d => grouped.ContainsKey(d.Id)));
        Assert.Equal(["Inventory", "Maintenance"], grouped["support"]!["required"]!.AsArray().Select(v => v!.ToString()));
        Assert.Equal(StrategicOpportunities.Domains.Order(), grouped.Where(g => g.Key != "version")
            .SelectMany(g => g.Value!["properties"]!.AsObject().Select(r => r.Key)).Where(k => k != "elements").Order());
        Assert.Equal("1. Check materials.", result.Advice!.NextSteps);
        Assert.True(Assert.Single(result.Advice.StepCompletion!).ManualOnly);
        Assert.Equal(7, Assert.Single(result.Advice.JourneyReview!.Quests).QuestId);
        Assert.NotEmpty(result.Advice.StrategicReview!.Goals);
        var choices = result.StrategyResponse!.Opportunities;
        Assert.Equal(new[] { 1, 0 }, choices.Select(o => o.AdviceStep));
        Assert.Equal(costCase is "UnknownOrZero" or "Omitted" ? (long?)null : 55L, choices[0].CostCopper);
        Assert.Equal(3, choices[0].RequiredItems[42]);
        var outcome = Assert.Single(choices[0].OutcomeCriteria);
        Assert.Equal("bag-capacity", outcome.Id);
        Assert.Equal("One available slot.", outcome.Description);
        Assert.DoesNotContain("objective:redundant", choices[0].ObjectiveIds);
        Assert.Equal(observedSelection ? "Observation" : "Model", choices[0].Source.Origin);
        if (costCase is "Known" || observedSelection && costCase != "Omitted")
        {
            var conflicting = response.DeepClone();
            conflicting["strategy"]!["opportunities"]![1]!["costCopper"] = 56;
            var conflictRpc = new ChatGptAdvisorTests.FakeRpc { Response = conflicting.ToJsonString() };
            var conflict = await new ChatGptAdvisor(conflictRpc, "fixture", "fixture").RecommendAsync(state, update, default);
            Assert.True(conflict.SelectionConflict);
            Assert.Empty(AdviceCoverage.Revision(state, conflict).DraftActions);
            Assert.Contains("Duplicate strategic identifiers", Assert.Throws<ProtocolException>(() =>
                StrategicValidation.BindSources(state, conflict.StrategyResponse!, conflict.Sources,
                    conflict.WebResearchPerformed, update.BatchId, update.ObservedAt, out _, omitUnverifiedAlternatives: true)).Message);
        }
        if (costCase == "Known")
        {
            var conflicting = response.DeepClone();
            conflicting["strategy"]!["opportunities"]![1]!["outcomeCriteria"]![0]!["amount"] = 2;
            var conflictRpc = new ChatGptAdvisorTests.FakeRpc { Response = conflicting.ToJsonString() };
            var conflict = await new ChatGptAdvisor(conflictRpc, "fixture", "fixture").RecommendAsync(state, update, default);
            Assert.True(conflict.SelectionConflict);
            Assert.Empty(AdviceCoverage.Revision(state, conflict).DraftActions);
            Assert.Contains("Duplicate strategic identifiers", Assert.Throws<ProtocolException>(() =>
                StrategicValidation.BindSources(state, conflict.StrategyResponse!, conflict.Sources,
                    conflict.WebResearchPerformed, update.BatchId, update.ObservedAt, out _, omitUnverifiedAlternatives: true)).Message);
        }
        Assert.Null(fields["researchCheck"]);
        Assert.Null(fields["planQuestIds"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnverifiedTalentRankLeavesIndependentAdviceAvailableForCorrection(bool retail)
    {
        var state = RetailTests.State(retail);
        TalentAdviceTests.Observe(state);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var reply = Reply(state, update.ObservedAt);
        var itinerary = reply["itinerary"]!.AsArray();
        itinerary[0]!["selectedOpportunity"]!["costCopper"] = 0;
        itinerary[0]!["selectedOpportunity"]!["requiredItems"] = new JsonArray();
        var talent = itinerary[0]!.DeepClone();
        talent["number"] = 2;
        talent["id"] = "talent";
        talent["text"] = "Buy rank four.";
        var accounting = talent["selectedOpportunity"]!;
        accounting["id"] = "spend";
        accounting["domain"] = "Talents";
        accounting["requiredItems"] = new JsonArray();
        accounting["costCopper"] = 0;
        accounting["outcomeCriteria"] = JsonSerializer.SerializeToNode(new[]
        {
            new ExpectedOutcomeCriterion("rank", "Talent", "71", 4, "Rank four.")
        }, Protocol.Json);
        itinerary.Add(talent);

        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        var draft = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.False(draft.SelectionConflict);
        Assert.Equal([2], draft.ConflictingActivitySteps);
        Assert.Equal("1. Check materials.", draft.Advice!.NextSteps);
        var correction = AdviceCoverage.Revision(state, draft);
        Assert.Contains(correction.Gaps, gap => gap.Contains("verified next rank", StringComparison.Ordinal));
        Assert.Equal(1, Assert.Single(correction.DraftActions).Number);
        Assert.DoesNotContain(draft.StrategyResponse!.Opportunities, opportunity => opportunity.Id == "spend");
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
    }


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConflictingActivityIdsOfferOnlyTheValidatedIndependentActionForCorrection(bool retail)
    {
        var state = RetailTests.State(retail);
        var update = ContextTests.Update() with { CharacterId = state.CharacterId, SessionId = state.SessionId };
        var reply = Reply(state, update.ObservedAt);
        var itinerary = reply["itinerary"]!.AsArray();
        var primary = itinerary[0]!["selectedOpportunity"]!.AsObject();
        primary.Remove("objectiveIds");
        var echo = primary.DeepClone();
        echo["adviceStep"] = 0;
        echo["objectiveIds"] = new JsonArray();
        echo["conflictKeys"] = new JsonArray("same-resource");
        reply["strategy"]!["opportunities"]!.AsArray().Add(echo);
        var independent = itinerary[0]!.DeepClone();
        independent["number"] = 2;
        independent["id"] = "inventory";
        independent["text"] = "Review backpack space.";
        independent["selectedOpportunity"]!["id"] = "check-bags";
        independent["selectedOpportunity"]!["domain"] = "Inventory";
        independent["selectedOpportunity"]!["requiredItems"] = new JsonArray();
        independent["selectedOpportunity"]!["costCopper"] = 0;
        itinerary.Add(independent);

        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = reply.ToJsonString() };
        var draft = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.False(draft.SelectionConflict);
        Assert.Equal([1], draft.ConflictingActivitySteps);
        Assert.Equal("1. Review backpack space.", draft.Advice!.NextSteps);
        var correction = AdviceCoverage.Revision(state, draft);
        Assert.Contains(correction.Gaps, gap => gap.Contains("conflicting activity IDs", StringComparison.Ordinal));
        Assert.Equal(1, Assert.Single(correction.DraftActions).Number);
        Assert.DoesNotContain(draft.StrategyResponse!.Opportunities, opportunity => opportunity.Id == "materials");
        var bound = StrategicValidation.BindSources(state, draft.StrategyResponse, draft.Sources,
            draft.WebResearchPerformed, update.BatchId, update.ObservedAt, out _, omitUnverifiedAlternatives: true);
        Assert.Equal("check-bags", Assert.Single(bound.Opportunities, opportunity => opportunity.AdviceStep > 0).Id);
        Assert.Single(rpc.Calls, call => call.Method == "turn/start");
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
        Assert.Equal(GameplayCatalog.ReviewKeys.Count, metrics.Links!.Reviewed.Count);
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
