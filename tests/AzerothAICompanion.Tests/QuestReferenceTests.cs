using System.Drawing;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestReferenceTests
{
    private static CharacterState State() => new() { Sections = new()
    {
        ["client"] = new("available", 1000, new() { ["flavor"] = "Forever", ["version"] = "fixture", ["build"] = "fixture" }),
        ["quests"] = new("available", 1000, JsonNode.Parse("""{"active":[{"id":980101,"title":"Fixture Story","level":17,"complete":true,"readyToTurnIn":true,"objectives":[]}]}""")!.AsObject()),
        ["equipment"] = new("available", 1000, JsonNode.Parse("""{"slots":[{"itemId":980201,"name":"Fixture Sash","quality":2}]}""")!.AsObject())
    } };
    [Theory]
    [InlineData("Player-fixture", "forever/")]
    [InlineData("Retail:Player-fixture", "")]
    public void NumericQuestListsBecomeLinkedTitlesInTheCurrentEdition(string character, string path)
    {
        var state = State() with { CharacterId = character };
        state.Sections["client"].Data!["flavor"] = path == "" ? "Retail" : "Forever";
        var active = state.Sections["quests"].Data!["active"]!.AsArray();
        active.Add(new JsonObject { ["id"] = 980102, ["title"] = "Second Story" });
        active.Add(new JsonObject { ["id"] = 980103, ["title"] = "Final Story" });
        var catalog = QuestCatalog.From(state, 1001);
        string Format(string text) => ReferenceBrackets.Format(text, ItemCatalog.Empty, catalog);
        var result = Format("Hand-ins at quests 980101, 980102 and 980103 remain deferred.");
        Assert.Equal("Hand-ins at [Fixture Story], [Second Story] and [Final Story] remain deferred.", result);
        Assert.Equal(result, Format(result));
        Assert.Equal(new[] { 980101, 980102, 980103 }.Select(id => "https://www.wowhead.com/" + path + "quest=" + id),
            catalog.Mentions(result, true).Select(m => m.Quest.Url.AbsoluteUri));
        Assert.Equal("[Fixture Story] and 3 items. `quest 980101`", Format("Quest ID: 980101 and 3 items. `quest 980101`"));
        Assert.Equal("an unidentified quest", Format("quest #980104"));
    }

    [Fact]
    public void ItemAndQuestNamesGetOnePairOfBracketsWhileCodeAndCountsStayUnchanged()
    {
        var state = State(); var items = ItemCatalog.From(state, 1001); var quests = QuestCatalog.From(state, 1001);
        const string source = "Turn in Fixture Story. Bring 2 Fixture Sashes and [Fixture Sash].\n`Fixture Story`\n```\nFixture Sash\n```";
        const string expected = "Turn in [Fixture Story]. Bring 2 [Fixture Sashes] and [Fixture Sash].\n`Fixture Story`\n```\nFixture Sash\n```";
        var formatted = ReferenceBrackets.Format(source, items, quests);
        Assert.Equal(expected, formatted);
        Assert.Equal(formatted, ReferenceBrackets.Format(formatted, items, quests));
        Assert.Equal("[Fixture Story]", ReferenceBrackets.Format("[Fixture Story](https://www.wowhead.com/forever/quest=980101)", items, quests));
    }
    [Fact]
    public void BracketedNamesDropRedundantParentheticalSuffixesButKeepExplanationsAndCode()
    {
        const string source = "Seek [Whitestone Oak Lumber] (Lumber) for [The Test of Righteousness]. "
            + "It leads to [Verigan's Fist]\\( Fist), a stronger-damage mace than your current hammer. "
            + "Bring [Fixture Sash] (fixture sash), [Shadowgem] (gem) and [Fixture Sword] (two-handed). "
            + "[Fixture Sash] (keep for the quest). ` [Fixture Sash] (Sash)`\n```\n[Fixture Sash] (Sash)\n```";
        const string expected = "Seek [Whitestone Oak Lumber] for [The Test of Righteousness]. "
            + "It leads to [Verigan's Fist], a stronger-damage mace than your current hammer. "
            + "Bring [Fixture Sash], [Shadowgem] (gem) and [Fixture Sword] (two-handed). "
            + "[Fixture Sash] (keep for the quest). ` [Fixture Sash] (Sash)`\n```\n[Fixture Sash] (Sash)\n```";
        var state = State(); var items = ItemCatalog.From(state, 1001); var quests = QuestCatalog.From(state, 1001);
        var formatted = ReferenceBrackets.Format(source, items, quests);
        Assert.Equal(expected, formatted);
        Assert.Equal(expected, ReferenceBrackets.Format(formatted, items, quests));
        Assert.Equal("[Fixture Sash]", ReferenceBrackets.Format("Fixture Sash (Sash)", items, quests));
        Assert.Equal("[Fixture Sash]", ReferenceBrackets.Format("[Fixture Sash] \\(Sash\\)", items, quests));
        Assert.Equal("[Fixture Sash]", ReferenceBrackets.Format(
            "[Fixture Sash](https://www.wowhead.com/forever/item=980201) (Sash)", items, quests));
    }
    [Fact]
    public void QuestLinksPreferCitationBackedSourcesAndFallBackToObservedForeverIds()
    {
        var state = State(); const string url = "https://example.org/quests/fixture-story";
        var pin = new MapPoi("fixture", 1432, "Fixture Story", "Quest", .3, .4, "Fixture source", url, QuestId: 980101);
        state = state with { AdviceMapPins = [pin] };
        Assert.Equal("https://www.wowhead.com/forever/quest=980101", QuestCatalog.From(state, 1001).Quests.Single().Url.AbsoluteUri);
        var receipt = new Receipt(1, "fixture", "s", "b", 1, 1000, "Fixture", [new("Quest source", url)], WebResearchPerformed: true);
        state = state with { Receipts = new() { ["b"] = new("", receipt) } };
        var quest = Assert.Single(QuestCatalog.From(state, 1001).Quests);
        Assert.Equal(url, quest.Url.AbsoluteUri);
        Assert.Contains(quest.Details, l => l.Text == "Ready to turn in");
        Assert.Equal(1000, quest.ObservedAt);
    }
    [Fact]
    public void ExplicitForeverQuestLinksWorkWithoutCharacterDataAndAmbiguousTitlesAreNotGuessed()
    {
        var catalog = QuestCatalog.Empty.WithNamedLinks("[Unseen Fixture Quest](https://www.wowhead.com/forever/quest=980301)");
        Assert.Equal(980301, Assert.Single(catalog.Mentions("[Unseen Fixture Quest]", true)).Quest.QuestId);
        var state = State();
        state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject { ["id"] = 980102, ["title"] = "Fixture Story" });
        Assert.Empty(QuestCatalog.From(state, 1001).Mentions("Fixture Story"));
    }
    [Fact]
    public void NativeBracketedQuestAndItemLinksRemainIndependentAndClickTheirOwnTargets()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = State(); var items = ItemCatalog.From(state, 1001); var quests = QuestCatalog.From(state, 1001);
                using var form = new Form { ClientSize = new(600, 300), Opacity = 0, ShowInTaskbar = false };
                using var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false };
                form.Controls.Add(box); form.Show(); Uri? opened = null;
                using var links = new ItemTextLinks(box, url => opened = url);
                MarkdownView.Set(box, ReferenceBrackets.Format("Turn in Fixture Story. Equip Fixture Sash.", items, quests));
                links.Refresh(items, quests);
                var quest = Assert.Single(links.QuestMentions); var item = Assert.Single(links.Mentions);
                Assert.Equal("[Fixture Story]", box.Text.Substring(quest.Start, quest.Length));
                Assert.Equal("[Fixture Sash]", box.Text.Substring(item.Start, item.Length));
                var point = box.GetPositionFromCharIndex(quest.Start + 3); point.Offset(1, 3);
                typeof(Control).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(box,
                    [new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, 0)]);
                Assert.Equal(980101, links.HoveredQuest!.QuestId); Assert.Null(links.HoveredItem);
                Assert.True(links.ActivateAt(point)); Assert.Equal("https://www.wowhead.com/forever/quest=980101", opened!.AbsoluteUri);
                point = box.GetPositionFromCharIndex(item.Start + 3); point.Offset(1, 3);
                Assert.True(links.ActivateAt(point)); Assert.Equal("https://www.wowhead.com/forever/item=980201", opened!.AbsoluteUri);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
