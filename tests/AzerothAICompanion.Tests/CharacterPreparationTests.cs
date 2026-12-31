using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CharacterPreparationTests
{
    private const string Answer="""
        {"text":"Reviewed.","nextSteps":"1. Prepare for the selected activity.","questAdvice":"Prepare before the next run.",
         "professionAdvice":"","gearAdvice":"","sources":[],
         "preparationReview":{"classTraining":"Compare the observed rank with applicable offerings; price unresolved.",
           "talentAllocation":"Review the current build against the chosen story and the next verified point opportunity.",
           "dungeonQuests":"Review unfinished eligible dungeon quests and their pickup prerequisites before entry.",
           "activityReadiness":"Comfortable readiness is conditional on resolving the role upgrade."}}
        """;
    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        return state with{Preferences=state.Preferences with{GroupRole="Healer",AllowChallenging=false},
            Sections=new(state.Sections)
            {
                ["character"]=new("available",1000,new(){["classToken"]="FIXTURE",["level"]=22,["moneyCopper"]=25299,
                    ["experience"]=18600,["requiredExperience"]=20000}),
                ["spells"]=new("partial",1000,JsonNode.Parse("""
                    {"coverage":"Visible learned entries only","known":[{"spellId":100,"name":"Fixture spell","rank":"Rank 1"}]}
                    """)!.AsObject()),
                ["trainer"]=new("stale",900,JsonNode.Parse("""
                    {"coverage":"Filtered services","source":{"npcName":"Unrelated service"},"services":[]}
                    """)!.AsObject())
            }};
    }
    private static void Evidence(JsonNode input,long money=25299,int? experience=18600,int? requiredExperience=20000)
    {
        var preparation=input["preparationPlanning"]!;
        Assert.Equal("Healer",preparation["groupRole"]!.GetValue<string>());
        Assert.False(preparation["allowChallenging"]!.GetValue<bool>());
        Assert.Equal(22,preparation["character"]!["data"]!["level"]!.GetValue<int>());
        Assert.Equal(1000,preparation["character"]!["observedAt"]!.GetValue<long>());
        Assert.Equal(experience,preparation["character"]!["data"]!["experience"]?.GetValue<int>());
        Assert.Equal(requiredExperience,preparation["character"]!["data"]!["requiredExperience"]?.GetValue<int>());
        Assert.Equal(money,preparation["character"]!["data"]!["moneyCopper"]!.GetValue<long>());
        Assert.Equal("partial",preparation["knownSpells"]!["status"]!.GetValue<string>());
        Assert.Equal("spells",preparation["knownSpells"]!["observationId"]!.GetValue<string>());
        Assert.Null(preparation["knownSpells"]!["data"]);
        Assert.Equal("stale",preparation["trainer"]!["status"]!.GetValue<string>());
        Assert.Equal(900,preparation["trainer"]!["observedAt"]!.GetValue<long>());
        Assert.Equal("trainer",preparation["trainer"]!["observationId"]!.GetValue<string>());
        Assert.Null(preparation["trainer"]!["data"]);
        Assert.Null(preparation["character"]!["data"]!["x"]);
    }

    [Fact]
    public async Task SubscriptionAssessmentDeltasRetainRanksAndFundsAndReflectSubsequentLearning()
    {
        var state=State();var update=ContextTests.Update();
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=Answer};var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var answer=await advisor.RecommendAsync(state,update,default);
        var delta=ContextTests.Update("delta",1,2,"quest-only") with{Sections=new()};
        state=ContextMerger.Apply(state with{ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(state,delta,default);
        var learned=state.Sections["spells"] with{ObservedAt=1002,Data=JsonNode.Parse("""
            {"coverage":"Visible learned entries only","known":[{"spellId":101,"name":"Fixture spell","rank":"Rank 2"}]}
            """)!.AsObject()};
        var purchase=ContextTests.Update("delta",2,3,"after-learning") with{Sections=new(){["spells"]=learned,
            ["character"]=state.Sections["character"] with{Data=new(){["classToken"]="FIXTURE",["level"]=22,["moneyCopper"]=0}}}};
        state=ContextMerger.Apply(state,purchase);
        await advisor.RecommendAsync(state,purchase,default);
        var turns=rpc.Calls.Where(c=>c.Method=="turn/start").ToList();Assert.Equal(3,turns.Count);
        var inputs=turns.Select(t=>JsonNode.Parse(t.Parameters["input"]![0]!["text"]!.GetValue<string>())!).ToList();
        Evidence(inputs[0]);Evidence(inputs[1]);Evidence(inputs[2],0,null,null);
        for (var index = 0; index < 3; index++)
        {
            var lookup = rpc.ToolSessions[index].Invoke("game_data_query", new() { ["dataset"] = "observations", ["id"] = "spells/known/0" });
            var spell = JsonNode.Parse(lookup["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;
            Assert.Equal(index == 2 ? "Rank 2" : "Rank 1", spell["data"]!["value"]!["rank"]!.GetValue<string>());
            Assert.Equal(index == 2 ? 1002 : 1000, spell["provenance"]!["observedAt"]!.GetValue<long>());
        }
        Assert.Null(inputs[1]["sections"]!["spells"]); // The retained positive observation remains available through the frozen lookup.
        Assert.Single(rpc.Calls,c=>c.Method=="thread/start");
        Assert.All(turns,t=>Assert.Contains(t.Parameters["outputSchema"]!["required"]!.AsArray(),
            field=>field!.GetValue<string>()=="preparationReview"));
        Assert.NotNull(answer.Advice!.PreparationReview);Assert.False(answer.WebResearchPerformed);
        Assert.Contains("current build",answer.Advice.PreparationReview.TalentAllocation);
        Assert.Contains("before entry",answer.Advice.PreparationReview.DungeonQuests);
        Assert.Null(answer.MapPins); // A model review cannot create researched markers.
    }

    [Fact]
    public async Task PartialSpellbookRetainsAllLearnedRanksInNameLookupsAcrossAssessmentDeltas()
    {
        var state=State();
        state.Sections["spells"].Data!["known"]=JsonNode.Parse("""
            [{"spellId":100,"name":"Fixture spell","rank":"Rank 1"},
             {"spellId":101,"name":"Fixture spell","rank":"Rank 2"}]
            """);
        var original=JsonSerializer.Serialize(state,Protocol.Json);
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=Answer};var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var answer=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"quest-only") with{Sections=new()};
        var changed=ContextMerger.Apply(state with{ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(changed,delta,default);
        Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));
        // Later mutations must not replace the two request-owned positive rank observations.
        state.Sections["spells"].Data!["known"]!.AsArray().RemoveAt(1);
        foreach(var session in rpc.ToolSessions)
        {
            JsonNode Lookup(JsonObject arguments)
            {
                var response=session.Invoke("game_data_query",arguments);
                Assert.True(response["success"]!.GetValue<bool>());
                return JsonNode.Parse(response["contentItems"]![0]!["text"]!.GetValue<string>())!;
            }
            var lower=Lookup(new(){["dataset"]="observations",["id"]="spells/known/0"});
            Assert.Equal("Rank 1",lower["records"]![0]!["data"]!["value"]!["rank"]!.GetValue<string>());
            var first=Lookup(new(){["dataset"]="observations",["text"]="Fixture spell",["limit"]=1});
            Assert.Equal(2,first["total"]!.GetValue<int>());
            var second=Lookup(new(){["dataset"]="observations",["text"]="Fixture spell",["limit"]=1,
                ["offset"]=first["nextOffset"]!.GetValue<int>()});
            Assert.Null(second["nextOffset"]);
            var rank=Assert.Single(second["records"]!.AsArray())!;
            Assert.Equal("Rank 2",rank["data"]!["value"]!["rank"]!.GetValue<string>());
            Assert.Equal("partial",rank["data"]!["status"]!.GetValue<string>());
            Assert.Equal(1000,rank["provenance"]!["observedAt"]!.GetValue<long>());
        }
        if (EngineFixture.Official)
        {
            var instructions=Assert.Single(rpc.Calls,call=>call.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("inspect every matching learned entry and follow nextOffset",instructions);
            Assert.Contains("Public trainer listings establish offerings",instructions);
            Assert.Contains("preparationReview.conditionalTraining",instructions);
            Assert.Contains("an exact row lookup cannot establish that higher ranks are unlearned",instructions);
        }
        Assert.Null(answer.Memory);Assert.False(answer.WebResearchPerformed);
    }

    private sealed class TrainingStore(CharacterState state) : ICharacterStore
    {
        public CharacterState Current { get; private set; } = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(Current);
        public Task SaveAsync(CharacterState next, CancellationToken token) { Current=next; return Task.CompletedTask; }
    }

    private sealed class TrainingAdvisor : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
            => Task.FromResult(TrainingAnswer());
    }

    [Fact]
    public async Task RepeatedAssessmentPublishesConditionalOptionsOnlyOnce()
    {
        var store=new TrainingStore(State());
        var engine=new ObservationEngine(store,new TrainingAdvisor(),TimeProvider.System);
        var id=store.Current.CharacterId;
        await engine.AskAsync(id,"Assess",null,false,default);
        Assert.Equal(2,store.Current.ShownTraining.Count);
        Assert.Contains("Fixture spell",BriefingPresentation.From(store.Current.Advice,store.Current).Advice.Quests);
        await engine.AskAsync(id,"Reassess",null,false,default);
        Assert.Equal(2,store.Current.ShownTraining.Count);
        Assert.DoesNotContain("Fixture spell",BriefingPresentation.From(store.Current.Advice,store.Current).Advice.Quests);
    }

    private static Recommendation TrainingAnswer()
    {
        var response = JsonNode.Parse(Answer)!;
        response["preparationReview"]!["conditionalTraining"] = JsonNode.Parse("""
            [{"spellId":101,"name":"Fixture spell","rank":2,"sourceUrl":"https://example.org/training"},
             {"spellId":101,"name":"Fixture spell","rank":2,"sourceUrl":"https://example.org/training"},
             {"spellId":102,"name":"New skill","rank":0,"sourceUrl":"https://example.org/training"}]
            """);
        return new("Reviewed", [new("Training","https://example.org/training")], "fixture",
            WebResearchPerformed:true, Advice:AdviceFormat.Parse(response).Sections);
    }

    [Fact]
    public void ConditionalTrainingIsGroupedOncePerCharacterAndSurvivesRestartWithoutReissuing()
    {
        var state=State();
        var answer=TrainingAnswer();
        var panels=ClassTraining.Screen(answer.Advice!,state,answer);
        Assert.Empty(state.ShownTraining);
        var published=ClassTraining.Publish(state with { Advice=panels, AssessedSections=state.Sections });
        var saved=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(published,Protocol.Json),Protocol.Json)!;
        Assert.Equal(2,saved.ShownTraining.Count);
        var shown=BriefingPresentation.From(saved.Advice,saved).Advice;
        Assert.Contains("Fixture spell (Rank 2), New skill",shown.Quests);
        Assert.Equal(panels.NextSteps,shown.NextSteps);
        var changed=saved with { Sections=new(saved.Sections) { ["client"]=ContextTests.FutureClient().Sections["client"] } };
        Assert.Equal(panels.Quests,BriefingPresentation.From(changed.Advice,changed).Advice.Quests);
        Assert.DoesNotContain("Fixture spell",saved.Advice.Quests);
        Assert.Empty(ClassTraining.Screen(answer.Advice!,saved,answer).PreparationReview!.ConditionalTraining);
        Assert.Equal(2,ClassTraining.Screen(answer.Advice!,State(),answer).PreparationReview!.ConditionalTraining.Count);
        var higher=answer.Advice! with { PreparationReview=answer.Advice!.PreparationReview! with
            { ConditionalTraining=[new(103,"Fixture spell",3,"https://example.org/training")] } };
        Assert.Single(ClassTraining.Screen(higher,saved,answer).PreparationReview!.ConditionalTraining);
    }

    [Theory]
    [InlineData(101,"Other spelling","")]
    [InlineData(105,"Fixture spell","Rank 2")]
    [InlineData(106,"Fixture spell","Rank 3")]
    [InlineData(107,"Fixture spell","")]
    public void LearningOverridesLowerRanksBeforeDuringAndAfterResearch(int id,string name,string rank)
    {
        var state=State();
        var answer=TrainingAnswer();
        var panels=ClassTraining.Screen(answer.Advice!,state,answer);
        var published=ClassTraining.Publish(state with { Advice=panels, AssessedSections=state.Sections });
        var entries=state.Sections["spells"].Data!["known"]!.AsArray();
        entries.Add(new JsonObject { ["spellId"]=id, ["name"]=name, ["rank"]=rank });
        entries.Add(new JsonObject { ["spellId"]=102, ["name"]="New skill" });
        Assert.Empty(ClassTraining.Screen(answer.Advice!,state,answer).PreparationReview!.ConditionalTraining);
        Assert.Empty(ClassTraining.Publish(state with { Advice=panels, AssessedSections=state.Sections }).ShownTraining);
        Assert.Equal(panels.Quests,BriefingPresentation.From(published.Advice,published).Advice.Quests);
    }

    [Fact]
    public void ConditionalTrainingRequiresObservedResearchMatchingCitationAndPartialBook()
    {
        var state=State();
        var answer=TrainingAnswer();
        foreach(var invalid in new[]{answer with { WebResearchPerformed=false },answer with { Sources=[] }})
            Assert.Empty(ClassTraining.Screen(answer.Advice!,state,invalid).PreparationReview!.ConditionalTraining);
        state.Sections.Remove("spells");
        Assert.Empty(ClassTraining.Screen(answer.Advice!,state,answer).PreparationReview!.ConditionalTraining);
        var response=JsonNode.Parse(Answer)!;
        response["preparationReview"]!["conditionalTraining"]=JsonNode.Parse("""[{"spellId":1}]""");
        Assert.Throws<ProtocolException>(()=>AdviceFormat.Parse(response));
    }

    [Fact]
    public void MissingEvidenceStaysUnknownAndPrivateReviewRoundTripsWithoutBecomingAnObservation()
    {
        var state=State() with{Sections=new()};
        var context=JsonSerializer.SerializeToNode(CharacterPreparation.Context(state),Protocol.Json)!;
        Assert.Null(context["character"]);Assert.Null(context["knownSpells"]);Assert.Null(context["trainer"]);
        Assert.Null(context["talents"]);Assert.Null(context["legacy"]);
        var response=JsonNode.Parse(Answer)!;
        response["preparationReview"]!["opportunityWindows"]=JsonNode.Parse("""
            [{"target":"Story run","timing":"Verify range","preparation":"Check prerequisites","checkpoint":"Before next trip"}]
            """);
        var advice=AdviceFormat.Parse(response).Sections;
        var saved=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state with{Advice=advice},Protocol.Json),Protocol.Json)!;
        Assert.Equal(JsonSerializer.Serialize(advice.PreparationReview,Protocol.Json),
            JsonSerializer.Serialize(saved.Advice.PreparationReview,Protocol.Json));
        Assert.Equal("Before next trip",Assert.Single(saved.Advice.PreparationReview!.OpportunityWindows).Checkpoint);
        Assert.Empty(saved.Sections);Assert.Empty(saved.NextStepChecks);
        Assert.Equal(advice.PreparationReview,advice.Merge(new(Navigation:"Local route.")).PreparationReview);
        Assert.Null(advice.Merge(new(NextSteps:"1. A replacement action.")).PreparationReview);
        Assert.Null(ChatFormat.Schema()["properties"]?["preparationReview"]);
        Assert.Null(NavigationRequests.Schema()["properties"]?["preparationReview"]);
    }

    [Fact]
    public void ExperienceForecastRequiresValidCurrentEvidenceAndDoesNotBankRestedExperience()
    {
        var state=State();
        var character=state.Sections["character"];
        character.Data!["restedExperience"]=5000;
        JsonNode Planning()=>JsonSerializer.SerializeToNode(CompactAdviceContext.Preparation(state),Protocol.Json)!;
        Assert.Equal(1400,Planning()["experienceToNextLevel"]!.GetValue<int>());
        Assert.Equal(5000,Planning()["character"]!["data"]!["restedExperience"]!.GetValue<int>());
        state.Sections["character"]=character with{Status="stale"};
        Assert.Null(Planning()["experienceToNextLevel"]);
        state.Sections["character"]=character;
        foreach(int? xp in new int?[]{null,-1,20000,21000})
        {
            character.Data["experience"]=xp;
            Assert.Null(Planning()["experienceToNextLevel"]);
        }
    }

    [Fact]
    public async Task QuestOnlyChangesKeepLocalProfessionEvidenceAndIndependentPreparationDecisions()
    {
        var state=State();
        state.Sections["professions"]=new("partial",987,JsonNode.Parse("""
            {"observedSkillLines":[{"skillId":42,"rank":18,"maximumRank":75,"name":"Fixture skill"}]}
            """)!.AsObject());
        state.Sections["zone"]=new("partial",996,new(){["zone"]="Fixture coast",["mapId"]=99});
        var answer=JsonNode.Parse(Answer)!;
        answer["preparationReview"]!["professionOpportunities"]="No matching goal.";
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=answer.ToJsonString()};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var first=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"quest-only") with {Sections=new()
            {["quests"]=new("partial",1001,new(){["active"]=new JsonArray()})}};
        var changed=ContextMerger.Apply(state with {ProviderResponseId=first.ProviderResponseId,RequestsSinceRefresh=1},delta);
        var result=await advisor.RecommendAsync(changed,delta,default);
        Assert.Equal("No matching goal.",result.Advice!.PreparationReview!.ProfessionOpportunities);
        if (EngineFixture.Official)
        {
            var instructions=Assert.Single(rpc.Calls,c=>c.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("Sum distinct imminent hand-ins once",instructions);
            Assert.Contains("Estimate kills only with supported XP",instructions);
            Assert.Contains("actively research BOTH the next allocation and training",instructions);
            Assert.Contains("which suitable class trainer to visit",instructions);
            Assert.Contains("A broad profession goal covers learned secondary skills",instructions);
            Assert.Contains("when professions are unimportant or excluded",instructions);
        }
        var turns=rpc.Calls.Where(c=>c.Method=="turn/start").ToList();
        Assert.Equal(2,turns.Count);
        foreach(var turn in turns)
        {
            var input=JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            var planning=input["preparationPlanning"]!;
            Assert.Equal(1400,planning["experienceToNextLevel"]!.GetValue<int>());
            Assert.Equal(987,planning["professions"]!["observedAt"]!.GetValue<long>());
            Assert.Equal("zone",planning["zone"]!["observationId"]!.GetValue<string>());
            Assert.Contains(turn.Parameters["outputSchema"]!["properties"]!["preparationReview"]!["required"]!.AsArray(),
                field=>field!.GetValue<string>()=="professionOpportunities");
        }
        var rows=rpc.ToolSessions[1].Invoke("game_data_query",new(){["dataset"]="observations",["text"]="professions/observedSkillLines"});
        Assert.Contains("Fixture skill",rows.ToJsonString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"classTraining\":42,\"activityReadiness\":\"Reviewed\"}")]
    [InlineData("{\"classTraining\":\"Reviewed\",\"activityReadiness\":null}")]
    [InlineData("{\"classTraining\":\"Reviewed\",\"activityReadiness\":\"Reviewed\",\"talentAllocation\":null}")]
    [InlineData("{\"classTraining\":\"Reviewed\",\"activityReadiness\":\"Reviewed\",\"talentAllocation\":42}")]
    [InlineData("{\"classTraining\":\"Reviewed\",\"activityReadiness\":\"Reviewed\",\"dungeonQuests\":null}")]
    [InlineData("{\"classTraining\":\"Reviewed\",\"activityReadiness\":\"Reviewed\",\"dungeonQuests\":42}")]
    [InlineData("{\"classTraining\":\"\",\"activityReadiness\":\"\",\"opportunityWindows\":[{\"target\":\"\",\"timing\":\"Now\",\"preparation\":\"Carry gear\",\"checkpoint\":\"Before leaving\"}]}")]
    public void IncompletePresentReviewIsRejectedWhileLegacyAdviceRemainsReadable(string malformed)
    {
        var answer=JsonNode.Parse(Answer)!;answer["preparationReview"]=JsonNode.Parse(malformed);
        Assert.Throws<ProtocolException>(()=>AdviceFormat.Parse(answer));
        answer.AsObject().Remove("preparationReview");Assert.Null(AdviceFormat.Parse(answer).Sections.PreparationReview);
    }

    [Fact]
    public void EmptyPreparationFindingsKeepTheIndependentAdvice()
    {
        var answer = JsonNode.Parse(Answer)!;
        var original = AdviceFormat.Parse(answer).Sections;
        answer["preparationReview"] = JsonNode.Parse("""
            {"conditionalTraining":[],"opportunityWindows":[],"classTraining":"","talentAllocation":"",
             "dungeonQuests":"","flightPoints":"","professionOpportunities":"","activityReadiness":""}
            """);

        var advice = AdviceFormat.Parse(answer).Sections;
        Assert.False(string.IsNullOrWhiteSpace(advice.NextSteps));
        Assert.Equal(original.NextSteps, advice.NextSteps);
        Assert.Equal("", advice.PreparationReview!.ClassTraining);
        Assert.Equal("", advice.PreparationReview.ActivityReadiness);
        Assert.Empty(advice.PreparationReview.ConditionalTraining);
        Assert.Empty(advice.PreparationReview.OpportunityWindows);
    }

    [Fact]
    public void LegacyPreparationReviewsRemainReadableWithoutInventingATalentFinding()
    {
        var answer=JsonNode.Parse(Answer)!;answer["preparationReview"]!.AsObject().Remove("talentAllocation");
        answer["preparationReview"]!.AsObject().Remove("dungeonQuests");
        Assert.Equal("",AdviceFormat.Parse(answer).Sections.PreparationReview!.TalentAllocation);
        Assert.Equal("",AdviceFormat.Parse(answer).Sections.PreparationReview!.DungeonQuests);
    }

    [Theory]
    [InlineData(0,false,18600,20000)]
    [InlineData(0,false,1000,20000)]
    [InlineData(0,false,null,null)]
    [InlineData(1,true,18600,20000)]
    public async Task TalentReviewRequiresCurrentBuildEvidenceAndKeepsUnchangedPointsOnQuestDeltas(
        int points,bool staged,int? experience,int? requiredExperience)
    {
        var state=State();
        state.Sections["character"].Data!["experience"]=experience;
        state.Sections["character"].Data!["requiredExperience"]=requiredExperience;
        state.Sections["talents"]=new("partial",910,JsonNode.Parse("""
            {"allocatedNodes":[{"nodeId":10,"currentRank":2}],
             "purchasableEntries":[{"nodeId":20,"canPurchase":false}],
             "treeCurrencies":[{"treeId":1,"currencies":[{"traitCurrencyID":2,"quantity":0,"spent":2}]}],
             "hasStagedChanges":false}
            """)!.AsObject());
        state.Sections["talents"].Data!["treeCurrencies"]![0]!["currencies"]![0]!["quantity"]=points;
        state.Sections["talents"].Data!["hasStagedChanges"]=staged;
        state.Sections["legacy"]=new("partial",900,JsonNode.Parse("""
            {"trees":[{"treeId":3,"status":"partial","data":{"treeCurrencies":[
              {"treeId":3,"currencies":[{"traitCurrencyID":4,"quantity":1}]}]}}]}
            """)!.AsObject());
        var original=JsonSerializer.Serialize(state,Protocol.Json);
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=Answer};var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var result=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"quest-only") with {Sections=new()
            {["quests"]=new("partial",1001,new(){["active"]=new JsonArray()})}};
        var changed=ContextMerger.Apply(state with {ProviderResponseId=result.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(changed,delta,default);
        var start=Assert.Single(rpc.Calls,call=>call.Method=="thread/start").Parameters;
        if (EngineFixture.Official)
        {
            Assert.Contains("also assess the talent point opportunity at that milestone",start["baseInstructions"]!.GetValue<string>());
            Assert.Contains("An early XP bar, unknown XP or an allocation several levels away",start["baseInstructions"]!.GetValue<string>());
        }
        var turns=rpc.Calls.Where(call=>call.Method=="turn/start").ToList();Assert.Equal(2,turns.Count);
        foreach(var turn in turns)
        {
            var input=JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            var preparation=input["preparationPlanning"]!;
            Assert.Equal(experience,preparation["character"]!["data"]!["experience"]?.GetValue<int>());
            Assert.Equal(requiredExperience,preparation["character"]!["data"]!["requiredExperience"]?.GetValue<int>());
            foreach (var section in new[] { "talents", "legacy" })
            {
                Assert.Equal(section, preparation[section]!["observationId"]!.GetValue<string>());
                Assert.Equal(state.Sections[section].ObservedAt, preparation[section]!["observedAt"]!.GetValue<long>());
                Assert.Null(preparation[section]!["data"]);
            }
            Assert.Contains(turn.Parameters["outputSchema"]!["properties"]!["preparationReview"]!["required"]!.AsArray(),
                field=>field!.GetValue<string>()=="talentAllocation");
        }
        var deltaInput=JsonNode.Parse(turns[1].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Null(deltaInput["sections"]!["talents"]);Assert.Null(deltaInput["sections"]!["legacy"]);
        Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Null(result.Memory);Assert.False(result.WebResearchPerformed);Assert.Null(result.MapPins);
    }

}
