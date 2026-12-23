using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NextStepInformationTests
{
    [Fact]
    public void EveryStepHasAnIndependentBrowserLinkThatSurvivesWrappingRefreshAndCompletion()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var opened = new List<Uri>();
                using var panels = new AdvicePanels(compact: true, openReference: opened.Add) { Dock = DockStyle.Fill };
                using var form = new Form { ClientSize = new(370, 700), ShowInTaskbar = false, Opacity = 0 };
                form.Controls.Add(panels);
                var advice = new AdviceSections(NextSteps: "1. **Find a party** and prepare for [Fixture Dungeon](https://example.com/dungeon).\n2. Speak to the trainer for information about the next useful spell.");
                var state = new CharacterState { CharacterId = "fixture", Advice = advice };
                var original = state.Advice;
                var completions = 0;
                panels.StepCompletionRequested += (_, _) => completions++;
                var sources = new List<Citation> { new("Dungeon guide", "https://example.com/dungeon") };
                panels.Display(advice, sources, state: state);
                form.Show(); Application.DoEvents();
                var text = panels.Controls.OfType<QuestBriefingPage>().Single().Controls.OfType<WowTextScrollPanel>()
                    .Single().Controls.OfType<RichTextBox>().Single();
                Assert.Equal(2, panels.StepInformationLinks.Count);
                Assert.Equal(2, text.Text.Count(c => c == NextStepInformation.Icon[0]));
                Assert.Contains("Fixture Dungeon", text.Text);
                Assert.DoesNotContain("https://", text.Text);
                Assert.Equal("https://example.com/dungeon", panels.StepInformationLinks[0].Url.AbsoluteUri);
                Assert.False(panels.StepInformationLinks[0].Search);
                Assert.True(panels.StepInformationLinks[1].Search);
                Assert.Contains("WoW Forever Speak to the trainer", Uri.UnescapeDataString(panels.StepInformationLinks[1].Url.Query));

                void ClickLinks()
                {
                    foreach (var link in panels.StepInformationLinks)
                    {
                        text.Select(link.Start, 0); text.ScrollToCaret(); Application.DoEvents();
                        var point = text.GetPositionFromCharIndex(link.Start);
                        point.Offset(2, 3);
                        Assert.True(panels.ActivateStepInformation(point));
                    }
                }
                ClickLinks();
                Assert.Equal(panels.StepInformationLinks.Select(link => link.Url), opened);
                Assert.Equal(0, completions);
                var check = NextStepChecklist.Current(state, 1)[0];
                state = NextStepChecklist.Set(state, check.Key, true, 2);
                panels.Display(advice, sources, state: state);
                panels.Display(advice, sources, state: state);
                form.ClientSize = new(560, 700); Application.DoEvents();
                Assert.Contains("☑ 1.", text.Text);
                Assert.Equal(2, panels.StepInformationLinks.Count);
                ClickLinks();
                text.Select(panels.StepInformationLinks[0].Start, 0);
                typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(text, [new KeyEventArgs(Keys.Enter)]);
                Assert.Equal(5, opened.Count);
                Assert.Equal(0, completions);
                Assert.Equal(original, state.Advice);
                Assert.Empty(state.History); Assert.Empty(state.PendingEvents); Assert.Empty(state.AutomaticAttempts);

                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var preview = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(preview, new Rectangle(Point.Empty, form.Size));
                    preview.Save(Path.Combine(output, "next-step-information.png"));
                }
                panels.Display(new(NextSteps: "[clear]"), []);
                Assert.Empty(panels.StepInformationLinks);
                Assert.DoesNotContain(NextStepInformation.Icon, text.Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void MissingOrUncitedLinksUseAnEncodedSearchAndKnownQuestsUseTheirExistingPage()
    {
        ExternalTextLink Resolve(string text, IReadOnlyList<Citation>? sources = null, QuestCatalog? quests = null)
            => NextStepInformation.Resolve(0, text, ItemCatalog.Empty, quests ?? QuestCatalog.Empty,
                DestinationCatalog.Empty, sources ?? []);
        Assert.True(Resolve("Visit [Unknown place](https://example.com/uncited).").Search);
        var search = Resolve("Find herbs & ore? #nearby");
        Assert.True(search.Search);
        Assert.Equal("?q=WoW Forever Find herbs & ore? #nearby", Uri.UnescapeDataString(search.Url.Query));
        Assert.Empty(search.Url.Fragment);
        var state = new CharacterState { Sections = new() { ["quests"] = new("available", 1,
            System.Text.Json.Nodes.JsonNode.Parse("""{"active":[{"id":42,"title":"Fixture Quest"}]}""")!.AsObject()) } };
        var known = Resolve("Turn in Fixture Quest.", quests: QuestCatalog.From(state));
        Assert.False(known.Search);
        Assert.Equal(QuestCatalog.WowheadUrl(42), known.Url);
        Assert.True(Resolve("Read [guide](https://user:secret@example.com/guide).",
            [new("Unsafe", "https://user:secret@example.com/guide")]).Search);
    }
}
