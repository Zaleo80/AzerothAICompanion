using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ReleaseBTests
{
    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["character"] = new("available", 1001, new() { ["level"] = 60, ["maximumLevel"] = 60,
            ["faction"] = "Alliance", ["classToken"] = "MAGE" });
        return state;
    }

    private static CharacterState Accept(CharacterState state, params ObjectiveCriterion[] criteria)
    {
        var definition = new ObjectiveDefinition("My target", Criteria: criteria.ToList())
            { Role = "Support", Investment = "Prepared", Maintain = criteria[0].Kind == "SlotItem" };
        state = PlayerObjectives.Apply(state, new("Create", "objective:test", definition), 999);
        return PlayerObjectives.Apply(state, new("Accept", "objective:test"), 1000);
    }

    private static CharacterState Observe(CharacterState state, long now = 1002) =>
        PlayerObjectives.Observe(state, [], "export", now);

    [Fact]
    public void EquipmentRequiresConcurrentWornEvidenceAndOnlyReopensOnKnownLoss()
    {
        var state = Accept(State(), new("item","Wear item","SlotItem"){Target="5:112"},
            new("level","Item level","SlotLevel"){Target="5", Minimum=45},
            new("enchant","Enchant","SlotEnchant"){Target="5:9"},
            new("set","Wear set","EquipmentSet"){Target="0"});
        state.Sections["equipment"] = new("partial",1001,JsonNode.Parse("""
            {"slots":[{"itemId":112,"slot":5,"itemLevel":47,"informationPending":true,"enchantId":9}]}
            """)!.AsObject());
        state.Sections["equipmentSets"] = new("partial",1001,JsonNode.Parse("""{"sets":[{"id":0,"isEquipped":true}]}""")!.AsObject());
        var check = Assert.Single(DevelopmentReview.Targets(state));
        Assert.Equal("Support", check.Role);
        Assert.Equal("Prepared", check.Investment);
        Assert.Equal("level", Assert.Single(check.Unknown));
        state = Observe(state);
        Assert.Equal(ObjectiveStatus.Active, state.Objectives.Items.Single().Status);
        var slot = state.Sections["equipment"].Data!["slots"]![0]!;
        slot["informationPending"] = false;
        slot["enchantId"] = 0;
        Assert.Equal("enchant", Assert.Single(DevelopmentReview.Targets(state).Single().Missing));
        state = Observe(state);
        Assert.Equal(ObjectiveStatus.Active, state.Objectives.Items.Single().Status);
        slot["enchantId"] = 9;
        state = Observe(state);
        Assert.Equal(ObjectiveStatus.Completed, state.Objectives.Items.Single().Status);
        state.Sections["equipment"] = new("partial",1003,new());
        state = Observe(state,1003);
        Assert.Equal(ObjectiveStatus.Completed, state.Objectives.Items.Single().Status);
        state.Sections["equipment"] = new("available",1004,JsonNode.Parse("""{"slots":[{"slot":5,"empty":true}]}""")!.AsObject());
        Assert.Equal(ObjectiveStatus.Active, Observe(state,1004).Objectives.Items.Single().Status);
    }

    [Fact]
    public void InstanceChangesCompareOnlySharedStats()
    {
        var state = State();
        state.Sections["equipment"] = new("partial",1001,JsonNode.Parse("""
            {"slots":[{"slot":1,"itemId":42,"link":"new","statsStatus":"available","stats":{"power":10,"other":2}}]}
            """)!.AsObject());
        state = state with { AssessedSections = new(state.Sections) };
        state.AssessedSections["equipment"] = new("partial",1000,JsonNode.Parse("""
            {"slots":[{"slot":1,"itemId":42,"link":"old","statsStatus":"available","stats":{"power":5}}]}
            """)!.AsObject());
        var change = Assert.Single(DevelopmentReview.Changes(state));
        Assert.True(change.VariantChanged);
        Assert.Equal(5, Assert.Single(change.StatChanges).Value);
        Assert.Null(change.LevelChange);
    }

    [Fact]
    public void VisitsAreDistinctDurableAndExcludeTaxi()
    {
        var state = Accept(State(),new("a","Visit","VisitSubzone"){Target="10:Harbour"}, new("b","Travel","VisitMap"){Target="11"});
        var discovery = new JsonObject { ["mapId"]=10, ["subzone"]="Harbour", ["onTaxi"]=true };
        state.Sections["discovery"] = new("partial",1001,discovery);
        state = Observe(WorldProgress.Observe(state,"first",1002));
        Assert.Empty(state.Visits);
        Assert.Empty(state.Objectives.Items.Single().Evidence);
        discovery["onTaxi"]=false;
        state = Observe(WorldProgress.Observe(state,"second",1002));
        Assert.Equal("second", Assert.Single(WorldProgress.Observe(state,"third",1003).Visits).Export);
        discovery["mapId"]=11;
        state = Observe(WorldProgress.Observe(state,"fourth",1004),1004);
        Assert.Equal(ObjectiveStatus.Completed, state.Objectives.Items.Single().Status);
        var restored = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        Assert.Equal(2,GameDataSnapshot.CharacterRecords(restored,1005).Count(r=>r.Category=="Visit"));
        Assert.Empty(WorldProgress.Visits(State()));
    }

    [Fact]
    public void NetworkExcludesIneligibleAndRequiresEveryPositiveProof()
    {
        var state = Accept(State(),new ObjectiveCriterion("all","Learn all","FlightNetwork"));
        var catalogue = FlightReferences.Catalogue;
        var start = WorldProgress.Network(state,catalogue);
        Assert.NotEmpty(start.Eligible);
        Assert.DoesNotContain(start.Eligible,f=>f.Faction=="Horde" || f.ClassToken=="DRUID");
        Assert.False(WorldProgress.Network(state,catalogue with { Flights=[] }).Complete);
        Assert.Contains(start.Ineligible, f=>f.ClassToken=="DRUID");
        var nodes = start.Eligible.Select(f=>new FlightObservation(f.Id,f.Name,f.MapId??1,false,990,"TaxiWindow")).ToList();
        state = state with { TravelKnowledge = new("Forever/1.60.0/70000", nodes, []) };
        state.Sections["travel"] = new("partial",1001,new());
        state.Sections["character"].Data!["classToken"]=null;
        Assert.False(WorldProgress.Network(state,catalogue).Complete);
        state.Sections["character"].Data!["classToken"]="MAGE";
        nodes[0]=nodes[0] with { Evidence="Passive" };
        Assert.Single(WorldProgress.Network(state,catalogue).Unknown);
        Assert.Equal(ObjectiveStatus.Active,Observe(state).Objectives.Items.Single().Status);
        nodes[0]=nodes[0] with { Evidence="TaxiWindow" };
        state = Observe(state);
        var item = state.Objectives.Items.Single();
        Assert.Equal(ObjectiveStatus.Completed,item.Status);
        var proof = Assert.Single(item.Evidence).Network!;
        Assert.All(proof.Nodes,n=>Assert.Equal(990,n.ObservedAt));
        Assert.Equal(nodes.Count,TravelEvidence.Merge(state).Flights.Count);
        // Model the previous catalogue having one fewer eligible point.
        proof.Nodes.RemoveAt(0);
        nodes.RemoveAt(0);
        var reopened = Observe(state,1003).Objectives.Items.Single();
        Assert.Equal(ObjectiveStatus.Active,reopened.Status);
        Assert.Single(reopened.Cycles);
    }

    [Fact]
    public void ObservedDevelopmentTargetsAreIndependentOfLevelCap()
    {
        var state = Accept(State(), new("pet","Pet","PetLevel"){Target="4",Minimum=12},
            new("mount","Mount","Mount"){Target="22"}, new("skill","Skill","Skill"){Target="17",Minimum=50});
        state.Sections["stablePets"]=new("partial",1001,JsonNode.Parse("""{"pets":[{"id":4,"level":12}]}""")!.AsObject());
        state.Sections["professions"]=new("partial",1001,JsonNode.Parse("""{"observedSkillLines":[{"skillId":17,"rank":50}]}""")!.AsObject());
        state=Observe(state);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items.Single().Status);
        state.Sections["mounts"]=new("partial",1001,JsonNode.Parse("""{"collected":[{"id":22}]}""")!.AsObject());
        Assert.Equal(ObjectiveStatus.Completed,Observe(state).Objectives.Items.Single().Status);
    }

    [Fact]
    public void CollectorsRespectVisibleJournalStableWindowAndOptionalArtwork()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            C_Map={GetBestMapForUnit=function() return 55 end}
            GetZoneText=function() return "Zone" end
            GetSubZoneText=function() return "Harbour" end
            UnitOnTaxi=function() return false end
            assert(A.collectors.discovery().overlayFiles==nil)
            C_MapExplorationInfo={GetExploredMapTextures=function() return {{fileDataIDs={3,1,1}}} end}
            local d=A.collectors.discovery()
            assert(#d.overlayFiles==2 and d.overlayFiles[1]==1 and d.mapId==55 and d.subzone=="Harbour")
            C_StableInfo={IsAtStableMaster=function() return false end,
                GetStabledPetList=function() return {{petNumber=4,name="Pet",level=12}} end}
            assert(not pcall(A.collectors.stablePets))
            C_StableInfo.IsAtStableMaster=function() return true end
            assert(A.collectors.stablePets().pets[1].id==4)
            C_MountJournal={GetMountIDs=function() return {22,23,24} end,
                GetMountInfoByID=function(id) return "Name",12,nil,nil,nil,nil,nil,nil,nil,id==23,id~=24,id end}
            local mounts=A.collectors.mounts().collected
            assert(#mounts==1 and mounts[1].id==22)
            GetInventoryItemID=function(_,slot) if slot==1 or slot==2 then return 42 end return nil end
            GetInventoryItemLink=function(_,slot) if slot==1 then return "|Hitem:42:9:0|h" end return nil end
            C_Item={GetItemInfo=function() return "Hat","item:42:88:0" end}
            local count=0
            for _,slot in ipairs(A.collectors.equipment().slots) do
                if slot.slot==1 then assert(slot.enchantId==9); count=count+1 end
                if slot.slot==2 then assert(slot.enchantId==nil); count=count+1 end
            end
            assert(count==2)
            """);
    }
}
