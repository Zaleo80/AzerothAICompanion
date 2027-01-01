using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ModelComparisonTests
{
    internal static LlmCommunication Sample(long id, string model, string batch, string edition = "Retail")
    {
        var metrics = new TurnMetrics(edition, "Parsed", new(100, 20, 120), 75000, 100, 5000,
            500, 1, 2, ["nextSteps"], new() { Reviewed = [.. StrategicOpportunities.Domains], Selected = ["Gear"] });
        return new("chatgpt", model, "fixture", batch, "Advice", "Model metrics", JsonSerializer.Serialize(metrics, Protocol.Json), id);
    }

    [Fact]
    public void SeparatesConcreteResultsFromAcceptanceAndPreservesRejectedSearchReasons()
    {
        var a = Sample(1, "model", "first");
        var stats = JsonSerializer.Deserialize<TurnMetrics>(a.Detail, Protocol.Json)!;
        var cleared = stats with { Links = new() { ConcreteResult = false, CombinedSteps = 0 } };
        var map = stats with { Outcome = "Rejected", LocationResult = "Evidence not validated / Reported missing coordinates" };
        var report = Assert.Single(ModelComparison.Read([
            a with { Detail = JsonSerializer.Serialize(cleared, Protocol.Json) },
            a with { Id = 2, Stage = "Applied" },
            Sample(3, "model", "second") with { Activity = "Map search", Detail = JsonSerializer.Serialize(map, Protocol.Json) }
        ])).Report();
        Assert.Contains("Advice with concrete output 0/1", report);
        Assert.Contains("Map search (Rejected)  Evidence not validated / Reported missing coordinates", report);
    }

    [Fact]
    public void FinalDecisionsStayWithTheActualModelAndEditionWithoutCountingRejectionsTwice()
    {
        var a = Sample(1, "a", "first");
        var b = Sample(3, "a", "second");
        var rows = ModelComparison.Read([a, a with { Stage = "Applied", Id = 2, Model = "auto" },
            b, b with { Stage = "Rejected", Id = 4, Model = "auto" }, b with { Stage = "Error", Id = 5 },
            Sample(6, "b", "third"), Sample(7, "a", "fourth", "Forever"), a with { Detail = "{", Id = 8 }]);
        Assert.Equal(3, rows.Count);
        var summary = rows.Single(m => m.Model == "a" && m.Edition == "Retail");
        Assert.Equal(2, summary.Turns.Count);
        Assert.Equal(1, summary.Rejected);
        Assert.Equal(1, summary.Applied);
        Assert.Equal(1, summary.Restored);
        Assert.Equal(0, summary.Failed);
        Assert.All(StrategicOpportunities.Domains, d => Assert.Contains(d, summary.Report()));
        Assert.DoesNotContain("fixture", summary.Report());
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void PublishedAdviceCountsSharedProofOnceAndRejectsAnUnverifiedDestination(bool retail, int mapId)
    {
        var state = RetailTests.State(retail) with
        {
            AssessedAt = 1000,
            Preferences = new() { GoalPreferences = new()
            {
                Goals = [new("goal", "Current journey", 6000), new("reserve", "Save for training", 4000)]
            } }
        };
        var pin = new MapPoi("marker", mapId, "Observed fixture area", "Quest", .4, .3,
            "AI research", "https://example.com/objective", QuestId: 7, NextStep: true);
        var first = new ItineraryAction("first", 1, "Do the first activity.", [new(7, "Objective")],
            true, [pin.Id], [], "", []);
        var trip = new ProgressionItinerary([first, first with { Id = "second", Number = 2, Text = "Do the next activity." }]);
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var members = trip.Actions.Select(action => new StrategicOpportunity(action.Id, "Quests", action.Text,
            [], [], [], [new("goal", 100)], [], "Advance the quest", null, 0, .8, 1, [pin.Id], action.Requirements,
            [], new("Model", action.Id, client, 1000, 0, new('A', 64))) { AdviceStep = action.Number }).ToList();
        var steps = trip.Actions.Select(action => new StrategicPlanStep(action.Id, action.Number, [], [action.Id],
            [], [pin.Id], "Advance the quest", action.Requirements, 0, [], "")).ToList();
        state = ResearchFixture.Ground(state with
        {
            Advice = new(NextSteps: trip.Text, Itinerary: trip, Quests: "Check the ready hand-in.",
                Gear: "Keep the worn ring for this trip.", Inventory: "Retained bag advice."),
            AdviceMapPins = [pin],
            Strategy = state.Strategy with
            {
                Plan = new("plan", 1, "revision", client, state.SessionId, 1000, steps, [], ""),
                Opportunities = members
            }
        });
        var answer = new Recommendation("Ready", [], "fixture", Advice: state.Advice with
        {
            Quests = "  Check the ready hand-in.  ", Professions = "Dropped profession advice.", Inventory = ""
        });
        var metrics = new TurnLinks { Steps = 2, Accounted = 2 };
        var confirmed = Assert.IsType<TurnLinks>(metrics.ConfirmPublishedAdvice(state, answer, 1002));
        Assert.False(confirmed.Unresolved);
        Assert.Equal(2, confirmed.Accounted);
        Assert.Equal(1, confirmed.PublishedLocations);
        Assert.Equal(1, confirmed.PublishedGoals);
        Assert.Equal(6000, confirmed.PublishedGoalWeight);
        Assert.Equal(1, confirmed.PublishedPriorityGoals);
        Assert.Equal(1, confirmed.PublishedQuestPhases);
        Assert.True(confirmed.PublishedQuestAdvice);
        Assert.True(confirmed.PublishedGearAdvice);
        Assert.False(confirmed.PublishedProfessionAdvice);
        Assert.False(confirmed.PublishedInventoryAdvice);
        var cleared = answer with { Advice = answer.Advice! with { Gear = "[clear]" } };
        Assert.False(metrics.ConfirmPublishedAdvice(state, cleared, 1002)!.PublishedGearAdvice);

        var captured = state with { Preferences = state.Preferences with
        {
            GoalPreferences = state.Preferences.GoalPreferences with
            { Goals = [new("goal", "Current journey", 4000), new("reserve", "Save for training", 6000)] }
        } };
        var otherWeights = metrics.ConfirmPublishedAdvice(state, answer, 1002, captured)!;
        Assert.Equal(1, otherWeights.PublishedGoals);
        Assert.Equal(4000, otherWeights.PublishedGoalWeight);
        Assert.Equal(0, otherWeights.PublishedPriorityGoals);
        Assert.True(metrics.ConfirmPublishedAdvice(state with { Research = [] }, answer, 1002)!.Unresolved);
        Assert.Null(metrics.ConfirmPublishedAdvice(state with { Advice = new() }, answer, 1002));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DomainsFollowExplicitPlanLinksAndChatHasSeparateStepNumbers(bool retail)
    {
        var state = RetailTests.State(retail);
        var request = ContextTests.Update() with { CharacterId = state.CharacterId };
        var action = new ItineraryAction("prepare", 1, "Prepare.", [new(7, "Objective")], false, [], [], "", []);
        var itinerary = new ProgressionItinerary([action]);
        var first = new StrategicOpportunity("gear", "Gear", "Check gear", [], [], [], [], [], "Ready", null,
            null, .8, 1, [], [], [], new("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, 100, 0, new('A', 64))) { AdviceStep = 1 };
        first = first with { Contributions = [new("goal", 100)] };
        var second = first with { Id = "craft", Domain = "Professions" };
        var step = new StrategicPlanStep(action.Id, 1, [], [first.Id, second.Id], [], [], "Ready", action.Requirements, null, [], "Prepare");
        step = step with { RelatedBenefits = [new("Economy", "goal"), new("Social", "inactive")] };
        state = state with
        {
            Preferences = new() { GoalPreferences = new() { Goals = [new("goal", "Goal", 10000)] } },
            Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary),
            Strategy = state.Strategy with
            {
                Opportunities = [first, second],
                Plan = new("id", 1, "rev", SqliteKnowledgeStore.ClientKey(state)!, state.SessionId, 100, [step], [], "Ready")
            }
        };
        var answer = new Recommendation("Ready", [], "fixture", Advice: state.Advice)
            { StrategyResponse = new([first, second, first with { Domain = "Travel", AdviceStep = 0 }], [], [], [], [], []) };
        var links = TurnLinks.Capture(state, request, answer, new JsonObject(), "Advice")!;
        Assert.Equal(1, links.Accounted);
        Assert.True(links.ConcreteResult);
        Assert.Equal(1, links.CombinedSteps);
        Assert.False(TurnLinks.Capture(state, request, answer with { Advice = new(NextSteps: "[clear]") },
            new JsonObject(), "Advice")!.ConcreteResult);
        Assert.Equal(["Gear", "Professions"], links.Shared);
        Assert.DoesNotContain("Travel", links.Selected);
        var fingerprint = NavigationNetworks.Fingerprint(itinerary.Text);
        var network = new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!, 100, 1000, [], [], [new(1, "node", 7)], [],
            AdviceFingerprint: fingerprint);
        var nav = answer with { NavigationNetwork = network };
        Assert.Equal(links.Selected, TurnLinks.Capture(state, request, nav, null, "Navigation")!.Navigation);
        Assert.Equal(["Economy"], TurnLinks.Capture(state, request, nav, null, "Navigation")!.NavigationBenefits);
        var stale = nav with { NavigationNetwork = network with { AdviceFingerprint = "old" } };
        Assert.Empty(TurnLinks.Capture(state, request, stale, null, "Navigation")!.Navigation);
        var chat = request with { Purpose = RequestPurpose.Chat, ChatObjective = new(state.CharacterId, 1, "Prepare.",
            fingerprint, state.AssessedAt, action.Requirements) };
        var journey = new ChatJourney("chat", "Separate", "Steps", "Directions", network with { Stops = [new(4, "node", 7)] });
        var match = TurnLinks.Capture(state, chat, answer with { ChatJourney = journey }, null, "Chat")!;
        Assert.Equal(links.Selected, match.ChatStep);
        Assert.Equal(links.Selected, match.ChatMatch);
        Assert.Equal(["Economy"], match.ChatBenefits);
        var unrelated = journey with { Network = network with { Stops = [new(1, "node", 7, "TurnIn")] } };
        Assert.Empty(TurnLinks.Capture(state, chat, answer with { ChatJourney = unrelated }, null, "Chat")!.ChatMatch);
        var switched = state with { SessionId = "another" };
        var context = JsonSerializer.Serialize(PlanLinks.Context(state, 110), Protocol.Json);
        var activities = JsonNode.Parse(context)![0]!["activities"]!.AsArray();
        Assert.Equal(new[] { first.Domain, second.Domain }, activities.Select(a => a!["domain"]!.ToString()));
        Assert.Equal(first.Description, activities[0]!["description"]!.ToString());
        Assert.Contains("Gear", context);
        Assert.Contains("Professions", context);
        Assert.Contains("Economy", context);
        Assert.DoesNotContain("Social", context);
        Assert.DoesNotContain("Economy", JsonSerializer.Serialize(PlanLinks.Context(state with { Preferences = new() }, 110), Protocol.Json));
        Assert.Null(PlanLinks.Context(switched, 110));
        var plan = state.Strategy.Plan!;
        Assert.Null(PlanLinks.Context(state with { Strategy = state.Strategy with
            { PendingPresentation = new(state.Advice, [], [], null, plan, "revision", plan.ClientKey, 100, 200) } }, 110));
        Assert.Null(PlanLinks.Context(state with { Strategy = state.Strategy with
            { Opportunities = [first, second with { Source = second.Source with { ExpiresAt = 109 } }] } }, 110));
        Assert.Empty(TurnLinks.Capture(switched, chat, nav, null, "Navigation")!.Navigation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryDomainSurvivesCommitAndReloadWithoutCreatingExtraTasks(bool retail)
    {
        var state = RetailTests.State(retail) with
        {
            Preferences = new() { GoalPreferences = new() { Goals = [new("goal", "Goal", 10000)] } }
        };
        var action = new ItineraryAction("prepare", 1, "Prepare.", [], true, [], [], "", []);
        var itinerary = new ProgressionItinerary([action]);
        var advice = new AdviceSections(NextSteps: itinerary.Text, Itinerary: itinerary);
        var domains = StrategicOpportunities.Domains;
        var member = new StrategicOpportunity("main", domains[0], "Prepare", [], [], [], [new("goal", 100)], [],
            "Ready", null, 0, .8, 1, [], [], [], new("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!,
                100, 0, new('A', 64))) { AdviceStep = 1 };
        var strategy = new StrategicResponse([member], [], [], [], [], []);
        var payload = JsonSerializer.SerializeToNode(new
        {
            sessionReview = domains.ToDictionary(d => d, _ => member.Contributions),
            itinerary = new[] { new { number = 1, relatedDomains = domains.Skip(1).Select(d => new PlanBenefit(d, "goal")) } }
        }, Protocol.Json)!.AsObject();
        var answer = new Recommendation("Ready", [], "fixture", Advice: advice)
        {
            StrategyResponse = strategy, RelatedBenefits = PlanLinks.Benefits(payload, strategy, PlanLinks.Active(state))
        };
        var saved = StrategicOrchestrator.Commit(state, state with { Advice = advice }, state, answer, "fixture", 110, false, true);
        var reopened = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(saved, Protocol.Json), Protocol.Json)!;
        var step = Assert.Single(reopened.Strategy.Plan!.Steps);
        Assert.Single(step.OpportunityIds);
        Assert.Equal(GameplayCatalog.ReviewKeys.Count - 1, step.RelatedBenefits.Count);
        Assert.Equal(0L, step.CostCopper);
        var context = JsonSerializer.Serialize(PlanLinks.Context(reopened, 120), Protocol.Json);
        Assert.All(domains, domain => Assert.Contains(domain, context));
        Assert.Equal(ProgressionItineraries.ConfirmationScope(state with { Advice = advice }),
            ProgressionItineraries.ConfirmationScope(reopened));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SharedStepReferencesDoNotInventTravelOrCombineQuestPhases(bool retail)
    {
        var state = RetailTests.State(retail);
        var first = new ItineraryAction("first", 1, "First.", [new(7, "Objective")], false, ["place"], [], "", []);
        var second = first with { Id = "second", Text = "Second.", Number = 2, Requirements = [new(7, "TurnIn")] };
        var itinerary = new ProgressionItinerary([first, second]);
        var source = new StrategyProvenance("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, 100, 0, new('A', 64));
        var one = new StrategicOpportunity("one", "Gear", "Check", [], [], [], [], [], "Ready", null,
            null, .8, 1, [], [], [], source) { AdviceStep = 1 };
        var two = one with { Id = "two", AdviceStep = 2, Domain = "Maintenance", Dependencies = ["one"] };
        var step = new StrategicPlanStep(first.Id, 1, [], ["one"], [], ["place"], "Ready", first.Requirements, null, [], "Prepare");
        state = state with
        {
            Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary),
            Strategy = state.Strategy with
            {
                Opportunities = [one, two],
                Plan = new("id", 1, "revision", source.ClientKey, state.SessionId, 100,
                    [step, step with { Id = second.Id, Number = 2, OpportunityIds = ["two"], SuccessCriteria = second.Requirements }], [], "Ready")
            }
        };
        var rows = JsonSerializer.SerializeToNode(PlanLinks.Context(state, 110), Protocol.Json)!.AsArray();
        var link = Assert.Single(rows[1]!["sharedWith"]!.AsArray())!;
        Assert.True(link["sameDestinationKey"]!.GetValue<bool>());
        Assert.False(link["sameQuestPhase"]!.GetValue<bool>());
        Assert.False(link["sameGoal"]!.GetValue<bool>());
        Assert.Equal(1, Assert.Single(rows[1]!["prerequisites"]!.AsArray())!.GetValue<int>());
        Assert.Empty(rows[1]!["relatedBenefits"]!.AsArray());
        Assert.Null(state.NavigationNetwork);
    }
}
