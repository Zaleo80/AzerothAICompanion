using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Tests;

public sealed class WorldKnowledgeTests
{
    private const string Url="https://www.wowhead.com/forever/quest=42/fixture";
    private const string Client="Forever/1.60.1/71139";
    private static readonly WorldFinding Link=new("quest:42","requires","item:123","Private explanation",Url,Client,true);

    [Fact]
    public void ChangedQuestBeatsIncidentalTextWhileOtherFactsRemainQueryable()
    {
        var update=ContextTests.Update() with {Events=[new(1,"quest_accepted","42",1000)]};
        var fact=new WorldFact(Link,1000,1000+180*86400);
        var other=fact with {Finding=Link with {Subject="quest:256",SourceUrl="https://www.wowhead.com/forever/quest=256/fixture"}};
        var state=ContextMerger.Apply(null,ContextTests.Update()) with {WorldFacts=[other,fact],Advice=new(NextSteps:"1. Read the private explanation.")};
        state.Sections["quests"]=new("available",1000,new(){["active"]=new JsonArray()});
        var request=new KnowledgeRequest(state,update,1001);
        Assert.Equal(2,request.Records.Count);
        var facts=JsonSerializer.SerializeToNode(request.Summary,Protocol.Json)!["facts"]!.AsArray();
        Assert.Equal(fact.Id,Assert.Single(facts)!["id"]!.ToString());
        var sharedName=state with {Advice=new(NextSteps:"1. Read [Private explanation].")};
        var linked=new KnowledgeRequest(sharedName,update,1001);
        Assert.Equal(2,JsonSerializer.SerializeToNode(linked.Summary,Protocol.Json)!["facts"]!.AsArray().Count);
    }

    [Fact]
    public async Task ConfirmedEarlierPickupRetiresOnlyTheDisprovedMinimumWithoutProviderWork()
    {
        var directory=Directory.CreateTempSubdirectory("knowledge-pickup-");
        try
        {
            var store=new SqliteCharacterStore(directory.FullName);
            var cache=new SqliteKnowledgeStore(directory.FullName);
            var state=ContextMerger.Apply(null,ContextTests.Update());
            await store.SaveAsync(state,default);
            var finding=Link with{Relation="startsAt",Target="npc:9",Universal=false,Requirements=new("","",20,0,0)};
            var fact=new WorldFact(finding,900,900+180*86400);
            var unrelated=fact with{Finding=Link};
            cache.SaveFacts(state,new("Test",[new("Source",Url)],"fixture",WebResearchPerformed:true){Findings=[fact,unrelated]},1000);
            var rpc=new ChatGptAdvisorTests.FakeRpc();
            var clock=new Clock{Now=1010};
            var engine=new ObservationEngine(store,new ChatGptAdvisor(rpc,"fixture","fixture"),clock,cache);
            var sections=new Dictionary<string,ObservedSection>(state.Sections)
            {
                ["quests"]=new("available",1010,new(){["active"]=new JsonArray(new JsonObject{["id"]=42})}),
                ["character"]=new("available",1010,new(){["level"]=14})
            };
            await engine.ImportAsync(new(2,state.CharacterId,state.SessionId,"pickup",1010,sections,
                [new(1,"quest_accepted","42",1010)],null,false),default);
            Assert.Empty(rpc.Calls);
            Assert.Equal(unrelated,Assert.Single(cache.ReadFacts(state,1011)));
            Assert.Equal("requires",Assert.Single(cache.ReadFacts(state with{CharacterId="alt"},1011)).Finding.Relation);
        }
        finally {directory.Delete(true);}
    }

    [Theory]
    [InlineData("partial",55,456,true)]
    [InlineData("stale",55,456,false)]
    [InlineData("partial",56,456,false)]
    [InlineData("partial",55,0,false)]
    [InlineData("partial",55,123,false)]
    public void RecipeEvidenceMustShowAFixedReplacementOnTheSameSchematic(string status,int recipe,int ingredient,bool retired)
    {
        var directory=Directory.CreateTempSubdirectory("knowledge-schematic-");
        try
        {
            var cache=new SqliteKnowledgeStore(directory.FullName);
            var state=ContextMerger.Apply(null,ContextTests.Update());
            ObservedSection Recipe(string availability,int id,int item,long at)
            {
                var row=new JsonObject{["recipeId"]=id,["outputItemId"]=42,
                    ["reagents"]=new JsonArray(new JsonObject{["required"]=true,["quantityRequired"]=1,
                        ["reagents"]=new JsonArray(new JsonObject{["itemID"]=item})})};
                var skill=new JsonObject{["professionId"]=18,["observedAt"]=at,["knownById"]=new JsonObject{[id.ToString()]=row}};
                return new(availability,at,new(){["professions"]=new JsonObject{["18"]=skill},
                    ["observedClient"]=state.Sections["client"].Data!.DeepClone()});
            }
            const string url="https://www.wowhead.com/forever/item=42";
            var fact=new WorldFact(Link with{Subject="item:42",SourceUrl=url},900,900+180*86400);
            var answer=new Recommendation("Test",[new("Source",url)],"fixture",WebResearchPerformed:true){Findings=[fact]};
            cache.SaveFacts(state,answer,1000);
            var alt=state with{CharacterId="alternate"};
            alt.Sections["recipes"]=Recipe("stale",55,123,1000);
            var changed=alt with{Sections=new(alt.Sections){["recipes"]=Recipe(status,recipe,ingredient,1010)}};
            cache.ReconcileFacts(alt,changed,[],1010);
            cache.SaveFacts(state,answer,1011);
            Assert.Equal(retired,cache.ReadFacts(state,1011).Count==0);
            Assert.Equal(retired,cache.ReadFacts(alt,1011).Count==0);
        }
        finally {directory.Delete(true);}
    }
    [Theory]
    [InlineData("quest:42","requires",180)]
    [InlineData("item:42","requires",180)]
    [InlineData("quest:42","startsAt",180)]
    [InlineData("quest:42","endsAt",180)]
    [InlineData("npc:42","teaches",180)]
    [InlineData("quest:42","unlocks",180)]
    [InlineData("npc:42","drops",90)]
    [InlineData("quest:42","rewards",90)]
    [InlineData("quest:42","mechanic",90)]
    [InlineData("spell:42","mechanic",30)]
    [InlineData("object:42","mechanic",30)]
    public void LifetimeDependsOnKindAndNeverOverridesVersionOrBuild(string subject,string relation,int days)
    {
        var finding=Link with{Subject=subject,Relation=relation,Target=relation=="mechanic"?"":"item:123"};
        var fact=new WorldFact(finding,1000,1000+days*86400L);
        Assert.True(fact.Current(Client,fact.ExpiresAt-1));
        Assert.False(fact.Current(Client,fact.ExpiresAt));
        Assert.False(fact.Current(Client,999));
        Assert.False(fact.Current("Forever/1.60.2/71139",1001));
        Assert.False(fact.Current("Forever/1.60.1/71140",1001));
        Assert.False((fact with{ExpiresAt=fact.ExpiresAt+1}).Current(Client,1001));
    }

    [Fact]
    public void LegacyMigrationPreservesTheEvidenceClockAndSkipsExpiredOrInconsistentRows()
    {
        var directory=Directory.CreateTempSubdirectory("knowledge-policy-");
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update());
            const long now=100000;
            using var db=new SqliteConnection($"Data Source={Path.Combine(directory.FullName,"AzerothAICompanion.db")};Pooling=False");
            db.Open();
            using var cmd=db.CreateCommand();
            cmd.CommandText="CREATE TABLE world_facts(owner TEXT,client TEXT,id TEXT,expires INTEGER,data TEXT,PRIMARY KEY(owner,client,id))";
            cmd.ExecuteNonQuery();
            void Insert(string owner,WorldFact fact,long drift=0)
            {
                cmd.Parameters.Clear();
                cmd.CommandText="INSERT INTO world_facts VALUES($owner,$client,$id,$expires,$data)";
                cmd.Parameters.AddWithValue("$owner",owner);
                cmd.Parameters.AddWithValue("$client",Client);
                cmd.Parameters.AddWithValue("$id",fact.Id);
                cmd.Parameters.AddWithValue("$expires",fact.ExpiresAt+drift);
                cmd.Parameters.AddWithValue("$data",JsonSerializer.Serialize(fact,Protocol.Json));
                cmd.ExecuteNonQuery();
            }
            var shared=new WorldFact(Link with{Detail=""},90000,90000+7*86400);
            var personal=new WorldFact(Link with{Relation="mechanic",Target="",Universal=false},80000,80000+86400);
            Insert("",shared);
            Insert(state.CharacterId,personal);
            Insert(state.CharacterId,personal with{Finding=personal.Finding with{Detail="Expired"},ResearchedAt=1,ExpiresAt=86401});
            Insert(state.CharacterId,personal with{Finding=personal.Finding with{Detail="Damaged"}},1);
            var store=new SqliteKnowledgeStore(directory.FullName);
            var migrated=store.ReadFacts(state,now);
            Assert.Equal(2,migrated.Count);
            Assert.Contains(shared with{OriginalExpiresAt=shared.ExpiresAt,ExpiresAt=90000+180*86400},migrated);
            Assert.Contains(personal with{OriginalExpiresAt=personal.ExpiresAt,ExpiresAt=80000+90*86400},migrated);
            var reopened=new SqliteKnowledgeStore(directory.FullName);
            Assert.Equal(migrated,reopened.ReadFacts(state,now+86400));
            Assert.Single(reopened.ReadFacts(state with{CharacterId="alternate"},now+86400));
            Assert.Empty(reopened.ReadFacts(state,90000+180*86400));
            cmd.Parameters.Clear();
            cmd.CommandText="SELECT count(*) FROM world_facts WHERE json_extract(data,'$.originalExpiresAt') IS NULL";
            Assert.Equal(2L,cmd.ExecuteScalar());
        }
        finally {directory.Delete(true);}
    }
    [Fact]
    public void ReviewedMigrationMovesOnlySelectedRowsAndPreservesOriginalEvidence()
    {
        var directory=Directory.CreateTempSubdirectory("reviewed-world-");
        try
        {
            var store=new SqliteKnowledgeStore(directory.FullName);
            var state=ContextMerger.Apply(null,ContextTests.Update());
            var other=state with{CharacterId="other"};
            var reviewed=Link with {Universal=false,Detail="Quest hand-in reference.",Target="",Relation="mechanic"};
            var one=new WorldFact(reviewed,1000,1000+90*86400);
            var two=one with {Finding=reviewed with{Detail="Character-only context"}};
            store.SaveFacts(state,new("Test",[new("Source",Url)],"fixture",WebResearchPerformed:true){Findings=[one,two]},1001);
            Assert.Empty(store.ReadFacts(other,1001));
            var restrictions=new WorldRequirements("Alliance","PALADIN",0,0,0);
            Assert.Throws<ProtocolException>(()=>store.ShareReviewed(state,new(){[one.Id]=restrictions,
                [two.Id]=new("bad","",0,0,0)},1002));
            Assert.Empty(store.ReadFacts(other,1002));
            Assert.Equal(0,store.ShareReviewed(other,new(){[one.Id]=restrictions},1002));
            Assert.Equal(1,store.ShareReviewed(state,new(){[one.Id]=restrictions},1002));
            Assert.Equal(0,store.ShareReviewed(state,new(){[one.Id]=restrictions},1003));
            var shared=Assert.Single(store.ReadFacts(other,1003));
            Assert.Equal(one.ResearchedAt,shared.ResearchedAt);
            Assert.Equal(one.ExpiresAt,shared.ExpiresAt);
            Assert.Equal(one.Finding,shared.Finding with{Requirements=null});
            Assert.Equal(2,store.ReadFacts(state,1003).Count);
            Assert.Empty(store.ReadFacts(other,shared.ExpiresAt));
            Assert.Empty(store.ReadFacts(ContextMerger.Apply(null,ContextTests.FutureClient()),1003));
            var update=ContextTests.Update() with{Events=[new(1,"quest_accepted","42",1002)]};
            other=other with{WorldFacts=[shared]};
            other.Sections["character"]=new("available",1002,new(){["classToken"]="WARLOCK",["faction"]="Alliance"});
            var view=new KnowledgeRequest(other,update,1003);
            Assert.Empty(JsonSerializer.SerializeToNode(view.Summary,Protocol.Json)!["facts"]!.AsArray());
            Assert.Contains("\"meetsListedRequirements\":false",JsonSerializer.Serialize(Assert.Single(view.Records).Data,Protocol.Json));
            other.Sections["character"]!.Data!["classToken"]="PALADIN";
            var eligible=new KnowledgeRequest(other,update,1003);
            Assert.Single(JsonSerializer.SerializeToNode(eligible.Summary,Protocol.Json)!["facts"]!.AsArray());
            other.Sections["character"]!.Data!["faction"]="Horde";
            Assert.False(restrictions.Matches(other));
        }
        finally {directory.Delete(true);}
    }

    [Fact]
    public void CitedCataloguesCanShareFactsButPrivateProseDoesNotCrossCharacters()
    {
        const string source="https://bindonforever.com/quest/42";
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{WorldFacts=[]};
        var view=new KnowledgeRequest(state,ContextTests.Update(),1000);
        var requirement=new WorldRequirements("","",14,18,50);
        var publicFact=Link with{Universal=false,Requirements=requirement,SourceUrl=source,Relation="mechanic",Target="",Detail="Training requires rank 50."};
        var privateNote=publicFact with{Detail="Private note."};
        var conditional=Link with{Universal=false,Requirements=requirement,SourceUrl=source};
        view.ObserveSearch(new JsonObject{["results"]=new JsonArray(new JsonObject{["url"]=source,["snippet"]=publicFact.Detail})});
        var rows=JsonSerializer.SerializeToNode(new {newFindings=new[]{publicFact,privateNote,conditional}},Protocol.Json);
        var collected=view.Collect(rows,[new("Source",source)],1001,(_,_)=>{},new HashSet<string>(),null);
        Assert.Equal(3,collected.Count);
        Assert.True(collected[0].PublicSafe);
        Assert.False(collected[1].PublicSafe);
        Assert.False((publicFact with{SourceUrl=source+"?account=mine"}).PublicSource);
        Assert.False((publicFact with{SourceUrl="https://other.invalid/quest/42"}).PublicSource);
        Assert.False((publicFact with{SourceUrl="https://bindonforever.com/account/private/quest/42"}).PublicSource);
        Assert.True((publicFact with{SourceUrl="https://senseos.gg/wiki/wow-forever/quests/42/fixture/"}).PublicSource);
        Assert.False((publicFact with{Subject="quest:43"}).PublicSource);
        Assert.False(requirement.Matches(state));
        state.Sections["professions"]=new("partial",1000,new(){["observedSkillLines"]=new JsonArray(new JsonObject{["skillId"]=18,["rank"]=50})});
        Assert.True(requirement.Matches(state));
        Assert.False((requirement with{MinimumLevel=15}).Matches(state));
        Assert.False((requirement with{MinimumRank=51}).Matches(state));
        var directory=Directory.CreateTempSubdirectory("shared-world-");
        try
        {
            var store=new SqliteKnowledgeStore(directory.FullName);
            store.SaveFacts(state,new("Test",[new("Source",source)],"fixture",WebResearchPerformed:true){Findings=collected},1001);
            var shared=store.ReadFacts(state with {CharacterId="new-character"},1002);
            Assert.Equal(2,shared.Count);
            Assert.Contains(shared,x=>x.Finding==publicFact);
            Assert.Contains(shared,x=>x.Finding==(conditional with {Detail=""}));
            Assert.DoesNotContain("Private",JsonSerializer.Serialize(shared,Protocol.Json));
        }
        finally {directory.Delete(true);}
    }
    private sealed class Clock:TimeProvider
    {
        public long Now=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Now);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcceptedFindingsSurviveRestartAndFeedAdviceWithoutResearchOrRenewal(bool chat)
    {
        var directory=Directory.CreateTempSubdirectory("knowledge-");
        try
        {
            var clock=new Clock();
            var store=new SqliteCharacterStore(directory.FullName);
            var state=ContextMerger.Apply(null,ContextTests.Update());
            state.Sections["quests"]=new("available",1000,JsonNode.Parse("""{"active":[{"id":42,"title":"Fixture"}]}""")!.AsObject());
            await store.SaveAsync(state,default);
            var trace=new List<LlmCommunication>();
            ObservationEngine Engine(ChatGptAdvisorTests.FakeRpc rpc)
            {
                var knowledge=new SqliteKnowledgeStore(directory.FullName);
                var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",reportCommunication:trace.Add,clock:clock);
                return new(store,new ResearchCachingAdvisor(advisor,knowledge,clock),clock,knowledge);
            }
            var first=new ChatGptAdvisorTests.FakeRpc {WebSearch=true,SearchResultUrl=Url,
                Response=JsonSerializer.Serialize(new {text="Fixture",questAdvice="",professionAdvice="",gearAdvice="",sources=new[]{new Citation("Source",Url)},
                    newFindings=new[]{Link, Link with{Target="item:456",ClientKey="other"},Link with{Subject="not an entity"}},
                    reusedFacts=Array.Empty<string>()},Protocol.Json)};
            await Engine(first).AskAsync(state.CharacterId,"Review fixture.",null,false,default,chat:chat);
            var cache=new SqliteKnowledgeStore(directory.FullName);
            var fact=Assert.Single(cache.ReadFacts(state,1001));
            Assert.Equal(Link,fact.Finding);
            Assert.Equal(1000,fact.ResearchedAt);
            var shared=Assert.Single(cache.ReadFacts(state with{CharacterId="alternate"},1001));
            Assert.Equal("",shared.Finding.Detail);
            Assert.Equal("item:123",shared.Finding.Target);
            Assert.Single(cache.ReadFacts(state,1000+7*86400));
            Assert.Empty(cache.ReadFacts(state,1000+180*86400));
            Assert.Empty(cache.ReadFacts(ContextMerger.Apply(null,ContextTests.FutureClient()),1001));
            clock.Now+=120;
            var second=new ChatGptAdvisorTests.FakeRpc {Response=JsonSerializer.Serialize(new {text="Reused.",
                questAdvice="",professionAdvice="",gearAdvice="",sources=Array.Empty<Citation>(),newFindings=new[]{Link},reusedFacts=new[]{fact.Id,fact.Id,"unknown"}},Protocol.Json)};
            var response=await Engine(second).AskAsync(state.CharacterId,"Reconsider.",null,false,default);
            Assert.False(response.WebResearchPerformed);
            var turn=Assert.Single(second.Calls,c=>c.Method=="turn/start").Parameters;
            Assert.NotNull(turn["outputSchema"]!["properties"]!["newFindings"]);
            var payload=JsonNode.Parse(turn["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal(fact.Id,Assert.Single(payload["priorResearch"]!["facts"]!.AsArray())!["id"]!.ToString());
            var lookup=Assert.Single(second.ToolSessions).Invoke("game_data_query",new(){["dataset"]="knowledge",["id"]=fact.Id});
            Assert.Contains("Private explanation",lookup.ToJsonString());
            Assert.Equal(fact,Assert.Single(cache.ReadFacts(state,clock.Now)));
            var debug=JsonNode.Parse(trace.Last(entry=>entry.Stage=="Knowledge").Detail)!;
            Assert.Equal(1,debug["reportedReused"]!.GetValue<int>());
            Assert.Equal(0,debug["webSearchActions"]!.GetValue<int>());
        }
        finally {directory.Delete(true);}
    }

    [Fact]
    public async Task DeltaReplacesTheShortlistAndExpiresLookupRecordsWithoutANewThread()
    {
        var clock=new Clock();
        var rpc=new ChatGptAdvisorTests.FakeRpc();
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",clock:clock);
        var update=ContextTests.Update();
        var fact=new WorldFact(Link,1000,1000+180*86400);
        var state=ContextMerger.Apply(null,update) with {WorldFacts=[fact],Advice=new(NextSteps:"1. Prepare for the fixture.",
            StepCompletion:[new(1,[new(42,"Objective")],false)])};
        var result=await advisor.RecommendAsync(state,update,default);
        clock.Now=fact.ExpiresAt;
        var delta=ContextTests.Update("delta",1,2,"later") with{Sections=[],ObservedAt=clock.Now};
        var next=ContextMerger.Apply(state with{ProviderResponseId=result.ProviderResponseId},delta);
        await advisor.RecommendAsync(next,delta,default);
        Assert.Single(rpc.Calls,c=>c.Method=="thread/start");
        var offered=rpc.Calls.Where(c=>c.Method=="turn/start")
            .Select(c=>JsonNode.Parse(c.Parameters["input"]![0]!["text"]!.GetValue<string>())!["priorResearch"]!["facts"]!.AsArray()).ToArray();
        Assert.Single(offered[0]);
        Assert.Empty(offered[1]);
        var lookup=rpc.ToolSessions.Last().Invoke("game_data_query",new(){["dataset"]="knowledge"});
        Assert.DoesNotContain("Private explanation",lookup.ToJsonString());
    }

    [Fact]
    public void SearchResultAndCitationMustBothMatchAndDistinctMechanicsStayPrivate()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{WorldFacts=[]};
        var view=new KnowledgeRequest(state,ContextTests.Update(),1000);
        var mechanic=Link with{Relation="mechanic",Target=""};
        var answer=JsonSerializer.SerializeToNode(new {newFindings=new[]{mechanic,mechanic with{Detail="Another fact"}}},Protocol.Json);
        List<WorldFact> Read(string url)=>view.Collect(answer,[new("Source",url)],1001,(_,_)=>{},new HashSet<string>(),null);
        Assert.Empty(Read(Url));
        view.ObserveSearch(new JsonObject{["results"]=new JsonArray(new JsonObject{["url"]=Url})});
        Assert.Empty(Read("https://example.org/other"));
        var facts=Read(Url);
        Assert.Equal(2,facts.Count);
        Assert.All(facts,f=>{Assert.False(f.Finding.Shareable); Assert.True(f.Current(Client,1000+86400)); Assert.False(f.Current(Client,1000+90*86400));});
        Assert.False((Link with{SourceUrl=Url+"?character=private"}).Shareable);
        Assert.False((Link with{Universal=false}).Shareable);
        Assert.False((Link with{Subject="quest:1"}).Shareable);
        Assert.Equal(new TokenUsage(80,20,100,50),TokenUsage.Difference(new(100,30,130,60),new(20,10,30,10)));
        Assert.Null(TokenUsage.Difference(new(1,1,2),new(2,2,4)));
    }
}
