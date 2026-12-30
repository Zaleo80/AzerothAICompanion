using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TravelAdviceTests
{
    private const long Now = 1001;
    private const string Url = "https://example.test/journey";

    private static Recommendation Draft(List<ItineraryAction> actions, params MapPoi[] pins)
    {
        var itinerary = new ProgressionItinerary(actions);
        return new("Fixture journey", [new("Fixture", Url)], "fixture", WebResearchPerformed: true,
            Advice: new(NextSteps: itinerary.Text, Itinerary: itinerary,
                StepCompletion: actions.Select(a => new StepCompletionDefinition(a.Number, a.Requirements, a.ManualOnly)).ToList()),
            MapPins: [..pins]);
    }

    private static CharacterState Published(CharacterState state, Recommendation answer) => state with
    {
        AssessedAt = Now, Advice = answer.Advice!, AdviceMapPins = ResearchMapPins.AppliedPins(state, answer),
        Research = ResearchMapPins.Latest(state.Research.Concat(ResearchMapPins.FromAnswer(state, answer, Now)))
    };

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void IdentityConflictRemovesDependentWorkAndKeepsTheIndependentMapPoint(bool retail, int mapId)
    {
        var state = RetailTests.State(retail);
        var disputed = new MapPoi("disputed", mapId, "Disputed contact", "Landmark", .3, .4, "Fixture", Url, NextStep: true);
        var independent = disputed with { Id = "independent", Name = "Independent contact", X = .6 };
        var draft = Draft([
            new("disputed-stop", 1, "Visit the disputed contact.", [], true, ["disputed"], [], "", []),
            new("follow-up", 2, "Read their report.", [], true, [], [], "", [], false),
            new("independent-stop", 3, "Ask the independent contact.", [], true, ["independent"], [], "", [])
        ], disputed, independent);
        var source = new StrategyProvenance("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, Now, 2000, new('A', 64));
        StrategicOpportunity Member(string id, int step, List<string> keys, List<string> deps) =>
            new(id, "Travel", "Fixture work.", [], deps, [], [], [], "Reviewed", 20, 0, 1, 0, keys, [], [], source)
            { AdviceStep = step };
        draft = draft with
        {
            StrategyResponse = new([
                Member("contact", 1, ["disputed"], []),
                Member("contact", 0, ["disputed"], []) with { CostCopper = 300 },
                Member("required-report", 0, [], ["contact"]),
                Member("review-report", 2, [], ["required-report"]),
                Member("ask", 3, ["independent"], [])
            ], [], [], [], [], [])
        };

        var safe = TravelAdvice.QuarantineIdentityConflicts(state, draft, new HashSet<string> { "contact" });
        Assert.Equal([1, 2], safe.ConflictingActivitySteps);
        Assert.False(safe.SelectionConflict);
        Assert.Equal("1. Ask the independent contact.", safe.Advice!.NextSteps);
        Assert.Null(safe.Advice.Itinerary!.DeferredTravel);
        Assert.Equal("ask", Assert.Single(safe.StrategyResponse!.Opportunities).Id);
        Assert.Equal(independent, Assert.Single(safe.MapPins!));
        var shown = Published(state, safe);
        Assert.Equal(1, Assert.Single(NextStepChecklist.Current(shown, Now)).Number);
        Assert.Equal("independent", Assert.Single(MainAdvice.StepLocations(shown, Now)[1]).Point.Id);

        var correction = safe with { ConflictingActivitySteps = [] };
        Assert.Same(correction, AdviceCoverage.Prefer(state, safe, correction, Now));
        var member = Assert.Single(correction.StrategyResponse!.Opportunities);
        var changed = correction with { StrategyResponse = correction.StrategyResponse with
        {
            Opportunities = [member with { CostCopper = 300 }]
        } };
        Assert.Same(safe, AdviceCoverage.Prefer(state, safe, changed, Now));
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AUniqueObservedQuestAreaNeedsNeitherAProviderKeyNorResearch(bool retail, int mapId)
    {
        var marker = new MapPoi("quest:7", mapId, "Observed area", "Quest", .4, .45, "Fixture", QuestId: 7);
        var state = RetailTests.State(retail) with { MapObservation = new("available", Now, new()
        {
            ["mapId"] = mapId, ["points"] = JsonSerializer.SerializeToNode(new[] { marker }, Protocol.Json)
        }) };
        var draft = Draft([new("visit", 1, "Investigate the area.", [new(7, "Objective")], false, [], [], "", [])])
            with { WebResearchPerformed = false, Sources = [] };
        Assert.Same(draft, TravelAdvice.Select(state, draft, Now));
        var shown = Published(state, draft);
        Assert.True(Assert.Single(MainAdvice.StepLocations(shown, Now)[1]).Approximate);
        Assert.Empty(shown.Research);
        Assert.True(TravelAdvice.Select(state with { MapObservation = null }, draft, Now).DestinationUnresolved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TerrainBackedContactsFollowAvailableFilesWithoutChangingPinnedMaps(bool restored)
    {
        var state = RetailTests.State();
        var root = Directory.CreateTempSubdirectory("travel-atlas-");
        static string[] Contacts(RetailAtlas atlas) => atlas.World.SelectMany(m => m.Points)
            .Where(p => p.Notes?.Contains("Mainline terrain without an area ID") == true)
            .Select(p => p.Id).Order().ToArray();
        try
        {
            var complete = RetailAtlas.For(state);
            var expected = Contacts(complete);
            Assert.NotEmpty(expected);
            RetailAtlas baseline;
            using (new GameFilesTests.IsolatedCache(keepBaseline: true))
            {
                if (restored)
                {
                    var folder = root.CreateSubdirectory("RetailReferences");
                    using (var input = GameFiles.Open("Retail.references.zip")!)
                    using (var copy = File.Create(Path.Combine(folder.FullName, "current.zip")))
                        input.CopyTo(copy);
                    RetailAtlas.Restore(root.FullName);
                }
                baseline = RetailAtlas.For(state);
                Assert.Empty(Contacts(baseline));
                Assert.Equal(complete.Revision, baseline.Revision);
                using (RetailAtlas.PinRoutes(state, complete))
                    Assert.Same(complete, RetailAtlas.For(state));
                Assert.Same(baseline, RetailAtlas.For(state));
            }
            var available = RetailAtlas.For(state);
            Assert.Equal(expected, Contacts(available));
            Assert.Empty(Contacts(baseline));
            Assert.Same(available, RetailAtlas.For(state));
            if (restored) Assert.NotSame(complete, available);
            else Assert.Same(complete, available);
            using (new GameFilesTests.IsolatedCache(keepBaseline: true))
                Assert.Same(baseline, RetailAtlas.For(state));
        }
        finally
        {
            root.Delete(true);
            if (restored) RetailAtlas.Restore(root.FullName);
        }
    }

    [Fact]
    public void AStationLabelAndContactNameCanDifferOnlyWithAnIndependentMatch()
    {
        var state = RetailTests.State();
        state.Sections["character"].Data!["faction"] = "Alliance";
        var station = FlightReferences.For(state).Flights.First(f =>
            f.MapId > 0 && f.X is > .1 and < .9 && f.Y is > .1 and < .9 && f.CoordinateSourceUrl is not null &&
            NavigationLocations.ReferenceMaps(state).Any(map => map.MapId == f.MapId) &&
            NavigationLocations.Distance(state, f.MapId.Value, new(f.X.Value, f.Y.Value), f.MapId.Value, new(f.X.Value, f.Y.Value)) == 0 &&
            RetailAtlas.For(state).ObservedFlights(state with
            {
                TravelKnowledge = new(RetailAtlas.Client, [new(f.Id, f.Name, 947, true, Now, "MapHint", RetailAtlas.Client)
                    { Faction = "Neutral" }], [])
            }, []).Any());
        var observation = new FlightObservation(station.Id, station.Name, 947, true, Now, "MapHint", RetailAtlas.Client)
            { Faction = "Neutral" };
        state = state with { TravelKnowledge = new(RetailAtlas.Client, [observation], []) };
        var pin = new MapPoi("station", station.MapId!.Value, "Fixture dispatcher", "Flight", station.X!.Value + .00001,
            station.Y!.Value, "AI research · Fixture", Url, NextStep: true);
        var action = new ItineraryAction("visit", 1, "Ask the dispatcher.", [], true, ["station"], [], "If accessible.", []);
        var member = new StrategicOpportunity("learn", "Travel", action.Text, [], [], [], [], [], "Learn", 10, 0,
            1, 0, ["station"], [], [], new("Model", "fixture", RetailAtlas.Client, Now, 2000, new('A', 64)))
        {
            AdviceStep = 1, OutcomeCriteria = [new("learned", "Flight", station.Id, 1, "Learned")]
        };
        var draft = Draft([action], pin) with { StrategyResponse = new([member], [], [], [], [], []) };
        Assert.Empty(MainAdvice.MissingDestinations(state, draft, Now));
        Assert.DoesNotContain(station.Id, NavigationPlanner.Access(state, Now));
        Assert.True(TravelAdvice.Select(state, draft with { MapPins = [pin with { X = .01 }] }, Now).DestinationUnresolved);
        Assert.True(TravelAdvice.Select(state, draft with { StrategyResponse = null }, Now).DestinationUnresolved);
        Assert.True(TravelAdvice.Select(state with { TravelKnowledge = null }, draft, Now).DestinationUnresolved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneMissingEndpointDefersTheWholeStopAndItsDependentsOnly(bool retail)
    {
        var state = RetailTests.State(retail);
        int map = retail ? 84 : 1453;
        var start = new MapPoi("start", map, "First contact", "Landmark", .3, .4, "Fixture", Url, NextStep: true);
        var finish = start with { Id = "finish", Name = "Independent contact", X = .6 };
        var plan = Draft([
            new("gear", 1, "Check the spare gear.", [], true, [], [], "", [], false),
            new("pair", 2, "Visit both contacts.", [], true, ["start", "absent"], [], "When available.", []),
            new("dependent", 3, "Compare their reports.", [], true, [], ["pair"], "", [], false),
            new("last", 4, "Visit the independent contact.", [], true, ["finish"], [], "", [])
        ], start, finish);
        var source = new StrategyProvenance("Model", "fixture", SqliteKnowledgeStore.ClientKey(state)!, Now, 2000, new('A', 64));
        var members = plan.Advice!.Itinerary!.Actions.Select(a => new StrategicOpportunity(a.Id, "Travel", a.Text,
            [], [], [], [], [], "Reviewed", 20, 0, 1, 0, a.DestinationKeys, [], [], source) { AdviceStep = a.Number }).ToList();
        plan = plan with
        {
            StrategyResponse = new(members, [], [], [], [], []),
            RelatedBenefits = new() { [4] = [new("Travel", "journey")] }
        };
        var draft = ReplyEvidence.Reconcile(state, plan, null, Now, (_, _) => { });
        Assert.True(draft.UnresolvedBindings);
        Assert.Empty(draft.ReviewGaps);
        Assert.Equal([2], MainAdvice.MissingDestinations(state, draft, Now));
        var result = TravelAdvice.Select(state, draft, Now);
        var saved = JsonSerializer.Deserialize<AdviceSections>(JsonSerializer.Serialize(result.Advice, Protocol.Json), Protocol.Json)!;
        Assert.Equal(["gear", "last"], saved.Itinerary!.Actions.Select(a => a.Id));
        Assert.Equal([1, 2], saved.StepCompletion!.Select(d => d.AdviceStep));
        Assert.Equal(saved.Itinerary.Text, saved.NextSteps);
        Assert.Equal(["Visit both contacts. When available.", "Compare their reports."], saved.Itinerary.DeferredTravel!);
        Assert.Equal([1, 0, 0, 2], result.StrategyResponse!.Opportunities.Select(o => o.AdviceStep));
        Assert.Equal(2, Assert.Single(result.RelatedBenefits).Key);
        var shown = Published(state, result with { Advice = saved });
        Assert.Equal(2, NextStepChecklist.Current(shown, Now).Count);
        Assert.Equal(finish.Id, Assert.Single(MainAdvice.StepLocations(shown, Now)[2]).Point.Id);
        Assert.Equal(finish.Name, Assert.Single(LocalNavigationPlanner.Destinations(shown, Now)).Name);
        Assert.Empty(state.AutomaticAttempts);
        Assert.Equal(4, plan.Advice.Itinerary.Actions.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AKeyCannotSubstituteForTheRightEditionMapPhaseOrCharacter(bool retail)
    {
        var state = RetailTests.State(retail);
        var pin = new MapPoi("contact", retail ? 84 : 1453, "Contact", "Quest", .4, .5, "Fixture", Url,
            QuestId: 7, QuestPhase: "Objective", NextStep: true);
        var draft = Draft([new("visit", 1, "Visit the site.", [new(7, "Objective")], false, ["contact"], [], "", [])], pin);
        Assert.Empty(MainAdvice.MissingDestinations(state, draft, Now));
        var cached = Published(state, draft);
        var local = draft with { WebResearchPerformed = false, MapPins = null };
        Assert.Empty(MainAdvice.MissingDestinations(cached, local, Now));
        var entry = Assert.Single(cached.Research);
        foreach (var invalid in new[]
        {
            entry with { OwnerCharacterId = "other" },
            entry with { ClientKey = SqliteKnowledgeStore.ClientKey(RetailTests.State(!retail))! },
            entry with { ClientKey = entry.ClientKey + "0" },
            entry with { ExpiresAt = Now },
            entry with { Location = pin with { MapId = 99999999 } },
            entry with { Location = pin with { SourceMapName = "Wrong frame" } },
            entry with { Location = pin with { QuestPhase = "TurnIn" } },
            entry with { Location = pin with { Faction = "Horde" } },
            entry with { Location = pin with { X = 1.1 } }
        })
            Assert.True(TravelAdvice.Select(cached with { Research = [invalid] }, local, Now).DestinationUnresolved);
        Assert.True(TravelAdvice.Select(RetailTests.State(!retail) with { Research = cached.Research }, local, Now).DestinationUnresolved);
        Assert.False(TravelAdvice.Select(cached, local, Now).DestinationUnresolved);
        Assert.Same(local, TravelAdvice.Select(state with { Preferences = new() { IsBankAlt = true } }, local, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CorrectionReusesAKeyWithoutPlottingBothEarlierAndNewPositions(bool retail)
    {
        var state = RetailTests.State(retail);
        var pin = new MapPoi("v1", retail ? 84 : 1453, "Station", "Landmark", .4, .5, "Fixture", Url,
            NextStep: true) { ItineraryKey = "station" };
        var first = Draft([new("go", 1, "Visit the station.", [], true, ["station"], [], "", [])], pin);
        var cached = Published(state, first);
        var current = pin with { Id = "v2", X = .42 };
        var corrected = first with { MapPins = [current] };
        Assert.Empty(MainAdvice.MissingDestinations(cached, corrected, Now));
        var shown = Published(cached, corrected);
        Assert.Equal(2, shown.Research.Count);
        Assert.Equal(current, Assert.Single(MainAdvice.StepLocations(shown, Now)[1]).Point);
        Assert.Equal(current.X, Assert.Single(LocalNavigationPlanner.Destinations(shown, Now)).Position.X);
        Assert.True(TravelAdvice.Select(state, first with { MapPins = [pin, current] }, Now).DestinationUnresolved);
    }
}
