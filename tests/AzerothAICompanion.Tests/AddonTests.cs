using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class AddonTests
{
    private static string Root => TestRepository.Root;

    internal static Script Runtime()
    {
        var lua = new Script();
        lua.DoString("A = {}; function module(code) local fn = load(code); return fn('AzerothAICompanion', A) end");
        foreach (var file in new[] { "Bootstrap.lua", "Lib/Json.lua" })
            lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));
        return lua;
    }

    [Fact]
    public void AllAddonFilesParse()
    {
        var lua = new Script();
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "addon/AzerothAICompanion_Collector"), "*.lua", SearchOption.AllDirectories))
            lua.LoadString(File.ReadAllText(file));
    }

    [Fact]
    public void CollectorFailureDoesNotBlockHealthyCollectors()
    {
        var lua = Runtime();
        lua.DoString("time = function() return 1000 end; A.state = {profile = {language='enUS'}}");
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            A.collectors = { good = function() return {value=42} end,
                broken = function() error('unsupported API') end }
            local sections = A.Collect()
            assert(sections.good.data.value == 42)
            assert(sections.broken.status == 'unavailable')
            assert(sections.bank.status == 'unavailable' and sections.bank.data == nil)
            local version = A.state.version
            A.Collect()
            assert(A.state.version == version)
            A.collectors.good = function() return {value=43} end
            A.Collect()
            assert(A.state.version == version + 1)
            assert(A.state.pending == nil)
            """);
    }

    [Fact]
    public void ProgressionCollectorsReportObservedSkillsReputationAndTalentCoverage()
    {
        var lua = Runtime();
        lua.DoString("""
            time = function() return 1000 end
            A.state = { profile = {pvp=false} }
            C_SkillInfo = {GetNumSkillLines=function() return 1 end,
                GetSkillLineInfo=function() return {skillID=1,name='Observed skill',rank=75,maxRank=150} end}
            C_Reputation = {GetNumFactions=function() return 1 end,
                GetFactionDataByIndex=function() return {factionID=1,name='Observed faction',reaction=4,
                    currentStanding=200,currentReactionThreshold=0,nextReactionThreshold=3000} end}
            C_ClassTalents = {GetActiveConfigID=function() return 10 end}
            C_Traits = {GetConfigInfo=function() return {name='Observed tree',treeIDs={11}} end,
                GetTreeNodes=function() return {12} end,
                GetNodeInfo=function() return {ranksPurchased=1,currentRank=1,maxRanks=5,activeEntry={entryID=13,rank=1}} end,
                GetEntryInfo=function() return {definitionID=14} end,
                GetDefinitionInfo=function() return {spellID=15} end}
            """);
        foreach (var file in new[] { "Collectors.lua", "ProgressionCollectors.lua" })
            lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));
        lua.DoString("""
            local observed = A.Collect()
            assert(observed.professions.status == 'partial')
            assert(observed.professions.data.observedSkillLines[1].rank == 75)
            assert(observed.reputation.status == 'partial')
            assert(observed.reputation.data.observedFactions[1].nextThreshold == 3000)
            assert(observed.talents.data.allocatedNodes[1].spellId == 15)
            C_ClassTalents.GetActiveConfigID = function() return nil end
            observed = A.Collect()
            assert(observed.talents.status == 'unavailable' and observed.talents.data == nil)
            assert(observed.professions.status == 'partial')
            """);
    }

}
