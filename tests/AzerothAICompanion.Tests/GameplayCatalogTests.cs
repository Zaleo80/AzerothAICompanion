using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class GameplayCatalogTests
{
    private static readonly long ReviewTime = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    [Fact]
    public void OriginalVocabularyRoundTripsWithoutBroadeningAndUnknownKeysStayUnknown()
    {
        string[] oldKeys = ["Quests", "Gear", "Dungeons", "Travel", "Talents", "Inventory", "Professions", "Raids",
            "Outdoor", "PvP", "Mastery", "Social", "Maintenance", "CharacterDevelopment", "Exploration",
            "Economy", "Reputation", "Legacy", "Collections"];
        Assert.Equal(oldKeys, GameplayCatalog.LegacyKeys);
        Assert.Equal(oldKeys, GameplayCatalog.ReviewKeys.Take(oldKeys.Length));
        Assert.Equal(Enumerable.Range(1, 14).Select(i => $"G{i:00}"), GameplayCatalog.Domains.Select(d => d.Id));
        Assert.Equal(GameplayCatalog.ReviewKeys, StrategicOpportunities.Domains);
        foreach (var key in oldKeys)
        {
            var domain = Assert.IsType<string>(GameplayCatalog.DomainFor(key));
            Assert.Equal(key, GameplayCatalog.ElementFor(key));
            Assert.Equal(key, GameplayCatalog.LegacyKey(domain, key));
        }
        Assert.Equal("PvE", GameplayCatalog.LegacyKey("G04", null));
        Assert.Equal("Dungeons", GameplayCatalog.LegacyKey("G04", "MythicPlus"));
        Assert.Equal("Raids", GameplayCatalog.LegacyKey("G04", "Raids"));
        Assert.Equal("PvE", GameplayCatalog.LegacyKey("G04", "Delves"));
        Assert.Equal("Lifestyle", GameplayCatalog.LegacyKey("G12", "Housing"));
        Assert.Equal("Events", GameplayCatalog.LegacyKey("G13", "Timewalking"));
        Assert.Equal("Challenges", GameplayCatalog.LegacyKey("G14", "VoluntaryRules"));
        Assert.Null(GameplayCatalog.LegacyKey("G08", null));
        Assert.Null(GameplayCatalog.LegacyKey("G05", "Dungeons"));
        Assert.Null(GameplayCatalog.LegacyKey("G01", "Unknown"));
        Assert.Null(GameplayCatalog.DomainFor("Retired"));
        Assert.Null(GameplayCatalog.ElementFor("Retired"));
        Assert.Null(GameplayCatalog.ElementFor("PvE"));
    }

    [Fact]
    public void FocusTopicsKeepSharedActivitiesAndFilterEditionSpecificChoices()
    {
        foreach (var client in new[] { GameplayCoverage.Forever, GameplayCoverage.Retail, null, "Retail/1.60.1/71619" })
        {
            Assert.True(GameplayCoverage.FocusTopic(client, "Dungeons", ReviewTime));
            Assert.True(GameplayCoverage.FocusTopic(client, "Gathering", ReviewTime));
            Assert.Equal(client == GameplayCoverage.Retail, GameplayCoverage.FocusTopic(client, "Housing", ReviewTime));
            Assert.Equal(client == GameplayCoverage.Forever, GameplayCoverage.FocusTopic(client, "Camping", ReviewTime));
            Assert.False(GameplayCoverage.FocusTopic(client, "Hardcore", ReviewTime));
        }
    }

    [Fact]
    public void RelatedDomainsAreNotDuplicateActivityDefinitions()
    {
        var fishing = Assert.Single(GameplayCatalog.Elements, e => e.Id == "Fishing");
        Assert.Equal("G06", fishing.DomainId);
        Assert.Contains("G12", fishing.RelatedDomains);
        Assert.Contains("G13", fishing.RelatedDomains);
        var activity = Assert.Single(GameplayCatalog.Activities, a => a.Id == "GoFishing");
        Assert.Equal(fishing.Id, activity.ElementId);
        Assert.Equal("Fish", activity.ContentType);
        foreach (var row in GameplayCatalog.Elements)
        {
            Assert.Equal(row.ReviewKey, GameplayCatalog.LegacyKey(row.DomainId, row.Id));
            Assert.Equal(row.DomainId, GameplayCatalog.DomainFor(row.ReviewKey));
        }
    }

    [Fact]
    public void RejectsCyclesBrokenReferencesDuplicateActionsAndRetiredReviewAliases()
    {
        var domains = GameplayCatalog.Domains;
        var elements = GameplayCatalog.Elements;
        var activities = GameplayCatalog.Activities;
        void InvalidElement(string id, Func<GameplayElement, GameplayElement> change) =>
            Assert.Throws<InvalidDataException>(() => GameplayCatalog.Validate(domains,
                elements.Select(e => e.Id == id ? change(e) : e).ToArray(), activities));
        InvalidElement("Dungeons", e => e with { ParentId = "MythicPlus" });
        InvalidElement("Quests", e => e with { ParentId = "Raids" });
        InvalidElement("Gear", e => e with { ParentId = "Missing" });
        InvalidElement("Fishing", e => e with { RelatedDomains = ["G06"] });
        InvalidElement("Fishing", e => e with { RelatedDomains = ["Retired"] });
        InvalidElement("Dungeons", e => e with { ReviewKey = "Raids" });
        Assert.Throws<InvalidDataException>(() => GameplayCatalog.Validate(domains, elements, [.. activities, activities[0]]));
        Assert.Throws<InvalidDataException>(() => GameplayCatalog.Validate(domains, elements,
            [.. activities, new("Invalid", "Invalid", "Missing", "Item")]));
    }

    [Theory]
    [InlineData(GameplayCoverage.Forever)]
    [InlineData(GameplayCoverage.Retail)]
    public void RegisterHasOneScopedRowPerElementAndOnlyKnownCollectorPaths(string client)
    {
        var rows = GameplayCoverage.Register(client, ReviewTime).ToDictionary(row => row.ElementId);
        Assert.Equal(GameplayCatalog.Elements.Count, rows.Count);
        var path = Path.Combine(TestRepository.Root, "addon", "AzerothAICompanion_Collector");
        var collectors = new List<string> { "Collectors", "ProgressionCollectors", "ContextCollectors", "MapCollector" };
        if (client == GameplayCoverage.Retail) collectors.Add("RetailCollectors");
        var lua = string.Join("\n", collectors.Select(file => File.ReadAllText(Path.Combine(path, file + ".lua"))));
        foreach (var element in GameplayCatalog.Elements)
        {
            var row = rows[element.Id];
            Assert.Equal(client + "/" + element.Id, row.FixtureId);
            Assert.Equal(element.DomainId, row.DomainId);
            Assert.NotEmpty(row.Activities);
            Assert.All(row.Activities, a => Assert.Equal(element.Id, a.ElementId));
            Assert.NotEmpty(row.Prerequisites);
            Assert.NotEmpty(row.Timing);
            Assert.NotEmpty(row.NextCheck);
            Assert.Contains(row.Verification, new[] { "Conditional", "Blocked", "Unverified" });
            Assert.NotEqual("Available", row.Availability);
            if (row.ObservationSection is { } section)
                Assert.Matches(@"A\.collectors\." + section + @"\s*=\s*function\(", lua);
            if (row.Verification == "Blocked") Assert.Null(row.Lookup);
            Assert.Equal("Unknown", GameplayCatalog.Availability("Other/1.0/1", element.Id, ReviewTime));
        }
        Assert.Contains(rows.Values, r => r.Verification == "Unverified");
    }

    [Theory]
    [InlineData("Camping", "Housing")]
    [InlineData("Legacy", "Warbands")]
    [InlineData("LegacyPerks", "Renown")]
    [InlineData("LegacyRewards", "Delves")]
    [InlineData("LegacyPoints", "MythicPlus")]
    public void SwitchingClientsNeverTransfersEditionSpecificMechanics(string forever, string retail)
    {
        foreach (var client in new[] { GameplayCoverage.Forever, GameplayCoverage.Retail, GameplayCoverage.Forever })
        {
            var rows = GameplayCoverage.Register(client, ReviewTime).ToDictionary(row => row.ElementId);
            var expected = client == GameplayCoverage.Forever ? forever : retail;
            var excluded = client == GameplayCoverage.Forever ? retail : forever;
            Assert.Equal("Unknown", rows[expected].Availability);
            Assert.Equal("Unavailable", rows[excluded].Availability);
            Assert.Null(rows[excluded].Reference);
            Assert.Null(rows[excluded].ObservationSection);
        }
    }

    [Theory]
    [InlineData("Hardcore")]
    [InlineData("SelfFound")]
    public void AnnouncementDoesNotAuthorizeAccessEvenAfterPlannedStart(string id)
    {
        const string client = GameplayCoverage.Forever;
        var row = Assert.Single(GameplayCoverage.Register(client, ReviewTime), x => x.ElementId == id);
        Assert.Equal("Planned", row.Availability);
        Assert.Equal("F-Rules", row.Reference);
        Assert.Equal(GameplayCoverage.HardcoreAnnouncementEnds, row.RecheckAt);
        Assert.Equal("Unknown", GameplayCatalog.Availability(client, id, GameplayCoverage.HardcoreAnnouncementEnds));
        Assert.Equal("Unknown", GameplayCatalog.Availability(client, id, GameplayCoverage.HardcoreAnnouncementEnds + 1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Retail/12.1.7/Unknown")]
    [InlineData("Retail/1.60.1/71619")]
    [InlineData("Forever/12.1.7/71586")]
    [InlineData("Retail/12.1.7/0")]
    [InlineData("Retail/12.1.7/71586/PTR")]
    public void UnknownOrMismatchedClientCannotResolveCoverage(string? key)
    {
        Assert.Equal("Unknown", GameplayCatalog.Availability(key, "Camping", ReviewTime));
        Assert.Empty(GameplayCoverage.Register(key ?? "", ReviewTime));
    }
}
