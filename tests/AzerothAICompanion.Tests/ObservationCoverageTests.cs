using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class ObservationCoverageTests
{
    private static readonly string Root = TestRepository.Root;
    private static void Load(Script lua, string file) => lua.Call(lua.Globals.Get("module"),
        File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));
    private static Script Runtime()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("clock=1000; time=function() return clock end; A.state={}");
        Load(lua, "Collectors.lua"); Load(lua, "ContextCollectors.lua");
        return lua;
    }

    [Fact]
    public void StatisticsRetainPublicFieldsWhenOtherFieldsAreRestrictedOrUnavailable()
    {
        Runtime().DoString("""
            restricted={}; issecretvalue=function(value) return rawequal(value,restricted) end
            UnitStat=function(unit,index) if index==2 then error('not available') end; return 10,20+index end
            UnitHealth=function() return restricted end
            UnitHealthMax=function() return 300 end
            UnitPowerType=function() return 0 end
            UnitPower=function() return 0 end
            UnitPowerMax=function() return 100 end
            local data,status=A.collectors.statistics()
            assert(status=='partial' and data.health==nil and data.maximumHealth==300)
            assert(data.resource==0 and data.resourceType==0)
            assert(data.attributes.strength==21 and data.attributes.agility==nil)
            assert(data.fieldStatus.health=='unavailable' and data.fieldStatus.agility=='unavailable')
            assert(data.fieldStatus.maximumHealth=='available')
            assert(not pcall(A.Json.encode,{nested={value=restricted}}))
            UnitHealth=nil; UnitHealthMax=nil; UnitStat=nil; UnitPower=nil; UnitPowerMax=nil; UnitPowerType=nil
            local absent,unavailable=A.collectors.statistics()
            assert(absent==nil and unavailable=='unavailable')
            """);
    }

    private const string WindowFixture = """
        reads=0
        GetBuildInfo=function() return '1.60.1','71139','Nov 24 2026',16001 end
        GetUnitName=function() return 'Observed NPC' end
        UnitGUID=function(unit) return unit=='player' and 'character-1' or 'Creature-fixture' end
        GetZoneText=function() return 'Observed zone' end
        GetRealmName=function() return 'Observed realm' end
        Enum={TrainerType={General=0,Pet=3}}
        C_Trainer={GetTrainerType=function() return 0 end}
        GetNumTrainerServices=function() reads=reads+1; return 2 end
        GetTrainerServiceInfo=function(index) return 'Service '..index,'available',0,18,'Rank 2','Category' end
        GetTrainerServiceCost=function(index) return index==1 and 0 or 125 end
        GetTrainerServiceSkillReq=function() return 'Skill',75,true end
        GetTrainerServiceNumAbilityReq=function() return 1 end
        GetTrainerServiceAbilityReq=function() return 'Previous rank',true end
        GetMerchantNumItems=function() reads=reads+1; return 1 end
        C_MerchantFrame={GetItemInfo=function() return {name='Observed reagent',price=50,stackCount=5,
            numAvailable=-1,isPurchasable=true,isUsable=true,hasExtendedCost=true} end}
        GetMerchantItemID=function() return 100 end
        GetMerchantItemLink=function() return 'item:100' end
        GetMerchantItemCostInfo=function() return 1 end
        GetMerchantItemCostItem=function() return 0,2,'item:200','Token' end
        CanMerchantRepair=function() return true end
        GetRepairAllCost=function() return 19,true end
        C_AuctionHouse={GetNumCommoditySearchResults=function(id) assert(id==100); reads=reads+1; return 1 end,
            GetCommoditySearchResultInfo=function() return {quantity=8,unitPrice=30,owners={'Do not export'}} end,
            HasFullCommoditySearchResults=function() return false end,
            GetNumItemSearchResults=function(key) assert(key.itemID==101); return 1 end,
            GetItemSearchResultInfo=function() return {quantity=5,buyoutAmount=150,bidAmount=50,itemLink='item:101',owners={'Private'}} end,
            HasFullItemSearchResults=function() return true end,
            SendSearchQuery=function() error('must never search') end}
        BuyTrainerService=function() error('must never train') end
        BuyMerchantItem=function() error('must never buy') end
        RepairAllItems=function() error('must never repair') end
        """;

    [Fact]
    public void WindowQuotesPreserveUnitsAndOriginalDatesAfterClosingAndRestarting()
    {
        var lua = Runtime(); lua.DoString(WindowFixture);
        lua.DoString("""
            A.collectors={trainer=A.collectors.trainer,merchant=A.collectors.merchant,auctions=A.collectors.auctions}
            A.Collect(); assert(reads==0 and A.sections.trainer.status=='unavailable')
            A.trainerOpen=true; A.merchantOpen=true; A.auctionOpen=true
            A.auctionQuery={kind='commodity',itemId=100}; A.Collect()
            local trainer=A.sections.trainer.data
            assert(trainer.services[1].costCopper==0 and trainer.services[2].costCopper==125)
            assert(trainer.services[2].requiredLevel==18 and trainer.services[2].skillRequirement.rank==75)
            assert(trainer.services[2].abilityRequirements[1].met and trainer.source.build=='71139')
            local merchant=A.sections.merchant.data
            assert(merchant.items[1].purchasePriceCopper==50 and merchant.items[1].purchaseQuantity==5)
            assert(merchant.items[1].extendedCosts[1].quantity==2 and merchant.repairQuote.costCopper==19)
            local auction=A.sections.auctions.data
            assert(auction.results[1].unitPriceCopper==30 and auction.results[1].buyoutCopper==nil)
            assert(auction.results[1].owners==nil and auction.hasFullResults==false)
            A.auctionQuery={kind='item',itemKey={itemID=101,itemLevel=18,itemSuffix=3}}
            C_Trainer.GetTrainerType=function() return 3 end; clock=1010; A.Collect()
            assert(A.sections.trainer.data.services[2].costCopper==nil)
            assert(A.sections.trainer.data.services[2].costUnit=='petTrainingPoints')
            assert(A.sections.auctions.data.results[1].buyoutCopper==150)
            assert(A.sections.auctions.data.query.itemKey.itemSuffix==3)
            local before=reads
            A.trainerOpen=false; A.merchantOpen=false; A.auctionOpen=false
            A.state=A.Json.decode(A.Json.encode(A.state)); clock=2000; A.Collect()
            assert(reads==before)
            for _,name in ipairs({'trainer','merchant','auctions'}) do
                local section=A.sections[name]
                assert(section.status=='stale' and section.observedAt==1010,A.Json.encode(section))
            end
            """);
    }

    [Fact]
    public void BoundedPartialWindowsNeverTurnFailedRowsIntoFreeOffers()
    {
        var lua = Runtime(); lua.DoString(WindowFixture);
        lua.DoString("""
            A.trainerOpen=true; A.merchantOpen=true
            GetNumTrainerServices=function() return 300 end
            GetTrainerServiceCost=function() error('restricted') end
            GetTrainerServiceInfo=function(index) if index==2 then error('not loaded') end; return 'Service','unavailable' end
            local data,status=A.collectors.trainer()
            assert(status=='partial' and data.truncated and #data.services==255 and data.unavailableRows==1)
            assert(data.services[1].costCopper==nil and data.services[1].costAmount==nil)
            GetMerchantNumItems=function() return 200 end
            C_MerchantFrame.GetItemInfo=function(index) if index==2 then error('restricted') end; return {name='Offer',price=10,stackCount=1} end
            local merchant=A.collectors.merchant()
            assert(merchant.truncated and #merchant.items==127 and merchant.unavailableRows==1)
            assert(merchant.totalRows==200)
            """);
    }

    [Fact]
    public void WindowEventsRefreshAndBlockExportWithoutCreatingAdviceEvents()
    {
        var lua = Runtime(); lua.DoString(WindowFixture);
        lua.DoString("""
            SlashCmdList={}
            function CreateFrame() rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}; return rootFrame end
            A.collectors={client=A.collectors.client,trainer=A.collectors.trainer,merchant=A.collectors.merchant,auctions=A.collectors.auctions}
            A.collectors.location=function() return {zone='Zone',mapId=1455,x=.2,y=.3} end
            """);
        Load(lua, "CollectorCore.lua");
        var reportedVersion = lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN'); rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            rootFrame.OnEvent(rootFrame,'TRAINER_SHOW'); clock=1001; rootFrame.OnUpdate(rootFrame,1)
            assert(A.Json.decode(AzerothAICompanionExport).sections.trainer.data.services[2].costCopper==125)
            assert(A.Json.decode(AzerothAICompanionExport).blocked)
            rootFrame.OnEvent(rootFrame,'TRAINER_CLOSED'); rootFrame.OnEvent(rootFrame,'MERCHANT_SHOW')
            clock=1002; rootFrame.OnUpdate(rootFrame,1)
            rootFrame.OnEvent(rootFrame,'MERCHANT_CLOSED'); rootFrame.OnEvent(rootFrame,'AUCTION_HOUSE_SHOW')
            rootFrame.OnEvent(rootFrame,'COMMODITY_SEARCH_RESULTS_UPDATED',100)
            clock=1003; rootFrame.OnUpdate(rootFrame,1)
            assert(A.Json.decode(AzerothAICompanionExport).sections.auctions.data.results[1].unitPriceCopper==30)
            rootFrame.OnEvent(rootFrame,'AUCTION_HOUSE_CLOSED'); clock=1004; rootFrame.OnUpdate(rootFrame,1)
            local value=A.Json.decode(AzerothAICompanionExport)
            assert(not value.blocked and #value.events==1 and value.sections.auctions.observedAt==1003)
            return value.sections.client.data.collectorVersion
            """);
        Assert.Equal(Bridge.SoftwareRelease.Current.ToString(), reportedVersion.String);
    }

    private sealed class Advisor : IAdvisor
    {
        public ContextUpdate? Input;
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Input = update;
            return Task.FromResult(new Recommendation("Fixture", [], "fake", true));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LuaWindowSectionsReachWindowsPersistenceAndProviderOnlyAfterExplicitQuestion(bool visual)
    {
        var lua = Runtime(); lua.DoString(WindowFixture);
        lua.DoString("""
            A.trainerOpen=true; A.merchantOpen=true; A.auctionOpen=true; A.auctionQuery={kind='commodity',itemId=100}
            A.collectors={client=A.collectors.client,trainer=A.collectors.trainer,merchant=A.collectors.merchant,auctions=A.collectors.auctions}
            A.Collect()
            exportJson=A.Json.encode({schemaVersion=2,characterId='character-1',sessionId='session-1',exportId='windows-fixture',
                observedAt=1000,sections=A.sections,events={},blocked=false})
            """);
        var json = lua.Globals.Get("exportJson").String;
        var export = ObservationProtocol.Read(json);
        if (visual)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            export = export with { ObservedAt = now };
            var compressed = VisualContextCompression.Encode(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(export, Protocol.Json)));
            var assembler = new VisualContextAssembler(TimeProvider.System);
            var count = (ushort)((compressed.Length + 1023) / 1024);
            ObservationExport? received = null;
            for (ushort page = 0; page < count; page++)
                received = assembler.Accept(new VisualContextPacket(VisualLocationPacket.HashCharacter(export.CharacterId),
                    VisualLocationPacket.Checksum(compressed), now, now, compressed.Length, page, count,
                    compressed.Skip(page * 1024).Take(1024).ToArray(), false), [export.CharacterId]);
            export = Assert.IsType<ObservationExport>(received);
        }
        else
        {
            lua.Globals["exportJson"] = json;
            lua.DoString("savedVariables='AzerothAICompanionExport = '..string.format('%q',exportJson)");
            export = ObservationProtocol.Read(LuaExchange.ReadExport(lua.Globals.Get("savedVariables").String));
        }
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var advisor = new Advisor(); var store = new SqliteCharacterStore(directory);
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            await engine.ImportAsync(export, CancellationToken.None);
            Assert.Null(advisor.Input);
            var restored = await new SqliteCharacterStore(directory).LoadAsync(export.CharacterId, CancellationToken.None);
            Assert.Equal(125, restored!.Sections["trainer"].Data!["services"]![1]!["costCopper"]!.GetValue<int>());
            Assert.Empty(restored.PendingEvents);
            await engine.AskAsync(export.CharacterId, "Plan using observed quotes", null, false, CancellationToken.None);
            Assert.Equal(19, advisor.Input!.Sections["merchant"].Data!["repairQuote"]!["costCopper"]!.GetValue<int>());
            Assert.Equal(30, advisor.Input.Sections["auctions"].Data!["results"]![0]!["unitPriceCopper"]!.GetValue<int>());
        }
        finally { Directory.Delete(directory, true); }
    }
}
