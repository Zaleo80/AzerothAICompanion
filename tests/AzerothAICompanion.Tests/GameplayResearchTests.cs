using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using Microsoft.VisualBasic.FileIO;

namespace AzerothAICompanion.Tests;

public sealed class GameplayResearchTests
{
    private static JsonObject Project(string client, params string[] elements)
    {
        var payload = GameplayResearch.Context(client, elements);
        Assert.NotNull(payload);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Protocol.Json);
        Assert.InRange(bytes.Length, 1, 3500);
        return JsonNode.Parse(bytes)!.AsObject();
    }

    [Fact]
    public void RegisterMatchesAuditedClientsAndSeparatesHistoricalReferencesFromResearch()
    {
        using var csv = new TextFieldParser(Path.Combine(TestRepository.Root, "docs", "gameplay-gap-audit.csv"));
        csv.SetDelimiters(",");
        var header = csv.ReadFields()!;
        var primary = new Dictionary<string, int>();
        var all = new HashSet<string>();
        var keys = new HashSet<string>();
        while (!csv.EndOfData)
        {
            var fields = csv.ReadFields()!;
            var row = header.Zip(fields).ToDictionary(p => p.First, p => p.Second);
            string element = row["ElementId"], fixture = row["FixtureId"];
            Assert.True(all.Add(fixture));
            var client = fixture[..fixture.LastIndexOf('/')];
            Assert.Contains(client, new[] { GameplayCoverage.Forever, GameplayCoverage.Retail });
            Assert.Contains(GameplayCatalog.Elements, entry => entry.Id == element);
            var expected = row["SourceKeys"];
            Assert.Equal(expected.Length == 0 ? null : expected, GameplayResearch.Reference(client, element));
            var research = row["ProposedFirstStep"] == "Public research";
            Assert.Equal(research, GameplayResearch.IsResearchCase(client, element));
            if (research) primary[client] = primary.GetValueOrDefault(client) + 1;
            foreach (var key in expected.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                Assert.Equal(client[0], key[0]);
                keys.Add(key);
            }
            if (expected.Length == 0 || row["ProposedFirstStep"] is "Hold" or "Exclude")
            {
                Assert.Null(GameplayResearch.Context(client, [element]));
                continue;
            }

            var payload = Project(client, element);
            Assert.Equal(client, payload["clientKey"]!.ToString());
            Assert.Equal("Unknown", payload["publisherBuild"]!.ToString());
            Assert.Equal(0, payload["omitted"]!.GetValue<int>());
            var lead = Assert.Single(payload["leads"]!.AsArray())!;
            Assert.Equal(element, lead["elementId"]!.ToString());
            Assert.False(string.IsNullOrWhiteSpace(lead["verify"]!.ToString()));
            var ids = lead["sources"]!.Deserialize<string[]>()!;
            Assert.Equal(expected, string.Join(" ", ids));
            var urls = payload["urls"]!.AsObject();
            Assert.Equal(ids.Length, urls.Count);
            Assert.Equal(row["Sources"], string.Join(" ", ids.Select(id => urls[id]!.ToString())));
            foreach (var (_, url) in urls)
            {
                var uri = new Uri(url!.ToString());
                Assert.Equal("https", uri.Scheme);
                Assert.Contains(uri.Host, new[] { "www.wowhead.com", "worldofwarcraft.blizzard.com", "news.blizzard.com" });
                Assert.False(GameProduct.ConflictingSource(uri, client == GameplayCoverage.Retail));
            }
        }
        Assert.Equal(78, all.Count);
        Assert.Equal(33, keys.Count);
        Assert.Equal(11, primary[GameplayCoverage.Forever]);
        Assert.Equal(8, primary[GameplayCoverage.Retail]);
    }

    [Theory]
    [InlineData(GameplayCoverage.Forever)]
    [InlineData(GameplayCoverage.Retail)]
    public void OversubscribedContextPrioritizesResearchAndReportsOmissionsWithoutTruncatingSources(string client)
    {
        var ids = GameplayCatalog.Elements.Select(e => e.Id).Reverse().ToArray();
        var primary = ids.Where(id => GameplayResearch.IsResearchCase(client, id)).ToArray();
        var payload = Project(client, [.. ids, .. ids, "unknown private player text"]);
        var leads = payload["leads"]!.AsArray();
        var emitted = leads.Select(l => l!["elementId"]!.ToString()).ToArray();
        Assert.Equal(primary, emitted.Take(primary.Length));
        Assert.Equal(emitted.Length, emitted.Distinct().Count());
        int eligible = ids.Count(id => GameplayResearch.Context(client, [id]) != null);
        Assert.True(eligible > leads.Count);
        Assert.Equal(eligible - leads.Count, payload["omitted"]!.GetValue<int>());
        Assert.DoesNotContain("private player text", payload.ToJsonString());
        var urls = payload["urls"]!.AsObject();
        var references = leads.SelectMany(l => l!["sources"]!.Deserialize<string[]>()!).Distinct().Order();
        Assert.Equal(references, urls.Select(u => u.Key).Order());
        Assert.All(urls, entry => Assert.Equal(client[0], entry.Key[0]));
        Assert.All(leads, l => Assert.Equal(GameplayResearch.Reference(client, l!["elementId"]!.ToString()),
            string.Join(" ", l["sources"]!.Deserialize<string[]>()!)));
        Assert.True(JsonNode.DeepEquals(payload, Project(client, ids)));
    }

    [Fact]
    public void MissingChangedAndCrossedBuildsCannotReuseARegisteredSource()
    {
        foreach (var client in new[] { "", "Other", "Retail/12.1.7/71587", "Forever/1.60.1/71620",
                     "Forever/12.1.7/71586", "Retail/1.60.1/71619", GameplayCoverage.Forever + "/extra" })
        {
            Assert.Null(GameplayResearch.Reference(client, "DarkmoonFaire"));
            Assert.False(GameplayResearch.IsResearchCase(client, "DarkmoonFaire"));
            Assert.Null(GameplayResearch.Context(client, ["DarkmoonFaire"]));
        }
        Assert.Null(GameplayResearch.Context(GameplayCoverage.Retail, []));
        Assert.Null(GameplayResearch.Context(GameplayCoverage.Retail, ["invalid element", "Mastery"]));
    }

    [Fact]
    public void SwitchingBuildsNeverRenewsACompetitionOrTreatsItsScheduleAsPlayerEvidence()
    {
        var forever = Project(GameplayCoverage.Forever, "Competitions");
        var retail = Project(GameplayCoverage.Retail, "Competitions");
        Assert.NotNull(forever["urls"]!["F13"]);
        Assert.Null(retail["urls"]!["F13"]);
        Assert.NotNull(retail["urls"]!["R13"]);
        Assert.Contains("Historical lead only", retail["leads"]![0]!["verify"]!.ToString());
        var policy = retail["policy"]!.ToString();
        Assert.Contains("observed search and citations", policy);
        Assert.Contains("expiry", policy);
        Assert.Contains("private eligibility", policy);
        Assert.True(JsonNode.DeepEquals(forever, Project(GameplayCoverage.Forever, "Competitions")));
    }
}
