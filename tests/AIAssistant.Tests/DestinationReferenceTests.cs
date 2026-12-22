using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AIAssistant.Bridge;
using AIAssistant.Core;

namespace AIAssistant.Tests;

public sealed class DestinationReferenceTests
{
    private const string NpcUrl = "https://www.wowhead.com/forever/npc=980501";
    private const string OtherUrl = "https://example.org/npc/980502/another-guide";

    private static CharacterState State(long researched = 1000)
    {
        var client = new ObservedSection("available", researched, new JsonObject
            { ["flavor"] = "Forever", ["version"] = "fixture", ["build"] = "fixture" });
        var advice = new AdviceSections(NextSteps: $"Visit [Fixture Guide]({NpcUrl}).");
        var receipt = new Receipt(1, "fixture", "session", "batch", 2, researched,
            $"Ask [Fixture Guide]({NpcUrl}) or [Another Guide]({OtherUrl}).",
            [new("NPC source", NpcUrl), new("Other public source", OtherUrl)], true, advice);
        return new() { CharacterId = "fixture", Version = 2, AssessedVersion = 2, AssessedAt = researched,
            Sections = new() { ["client"] = client }, AssessedSections = new() { ["client"] = client },
            Receipts = new() { ["batch"] = new("", receipt) }, Advice = advice,
            Conversation = [new("Who should I speak to?", receipt.Text)] };
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("uncited")]
    [InlineData("unobserved")]
    [InlineData("not-applied")]
    [InlineData("old-steps")]
    [InlineData("wrong-build")]
    [InlineData("expired")]
    public void GuideReferencesBelongOnlyToCurrentApplicableResearchedSteps(string variant)
    {
        const string guide="https://reference.test/guides/fixture-dungeon";
        var state=State();
        var advice=new AdviceSections(NextSteps:$"1. Prepare using [Fixture dungeon guide]({guide}).");
        var receipt=state.Receipts["batch"].Receipt with {Text="Reviewed",Advice=advice,Sources=[new("Dungeon guide",guide)]};
        if(variant=="uncited") receipt=receipt with {Sources=[]};
        if(variant=="unobserved") receipt=receipt with {WebResearchPerformed=false};
        if(variant=="not-applied") receipt=receipt with {Applied=false};
        state=state with {Advice=variant=="old-steps"?new(NextSteps:"1. A different task."):advice,
            Receipts=new(){["batch"]=new("",receipt)}};
        if(variant=="wrong-build") state.Sections["client"]=new("available",1001,new(){["flavor"]="Forever",["version"]="fixture",["build"]="different"});
        Assert.Empty(DestinationCatalog.From(state,1001).Destinations);
        var references=DestinationCatalog.From(state,variant=="expired"?700000:1001,includeStepReferences:true);
        if(variant!="valid") {Assert.Empty(references.Destinations);return;}
        var reference=Assert.Single(references.Destinations);
        Assert.Equal(guide,reference.Url.AbsoluteUri);Assert.Null(reference.LocationKey);
        Assert.Contains(reference.Details,line=>line.Text=="Reference page");
        Assert.DoesNotContain(reference.Details,line=>line.Text=="Location not established.");
        Assert.Empty(state.AdviceMapPins);Assert.Null(state.NavigationNetwork);
    }

    [Fact]
    public void ActualNextStepsRenderAndActivateGuideReferencesThroughTheNativeLinkHandler()
    {
        OnUiThread(()=>
        {
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var state=State(now);
            const string guide="https://reference.test/guides/fixture-dungeon";
            var advice=new AdviceSections(NextSteps:$"1. Prepare with [Fixture dungeon guide]({guide}).");
            state=state with {Advice=advice,Receipts=new(){["batch"]=new("",state.Receipts["batch"].Receipt with
                {Advice=advice,Text="Reviewed",Sources=[new("Dungeon guide",guide)]})}};
            Uri? opened=null;
            using var panels=new AdvicePanels(compact:true,openReference:uri=>opened=uri){Dock=DockStyle.Fill};
            using var form=new Form{ClientSize=new(460,460),Opacity=0,ShowInTaskbar=false};
            form.Controls.Add(panels);form.Show();panels.Display(advice,state.Receipts["batch"].Receipt.Sources,state:state);form.PerformLayout();
            var box=Descendants(panels).OfType<RichTextBox>().Single();
            var links=(ItemTextLinks)typeof(AdvicePanels).GetField("itemLinks",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(panels)!;
            var mention=Assert.Single(links.DestinationMentions);
            Assert.Contains("[Fixture dungeon guide]",box.Text);Assert.Null(opened);
            var point=box.GetPositionFromCharIndex(mention.Start+2);
            Assert.True(links.ActivateAt(new(point.X+1,point.Y+8)));Assert.Equal(guide,opened!.AbsoluteUri);
        });
    }

    [Fact]
    public void CitedNpcReferencesNeedNoInventedLocationOrNavigationStop()
    {
        var state = State(); var references = DestinationCatalog.From(state, 1001);
        Assert.Equal(2, references.Destinations.Count);
        Assert.All(references.Destinations, d => { Assert.Null(d.LocationKey); Assert.Equal(1000, d.ResearchedAt);
            Assert.Contains(d.Details, line => line.Text == "Location not established."); });
        Assert.Equal(NpcUrl, references.Mentions("Fixture Guide").Single().Destination.Url.AbsoluteUri);
        Assert.Empty(state.AdviceMapPins); Assert.Null(state.NavigationNetwork);
    }

    [Theory]
    [InlineData("unobserved")]
    [InlineData("uncited")]
    [InlineData("wrong-snapshot")]
    [InlineData("wrong-build")]
    [InlineData("missing-client")]
    [InlineData("expired")]
    [InlineData("future")]
    public void UnverifiedOrInapplicableReceiptLinksStayPlain(string invalid)
    {
        var state = State(); var receipt = state.Receipts["batch"].Receipt;
        if (invalid == "unobserved") receipt = receipt with { WebResearchPerformed = false };
        if (invalid == "uncited") receipt = receipt with { Sources = [new("Near match", NpcUrl + "#different")] };
        if (invalid == "wrong-snapshot") receipt = receipt with { SnapshotVersion = 1 };
        if (invalid == "expired") receipt = receipt with { GeneratedAt = 1 };
        if (invalid == "future") receipt = receipt with { GeneratedAt = 1002 };
        if (invalid == "wrong-build") state.Sections["client"] = new("available", 1001,
            new JsonObject { ["flavor"] = "Forever", ["version"] = "fixture", ["build"] = "new-build" });
        if (invalid == "missing-client") state.Sections.Clear();
        state.Receipts["batch"] = new("", receipt);
        Assert.Empty(DestinationCatalog.From(state, invalid == "expired" ? 700000 : 1001).Destinations);
    }

    [Theory]
    [InlineData("https://www.wowhead.com/classic/npc=980501")]
    [InlineData("https://www.wowhead.com/npc=980501")]
    [InlineData("https://www.wowhead.com/forever/quest=980501")]
    [InlineData("https://www.wowhead.com/forever/npc=0")]
    [InlineData("https://example.org/guide")]
    [InlineData("https://user@example.org/npc/980501")]
    [InlineData("file:///C:/npc/980501")]
    public void SourceOnlyMarkdownRequiresAnExplicitNpcEntityAndSafeWebUrl(string url)
    {
        var state = State(); var receipt = state.Receipts["batch"].Receipt with
            { Text = $"[A reference]({url})", Advice = null, Sources = [new("Source", url)] };
        state.Receipts["batch"] = new("", receipt);
        Assert.Empty(DestinationCatalog.From(state, 1001).Destinations);
    }

    [Fact]
    public void MarkdownInsideLiteralCodeIsNotReferenceEvidence()
    {
        var state = State();
        state.Receipts["batch"] = new("", state.Receipts["batch"].Receipt with
            { Text = $"`[Fixture Guide]({NpcUrl})`\n```\n[Another Guide]({OtherUrl})\n```", Advice = null });
        Assert.Empty(DestinationCatalog.From(state, 1001).Destinations);
    }

    [Fact]
    public void CachedPinsAndNavigationNodesKeepTheirOwnBuildFreshnessAndSourceEvidence()
    {
        var state = State() with { Receipts = [] };
        var key = SqliteKnowledgeStore.ClientKey(state)!;
        var pin = new MapPoi("vendor", 1455, "Fixture Vendor", "Vendor", .2, .3, "Source", "https://example.org/vendor");
        state = state with { Research = [new(key, 1000, 2000, pin), new(key + "old", 1000, 2000, pin with { Name = "Wrong build" }),
            new(key, 900, 1001, pin with { Name = "Expired" }), new(key, 1002, 2000, pin with { Name = "Future" }),
            new(key, 1000, 2000, pin with { Name = "Personal", Personal = true })],
            NavigationNetwork = new(key, 1000, 2000,
                [new("node", "Fixture Landmark", 1455, .4, .5, "https://example.org/landmark")], [], [], [new("Source", "https://example.org/landmark")]) };
        var references = DestinationCatalog.From(state, 1001);
        Assert.Equal(new[] { "Fixture Landmark", "Fixture Vendor" }, references.Destinations.Select(d => d.Name));
        Assert.All(references.Destinations, d => Assert.NotNull(d.LocationKey));
        Assert.Single(DestinationCatalog.From(state with { NavigationNetwork = state.NavigationNetwork with { Sources = [] } }, 1001).Destinations);
        Assert.Single(DestinationCatalog.From(state with { NavigationNetwork = state.NavigationNetwork with { ClientKey = "other" } }, 1001).Destinations);
        Assert.Empty(DestinationCatalog.From(state, 2000).Destinations);
    }

    [Fact]
    public void CurrentPinsRequireMatchingCapturedPinAndCitationRatherThanJustAnotherCitedName()
    {
        var state = State(); var pin = new MapPoi("pin", 1455, "Fixture Guide", "Trainer", .2, .3, "NPC research", NpcUrl);
        state = state with { AdviceMapPins = [pin] };
        var receipt = state.Receipts["batch"].Receipt;
        state.Receipts["batch"] = new("", receipt with { Text = "", Advice = null });
        Assert.Empty(DestinationCatalog.From(state, 1001).Destinations);
        state.Receipts["batch"] = new("", receipt with { MapPins = [pin], Text = "", Advice = null });
        Assert.NotNull(Assert.Single(DestinationCatalog.From(state, 1001).Destinations).LocationKey);
        state = state with { AdviceMapPins = [pin with { X = .7 }] };
        Assert.Empty(DestinationCatalog.From(state, 1001).Destinations);
    }

    [Fact]
    public void AmbiguousSourcesOrLocationsAreNotChosenAndFormattingSkipsCodeAndSubstrings()
    {
        var state = State(); var key = SqliteKnowledgeStore.ClientKey(state)!;
        var pin = new MapPoi("pin", 1455, "Fixture Guide", "Trainer", .2, .3, "NPC research", NpcUrl);
        state = state with { Research = [new(key, 1000, 2000, pin)] };
        var references = DestinationCatalog.From(state, 1001);
        Assert.NotNull(references.Mentions("Fixture Guide").Single().Destination.LocationKey);
        const string text = "Visit Fixture Guide, [Another Guide] and Fixture Guideline. `Fixture Guide`\n```\nAnother Guide\n```";
        var rendered = ReferenceBrackets.Format(text, ItemCatalog.Empty, QuestCatalog.Empty, references);
        Assert.Equal("Visit [Fixture Guide], [Another Guide] and Fixture Guideline. `Fixture Guide`\n```\nAnother Guide\n```", rendered);
        Assert.Equal(rendered, ReferenceBrackets.Format(rendered, ItemCatalog.Empty, QuestCatalog.Empty, references));
        state = state with { Research = [..state.Research, new(key, 1000, 2000, pin with { Id = "other", X = .7 })] };
        Assert.Empty(DestinationCatalog.From(state, 1001).Mentions("Fixture Guide"));
        state = state with { Research = [new(key, 1000, 2000, pin with { SourceUrl = OtherUrl })] };
        Assert.Empty(DestinationCatalog.From(state, 1001).Mentions("Fixture Guide"));
    }

    [Fact]
    public void RefreshedDestinationStopSupersedesOlderCoarseGuidesWhileRetainedRoadNodesKeepTheirDates()
    {
        const string directNpc = "https://example.org/forever/npcs/fixture-guide/";
        const string oldGuide = "https://example.org/zones/fixture-zone/";
        var state = State() with { Receipts = [] }; var key = SqliteKnowledgeStore.ClientKey(state)!;
        state = state with
        {
            Research = [new(key, 1080, 2000, new("coarse", 1455, "Fixture Guide", "Quest", .56, .47, "Guide", oldGuide))],
            NavigationNetwork = new(key, 900, 2000, [new("npc", "Fixture Guide", 1455, .563, .475, directNpc)],
                [], [new(1, "npc")], [new("NPC source", directNpc)], UpdatedAt: 1100)
        };
        var reference = Assert.Single(DestinationCatalog.From(state, 1101).Destinations);
        Assert.Equal(directNpc, reference.Url.AbsoluteUri); Assert.Equal(1100, reference.ResearchedAt);
        Assert.Equal("1455/0.563/0.475", reference.LocationKey);
        var retained = state with { NavigationNetwork = state.NavigationNetwork with { Stops = [] } };
        Assert.Equal(oldGuide, Assert.Single(DestinationCatalog.From(retained, 1101).Destinations).Url.AbsoluteUri);
        state.Research.Add(new(key, 1100, 2000, new("conflict", 1455, "Fixture Guide", "Quest", .6, .5, "Current conflict", oldGuide)));
        Assert.Empty(DestinationCatalog.From(state, 1101).Destinations);
    }

    [Fact]
    public void ExactBuildUnexpiredBundleNodesSupplyNamedReferencesWithoutChangingTheirAge()
    {
        using var stream = typeof(NavigationReferences).Assembly.GetManifestResourceStream("Travel.navigation-reference.json")!;
        var bundled = JsonSerializer.Deserialize<NavigationNetwork>(stream, Protocol.Json)!;
        var client = bundled.ClientKey.Split('/'); var now = bundled.ResearchedAt + 1;
        var state = new CharacterState { Sections = new() { ["client"] = new("available", now,
            new JsonObject { ["flavor"] = client[0], ["version"] = client[1], ["build"] = client[2] }) } };
        var node = bundled.Nodes.GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase).First(g => g.Count() == 1).Single();
        var reference = Assert.Single(DestinationCatalog.From(state, now).Mentions(node.Name)).Destination;
        Assert.Equal(node.SourceUrl, reference.Url.AbsoluteUri); Assert.Equal(bundled.ResearchedAt, reference.ResearchedAt);
        Assert.Empty(DestinationCatalog.From(state, bundled.ExpiresAt).Destinations);
        state.Sections["client"].Data!["build"] = "other-build";
        Assert.Empty(DestinationCatalog.From(state, now).Destinations);
    }

    [Fact]
    public void ExactCitedNpcSlugCanLinkWithoutCoordinatesAndNewerEvidenceSupersedesEarlierGuides()
    {
        var state = State(); const string directNpc = "https://example.org/forever/npcs/fixture-guide/";
        state.Receipts["batch"] = new("", state.Receipts["batch"].Receipt with
            { Text = $"Speak to [Fixture Guide]({directNpc}).", Sources = [new("NPC source", directNpc)], Advice = null });
        var key = SqliteKnowledgeStore.ClientKey(state)!;
        state.Research.Add(new(key, 900, 2000, new("old", 1455, "Fixture Guide", "Quest", .4, .5, "Old guide", NpcUrl)));
        var reference = Assert.Single(DestinationCatalog.From(state, 1001).Destinations);
        Assert.Equal(directNpc, reference.Url.AbsoluteUri); Assert.Null(reference.LocationKey);
    }

    [Fact]
    public void LookingAheadPlaceOpensItsMapFromTheRenderedBriefing()
    {
        OnUiThread(() =>
        {
            var state = JourneyAcceptanceTests.State();
            var actions = state.Advice.Itinerary!.Actions.Select(a => a with
                { Outlook = "Earn another quest in [The Stockade]!" }).ToList();
            state = state with { Advice = state.Advice with { Itinerary = new(actions) } };
            using var form = new Form { ClientSize = new(800, 640), Opacity = 0, ShowInTaskbar = false };
            using var panel = new AdvicePanels(openReference: _ => throw new InvalidOperationException("Unexpected browser link."))
                { Dock = DockStyle.Fill };
            int? opened = null;
            panel.ConnectMap(new MapNameLinks(MapCatalog.Maps, null, _ => true, (id, _) => opened = id));
            form.Controls.Add(panel);
            form.Show();
            panel.Display(state.Advice, [], state: state);
            var box = panel.Controls.Find("QuestBriefing", true).OfType<RichTextBox>().Single();
            var index = box.Text.IndexOf("Stockade", StringComparison.Ordinal);
            Assert.True(index >= 0);
            var point = box.GetPositionFromCharIndex(index);
            Assert.True(panel.ActivateStepInformation(new(point.X + 2, point.Y + 6)));
            Assert.Contains(MapCatalog.Maps, m => m.Id == opened && (m.Instance?.Name == "The Stockade"
                || m.Points.Any(p => p.Name == "The Stockade" && p.Category == "Dungeon")));
        });
    }

    [Fact]
    public void MapNamesAndSourcedNpcsOpenLocallyAndRecheckEvidenceOnClick()
    {
        OnUiThread(() =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var state = State(now);
            var pin = new MapPoi("guide", 1455, "Fixture Guide", "Landmark", .2, .3, "AI research", NpcUrl);
            state = state with { Research = [new(SqliteKnowledgeStore.ClientKey(state)!, now, now + 600, pin,
                OwnerCharacterId: state.CharacterId)] };
            var map = new MapDefinition(1455, "Fixture Vale", "", "", "",
                [pin with { Name = "Twin" }, pin with { Name = "Twin", X = .5 }, pin with { Name = "Watch Tower" }]);
            var visits = new List<(int, MapPoi?)>();
            var index = new MapNameLinks([map], null, _ => true, (id, point) => visits.Add((id, point)))
                { ReadCharacter = () => state };
            Assert.Empty(index.Find("[Twin] and Fixture Vales"));
            using var box = new RichTextBox { Text = "Looking ahead  Visit [Fixture Guide] in Fixture Vale near [Watch Tower]." };
            Uri? opened = null;
            using var links = new ItemTextLinks(box, url => opened = url) { MapLinks = index };
            links.Refresh(ItemCatalog.Empty, QuestCatalog.Empty, DestinationCatalog.From(state));
            void Click(string name)
            {
                box.Select(box.Text.IndexOf(name, StringComparison.Ordinal), 0);
                Assert.True(links.ActivateSelection());
            }
            Click("Fixture Vale");
            Assert.Equal(1455, Assert.Single(visits).Item1);
            Assert.Null(visits[0].Item2);
            Click("Watch Tower");
            Assert.Equal("Watch Tower", visits[1].Item2?.Name);
            Click("Fixture Guide");
            Assert.Equal(pin, visits[2].Item2);
            Assert.Null(opened);
            state = state with { Research = [] };
            Click("Fixture Guide");
            Assert.Equal(3, visits.Count);
            Assert.Equal(NpcUrl, opened?.AbsoluteUri);
        });
    }

    [Fact]
    public void NativeDestinationLinkWrapsAndClicksItsExactReferenceWithoutBrowserOrProviderCalls()
    {
        OnUiThread(() =>
        {
            var references = DestinationCatalog.From(State(), 1001);
            using var form = new Form { ClientSize = new(110, 150), Opacity = 0, ShowInTaskbar = false };
            using var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, Font = new Font("Segoe UI", 14) };
            form.Controls.Add(box); form.Show(); Uri? opened = null;
            using var links = new ItemTextLinks(box, uri => opened = uri);
            MarkdownView.Set(box, ReferenceBrackets.Format("Visit Fixture Guide.", ItemCatalog.Empty, QuestCatalog.Empty, references));
            links.Refresh(ItemCatalog.Empty, QuestCatalog.Empty, references);
            var mention = Assert.Single(links.DestinationMentions);
            Assert.Null(opened);
            var first = box.GetPositionFromCharIndex(mention.Start); var last = box.GetPositionFromCharIndex(mention.Start + mention.Length - 1);
            Assert.True(last.Y > first.Y);
            foreach (var point in new[] { new Point(first.X + 1, first.Y + 8), new(last.X + 1, last.Y + 8) })
            {
                Assert.Equal("Fixture Guide", links.DestinationAt(point)?.Name);
                Assert.True(links.ActivateAt(point)); Assert.Equal(NpcUrl, opened!.AbsoluteUri);
            }
            Assert.False(links.ActivateAt(new(100, 140)));
            opened = null;
            var mouse = new MouseEventArgs(MouseButtons.Left, 1, first.X + 1, first.Y + 8, 0);
            typeof(Control).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, [mouse]);
            box.Select(mention.Start, mention.Length);
            typeof(Control).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(box, [mouse]);
            Assert.Null(opened);
            links.Refresh(ItemCatalog.Empty, QuestCatalog.Empty, DestinationCatalog.Empty);
            Assert.Empty(links.DestinationMentions); Assert.Null(links.DestinationAt(new(first.X + 1, first.Y + 8)));
        });
    }

    [Fact]
    public void BriefingChatAndNavigationUseTheSameSourcedNamesWithoutTheHearthstoneStatusBox()
    {
        OnUiThread(() =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); var state = State(now);
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true);
            using var form = new Form { ClientSize = new(650, 700), Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(state.CharacterId);
            var stone = new HearthstonePlanningContext("Fixture Inn", 1455, true, 6948, now, now, now + 600, 600, "observed");
            view.SetNavigation(state.CharacterId, new(NavigationRoute.Empty("Unknown"), [], "Speak to Fixture Guide.", []), stone: stone);
            Assert.DoesNotContain(Descendants(view), c => c.Name == "HearthstoneStatus");
            Assert.Contains("[Fixture Guide]", Descendants(view).OfType<RichTextBox>().Single(b => b.Name == "QuestBriefing").Text);
            Assert.Contains("[Fixture Guide]", Descendants(view).OfType<RichTextBox>().Single(b => b.Name == "GeneralChat").Text);
            Assert.DoesNotContain(Descendants(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
            if (Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is { } output)
            {
                Directory.CreateDirectory(output);
                form.PerformLayout();
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(output, "npc-links-Next-steps.png"));
            }
        });
    }

    private static IEnumerable<Control> Descendants(Control control) => control.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static void OnUiThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
