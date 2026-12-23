using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ItemReferenceTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Handler(Func<int, HttpResponseMessage> response) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Null(request.Headers.Authorization); Assert.Null(request.Content);
            Assert.Equal("nether.wowhead.com", request.RequestUri!.Host);
            Assert.Equal("?dataEnv=16&locale=0", request.RequestUri.Query);
            Requests.Add(request.RequestUri);
            return Task.FromResult(response(int.Parse(request.RequestUri.AbsolutePath.Split('/').Last())));
        }
    }
    private sealed class NeverAdvisor : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
            => throw new InvalidOperationException("Reference updates must not request AI.");
    }
    private static CharacterState State(string build = "fixture-build") => new() { CharacterId = "Player-test", Sections = new()
    {
        ["client"] = new("available", 1000, new() { ["flavor"] = "Forever", ["version"] = "fixture-version", ["build"] = build })
    } };
    private static HttpResponseMessage Response(int id) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
    {
        name = "Fixture Material " + id, quality = 2,
        tooltip = "<table><tr><td><b>Fixture Material " + id + "</b><br>Item Level 42<br>+7 Strength<br>Equip: Fixture effect.<script>danger()</script></td></tr></table>"
    })) };

    [Fact]
    public async Task ArbitraryReferencedIdsAndRecipeMaterialsResolveDynamicallyAndCacheByBuildAndExpiry()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-items-" + Guid.NewGuid());
        try
        {
            var clock = new Clock(); var store = new SqliteKnowledgeStore(root);
            var handler = new Handler(Response); using var http = new HttpClient(handler);
            using var resolver = new WowheadItemResolver(store, clock, http);
            var state = State() with { Advice = new(Professions: "Use 8 of reagent 910101. Make Assemble Fixture.") };
            state.Sections["recipes"] = new("stale", 950, JsonNode.Parse("""
                {"professions":{"164":{"knownById":{"1":{"recipeId":1,"name":"Assemble Fixture","outputItemId":910102,
                "reagents":[{"quantityRequired":2,"reagents":[{"itemID":910103},{"currencyID":999}]}]}}}}}
                """)!.AsObject());
            Assert.True(await resolver.ResolveAsync(state, CancellationToken.None));
            Assert.Equal(new[] { 910101, 910102, 910103 }, handler.Requests.Select(u => int.Parse(u.AbsolutePath.Split('/').Last())).Order());
            var found = new SqliteKnowledgeStore(root).ReadItems(state, 1001);
            Assert.Equal(3, found.Count); Assert.All(found, item => { Assert.Contains(item.ItemId.ToString(), item.Name); Assert.NotNull(item.EvidenceUrl); });
            Assert.False(await resolver.ResolveAsync(state, CancellationToken.None)); Assert.Equal(3, handler.Requests.Count);
            var catalog = ItemCatalog.From(state with { ItemReferences = found }, 1001);
            Assert.Equal("Bring 8 Fixture Material 910101, level 17.", catalog.ResolveNames("Bring 8 reagent 910101, level 17."));
            Assert.Equal("8 Fixture Material 910101", catalog.ResolveNames("8 of reagent 910101"));
            Assert.Equal("`item:910101`\n```\n/use item:910101\n```", catalog.ResolveNames("`item:910101`\n```\n/use item:910101\n```"));
            Assert.Contains("+7 Strength", found[0].Details!.Select(l => l.Text));
            Assert.DoesNotContain("danger", string.Join(" ", found[0].Details!.Select(l => l.Text)));
            Assert.Empty(store.ReadItems(State("other-build"), 1001));
            Assert.Empty(store.ReadItems(state, 1000 + 7 * 86400));
            var many = State() with { Advice = new(Professions: string.Join("; ", Enumerable.Range(910200, 72).Select(id => "reagent " + id))) };
            for (var pass = 0; pass < 9; pass++) await resolver.ResolveAsync(many, CancellationToken.None);
            Assert.Equal(75, handler.Requests.Count); Assert.Equal(75, handler.Requests.Distinct().Count());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task FailuresAreBackedOffAndEachPassHasABoundedRequestBudget()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-items-fail-" + Guid.NewGuid());
        try
        {
            var clock = new Clock(); var store = new SqliteKnowledgeStore(root);
            var handler = new Handler(_ => new(HttpStatusCode.Forbidden)); using var http = new HttpClient(handler);
            using var resolver = new WowheadItemResolver(store, clock, http);
            var state = State() with { Advice = new(Professions: string.Join("; ", Enumerable.Range(920001, 40).Select(id => "reagent " + id))) };
            Assert.False(await resolver.ResolveAsync(state, CancellationToken.None)); Assert.Equal(8, handler.Requests.Count);
            await resolver.ResolveAsync(state, CancellationToken.None); Assert.Equal(16, handler.Requests.Count);
            Assert.Equal(16, handler.Requests.Distinct().Count()); Assert.Empty(store.ReadItems(state, 1001));
            var single = State() with { Advice = new(Gear: "Inspect item 999001.") };
            await resolver.ResolveAsync(single, CancellationToken.None);
            await resolver.ResolveAsync(single, CancellationToken.None);
            Assert.Single(handler.Requests, u => u.AbsolutePath.EndsWith("999001"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void CatalogPreservesObservedInstanceStatsAndResolvesPluralNamesWithoutPartialMatches()
    {
        var state = State();
        state.Sections["equipment"] = new("available", 1000, JsonNode.Parse("""
            {"slots":[{"itemId":930001,"name":"Fixture Belt of the Bear","quality":2,"tooltip":[{"left":"+9 Stamina"}]},
                       {"itemId":930001,"name":"Fixture Belt of the Owl","quality":2,"tooltip":[{"left":"+8 Intellect"}]}]}
            """)!.AsObject());
        state.Sections["bank"] = new("stale", 900, JsonNode.Parse("""
            {"contents":[{"itemId":930002,"link":"|cnIQ2:|Hitem:930002:0|h[Runic Fixture Belt]|h|r"}]}
            """)!.AsObject());
        var catalog = ItemCatalog.From(state, 1001);
        Assert.Null(catalog.ById(930001));
        var matches = catalog.Mentions("Runic Fixture Belts, Fixture Belt of the Bear and Fixture Belt of the Owl; not Runic Fixture Belted.");
        Assert.Equal(3, matches.Count); Assert.Equal(930002, matches[0].Item.ItemId);
        Assert.Equal("+9 Stamina", matches[1].Item.Details.Single().Text);
        Assert.Equal("+8 Intellect", matches[2].Item.Details.Single().Text);
        Assert.Equal("stale", matches[0].Item.Status); Assert.Equal(900, matches[0].Item.ObservedAt);
        Assert.Equal("Unknown: unidentified crafting material.", catalog.ResolveNames("Unknown: reagent 123456."));
    }

    [Fact]
    public async Task ReferenceOnlyUpdatesPreservePendingEventsUncertaintyBaselinesAndObservationTimestamps()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-item-state-" + Guid.NewGuid());
        try
        {
            var clock = new Clock(); var cache = new SqliteKnowledgeStore(root); var store = new SqliteCharacterStore(root);
            var state = State() with { Version = 7, AssessedVersion = 6, ExportedAt = 800, ImportedAt = 900, AssessedAt = 950,
                UncertainBatchId = "in-flight", FirstPendingAt = 901, LastPendingAt = 901,
                PendingEvents = [new("session", new(5, "quest_accepted", "97", 900), 901)] };
            await store.SaveAsync(state, CancellationToken.None);
            cache.RecordItems(state, [new(SqliteKnowledgeStore.ClientKey(state)!, 960001, "Fixture Dust",
                ItemReferences.Url(960001).AbsoluteUri, 1000, 2000, [], 1)], 1000);
            var engine = new ObservationEngine(store, new NeverAdvisor(), clock, cache);
            var updated = (await engine.RefreshItemReferencesAsync(state.CharacterId, CancellationToken.None))!;
            Assert.Single(updated.ItemReferences);
            Assert.Equal(7, updated.Version); Assert.Equal(6, updated.AssessedVersion);
            Assert.Equal(800, updated.ExportedAt); Assert.Equal(900, updated.ImportedAt); Assert.Equal(950, updated.AssessedAt);
            Assert.Equal("in-flight", updated.UncertainBatchId); Assert.Equal(state.PendingEvents, updated.PendingEvents);
            Assert.Equal(901, updated.FirstPendingAt); Assert.Equal(901, updated.LastPendingAt);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task UnknownOversizedAndRedirectedMetadataRemainUnavailable()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-item-limits-" + Guid.NewGuid());
        try
        {
            var handler = new Handler(id =>
            {
                if (id == 970001) return new(HttpStatusCode.OK) { Content = new StringContent("{\"name\":\"Unknown item\",\"quality\":1}") };
                if (id == 970002) { var response = Response(id); response.Content.Headers.ContentLength = 200000; return response; }
                return new(HttpStatusCode.Redirect) { Content = new StringContent("{}") };
            });
            using var http = new HttpClient(handler); var cache = new SqliteKnowledgeStore(root);
            using var resolver = new WowheadItemResolver(cache, new Clock(), http);
            var state = State() with { Advice = new(Professions: "reagent 970001, reagent 970002, reagent 970003") };
            Assert.False(await resolver.ResolveAsync(state, CancellationToken.None)); Assert.Empty(cache.ReadItems(state, 1001));
            Assert.Equal(3, handler.Requests.Count);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void NamedResearchLinksRequireObservedSearchAndMatchingCitation()
    {
        var state = State(); const string url = "https://www.wowhead.com/forever/item=940001";
        var answer = new Recommendation("Use [Fixture Gem](" + url + ").", [new("Source", url)], "fake");
        Assert.Empty(ItemReferences.FromResearch(state, answer, 1000));
        Assert.Empty(ItemReferences.FromResearch(state, answer with { WebResearchPerformed = true, Sources = [] }, 1000));
        var item = Assert.Single(ItemReferences.FromResearch(state, answer with { WebResearchPerformed = true }, 1000));
        Assert.Equal(940001, item.ItemId); Assert.Equal("Fixture Gem", item.Name);
        Assert.False(ItemReferences.TryId("https://www.wowhead.com/item=940001", out _));
        Assert.False(ItemReferences.TryId("https://www.wowhead.com.evil.example/forever/item=940001", out _));
        var links = ItemCatalog.Empty.WithNamedLinks("Inspect [Fixture Gem](" + url + ").");
        Assert.Equal(940001, Assert.Single(links.Mentions("Inspect Fixture Gem.")).Item.ItemId);
    }
}
