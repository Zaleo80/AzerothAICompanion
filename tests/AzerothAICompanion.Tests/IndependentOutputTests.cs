using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class IndependentOutputTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NavigationSummaryNeedsValidatedStops(bool retail)
    {
        var state = RetailTests.State(retail);
        const string url = "https://example.com/place";
        var graph = new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!, 100, 200,
            [new("place", "Place", 1, .2, .3, url)], [], [new(1, "place")], [new("Place", url)]);
        var answer = new JsonObject { ["text"] = "", ["navigationAdvice"] = "Direction" };
        var restored = new List<string>();
        NavigationRequests.RestoreSummary(answer, graph with { Sources = [] }, restored);
        NavigationRequests.RestoreSummary(answer, graph with { Stops = [] }, restored);
        NavigationRequests.RestoreSummary(answer, null, restored);
        Assert.Empty(restored);
        Assert.Equal("", answer["text"]!.ToString());
        NavigationRequests.RestoreSummary(answer, graph, restored);
        Assert.Single(restored);
        Assert.Equal("Direction", AdviceFormat.Parse(NavigationRequests.ExpandResponse(answer)).Sections.Navigation);
        Assert.Throws<ProtocolException>(() => ReplyEvidence.ValidateNavigation(
            new Recommendation("Summary", [], "fixture"), new JsonObject()));
    }

    [Fact]
    public void SearchReasonCannotCreateAMarkerOrLeakFreeText()
    {
        var answer = new JsonObject { ["mapPins"] = new JsonArray(), ["locationEvidence"] = "MissingCoordinates" };
        Assert.Equal("Reported missing coordinates", ChatFormat.LocationResult(answer, [], 0));
        answer["locationEvidence"] = "private";
        Assert.Equal("No markers returned", ChatFormat.LocationResult(answer, [], 0));
        answer["mapPins"]!.AsArray().Add(new JsonObject { ["sourceUrl"] = "https://example.com/place" });
        Assert.Equal("Unmatched citation", ChatFormat.LocationResult(answer, [], 0));
        Assert.Equal("Invalid marker", ChatFormat.LocationResult(answer, [new("Place", "https://example.com/place")], 0));
    }
}
