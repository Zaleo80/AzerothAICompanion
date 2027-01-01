using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestBriefingTests
{
    [Fact]
    public void InventoryAdviceMergesIndependentlyOfGear()
    {
        var schema = AdviceFormat.Schema();
        Assert.Contains("inventoryAdvice", schema["required"]!.AsArray().Select(node => node!.GetValue<string>()));
        var answer = new JsonObject { ["text"] = "Review", ["questAdvice"] = "", ["professionAdvice"] = "",
            ["gearAdvice"] = "Equip the leggings.", ["inventoryAdvice"] = "Sell one spare tool." };
        var advice = new AdviceSections().Merge(AdviceFormat.Parse(answer).Sections);
        Assert.Equal("Sell one spare tool.", advice.Inventory);
        answer["gearAdvice"] = "[clear]";
        answer.Remove("inventoryAdvice");
        var retained = advice.Merge(AdviceFormat.Parse(answer).Sections);
        Assert.Empty(retained.Gear);
        Assert.Equal(advice.Inventory, retained.Inventory);
        var cleared = advice.Merge(new(Inventory: "[clear]"));
        Assert.Empty(cleared.Inventory);
        Assert.Equal(advice.Gear, cleared.Gear);
    }

    [Fact]
    public async Task MixedPlaystyleCanSupportDifferentGoalsInTheSameDomain()
    {
        var state = new CharacterState { Preferences = new() {
            Playstyle = new(Goals: "Normally solo, but group up for the main stories and dungeons."),
            GoalPreferences = new() { Goals = [new("story", "Stories", 6000), new("group", "Group play", 4000)] } } };
        var review = JsonNode.Parse("""{"Quests":[{"goalId":"story","value":8000},{"goalId":"group","value":8000}]}""")!.AsObject();
        var choices = AdventureChoice.Read(JsonNode.Parse("""
            [{"label":"Follow the story solo","domain":"Quests","icon":"Book","goalIds":["story"]},
             {"label":"Join a group for the next chapter","domain":"Quests","icon":"Tower","goalIds":["story","group"]}]
            """))!;
        var ranked = await AdventureChoice.RankAlternativesAsync(state, choices, review);
        Assert.Equal("story", Assert.Single(ranked[0].GoalBenefits!).GoalId);
        Assert.Equal(2, ranked[1].GoalBenefits!.Count);
        Assert.Equal("Observed", state.Preferences.GroupMode);
    }

    [Fact]
    public async Task ExcludedDomainsCannotWinByClaimingHighBenefits()
    {
        var state = new CharacterState { Preferences = new() { GoalPreferences = new()
            { HardConstraints = ["Avoid PvP."], Goals = [new("story", "Stories", 10000)] } } };
        var review = JsonNode.Parse("""
            {"Quests":[{"goalId":"story","value":2000}],"PvP":[{"goalId":"story","value":10000}],
             "Exploration":[{"goalId":"story","value":5000}],"Raids":null}
            """)!.AsObject();
        var choices = await AdventureChoice.RankAlternativesAsync(state, [
            new("Next chapter","Book") { Domain="Quests" }, new("Fight","Skull") { Domain="PvP" },
            new("Raid","Tower") { Domain="Raids" }, new("Explore","Boat") { Domain="Exploration" }], review);
        Assert.Equal(new[] { "Quests", "Exploration" }, choices.Select(choice => choice.Domain));
    }

    [Theory]
    [InlineData("PvP")]
    [InlineData("Social")]
    public async Task APlayerCanHaveDistinctAlternativesInsideOneDomain(string domain)
    {
        var state = new CharacterState { Preferences = new() { GoalPreferences = new()
            { Goals = [new("only", domain, 10000)] } } };
        var review = new JsonObject { [domain] = JsonNode.Parse("""[{"goalId":"only","value":9000}]"""), ["Travel"] = null };
        var choices = await AdventureChoice.RankAlternativesAsync(state, [
            new("First activity","Book") { Domain=domain }, new("Second activity","Tower") { Domain=domain },
            new("Unrelated","Boat") { Domain="Travel" }], review);
        Assert.Equal(new[] { "First activity", "Second activity" }, choices.Select(choice => choice.Label));
    }

    [Fact]
    public async Task ActiveGoalWeightsOrderAlternativesWithoutChangingTheRecommendedPlan()
    {
        var choices = AdventureChoice.Read(JsonNode.Parse("""
            [{"label":"Explore together", "icon":"Tower","domain":"Exploration"},
             {"label":"Craft supplies", "icon":"Ore","domain":"Professions"},
             {"label":"Finish a chapter", "icon":"Book","domain":"Quests"}]
            """))!;
        var review = JsonNode.Parse("""
            {"Exploration":[{"goalId":"story","value":2000},{"goalId":"skills","value":2000}],
             "Professions":[{"goalId":"skills","value":8000},{"goalId":"skills","value":8000},
               {"goalId":"future","value":10000},{"goalId":"excluded","value":10000},{"goalId":"unknown","value":10000}],
             "Quests":[{"goalId":"story","value":8000}]}
            """)!.AsObject();
        CharacterState Profile(int story) => new() { Preferences = new() { GoalPreferences = new()
        {
            Goals = [new("story", "Stories", story, true), new("skills", "Improve skills", 6000-story),
                new("future","Later",4000) { Timing = "EndGame" }, new("excluded","Excluded",0,Rejected:true)]
        } } };
        var ranked = await AdventureChoice.RankAlternativesAsync(Profile(4000), choices, review);
        Assert.Equal(new[] { "Exploration", "Quests", "Professions" }, ranked.Select(row => row.Domain));
        Assert.Equal(2, ranked[0].GoalBenefits!.Count);
        Assert.Equal("skills", Assert.Single(ranked[2].GoalBenefits!).GoalId);
        var changed = await AdventureChoice.RankAlternativesAsync(Profile(2000), choices, review);
        Assert.Equal(new[] { "Exploration", "Professions", "Quests" }, changed.Select(row => row.Domain));
    }

    [Fact]
    public void SessionComparisonCoversEveryPlanningDomainBeforeTheRoute()
    {
        var schema = AdviceFormat.Schema(false);
        var fields = schema["properties"]!.AsObject();
        var review = fields["sessionReview"]!;
        Assert.Equal(StrategicOpportunities.Domains, review["required"]!.AsArray().Select(id => id!.GetValue<string>()));
        Assert.Equal(StrategicOpportunities.Domains, review["properties"]!.AsObject().Select(pair => pair.Key));
        Assert.Contains(schema["required"]!.AsArray(), item => item!.ToString() == "sessionReview");
        var order = fields.Select(pair => pair.Key).ToList();
        Assert.True(order.IndexOf("sessionReview") < order.IndexOf("sessionChoices"));
        Assert.True(order.IndexOf("sessionChoices") < order.IndexOf("itinerary"));
        var choices = fields["sessionChoices"]!["anyOf"]!;
        Assert.Equal(2, choices[0]!["minItems"]!.GetValue<int>());
        Assert.Equal("noAlternativeReason", choices[1]!["required"]![0]!.ToString());
        Assert.Empty(AdventureChoice.Read(new JsonObject { ["noAlternativeReason"] = "The session window has ended." })!);
        Assert.Null(ChatFormat.Schema()["properties"]!["sessionReview"]);
        Assert.Null(NavigationRequests.Schema()["properties"]!["sessionReview"]);
    }

    [Fact]
    public void SessionChoicesNeverPadTheListOrPromoteAnInvalidRecommendation()
    {
        var rows = new JsonArray();
        Assert.Empty(AdventureChoice.Read(rows)!);
        foreach (var icon in AdventureChoice.Icons.Take(5))
        {
            rows.Add(new JsonObject { ["label"] = "Option " + icon, ["icon"] = icon });
            if (rows.Count > 1) Assert.Equal(rows.Count, AdventureChoice.Read(rows)!.Count);
        }
        rows[0]!["icon"] = "Unknown";
        Assert.Empty(AdventureChoice.Read(rows)!);
        rows.Add(new JsonObject { ["label"] = "Extra", ["icon"] = "Book" });
        Assert.Null(AdventureChoice.Read(rows));
        Assert.Equal(3, AdventureChoice.Schema()["maxItems"]!.GetValue<int>());
    }

    [Fact]
    public void SessionMenuUsesDistinctAllowedDomainsAndReservesOneRowForOther()
    {
        var state = new CharacterState { Preferences = new() { GoalPreferences = new() { HardConstraints = ["Avoid PvP."] } } };
        var options = new[] { "Quests", "PvP", "Quests", "Dungeons", "Reputation", "Social" }
            .Select(domain => new AdventureChoice(domain, "Quest") { Domain = domain }).ToList();
        state = state with { Advice = new(SessionChoices: options) };
        Assert.Equal(new[] { "Quests", "Dungeons", "Reputation" }, SessionMenu.Options(state).Select(c => c.Domain));
        Assert.Equal(new[] { "Quests", "PvP", "Dungeons" }, SessionMenu.Options(state with { Preferences = new() }).Select(c => c.Domain));
    }

    [Fact]
    public void DismissKeepsAdviceAndSuppressesTheQuestionAcrossLoginsUntilRestart()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var advice = new AdviceSections(NextSteps: "1. Walk to town.",
                    SessionChoices: [new("Visit town", "Tower"), new("Explore the coast", "Boat")]);
                var hero = new CharacterState { CharacterId = "hero", SessionId = "game", Advice = advice,
                    History = [new("game", new(1, "session_loaded", "login", 1000))] };
                using var form = new Form { ClientSize = new(450, 650), ShowInTaskbar = false, Opacity = 0 };
                using var panel = new AdvicePanels(true) { Dock = DockStyle.Fill };
                form.Controls.Add(panel);
                form.Show();
                panel.ActivityRequested += (_, _) => throw new Exception("Unexpected advice request");
                panel.FocusRequested += _ => throw new Exception("Unexpected editor");
                panel.Display(advice, [], state: hero);
                var text = (RichTextBox)panel.Controls.Find("QuestBriefing", true).Single();
                var index = text.Text.IndexOf("Dismiss", StringComparison.Ordinal);
                Assert.True(index > 0);
                Assert.Equal("Other", panel.ActivityActions.Last().Title);
                Assert.True(panel.ActivateStepInformation(text.GetPositionFromCharIndex(index + 2)));
                Assert.DoesNotContain(SessionMenu.Prompt, text.Text);
                Assert.Empty(panel.ActivityActions);
                Assert.Contains("Walk to town.", text.Text);
                panel.Display(advice, [], state: hero with { CharacterId = "alt" });
                Assert.Contains(SessionMenu.Prompt, text.Text);
                var next = hero with { History = [..hero.History, new("game", new(2, "session_loaded", "login", 1100))],
                    Advice = advice with { NextSteps = "1. Take the boat." }, LastAdviceBatchId = "updated" };
                panel.Display(next.Advice, [], state: next);
                Assert.DoesNotContain(SessionMenu.Prompt, text.Text);
                Assert.Contains("Take the boat.", text.Text);
                Assert.Null(next.Activity);
                using var restarted = new AdvicePanels(true);
                restarted.Display(next.Advice, [], state: next);
                Assert.NotEmpty(restarted.ActivityActions);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void SessionDialogueKeepsStepsVisibleAndOnlyRequestsAlternatives()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panels = new AdvicePanels(true) { Dock = DockStyle.Fill };
                using var form = new Form { ClientSize = new(450, 650), ShowInTaskbar = false, Opacity = 0 };
                form.Controls.Add(panels);
                form.Show();
                var rows = AdventureChoice.Read(JsonNode.Parse("""
                    [{"label":"Head to town.", "icon":"Tower"}, {"label":"Explore the coast.", "icon":"Boat"}]
                    """));
                var advice = new AdviceSections(NextSteps: "1. Walk to town.", SessionChoices: rows, SessionOpening: "Town is close, and you have two deliveries ready.");
                var state = new CharacterState { CharacterId = "hero", SessionId = "session", Advice = advice,
                    History = [new("session", new(1, "session_loaded", "login", 1000))] };
                using (var empty = new AdvicePanels(true) { Dock = DockStyle.Fill })
                {
                    form.Controls.Add(empty);
                    empty.BringToFront();
                    var notes = new AdviceSections(Quests: "A blocked objective.", Professions: "Skill totals.");
                    var assessed = state with { Advice = notes, AssessedAt = 1010, History = [] };
                    CharacterState? selected = null;
                    empty.FocusRequested += hero => selected = hero;
                    empty.Display(notes, [], state: assessed);
                    Assert.Equal(new[] { "Gameplay domains", "Other" }, empty.ActivityActions.Select(a => a.Title));
                    var focus = empty.ActivityActions.Last();
                    var view = (RichTextBox)empty.Controls.Find("QuestBriefing", true).Single();
                    Assert.Contains(SessionMenu.Prompt, view.Text);
                    Assert.DoesNotContain(notes.Quests, view.Text);
                    Assert.DoesNotContain(notes.Professions, view.Text);
                    Assert.True(empty.ActivateStepInformation(view.GetPositionFromCharIndex(focus.Start + 2)));
                    Assert.Same(assessed, selected);
                }
                var requests = new List<string>();
                panels.ActivityRequested += (_, request) => requests.Add(request);
                panels.Display(advice, [], state: state);
                var text = (RichTextBox)panels.Controls.Find("QuestBriefing", true).Single();
                Assert.Contains(advice.SessionOpening, text.Text);
                Assert.Contains("Walk to town.", text.Text);
                Assert.Equal(4, panels.ActivityActions.Count);
                var first = panels.ActivityActions[0];
                var second = panels.ActivityActions[1];
                Assert.NotEqual(first.RowIcon, second.RowIcon);
                Assert.Contains("Recommended", first.Title);
                Assert.Contains(SessionMenu.Prompt + "   Dismiss\n" + first.Title, text.Text);
                foreach (var choice in panels.ActivityActions)
                {
                    text.Select(choice.Start, 1);
                    Assert.True(text.SelectionIndent >= 16 * text.DeviceDpi / 96 + text.Font.GetHeight(text.DeviceDpi));
                }
                Assert.True(panels.ActivateStepInformation(text.GetPositionFromCharIndex(second.Start + 2)));
                Assert.Equal(rows![1].Request(state), Assert.Single(requests));
                CharacterState? requested = null;
                panels.FocusRequested += selected => requested = selected;
                var prompt = text.Text.IndexOf("What would you like to focus on this session?", StringComparison.Ordinal);
                Assert.InRange(prompt, 1, text.Text.IndexOf("Next steps", StringComparison.Ordinal));
                Assert.False(panels.ActivateStepInformation(text.GetPositionFromCharIndex(prompt + 2)));
                Assert.Null(requested);
                var other = panels.ActivityActions.Last();
                Assert.Equal("Other", other.Title);
                Assert.True(panels.ActivateStepInformation(text.GetPositionFromCharIndex(other.Start + 2)));
                Assert.Same(state, requested);
                Assert.Single(requests);
                using var dialog = new SessionFocusDialog(null);
                var apply = Assert.IsType<Button>(dialog.AcceptButton);
                Assert.False(apply.Enabled);
                dialog.Controls.OfType<TextBox>().Single().Text = "  Explore together  ";
                Assert.True(apply.Enabled);
                Assert.Equal("Explore together", dialog.FocusText);
                Assert.True(panels.ActivateStepInformation(text.GetPositionFromCharIndex(first.Start + 2)));
                Assert.DoesNotContain(SessionMenu.Prompt, text.Text);
                panels.Display(advice, [], state: state);
                Assert.Empty(panels.ActivityActions);
                state = state with { History = [..state.History, new("session",new(2,"session_loaded","login",1010))] };
                panels.Display(advice, [], state: state);
                Assert.DoesNotContain(SessionMenu.Prompt, text.Text);
                Assert.True(SessionMenu.IsOpening(state));
                state = state with { History = [..state.History, new("session",new(3,"quest_accepted","1",1011)),
                    new("session",new(4,"session_started","reload",1012))] };
                panels.Display(advice, [], state: state);
                Assert.False(SessionMenu.IsOpening(state));
                Assert.DoesNotContain(SessionMenu.Prompt, text.Text);
                Assert.Empty(panels.ActivityActions);
                Assert.Contains("Walk to town.", text.Text);
                Assert.Single(requests);
                panels.Display(null, []);
                Assert.Empty(panels.ActivityActions);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public async Task BriefingSurvivesRestartUnrelatedChatAndExplicitClearingWithLegacyCompatibility()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-briefing-" + Guid.NewGuid());
        try
        {
            var legacy = JsonSerializer.Deserialize<AdviceSections>("""{"quests":"Old quest details","professions":"","gear":""}""", Protocol.Json)!;
            Assert.Empty(legacy.NextSteps);
            Assert.Empty(legacy.Navigation);
            var advice = legacy.Merge(new(NextSteps: "1. **Visit town** to turn in both quests and repair.",
                Navigation: "Walk to the station, then take the free tram."));
            var store = new SqliteCharacterStore(directory);
            await store.SaveAsync(new() { CharacterId = "briefing", Advice = advice }, CancellationToken.None);
            var restored = (await new SqliteCharacterStore(directory).LoadAsync("briefing", CancellationToken.None))!.Advice;
            Assert.Equal(advice, restored);
            Assert.Equal(advice, restored.Merge(new()));
            var cleared = restored.Merge(new(Gear: "Repair before leaving.", NextSteps: "[clear]", Navigation: "[clear]"));
            Assert.Empty(cleared.NextSteps);
            Assert.Empty(cleared.Navigation);
            Assert.Equal("Old quest details", cleared.Quests);
            Assert.Equal("Repair before leaving.", cleared.Gear);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void QuestDialogIsOneReadOnlyPageWithOpeningThenSupportingDetailsAndFiveStepFallback()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var panels = new AdvicePanels(compact: true) { Dock = DockStyle.Fill };
                using var form = new Form { ClientSize = new(500, 850), ShowInTaskbar = false, Opacity = 0 };
                form.Controls.Add(panels);
                WowTheme.Apply(form);
                var plan = new ObjectivePlan(Enumerable.Range(1, 5).Select(i =>
                    new ObjectiveStep(i, "Chapter " + i, "TurnIn", 1439, "pin-" + i, "Turn in Chapter " + i, "Fixture", [])).ToList(), 1000);
                panels.Display(new(
                    "The marked search area is your quest destination. **Carved Stone Idols** are the stone figurines needed for the collection objective.",
                    "Gather eligible copper along the researched route. Save a separate training trip for the next confirmed rank cap.",
                    "Use the town stop for repairs before heading out. Keep the remaining money for the training already in your plan.",
                    "1. **Visit town** to turn in both ready quests and repair on the same stop.\n\n2. **Gather copper** along the researched quest route.\n\n3. **Collect the idols** in the marked search area.",
                    "1. **Walk to the station**.\n2. Take the free tram; keep your remaining money for repairs."),
                    [new("Fixture source", "https://example.com")], plan);
                form.Show(); form.PerformLayout();
                var page = panels.Controls.OfType<QuestBriefingPage>().Single();
                var text = page.Controls.OfType<WowTextScrollPanel>().Single().Controls.OfType<RichTextBox>().Single();
                Assert.True(text.ReadOnly); Assert.True(text.TabStop); Assert.False(text.DetectUrls);
                Assert.Empty(panels.Controls.OfType<GroupBox>());
                var headings = new[] { "Your next adventure", "Next steps", "Quests", "Professions", "Gear" };
                Assert.Equal(headings, headings.OrderBy(h => text.Text.IndexOf(h, StringComparison.Ordinal)));
                Assert.Contains("Visit town", text.Text); Assert.DoesNotContain("Turn in Quest 1", text.Text);
                Assert.DoesNotContain("free tram", text.Text);Assert.DoesNotContain("Navigation",text.Text);
                Assert.DoesNotContain("**", text.Text); Assert.DoesNotContain("No current action", text.Text);
                text.Select(0, headings[0].Length); Assert.Equal(18, text.SelectionFont!.Size);
                Assert.Contains("Metamorphous", text.Rtf);
                var start = text.Text.IndexOf("The marked", StringComparison.Ordinal);
                text.Select(start, 10); Assert.Equal(11, text.SelectionFont!.Size);
                Assert.Contains("Caudex", text.Rtf);
                text.Select(0, 0);
                using var paper = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(paper, new Rectangle(Point.Empty, form.Size));
                Assert.True(Enumerable.Range(60, 360).Select(x => paper.GetPixel(x, 680).ToArgb()).Distinct().Count() > 20);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    paper.Save(Path.Combine(output, "quest-briefing.png"));
                    panels.Display(new(string.Join("\n\n", Enumerable.Repeat("**Read the quest details** at the marked destination. Keep this trip together with gathering and repairs.", 35))), []);
                    text.Select(text.TextLength, 0); text.ScrollToCaret(); Application.DoEvents();
                    using var scrolled = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(scrolled, new Rectangle(Point.Empty, form.Size));
                    scrolled.Save(Path.Combine(output, "quest-briefing-scrolled.png"));
                }
                panels.Display(new(Gear: "[clear]", Inventory: "Sell one spare tool."), []);
                Assert.Contains("Inventory", text.Text);
                Assert.Contains("Sell one spare tool.", text.Text);
                Assert.DoesNotContain("Gear", text.Text);
                Assert.DoesNotContain("Quests", text.Text);
                Assert.DoesNotContain("Professions", text.Text);
                panels.Display(new("Previous quest details."), [], plan);
                Assert.DoesNotContain("Inventory", text.Text);
                Assert.Contains("4. Turn in Chapter 4", text.Text);
                Assert.Contains("5. Turn in Chapter 5", text.Text);
                Assert.DoesNotContain("Chapter 6", text.Text);
                panels.Display(null, []);
                Assert.DoesNotContain("Professions", text.Text);
                Assert.DoesNotContain("[clear]", text.Text);
                Assert.Contains("Choose a character", text.Text);
                var acknowledged = new CharacterState { Conversation = [new("Review", "Gathering Idols is turned in, and your new girdle is equipped.",
                    new(NextSteps: "1. Visit the Great Forge."))] };
                panels.Display(new(NextSteps: "1. Visit the Great Forge."), [], state: acknowledged);
                Assert.Contains("Visit the Great Forge", text.Text);
                Assert.DoesNotContain("Gathering Idols is turned in", text.Text);
                Assert.DoesNotContain("Latest assessment", text.Text);
                acknowledged = acknowledged with {
                    AssessedSections = new() { ["equipment"] = new("available", 1000, JsonNode.Parse("""{"slots":[{"itemId":2172}]}""")!.AsObject()) },
                    Sections = new() { ["equipment"] = new("available", 1050, JsonNode.Parse("""{"slots":[{"itemId":6548}]}""")!.AsObject()) } };
                panels.Display(new(Gear: "Equip the old bag upgrade.", NextSteps: "1. Equip the old bag upgrade."), [], plan, acknowledged);
                Assert.Contains("old bag upgrade", text.Text); Assert.DoesNotContain("Update needed", text.Text);
                Assert.DoesNotContain("Turn in Quest 1", text.Text);
                var beforeTravel = new ObservedSection("available", 1000, new() { ["moneyCopper"] = 100 });
                var afterTravel = new ObservedSection("available", 1010, new() { ["moneyCopper"] = 110 });
                var legacyTravel = new CharacterState { Plan = plan,
                    Sections = new() { ["character"] = afterTravel },
                    AssessedSections = new() { ["character"] = beforeTravel } };
                panels.Display(new(Quests: "The turn-in destination is pinned."), [], state: legacyTravel);
                Assert.DoesNotContain("No researched route is saved", text.Text);
                Assert.DoesNotContain("Navigation", text.Text);
                Assert.DoesNotContain("Update needed", text.Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }
}
