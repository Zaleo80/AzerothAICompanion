using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class SelectedPoiViewTests
{
    [Theory]
    [InlineData("shadowfang-keep", "Dungeon guide and boss tactics")]
    [InlineData("onyxias-lair", "Raid guide and boss overview")]
    public void InstanceAndBossGuidesOpenOnlyOnExplicitLinkActivation(string slug, string label)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Uri? opened = null;
                using var details = new SelectedPoiView(uri => opened = uri) { Dock = DockStyle.Fill };
                using var form = new Form { Size = new(510, 850), Opacity = 0, ShowInTaskbar = false };
                form.Controls.Add(details); form.Show();
                var map = InstanceMapCatalog.Maps.First(m => m.Instance!.Slug == slug);
                details.DisplayInstance(map, null);
                Assert.Null(opened);
                var text = details.Controls.OfType<QuestBriefingPage>().Single().Controls.OfType<WowTextScrollPanel>()
                    .Single().Controls.OfType<QuestBriefingText>().Single();
                Assert.Contains(label, text.Text);
                var guide = details.ReferenceLinks.Single(link => link.Url.AbsoluteUri == InstanceGuideLinks.For(map)!.Url);
                Assert.False(guide.Heading); Assert.True(guide.Length > NextStepInformation.Icon.Length);
                text.Select(guide.Start, label.Length);
                Assert.NotEqual("Segoe MDL2 Assets", text.SelectionFont!.FontFamily.Name);
                Assert.True(text.SelectionFont.Size >= text.Font.Size * .9f);
                var resolver = (ItemTextLinks)typeof(SelectedPoiView).GetField("links", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(details)!;
                text.Select(guide.Start, 0); Assert.True(resolver.ActivateSelection());
                Assert.Equal(guide.Url, opened);
                opened = null;
                details.Display(map.Points.First(), null);
                Assert.Null(opened);
                Assert.Contains(details.ReferenceLinks, link => link.Url == guide.Url);
                details.Clear(); Assert.Empty(details.ReferenceLinks);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
    [Fact]
    public void ContextRefreshesLocallyWithoutRedrawingUnchangedContentOrLeakingAcrossCharacters()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = ContextMerger.Apply(null, ContextTests.Update());
                state.Sections["quests"] = new("available",1000,System.Text.Json.Nodes.JsonNode.Parse("""
                    {"active":[{"id":42,"title":"Supply Run","level":25,"complete":false,"requiresGroup":false,
                        "objectives":[{"text":"Rations: 2/8","numFulfilled":2,"numRequired":8}]}]}
                    """)!.AsObject());
                state = state with {Advice=new(NextSteps:"1. Collect the remaining rations for [Supply Run].",
                    Quests:"[Supply Run] prepares your chosen story chapter and its researched weapon reward.")};
                using var details = new SelectedPoiView(_ => throw new Exception("Selection must not open a browser.")) { Dock=DockStyle.Fill };
                using var form = new Form { Size=new(510,850),Opacity=0,ShowInTaskbar=false };
                form.Controls.Add(details);form.Show();
                details.Display(new("quest:42",1433,"Supply Run","Quest",.26,.106,"Exported game map · Game quest map API",
                    Notes:"Quest map marker; not an exact spawn location",QuestId:42,Faction:"Alliance"),state);
                var text = details.Controls.OfType<QuestBriefingPage>().Single().Controls.OfType<WowTextScrollPanel>()
                    .Single().Controls.OfType<QuestBriefingText>().Single();
                Assert.Contains("In your journey",text.Text);Assert.Contains("Why it matters",text.Text);
                Assert.Contains("Faction: Alliance",text.Text);Assert.Contains("Rations: 2/8",text.Text);
                Assert.DoesNotContain("Quest map marker;",text.Text);
                text.Select(3,5);var changes=0;text.TextChanged+=(_,_)=>changes++;
                for(var i=0;i<5;i++)details.RefreshContext(state);
                Assert.Equal(0,changes);Assert.Equal(3,text.SelectionStart);Assert.Equal(5,text.SelectionLength);
                if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    text.Select(0,0);
                    Directory.CreateDirectory(output);using var bitmap=new Bitmap(form.Width,form.Height);
                    form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(output,"selected-poi-context.png"));
                }
                state.Sections["quests"].Data!["active"]![0]!["complete"]=true;
                details.RefreshContext(state);Assert.Contains("ready to turn in",text.Text);
                details.RefreshContext(state with {CharacterId="another-character"});
                Assert.DoesNotContain("Supply Run",text.Text);Assert.Empty(details.ReferenceLinks);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();Assert.Null(failure);
    }
    [Fact]
    public void QuestPickupShowsActionAndWrappingRelatedLinksWithoutOpeningThemOnSelection()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Uri? opened = null;
                using var details = new SelectedPoiView(uri => opened = uri) { Dock = DockStyle.Fill };
                using var form = new Form { Size = new(340, 480), Opacity = 0, ShowInTaskbar = false };
                form.Controls.Add(details); WowTheme.Apply(form); form.Show();
                var pin = new MapPoi("pickup", 1455, "Fixture contact", "Quest", .4, .5, "Fixture research",
                    "https://reference.test/parent", "Accept [Fixture Follow-up](https://www.wowhead.com/forever/quest=980123) after the earlier turn-in. "
                    + "[A detailed guide to the next part of this fixture story](https://reference.test/guide). "
                    + "[Duplicate source](https://reference.test/parent) [Unsafe](javascript:alert(1))",
                    QuestId: 980123, QuestPhase: "Pickup", QuestLevel: 22, GroupQuest: true);
                details.Display(pin, null); form.PerformLayout();
                var page = details.Controls.OfType<QuestBriefingPage>().Single();
                var text = page.Controls.OfType<WowTextScrollPanel>().Single().Controls.OfType<QuestBriefingText>().Single();
                var links = details.ReferenceLinks;
                Assert.Contains("What to do here", text.Text); Assert.Contains("Accept Fixture Follow-up", text.Text);
                Assert.Contains("Quest includes group/elite objectives", text.Text); Assert.DoesNotContain("Group/elite objective", text.Text);
                Assert.Equal(3, links.Count); Assert.Null(opened);
                Assert.DoesNotContain(page.Controls.Cast<Control>(), control => control.Dock == DockStyle.Bottom);
                var title = links[0]; Assert.True(title.Heading);
                Assert.Equal(text.Text.IndexOf('\n') - 1, title.Start);
                text.Select(title.Start, title.Length);
                Assert.Equal("Segoe MDL2 Assets", text.SelectionFont!.FontFamily.Name);
                Assert.True(text.SelectionFont.Size >= 12);
                var guide = links.Single(link => link.Url.AbsoluteUri == "https://reference.test/guide");
                var resolver = (ItemTextLinks)typeof(SelectedPoiView).GetField("links", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(details)!;
                var target = text.GetPositionFromCharIndex(title.Start);
                Assert.True(resolver.ActivateAt(new Point(target.X + 3, target.Y + 3)));
                Assert.Equal("https://reference.test/parent",opened!.AbsoluteUri);
                text.Select(guide.Start, 0); Assert.True(resolver.ActivateSelection());
                Assert.Equal("https://reference.test/guide", opened!.AbsoluteUri);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                    bitmap.Save(Path.Combine(output, "selected-poi-action-references.png"));
                }
                details.Clear(); Assert.Empty(details.ReferenceLinks); Assert.DoesNotContain(NextStepInformation.Icon, text.Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }

    [Fact]
    public void SourcedPoiUsesParchmentAndOpensOnlyItsAvailableWebReference()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Uri? opened = null;
                using var details = new SelectedPoiView(uri => opened = uri) { Dock = DockStyle.Fill };
                using var form = new Form { Size = new(480, 700), Opacity = 0, ShowInTaskbar = false };
                form.Controls.Add(details); WowTheme.Apply(form); form.Show();
                var page = details.Controls.OfType<QuestBriefingPage>().Single();
                var text = page.Controls.OfType<WowTextScrollPanel>().Single().Controls.OfType<QuestBriefingText>().Single();
                var pin = new MapPoi("fixture", 1455, "Example destination", "Landmark", .4, .5,
                    "Public reference · fixture", "https://www.wowhead.com/quest=1", "Example details for the selected location.");
                details.Display(pin, null);
                Assert.Contains(pin.Name, text.Text); Assert.Contains(pin.Source, text.AccessibleDescription);
                var source = Assert.Single(details.ReferenceLinks); Assert.True(source.Heading);
                Assert.Equal("www.wowhead.com", source.Url.Host); Assert.Null(opened);
                var resolver = (ItemTextLinks)typeof(SelectedPoiView).GetField("links", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(details)!;
                text.Select(source.Start, 0); Assert.True(resolver.ActivateSelection());
                Assert.Equal(pin.SourceUrl, opened!.AbsoluteUri);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                    bitmap.Save(Path.Combine(output, "selected-poi-reference.png"));
                }
                foreach (var url in new string?[] { null, "", "file:///C:/example.txt", "javascript:alert(1)" })
                {
                    details.Display(pin with { SourceUrl = url }, null);
                    Assert.Empty(details.ReferenceLinks); Assert.DoesNotContain(NextStepInformation.Icon, text.Text);
                }
                details.Clear(); Assert.DoesNotContain(pin.Name, text.Text); Assert.Empty(details.ReferenceLinks);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
