using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TalentAdviceTests
{
    internal static void Observe(CharacterState state)
    {
        state.Sections["character"].Data!["level"] = 35;
        state.Sections["talents"] = new("partial", 1000, JsonNode.Parse("""
            {"hasStagedChanges":false,
             "treeCurrencies":[{"treeId":10,"currencies":[{"traitCurrencyID":4,"quantity":1}]},
                               {"treeId":11,"currencies":[{"traitCurrencyID":4,"quantity":1},{"traitCurrencyID":5,"quantity":2}]}],
             "purchasableEntries":[
                 {"nodeId":71,"entryId":81,"treeId":10,"currentRank":0,"maximumRanks":3,
                  "costs":[{"ID":4,"amount":1}],"canPurchase":true},
                 {"nodeId":72,"entryId":82,"treeId":11,"currentRank":1,"maximumRanks":3,
                  "costs":[{"ID":4,"amount":1}],"canPurchase":true},
                 {"nodeId":73,"entryId":83,"treeId":11,"currentRank":1,"maximumRanks":5,
                  "costs":[{"ID":5,"amount":2}],"canPurchase":true}]}
            """)!.AsObject());
    }

    private static StrategicOpportunity Purchase(string id, int step, string node, long rank) =>
        new(id, "Talents", "Buy the next observed rank.", [], [], [], [], [], "One rank", 0, 0,
            1, 0, [], [], [], new("Model", "fixture", "", 1000, 0, new('A', 64)))
        { AdviceStep = step, OutcomeCriteria = [new("rank", "Talent", node, rank, "Observed rank.")] };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NextRankUsesTheExactNodeAndDoesNotDoubleCountSharedCurrency(bool retail)
    {
        var state = RetailTests.State(retail);
        Observe(state);
        var invalid = Purchase("wrong-rank", 1, "71", 4);
        var valid = Purchase("good", 2, "71", 1);
        var overBudget = Purchase("double-spend", 3, "72", 2);
        var separateCurrency = Purchase("different-pool", 4, "73", 2);
        Assert.Equal(["double-spend", "wrong-rank"], TalentAdvice.Unverified(state,
            [invalid, valid, overBudget, separateCurrency]).Order());
        Assert.Empty(TalentAdvice.Unverified(state, [valid, separateCurrency]));
        Assert.Equal(["bad-id"], TalentAdvice.Unverified(state, [Purchase("bad-id", 1, "81", 1)]));
        Assert.Equal(["good"], TalentAdvice.Unverified(state, [valid with { OutcomeCriteria = [] }]));
    }

    [Theory]
    [InlineData("staged")]
    [InlineData("conflicting balance")]
    [InlineData("missing cost")]
    [InlineData("wrong currency")]
    [InlineData("level below ten")]
    [InlineData("wrong edition")]
    [InlineData("missing balance")]
    [InlineData("stale section")]
    public void UnsupportedPurchasesAreDeferred(string issue)
    {
        var state = RetailTests.State();
        Observe(state);
        var data = state.Sections["talents"].Data!;
        switch (issue)
        {
            case "staged": data["hasStagedChanges"] = true; break;
            case "conflicting balance": data["treeCurrencies"]![1]!["currencies"]![0]!["quantity"] = 2; break;
            case "missing cost": data["purchasableEntries"]![0]!.AsObject().Remove("costs"); break;
            case "wrong currency": data["purchasableEntries"]![0]!["costs"]![0]!["ID"] = 5; break;
            case "level below ten": state.Sections["character"].Data!["level"] = 9; break;
            case "wrong edition": data["observedClient"] = RetailTests.State(false).Sections["client"].Data!.DeepClone(); break;
            case "missing balance": data["treeCurrencies"] = new JsonArray(); break;
            case "stale section": state.Sections["talents"] = new("stale", 1000, data); break;
        }
        Assert.Equal(["unconfirmed"], TalentAdvice.Unverified(state, [Purchase("unconfirmed", 1, "71", 1)]));
    }
}
