using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class EquipmentSetTests
{
    private static string Root=>TestRepository.Root;
    private static void Load(Script lua,string file)=>lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector",file)));
    private static Script Runtime()
    {
        var lua=AddonTests.Runtime();Load(lua,"Collectors.lua");
        lua.DoString("""
            clock=1000;time=function()return clock end;A.state={}
            EQUIPMENT_SET_EMPTY_SLOT=0;EQUIPMENT_SET_IGNORED_SLOT=1;EQUIPMENT_SET_ITEM_MISSING=-1
            names={[0]='Travel',[4]='Group',[9]='Alternate'};equipped={[0]=true,[4]=true,[9]=false}
            C_EquipmentSet={
                GetEquipmentSetIDs=function()return{9,4,0}end,
                GetEquipmentSetInfo=function(id)return names[id],123,id,equipped[id],2,1,1,0,1 end,
                GetItemIDs=function(id)return{[16]=100,[17]=101}end,
                GetIgnoredSlots=function(id)local rows={};for i=1,19 do rows[i]=i==19 end;return rows end,
                GetItemLocations=function(id)local rows={};for i=1,19 do rows[i]=i==19 and 1 or 0 end
                    rows[16]=id==9 and 2001 or 1016;rows[17]=-1;return rows end,
                UseEquipmentSet=function()error('No equipment actions permitted')end,
                SaveEquipmentSet=function()error('No equipment actions permitted')end,
                CreateEquipmentSet=function()error('No equipment actions permitted')end,
                ModifyEquipmentSet=function()error('No equipment actions permitted')end,
                DeleteEquipmentSet=function()error('No equipment actions permitted')end
            }
            EquipmentManager_GetLocationData=function(location)
                if location==2001 then return{isPlayer=true,isBank=false,isBags=true,bag=0,slot=1}end
                if location==3017 then return{isPlayer=false,isBank=true,isBags=false,slot=17}end
                return{isPlayer=true,isBank=false,isBags=false,slot=16}
            end
            GetInventoryItemID=function(_,slot)return slot==16 and 100 or nil end
            GetInventoryItemLink=function()return 'item:100:equipped-enchant'end
            C_Container={GetContainerItemInfo=function(bag,slot)
                assert(bag==0 and slot==1);return{itemID=100,hyperlink='item:100:alternate-enchant'}end}
            C_Item={GetItemInfo=function(item)
                if item==101 then return 'Saved shield','item:101:base'end
                return 'Saved sword','item:100:base'
            end}
            """);
        return lua;
    }
    private static ObservationExport Export(Script lua)
    {
        lua.DoString("""
            local data,status,diagnostic=A.collectors.equipmentSets()
            snapshot=A.Json.encode({schemaVersion=2,characterId='Player-test',sessionId='session',exportId='sets',
                observedAt=clock,collectorRevision=10,sections={equipmentSets={status=status,observedAt=clock,data=data,diagnostic=diagnostic}},events={},blocked=false})
            """);
        var export=ObservationProtocol.Read(lua.Globals.Get("snapshot").String);
        export.Sections["client"]=ContextTests.Update().Sections["client"];
        return export;
    }

    [Fact]
    public void NativeSetsRetainSparseAssignmentsMultipleMatchesAndExactLocatedInstances()
    {
        var lua=Runtime();lua.DoString("""
            local data,status=A.collectors.equipmentSets()
            assert(status=='available' and #data.sets==3 and data.totalSets==3 and not data.truncated)
            assert(data.sets[1].id==0 and data.sets[2].id==4 and data.sets[3].id==9)
            assert(#data.equippedSetIds==2 and data.equippedSetIds[1]==0 and data.equippedSetIds[2]==4)
            local set=data.sets[1];assert(set.name=='Travel' and set.isEquipped and #set.slots==19)
            assert(set.numItems==2 and set.numEquipped==1 and set.numInInventory==1 and set.numLost==0 and set.numIgnored==1)
            assert(set.slots[1].state=='empty' and set.slots[1].itemId==nil)
            assert(set.slots[19].state=='ignored' and set.slots[19].ignored and set.slots[19].itemId==nil)
            assert(set.slots[16].itemId==100 and set.slots[16].name=='Saved sword' and set.slots[16].slotName=='Main hand')
            assert(set.slots[16].link=='item:100:equipped-enchant' and set.slots[16].storage=='equipped')
            assert(set.slots[17].itemId==101 and set.slots[17].availability=='unavailable')
            assert(set.slots[17].baseItemLink=='item:101:base' and set.slots[17].link==nil)
            local alternate=data.sets[3];assert(alternate.isEquipped==false)
            assert(alternate.slots[16].link=='item:100:alternate-enchant' and alternate.slots[16].bag==0 and alternate.slots[16].bagSlot==1)
            -- Equal base IDs do not authorize an inferred equipped flag or fabricated instance.
            equipped={};local unknown,availability=A.collectors.equipmentSets()
            assert(availability=='partial' and unknown.sets[1].isEquipped==nil and #unknown.equippedSetIds==0)
            """);
    }

    [Fact]
    public void MissingRestrictedAndEmptyCollectionsRemainDistinctAndCannotDisableEquippedGear()
    {
        var lua=Runtime();lua.DoString("""
            C_EquipmentSet.GetEquipmentSetIDs=function()return{}end
            local empty,status=A.collectors.equipmentSets();assert(status=='available' and empty.totalSets==0 and #empty.sets==0)
            C_EquipmentSet.GetEquipmentSetIDs=function()return{0,4,9}end
            C_EquipmentSet.GetItemIDs=function(id)if id==4 then error('restricted')end;return{[16]=100}end
            local info=C_EquipmentSet.GetEquipmentSetInfo
            C_EquipmentSet.GetEquipmentSetInfo=function(id)if id==9 then return nil end;return info(id)end
            local partial,availability=A.collectors.equipmentSets()
            assert(availability=='partial' and partial.sets[1].name=='Travel' and partial.sets[2].status=='partial')
            assert(partial.sets[2].slots[16].state=='unknown' and partial.sets[3].status=='unavailable' and partial.unavailableSetCount==1)
            assert(partial.sets[1].slots[17].state=='unavailable' and partial.sets[1].slots[17].itemId==nil)
            C_EquipmentSet=nil;A.Collect()
            assert(A.sections.equipmentSets.status=='unavailable' and A.sections.equipmentSets.data==nil)
            assert(A.sections.equipment.data.slots[16].itemId==100)
            """);
    }

    [Fact]
    public void ClosedBankDoesNotExposeFreshInstanceDetailsAndSetListsAreBounded()
    {
        var lua=Runtime();lua.DoString("""
            local locations=C_EquipmentSet.GetItemLocations
            C_EquipmentSet.GetItemLocations=function(id)local rows=locations(id);rows[17]=3017;return rows end
            GetInventoryItemID=function(_,slot)if slot==17 then assert(A.bankOpen);return 101 end;return 100 end
            GetInventoryItemLink=function(_,slot)if slot==17 then assert(A.bankOpen);return 'item:101:bank-enchant'end;return 'item:100:equipped-enchant'end
            local closed=A.collectors.equipmentSets();assert(closed.sets[1].slots[17].storage=='bank' and closed.sets[1].slots[17].link==nil)
            A.bankOpen=true;local opened=A.collectors.equipmentSets();assert(opened.sets[1].slots[17].link=='item:101:bank-enchant')
            A.bankOpen=false;assert(A.collectors.equipmentSets().sets[1].slots[17].link==nil)
            C_EquipmentSet.GetEquipmentSetIDs=function()local ids={};for i=1,100 do ids[i]=i end;return ids end
            infoCalls=0;C_EquipmentSet.GetEquipmentSetInfo=function(id)infoCalls=infoCalls+1;return 'Observed '..id,123,id,false,0,0,0,0,0 end
            local limited,status=A.collectors.equipmentSets()
            assert(status=='partial' and limited.truncated and limited.totalSets==100 and #limited.sets==32 and infoCalls==32)
            """);
    }

    [Fact]
    public void RestrictedSlotValuesAreRejectedBeforeInspectionAndMalformedListsNeverMeanNoSets()
    {
        var lua=Runtime();lua.DoString("""
            secret={};issecretvalue=function(value)return value==secret end
            C_EquipmentSet.GetItemIDs=function()return{[16]=secret,[17]=101}end
            local data,status=A.collectors.equipmentSets()
            assert(status=='partial' and data.sets[1].slots[16].state=='unknown' and data.sets[1].slots[16].itemId==nil)
            assert(data.sets[1].slots[17].itemId==101 and data.sets[1].isEquipped==true)
            C_EquipmentSet.GetItemIDs=function()return secret end
            assert(select(2,A.collectors.equipmentSets())=='partial')
            C_EquipmentSet.GetEquipmentSetIDs=function()return secret end;A.Collect()
            assert(A.sections.equipmentSets.status=='unavailable' and A.sections.equipmentSets.data==nil)
            C_EquipmentSet.GetEquipmentSetIDs=function()return{unexpected=0}end;A.Collect()
            assert(A.sections.equipmentSets.status=='unavailable' and A.sections.equipmentSets.data==nil)
            C_EquipmentSet.GetEquipmentSetIDs=function()return{secret}end;A.Collect()
            assert(A.sections.equipmentSets.status=='unavailable')
            C_EquipmentSet.GetEquipmentSetIDs=function()return{0,0}end;A.Collect()
            assert(A.sections.equipmentSets.status=='unavailable')
            """);
    }

    [Fact]
    public void SetEditsRefreshSavedVariablesWithoutIntroducingGameplayEventsAndGearChangesKeepTheirTrigger()
    {
        var lua=Runtime();lua.DoString("""
            UnitGUID=function()return 'Player-test'end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            A.collectors={equipmentSets=A.collectors.equipmentSets,location=function()return{mapId=1432,zone='Fixture'}end}
            """);
        Load(lua,"CollectorCore.lua");lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',true,false)
            SlashCmdList.AZEROTHAICOMPANION('export')
            local saved=A.Json.decode(AzerothAICompanionExport)
            assert(saved.sections.equipmentSets.data.sets[1].name=='Travel' and #saved.events==1)
            clock=1001;names[0]='Renamed';equipped[0]=false
            rootFrame.OnEvent(rootFrame,'EQUIPMENT_SETS_CHANGED');rootFrame.OnUpdate(rootFrame,1)
            local changed=A.Json.decode(AzerothAICompanionExport)
            assert(changed.sections.equipmentSets.data.sets[1].name=='Renamed' and not changed.sections.equipmentSets.data.sets[1].isEquipped)
            assert(#changed.events==1 and changed.sections.equipmentSets.observedAt==1001)
            clock=1002;equipped[9]=true;rootFrame.OnEvent(rootFrame,'EQUIPMENT_SWAP_FINISHED',false,9);rootFrame.OnUpdate(rootFrame,1)
            assert(A.Json.decode(AzerothAICompanionExport).sections.equipmentSets.data.sets[3].isEquipped and #A.state.collectorEvents==1)
            clock=1003;rootFrame.OnEvent(rootFrame,'PLAYER_EQUIPMENT_CHANGED',16,true);rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==2 and A.state.collectorEvents[2].kind=='equipment_changed')
            local before=A.Json.decode(AzerothAICompanionExport).sections.equipmentSets.observedAt
            rootFrame.OnEvent(rootFrame,'PLAYER_LEAVING_WORLD');clock=1010;rootFrame.OnEvent(rootFrame,'PLAYER_LOGOUT')
            local final=A.Json.decode(AzerothAICompanionExport)
            assert(final.sections.equipmentSets.data.sets[1].name=='Renamed' and final.sections.equipmentSets.observedAt==before)
            """);
    }

    private sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(1001);}
    private static VisualContextPacket Packet(Script lua)
    {
        var page=lua.DoString("return A.VisualContext.NextPacket(false,true)").Table;
        return VisualContextPacket.Decode(Enumerable.Range(1,page.Length).Select(i=>(byte)page.Get(i).Number).ToArray())!;
    }
    [Fact]
    public async Task SetChangesCrossOnlyTheCumulativeStripeDeltaAndPersistThroughExeImportWithoutInference()
    {
        var lua=VisualDeltaTests.Runtime();var fixture=Runtime();var baseline=Export(fixture);
        lua.Globals["source"]=JsonSerializer.Serialize(baseline,Protocol.Json);
        lua.DoString("""
            clock=1001;time=function()return clock end;A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value=A.Json.decode(source);saved=A.Json.encode(value);A.VisualContext.UseSavedSnapshot(saved)
            value.observedAt=clock;value.exportId='changed-set';value.collectorRevision=11
            value.sections.equipmentSets=A.Copy(value.sections.equipmentSets)
            value.sections.equipmentSets.observedAt=clock
            value.sections.equipmentSets.data.sets[1].name='Changed label'
            value.sections.equipmentSets.data.sets[1].isEquipped=false
            value.sections.equipmentSets.data.equippedSetIds={4}
            A.VisualContext.Prepare(value)
            """);
        var saved=lua.Globals.Get("saved").String;var page=Packet(lua);Assert.Equal(1,page.PageCount);
        var delta=JsonSerializer.Deserialize<VisualContextDelta>(VisualContextCompression.Decode(page.Payload,page.Encoding),Protocol.Json)!;
        Assert.Empty(delta.Events);Assert.Empty(delta.Sections);Assert.Equal("equipmentSets",Assert.Single(delta.SectionPatches!).Key);
        var assembler=new VisualContextAssembler(new Clock());Assert.Null(assembler.SeedSavedSnapshot(saved));
        var restored=assembler.Accept(page,["Player-test"],true);Assert.NotNull(restored);
        var directory=Path.Combine(Path.GetTempPath(),"equipment-set-observations-"+Guid.NewGuid());
        try
        {
            var store=new SqliteCharacterStore(directory);var engine=new ObservationEngine(store,new NoProvider(),new Clock());
            await engine.ImportAsync(ObservationProtocol.Read(saved),default);await engine.ImportAsync(restored,default);
            var persisted=(await new SqliteCharacterStore(directory).LoadAsync("Player-test",default))!;
            Assert.Equal("Changed label",persisted.Sections["equipmentSets"].Data!["sets"]![0]!["name"]!.GetValue<string>());
            Assert.False(persisted.Sections["equipmentSets"].Data!["sets"]![0]!["isEquipped"]!.GetValue<bool>());
            Assert.Equal(1001,persisted.Sections["equipmentSets"].ObservedAt);Assert.Empty(persisted.PendingEvents);
            Assert.False(ObservationEngine.AutomaticReady(persisted,1020));
            Assert.Null(await store.LoadAsync("Player-other",default));
        }
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    private sealed class NoProvider:IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
            =>throw new InvalidOperationException("Observation import must not request inference.");
    }

    [Fact]
    public async Task AdviceChatAndQuestOnlyDeltasExposeTheSelectedCharactersSetsAndFreezeLocalLookupData()
    {
        var lua=Runtime();var baseline=Export(lua);
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Sections=new(baseline.Sections)};
        state.Sections["inventory"]=new("available",1000,JsonNode.Parse("""
            {"items":[{"itemId":100,"bag":0,"slot":1,"link":"item:100:alternate-enchant","isBound":true,"vendorPriceCopper":1052}]}
            """)!.AsObject());
        state.Sections["equipment"]=new("available",1000,JsonNode.Parse("""
            {"slots":[{"itemId":100,"slot":16,"link":"item:100:equipped-enchant"}]}
            """)!.AsObject());
        var rpc=new ChatGptAdvisorTests.FakeRpc();var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var result=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"quest-only") with{Sections=new()};
        state=ContextMerger.Apply(state with{ProviderResponseId=result.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(state,delta,default);
        await advisor.RecommendAsync(state,ContextTests.Update() with{Purpose=RequestPurpose.Chat,Question="Compare my saved sets."},default);
        var inputs=rpc.Calls.Where(c=>c.Method=="turn/start").Select(c=>JsonNode.Parse(c.Parameters["input"]![0]!["text"]!.GetValue<string>())!).ToList();
        Assert.Equal(3,inputs.Count);
        foreach(var index in new[]{0,1})
        {
            var sets=inputs[index]["preparationPlanning"]!["equipmentSets"]!;
            Assert.Equal(1000,sets["observedAt"]!.GetValue<long>()); Assert.Equal("equipmentSets",sets["observationId"]!.GetValue<string>());
            Assert.Null(sets["data"]);
            JsonNode Read(string filter, string value)
            {
                var resultPage = rpc.ToolSessions[index].Invoke("game_data_query", new() { ["dataset"]="observations", [filter]=value });
                return Assert.Single(JsonNode.Parse(resultPage["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]!.AsArray())!;
            }
            Assert.Equal("Travel", Read("id", "equipmentSets/sets/0")["data"]!["value"]!["name"]!.GetValue<string>());
            var alternate = Read("id", "equipmentSets/sets/2")["data"]!["value"]!;
            Assert.False(alternate["isEquipped"]!.GetValue<bool>());
            var savedWeapon = alternate["slots"]!.AsArray().Single(slot => slot!["slot"]!.GetValue<int>() == 16)!;
            foreach (var (path, enchant) in new[] { ("inventory/items/", "alternate"), ("equipment/slots/", "equipped") })
            {
                var summary = Read("text", path);
                Assert.True(summary["data"]!["detailsById"]!.GetValue<bool>());
                var detail = Read("id", summary["id"]!.GetValue<string>());
                Assert.Equal($"item:100:{enchant}-enchant", detail["data"]!["value"]!["link"]!.GetValue<string>());
                if (path == "inventory/items/")
                {
                    Assert.Equal(savedWeapon["link"]!.GetValue<string>(), detail["data"]!["value"]!["link"]!.GetValue<string>());
                    Assert.True(detail["data"]!["value"]!["isBound"]!.GetValue<bool>());
                    Assert.Equal(1052, detail["data"]!["value"]!["vendorPriceCopper"]!.GetValue<int>());
                }
            }
        }
        Assert.Null(inputs[1]["sections"]!["equipmentSets"]);
        var chatLookup = rpc.ToolSessions[2].Invoke("game_data_query", new() { ["dataset"] = "observations", ["id"] = "equipmentSets/sets/2" });
        Assert.Equal("Alternate", JsonNode.Parse(chatLookup["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!["data"]!["value"]!["name"]!.GetValue<string>());
        if (EngineFixture.Official)
        {
            var instruction=rpc.Calls.First(c=>c.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("Several overlapping sets",instruction);Assert.Contains("base metadata never establish",instruction);
            Assert.Contains("inventory/items/",instruction);
            Assert.Contains("equipment/slots/",instruction);
            Assert.Contains("equipmentSets/sets/",instruction);
            Assert.Contains("In gearAdvice recommend only concrete changes", instruction);
            Assert.Contains("Omit keep lists, unchanged loadouts", instruction);
            Assert.Contains("Return [clear] for gearAdvice when no supported action remains", instruction);
            foreach (var thread in rpc.Calls.Where(c => c.Method == "thread/start"))
            {
                var policy = thread.Parameters["baseInstructions"]!.GetValue<string>();
                Assert.Contains("every saved set including inactive off-specs", policy);
                Assert.Contains("PvP only if enabled and wanted", policy);
                Assert.DoesNotContain("Keep [item] for [set/role]", policy);
                Assert.Contains("Assess retention silently unless explicitly asked in Chat", policy);
                Assert.Contains("Plan one main set by default", policy);
                Assert.Contains("off-spec set only for a distinct intended role", policy);
                Assert.Contains("Never recommend a fourth set", policy);
                Assert.Contains("demonstrably redundant or obsolete", policy);
                Assert.Contains("Retiring a preset never authorizes selling its gear", policy);
                Assert.Contains("Compare each saved slot", policy);
                Assert.Contains("saved slot even when inactive", policy);
                Assert.Contains("Distinguish equip now from updating a saved set", policy);
                Assert.Contains("In your <set name> set, use [new item] instead of [saved item]", policy);
                Assert.Contains("[saved item] for <slot> because <specific role benefit>", policy);
                Assert.Contains("Omit unchanged sets", policy);
                Assert.Contains("Protect assigned, reserved or uncertain gear", policy);
                Assert.Contains("confirmed surplus [item] to vendor next visit", policy);
                Assert.Contains("vendorPriceCopper > 0", policy);
                Assert.Contains("or mail soulbound gear, even for disenchanting", policy);
            }
        }
        var snapshot=new GameDataSnapshot(GameDataSnapshot.CharacterRecords(state,1001),SqliteKnowledgeStore.ClientKey(state),1001);
        var tools=new GameDataToolSession(snapshot);
        state.Sections["equipmentSets"].Data!["sets"]![0]!["name"]="Changed after request";
        var query=tools.Invoke("game_data_query",new(){["dataset"]="observations",["id"]="equipmentSets/sets/0"});
        var response=JsonNode.Parse(query["contentItems"]![0]!["text"]!.GetValue<string>())!;
        var row=Assert.Single(response["records"]!.AsArray())!;
        Assert.Equal("Travel",row["data"]!["value"]!["name"]!.GetValue<string>());
        Assert.Equal(1000,row["provenance"]!["observedAt"]!.GetValue<long>());
        var catalog=ItemCatalog.From(state with { Sections=new(baseline.Sections) },1001);
        Assert.All(catalog.Items,item=>Assert.Contains("possession not established",item.Provenance));
    }
}
