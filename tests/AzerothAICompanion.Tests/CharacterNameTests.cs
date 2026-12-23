using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CharacterNameTests
{
    [Fact]
    public void ForeverCollectorExportsFirstAndFamilyNameWithoutTreatingSurnameAsRealm()
    {
        var lua = AddonTests.Runtime();
        var root = TestRepository.Root;
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(root, "addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            UnitName=function() return 'Example','Stonefist' end
            GetUnitName=function() return 'Example Stonefist' end
            UnitClass=function() return 'Paladin','PALADIN' end
            UnitRace=function() return 'Dwarf','Dwarf' end
            UnitGUID=function() return 'Player-test' end
            GetRealmName=function() return '' end
            UnitFactionGroup=function() return 'Alliance' end
            UnitLevel=function() return 15 end
            UnitXP=function() return 0 end
            UnitXPMax=function() return 100 end
            GetXPExhaustion=function() return 0 end
            GetMoney=function() return 0 end
            GetLocale=function() return 'enUS' end
            identity=A.collectors.character()
            assert(identity.firstName=='Example' and identity.familyName=='Stonefist')
            assert(identity.fullName=='Example Stonefist' and identity.realm=='')
            assert(identity.maximumLevel==nil)
            GameRulesUtil={GetEffectiveMaxLevelForPlayer=function() return 60 end}
            GetMaxLevelForPlayerExpansion=function() return 60 end
            GetMaxPlayerLevel=function() return 60 end
            assert(A.collectors.character().maximumLevel==60)
            GetMaxPlayerLevel=function() return 20 end
            assert(A.collectors.character().maximumLevel==nil)
            GetMaxPlayerLevel=function() error('unavailable') end
            assert(A.collectors.character().maximumLevel==nil)
            identityJson=A.Json.encode(identity)
            GetUnitName=nil
            assert(A.collectors.character().fullName=='Example Stonefist')
            """);
        var character = JsonNode.Parse(lua.Globals.Get("identityJson").String)!.AsObject();
        var state = new CharacterState { CharacterId = "Player-test", Sections = new()
        {
            ["character"] = new("available", 1000, character)
        } };
        var choice = CharacterChoice.From(state);
        Assert.Equal("Example Stonefist", choice.Label);
        Assert.Equal("Player-test", choice.Id);
    }

    [Fact]
    public void SameFirstNamesWithDifferentFamiliesKeepTheirOwnGuid()
    {
        CharacterChoice Choice(string id, string family) => CharacterChoice.From(new CharacterState
        {
            CharacterId = id, Sections = new() { ["character"] = new("available", 1000,
                new JsonObject { ["firstName"] = "Example", ["familyName"] = family, ["realm"] = "Not a surname" }) }
        });
        var first = Choice("Player-1", "Stonefist");
        var second = Choice("Player-2", "Ironforge");
        Assert.Equal("Example Stonefist", first.Label);
        Assert.Equal("Example Ironforge", second.Label);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void OlderExportsShowKnownFirstNameUntilSurnameIsExported()
    {
        var choice = CharacterChoice.From(new CharacterState
        {
            CharacterId = "Player-test", Sections = new() { ["character"] = new("available", 1000,
                new JsonObject { ["name"] = "Example", ["realm"] = "Never append this" }) }
        });
        Assert.Equal("Example", choice.Label);
        Assert.Equal("General chat", CharacterChoice.From(new CharacterState { CharacterId = ObservationEngine.GeneralChat }).Label);
    }
}
