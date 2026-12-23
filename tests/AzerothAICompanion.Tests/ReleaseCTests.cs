using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ReleaseCTests
{
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update());
    private static ObservedSection Section(string json, long at = 1001, string status = "available") =>
        new(status, at, JsonNode.Parse(json)!.AsObject());
    private static CharacterState Accept(CharacterState state, ObjectiveDefinition definition, string id = "objective:test")
    {
        state = PlayerObjectives.Apply(state, new("Create", id, definition), 998);
        return PlayerObjectives.Apply(state, new("Accept", id), 999);
    }
    private static CharacterState Observe(CharacterState state) => PlayerObjectives.Observe(state, [], "export", 1010);
    private static ObjectiveCriterion Goal(string kind, string target, long minimum = 1) =>
        new(kind, kind, kind) { Target = target, Minimum = minimum };

    [Fact]
    public void TrainingLimitDoesNotFinishMasteryOrRecipeGoals()
    {
        var state = Accept(State(), new("Develop", Criteria: [Goal("ProfessionMastery","9",300)]));
        state = Accept(state, new("Recipes", Criteria: [Goal("Recipe","14")]), "objective:recipes");
        state.Sections["professions"] = Section("""{"observedSkillLines":[{"skillId":9,"rank":75,"maximumRank":75}]}""");
        Assert.All(Observe(state).Objectives.Items, o => Assert.Equal(ObjectiveStatus.Active,o.Status));
        state.Sections["professions"] = Section("""{"observedSkillLines":[{"skillId":9,"rank":300,"maximumRank":300}]}""");
        state = Observe(state);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items[0].Status);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items[1].Status);
    }

    [Fact]
    public void PartialScopeAndAccountCreditDoNotFinishACharacterCollection()
    {
        var state = Accept(State(),new("Stories", Criteria: [Goal("QuestHistory","5"),Goal("LegacyChallenge","7")])
            { PartialCatalogue=true });
        state.Sections["completedQuests"]=Section("""{"historicalCompletedIds":[5]}""");
        state.Sections["legacy"]=Section("""{"challenges":[{"id":7,"completed":true,"earnedByMe":false}]}""");
        state = Observe(state);
        Assert.Single(state.Objectives.Items.Single().Evidence);
        state.Sections.Remove("completedQuests");
        state.Sections["legacy"]=Section("""{"challenges":[{"id":7,"earnedByMe":true}]}""");
        state = Observe(state);
        var objective = state.Objectives.Items.Single();
        Assert.Equal(2,objective.Evidence.Count);
        Assert.Equal(ObjectiveStatus.Active,objective.Status);
        Assert.Contains("scope incomplete", CompletionReview.Collections(state));
        state=PlayerObjectives.Apply(state,new("Edit",objective.Id,objective.Definition with { PartialCatalogue=false }),1010);
        Assert.Equal(ObjectiveStatus.Completed,Observe(state).Objectives.Items.Single().Status);
    }

    [Fact]
    public void SeparateCollectionEntriesSurviveChangesAndPerksRequireCommittedRanks()
    {
        var state = Accept(State(),new("Chosen list",Criteria:[Goal("Title","1"),Goal("Companion","2"),
            Goal("CollectedItem","3"),Goal("LegacyPerk","4",2),Goal("ReputationPoints","5",200)]));
        state.Sections["titles"]=Section("""{"known":[{"id":1}]}""");
        state.Sections["companions"]=Section("""{"known":[{"id":2}]}""");
        state.Sections["inventory"]=Section("""{"contents":[{"itemId":3,"stackCount":1}]}""");
        state.Sections["legacy"]=Section("""{"trees":[{"status":"partial","data":{"hasStagedChanges":true,"allocatedNodes":[{"nodeId":4,"ranksPurchased":2}]}}]}""");
        state.Sections["reputation"]=Section("""{"observedFactions":[{"factionId":5,"reputation":200,"nextThreshold":450}]}""");
        state = Observe(state);
        Assert.Contains("250 to next threshold",CompletionReview.Collections(state));
        Assert.Equal(4,state.Objectives.Items.Single().Evidence.Count);
        state.Sections["inventory"]=Section("""{"contents":[]}""");
        state.Sections["legacy"].Data!["trees"]![0]!["data"]!["hasStagedChanges"]=false;
        Assert.Equal(ObjectiveStatus.Completed, Observe(state).Objectives.Items.Single().Status);
    }

    [Fact]
    public void UpkeepForecastUsesSpendableGoldAndUnknownDurabilityCannotReopen()
    {
        var state=Accept(State(),new("Repairs",Criteria:[Goal("Durability","",90)]) { Maintain=true,ExpectedCopper=50,CostEveryDays=5 });
        state.Sections["character"].Data!["moneyCopper"]=450;
        state.Sections["equipment"]=Section("""{"durabilityChecked":true,"slots":[{"durability":9,"maximumDurability":10}]}""");
        Assert.Equal(150m,CompletionReview.Forecast(state,1001).RemainingAfter30Days);
        state=Observe(state);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items.Single().Status);
        state.Sections["equipment"]=Section("""{"slots":[]}""",1002);
        Assert.Equal(ObjectiveStatus.Completed,Observe(state).Objectives.Items.Single().Status);
        state.Sections["equipment"]=Section("""{"durabilityChecked":true,"slots":[{"durability":1,"maximumDurability":10}]}""",1003);
        Assert.Equal(ObjectiveStatus.Active,Observe(state).Objectives.Items.Single().Status);
    }

    private static CharacterState Workshop()
    {
        var state=State();
        state.Sections["inventory"]=Section("""{"contents":[{"itemId":1,"stackCount":4}]}""");
        state.Sections["recipes"]=Section("""
            {"observedClient":{"flavor":"Forever","version":"1.60.1","build":"71139"},
             "professions":{"5":{"knownById":{
              "11":{"recipeId":11,"outputItemId":3,"minimumOutput":2,"outputQuantity":4,"observedAt":1000,
                "reagents":[{"required":true,"quantityRequired":2,"reagents":[{"itemID":2}]}]},
              "12":{"recipeId":12,"outputItemId":2,"minimumOutput":1,"outputQuantity":1,"observedAt":1000,
                "reagents":[{"required":true,"quantityRequired":3,"reagents":[{"itemID":1}]}]}
             }}}}
            """);
        state.Sections["auctions"]=Section("""
            {"observedClient":{"flavor":"Forever","version":"1.60.1","build":"71139"},
             "query":{"kind":"commodity","itemId":1},"results":[{"quantity":40,"unitPriceCopper":10}]}
            """);
        return CraftPlanning.Observe(state,"original",1002);
    }

    [Fact]
    public void NestedProductionUsesMinimumYieldReservationsAndOriginalAsks()
    {
        var state=CraftPlanning.Observe(Workshop(),"replay",1004);
        Assert.Equal("original",Assert.Single(state.MarketHistory).Export);
        state.Strategy.Reservations.Add(new("reserve:one","","Item",1,2,"Held","",true,
            new("Player","manual","Forever/1.60.1/71139",1000,2000,new string('a',64)),1000));
        var plan=CraftPlanning.Plan(state,3,3,1004);
        Assert.Null(plan.Uncertainty);
        Assert.Equal(2,plan.Materials[0].Crafts);
        Assert.Equal(4,plan.Materials[1].Crafts);
        Assert.Equal(10,plan.Materials[2].Shortfall);
        Assert.Equal(100m,plan.InputAskCopper);
        Assert.Null(plan.GrossSpreadCopper);
        Assert.Contains(GameDataSnapshot.CharacterRecords(state,1004),r=>r.Id=="market/1/0");
        var restored=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        Assert.Equal(1001,Assert.Single(restored.MarketHistory).ObservedAt);
        restored.Sections["client"].Data!["build"]="71140";
        Assert.Null(CraftPlanning.Plan(restored,3,3,1004).InputAskCopper);
        Assert.DoesNotContain(GameDataSnapshot.CharacterRecords(restored,1004),r=>r.Category=="MarketAsk");
    }

    [Fact]
    public void CyclesUnknownYieldsAndAlternativesStayUnpriced()
    {
        var state=Workshop();
        var recipe=state.Sections["recipes"].Data!["professions"]!["5"]!["knownById"]!["11"]!;
        var options=recipe["reagents"]![0]!["reagents"]!.AsArray();
        options[0]!["itemID"]=3;
        Assert.Contains("Cyclic",CraftPlanning.Plan(state,3,3,1004).Uncertainty);
        options.Add(new JsonObject{["itemID"]=4});
        Assert.Contains("alternative",CraftPlanning.Plan(state,3,3,1004).Uncertainty);
        recipe["minimumOutput"]=null;
        Assert.Null(CraftPlanning.Plan(state,3,3,1004).InputAskCopper);
    }

    [Fact]
    public void OnlyPositiveJournalSpeciesAndTitlesAreExported()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/ContextCollectors.lua")));
        lua.DoString("""
            GetNumTitles=function() return 3 end
            IsTitleKnown=function(i) return i==2 end
            GetTitleName=function(i) return "Test" end
            local titles=A.collectors.titles().known
            assert(#titles==1 and titles[1].id==2)
            C_PetJournal={GetOwnedPetIDs=function() return {"secret1","secret2"} end,
                GetPetInfoTableByPetID=function(id) return {speciesID=10,customName="secret",name="Pet"} end}
            local data=A.collectors.companions()
            assert(#data.known==1 and data.known[1].id==10 and not A.Json.encode(data):find("secret"))
            """);
    }
}
