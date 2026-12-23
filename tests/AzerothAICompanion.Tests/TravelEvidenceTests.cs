using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TravelEvidenceTests
{
    [Fact]
    public void EmbeddedPublicCatalogueHasCoordinatesAndFaresButCannotEstablishCharacterAccess()
    {
        var state=State();var data=FlightReferences.Catalogue;
        Assert.NotEmpty(data.Flights);Assert.Contains(data.Flights,f=>f.Connections.Count>0);
        Assert.All(data.Flights.Where(f=>f.MapId is not null),f=>Assert.True(new MapPoint(f.X!.Value,f.Y!.Value).Valid));
        var context=JsonSerializer.SerializeToNode(FlightReferences.PlanningContext(state,data.ReviewedAt+8*86400),Protocol.Json)!;
        Assert.True(context["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.Empty(NavigationPlanner.Access(state));
        Assert.Null(FlightReferences.PlanningContext(state with{NavigationOptions=new(Enabled:false)},1000));
    }

    private static CharacterState State()=>ContextMerger.Apply(null,ContextTests.Update());

    [Fact]
    public void LearnedAccessSurvivesOtherMapsUnknownFlagsAndRestartButRejectsAnInvalidClientBuild()
    {
        var state=State();state.Sections["travel"]=new("partial",1000,JsonNode.Parse("""{"flights":[{"id":"flight:6","name":"A","mapId":1,"undiscovered":false,"observedAt":1000,"evidence":"TaxiWindow"}]}""")!.AsObject());
        state=state with{TravelKnowledge=TravelEvidence.Merge(state),MapObservation=null};
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        Assert.Contains("flight:6",NavigationPlanner.Access(state));
        state.Sections["travel"]=new("partial",1100,JsonNode.Parse("""{"flights":[{"id":"flight:6","name":"A","mapId":2,"observedAt":1100}]}""")!.AsObject());
        Assert.Contains("flight:6",NavigationPlanner.Access(state));
        state.Sections.Remove("travel");state.Sections["client"].Data!["build"]="different";
        Assert.DoesNotContain("flight:6",NavigationPlanner.Access(state));
    }

    [Theory]
    [InlineData("1.60.1")]
    [InlineData("1.60.2")]
    public async Task CompatiblePatchesRetainLegacyUnlocksAcrossSqliteRestartsWithoutRetainingOldPricesOrHints(string version)
    {
        var directory=Path.Combine(Path.GetTempPath(),"flight-patch-"+Guid.NewGuid().ToString("N"));
        try
        {
            var store=new SqliteCharacterStore(directory);
            var state=State() with { TravelKnowledge=new("Forever/1.60.1/71139",
                [new("flight:6","Learned origin",1,false,900,"TaxiWindow"),
                 new("flight:4","Unknown marker",1,null,1000,"MapHint"),
                 new("flight:8","Unlearned marker",1,true,1000,"MapHint"),
                 new("flight:9","Legacy unverified flag",1,false,1000)],
                [new("flight:6","flight:14",55,1000,"old-fare-context")]) };
            await store.SaveAsync(state,CancellationToken.None);
            state=(await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId,CancellationToken.None))!;
            state.Sections["client"].Data!["version"]=version;state.Sections["client"].Data!["build"]="71309";
            var retained=TravelEvidence.Merge(state);
            Assert.Equal("Forever/"+version+"/71309",retained.ClientKey);
            Assert.Equal(new[]{"flight:14","flight:6"},retained.Flights.Select(f=>f.Id).Order());
            Assert.All(retained.Flights,f=>{Assert.False(f.Undiscovered);Assert.Equal(1000,f.ObservedAt);Assert.Equal("Forever/1.60.1/71139",f.SourceClientKey);});
            Assert.Empty(retained.Fares);
            state=state with{TravelKnowledge=retained};
            await store.SaveAsync(state,CancellationToken.None);
            state=(await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId,CancellationToken.None))!;
            state.Sections["client"].Data!["version"]="1.60.3";state.Sections["client"].Data!["build"]="71399";
            Assert.Contains("flight:14",NavigationPlanner.Access(state));
            var providerFlight=TravelNavigation.PlanningContext(state).Flights.Single(f=>f.Id=="flight:14");
            Assert.Equal("Forever/1.60.1/71139",providerFlight.SourceClientKey);Assert.Equal(1000,providerFlight.ObservedAt);
            Assert.Empty(TravelEvidence.CurrentFares(state,1100));
            state.Sections["travel"]=new("partial",1100,JsonNode.Parse("""
                {"clientKey":"Forever/1.60.3/71399","fares":[{"from":"flight:6","to":"flight:14","costCopper":70,"observedAt":1100}]}
                """)!.AsObject());
            var quote=Assert.Single(TravelEvidence.CurrentFares(state,1101));
            Assert.Equal(70,quote.CostCopper);Assert.Equal("Forever/1.60.3/71399",quote.SourceClientKey);
            Assert.Empty(TravelEvidence.Merge(State()).Flights); // Another character never inherits these unlocks.
        }
        finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
    }

    [Theory]
    [InlineData("Forever","1.61.0","71309")]
    [InlineData("Forever","2.60.1","71309")]
    [InlineData("Classic","1.60.1","71309")]
    [InlineData("Forever","unknown","71309")]
    [InlineData("Forever","1.60","71309")]
    [InlineData("Forever","1.60.1","unknown")]
    public void IncompatibleClientsCannotReuseUnlocksFromEitherPersistenceOrTravelSections(string flavor,string version,string build)
    {
        var state=State();
        state.Sections["travel"]=new("partial",1000,JsonNode.Parse("""
            {"clientKey":"Forever/1.60.1/71139","flights":[{"id":"flight:6","name":"Origin","mapId":1,"undiscovered":false,"observedAt":1000,"evidence":"TaxiWindow"}],
             "fares":[{"from":"flight:6","to":"flight:14","costCopper":55,"observedAt":1000}]}
            """)!.AsObject());
        state=state with{TravelKnowledge=TravelEvidence.Merge(state)};
        state.Sections["client"].Data!["flavor"]=flavor;
        state.Sections["client"].Data!["version"]=version;state.Sections["client"].Data!["build"]=build;
        Assert.Empty(TravelEvidence.Merge(state).Flights);Assert.Empty(TravelEvidence.CurrentFares(state,1100));
    }

    [Fact]
    public void RetainedCollectorProofKeepsItsSourceWhileOldPatchQuotesAndPassiveFlagsCannotGrantAccess()
    {
        var state=State();state.Sections["client"].Data!["build"]="71309";
        state.Sections["travel"]=new("partial",1100,JsonNode.Parse("""
            {"clientKey":"Forever/1.60.1/71309","flights":[
              {"id":"flight:6","name":"Learned","mapId":1,"undiscovered":false,"observedAt":900,"evidence":"TaxiWindow","sourceClientKey":"Forever/1.60.1/71139"},
              {"id":"flight:8","name":"Unverified","mapId":1,"undiscovered":false,"observedAt":900,"sourceClientKey":"Forever/1.60.1/71139"}],
             "fares":[{"from":"flight:2","to":"flight:4","costCopper":55,"observedAt":1000,"sourceClientKey":"Forever/1.60.1/71139"}]}
            """)!.AsObject());
        var learned=Assert.Single(TravelEvidence.Merge(state).Flights);
        Assert.Equal("flight:6",learned.Id);Assert.Equal(900,learned.ObservedAt);Assert.Equal("Forever/1.60.1/71139",learned.SourceClientKey);
        Assert.Empty(TravelEvidence.CurrentFares(state,1100));
        state=state with{TravelKnowledge=TravelEvidence.Merge(state)};
        state.Sections.Remove("travel");state.Sections["client"].Data!["version"]="1.61.0";
        Assert.Empty(TravelEvidence.Merge(state).Flights); // The wrapper's newer key must not hide the original source.
    }

    [Fact]
    public void OlderFlightWindowProofAndFareProofOverrideNewerPassiveUnknownHintsWithoutRenewingTheirDates()
    {
        foreach (var fareOnly in new[] { false, true })
        {
            var state=State() with { TravelKnowledge=new("Forever/1.60.1/71139",
                [new("flight:4","Observed destination",1,null,2000,"MapHint")],
                fareOnly ? [new("flight:2","flight:4",110,1000,"old-price-context")] : []) };
            if(!fareOnly) state.Sections["travel"]=new("partial",2000,JsonNode.Parse("""
                {"flights":[{"id":"flight:4","name":"Observed destination","mapId":1,"undiscovered":false,"observedAt":1000,"evidence":"TaxiWindow"}]}
                """)!.AsObject());
            var learned=TravelEvidence.Merge(state).Flights.Single(f=>f.Id=="flight:4");
            Assert.False(learned.Undiscovered);Assert.Equal(1000,learned.ObservedAt);
            Assert.Contains("flight:4",NavigationPlanner.Access(state));
            state=state with{TravelKnowledge=TravelEvidence.Merge(state)};
            state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
            Assert.Contains("flight:4",NavigationPlanner.Access(state));
            Assert.Empty(TravelEvidence.CurrentFares(state,100000)); // Unlock evidence does not renew prices.
        }
    }

    [Fact]
    public void PassiveMapFlagsAndLegacyCacheCannotInventLearnedCharacterFlights()
    {
        var state=State() with{TravelKnowledge=new("Forever/1.60.1/71139",[new("flight:4","Unlearned destination",947,false,1000)],[]),
            MapObservation=new("available",1100,JsonNode.Parse("""{"mapId":947,"layers":{"flights":"available"},"points":[{"id":"flight:4","category":"Flight","mapId":947,"name":"Unlearned destination","flightUndiscovered":false}]}""")!.AsObject())};
        state.Sections["travel"]=new("partial",1100,JsonNode.Parse("""{"flights":[{"id":"flight:4","name":"Unlearned destination","mapId":947,"undiscovered":false,"observedAt":1100}]}""")!.AsObject());
        Assert.DoesNotContain("flight:4",NavigationPlanner.Access(state));
        Assert.Null(Assert.Single(TravelEvidence.Merge(state).Flights).Undiscovered);
        state.Sections["travel"].Data!["flights"]![0]!["evidence"]="TaxiWindow";
        Assert.Contains("flight:4",NavigationPlanner.Access(state));
    }

    [Fact]
    public void GameQuoteOverridesOnlyItsDirectionAndExpiresAfterPriceContextChanges()
    {
        var state=State();state.Sections["travel"]=new("partial",1000,JsonNode.Parse("""{"fares":[{"from":"flight:1","to":"flight:2","costCopper":55,"observedAt":1000}]}""")!.AsObject());
        state=state with{TravelKnowledge=TravelEvidence.Merge(state)};
        const string url="https://example.com/source";
        var a=new NavigationNode("a","A",1,.2,.3,url,"flight:1");var b=new NavigationNode("b","B",2,.2,.3,url,"flight:2");
        var graph=new NavigationNetwork("Forever/1.60.1/71139",1000,2000,[a,b],
            [new("flight","a","b","Flight",20,110,"Any",["flight:1","flight:2"],[],url,"Reference fare",true)],[],[new("Source",url)]);
        var priced=TravelEvidence.ApplyFares(graph,state,1001);
        Assert.Equal(55,Assert.Single(priced.Edges,e=>e.From=="a").CostCopper);
        Assert.Equal(110,Assert.Single(priced.Edges,e=>e.From=="b").CostCopper);
        state.Sections["travel"].Data!["priceRevision"]=2000;
        Assert.Equal(110,Assert.Single(TravelEvidence.ApplyFares(graph,state,1002).Edges,e=>e.From=="a").CostCopper);
        Assert.Empty(TravelEvidence.CurrentFares(state,100000));
    }

    [Fact]
    public void RoutineObservationTimestampsDoNotDiscardAnObservedDiscountButRealPriceContextChangesDo()
    {
        var state=State();state.Sections["legacy"]=new("partial",1000,JsonNode.Parse("""{"trees":[{"observedAt":1000,"spent":2}]}""")!.AsObject());
        var first=TravelEvidence.FareContext(state);
        state.Sections["legacy"].Data!["trees"]![0]!["observedAt"]=1100;
        Assert.Equal(first,TravelEvidence.FareContext(state));
        state.Sections["legacy"].Data!["trees"]![0]!["spent"]=3;
        Assert.NotEqual(first,TravelEvidence.FareContext(state));
    }
}
