using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>A separately researched manual journey, never a progression plan or completion record.</summary>
public sealed record ChatJourney(string Id, string Title, string Steps, string Directions, NavigationNetwork Network);

public static class ChatJourneys
{
    internal static string DestinationSteps(string command) =>
        "1. Go to " + command.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[1].ReplaceLineEndings(" ");

    internal static string DestinationInput(CharacterState state, string steps, long now, object gameContext, object gameData)
    {
        var view = state with { Advice = new(NextSteps: steps), RequestedSteps = [], AdviceMapPins = [],
            NextStepChecks = [], NavigationNetwork = null, Plan = ObjectivePlan.Empty };
        var scope = NavigationRequestContext.For(view, now);
        return JsonSerializer.Serialize(new
        {
            gameContext, nextSteps = steps, nativeRouting = true, gameData,
            question = NavigationRequests.Question, sections = NavigationRequests.Sections(view, scope.QuestIds),
            researchScope = LocalNavigationPlanner.ResearchScope(view, now),
            navigationArea = new { scope.WorldJourney, MapIds = scope.MapIds.Order().ToList() },
            travelPlanning = scope.Travel(view)
        }, Protocol.Json);
    }

    internal static ChatJourney? ReadDestination(JsonObject answer, string steps, CharacterState state,
        List<Citation> sources, bool researched, long now)
    {
        if (answer["navigationNetwork"] is not JsonObject network) return null;
        var graph = network.DeepClone();
        if (graph["stops"] is not JsonArray { Count: > 0 } stops ||
            stops.OfType<JsonObject>().Any(stop => stop["completion"]?.ToString() != "Manual")) return null;
        return Read(new JsonObject { ["chatRoute"] = new JsonObject {
            ["requested"] = true, ["steps"] = steps, ["title"] = "Chat destination",
            ["directions"] = answer["navigationAdvice"]?.DeepClone(), ["network"] = graph
        } },state,sources,researched,now);
    }

    public static bool Current(CharacterState state, ChatJourney? journey, long now) => journey is not null
        && state.CharacterId != ObservationEngine.GeneralChat && state.NavigationOptions.Enabled
        && journey.Id is { Length: > 0 and <= 100 } && journey.Title is { Length: > 0 and <= 300 }
        && journey.Steps is { Length: <= 4000 } && journey.Directions is { Length: <= 12000 }
        && NavigationNetworks.Valid(journey.Network) && journey.Network.Stops.Count > 0
        && journey.Network.Nodes.All(node => node.MapId < 1_000_000_000 && node.OriginMapId is null or < 1_000_000_000)
        && journey.Network.ClientKey == SqliteKnowledgeStore.ClientKey(state)
        && journey.Network.GoalFingerprint == NavigationNetworks.Goals(state)
        && journey.Network.AdviceFingerprint == NavigationNetworks.Fingerprint(journey.Steps)
        && journey.Network.ResearchedAt <= now + 300 && journey.Network.ExpiresAt > now
        && journey.Network.ExpiresAt <= journey.Network.ResearchedAt + 7 * 86400
        && MainAdvice.Actions(journey.Steps) is { Count: > 0 and <= 5 } actions
        && actions.Select((action, index) => action.Number == index + 1
            && journey.Network.Stops.Any(stop => stop.AdviceStep == action.Number)).All(valid => valid)
        && journey.Network.Stops.All(stop => stop.QuestId == 0 && stop.QuestPhase == "Objective"
            && stop.Completion == "Manual" && stop.AdviceStep <= actions.Count);

    internal static JsonObject Schema() => new()
    {
        ["type"] = "object", ["additionalProperties"] = false,
        ["properties"] = new JsonObject
        {
            ["requested"] = new JsonObject { ["type"] = "boolean" },
            ["title"] = new JsonObject { ["type"] = "string" },
            ["steps"] = new JsonObject { ["type"] = "string" },
            ["directions"] = new JsonObject { ["type"] = "string" },
            ["network"] = NavigationNetworks.Schema()
        },
        ["required"] = new JsonArray("requested", "title", "steps", "directions", "network")
    };

    internal static ChatJourney? Read(JsonNode? answer, CharacterState state, List<Citation> sources, bool researched, long now)
    {
        if (!state.NavigationOptions.Enabled || answer?["chatRoute"] is not JsonObject route) return null;
        try
        {
            if (route["requested"]?.GetValue<bool>() != true) return null;
            var title = route["title"]?.GetValue<string>() ?? "";
            var steps = route["steps"]?.GetValue<string>() ?? "";
            var directions = route["directions"]?.GetValue<string>() ?? "";
            var projected = state with { RequestedSteps = [], Advice = new(NextSteps: steps) };
            var network = NavigationNetworks.Read(new JsonObject { ["navigationNetwork"] = route["network"]?.DeepClone() },
                sources, true, projected, now, navigationOnly: true);
            if (network is null) return null;
            if (!researched)
            {
                // A model-supplied URL is not evidence. Without a completed search, every piece of
                // geometry must be an exact subset of an already dated, applicable sourced network.
                var cached = new[] { NavigationReferences.PlanningContext(state, now),
                    Current(state, state.ChatJourney, now) ? state.ChatJourney!.Network : null }
                    .FirstOrDefault(candidate => candidate is not null
                        && network.Nodes.All(node => candidate.Nodes.Any(old => Same(old, node)))
                        && network.Edges.All(edge => candidate.Edges.Any(old => Same(old, edge)))
                        && network.Sources.All(source => candidate.Sources.Any(old => old.Url == source.Url)));
                if (cached is null) return null;
                network = network with { ResearchedAt = cached.ResearchedAt, ExpiresAt = cached.ExpiresAt };
            }
            network = network with { ReservedCopper = Math.Max(network.ReservedCopper, state.NavigationNetwork?.ReservedCopper ?? 0),
                Opportunities = [], MaximumDetourSeconds = 0, NonTravelAdviceSteps = [] };
            var journey = new ChatJourney(Guid.NewGuid().ToString("N"), title, steps, directions, network);
            return Current(state, journey, now) ? journey : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or ArgumentException)
        { return null; }
    }

    private static bool Same<T>(T a, T b) => JsonSerializer.Serialize(a, Protocol.Json) == JsonSerializer.Serialize(b, Protocol.Json);

    public static bool Accept(CharacterState state, Recommendation answer, long now)
    {
        if (!Current(state, answer.ChatJourney, now)) return false;
        var network = answer.ChatJourney!.Network;
        if (!network.Sources.All(source => answer.Sources.Any(citation => citation.Url == source.Url))) return false;
        if (answer.WebResearchPerformed) return true;
        return new[] { NavigationReferences.PlanningContext(state, now),
            Current(state, state.ChatJourney, now) ? state.ChatJourney!.Network : null }
            .Any(cached => cached is not null && network.ResearchedAt == cached.ResearchedAt && network.ExpiresAt == cached.ExpiresAt
                && network.Nodes.All(node => cached.Nodes.Any(old => Same(old, node)))
                && network.Edges.All(edge => cached.Edges.Any(old => Same(old, edge)))
                && network.Sources.All(source => cached.Sources.Any(old => old.Url == source.Url)));
    }

    public static CharacterState? Projection(CharacterState state, long now)
    {
        if (!Current(state, state.ChatJourney, now)) return null;
        var journey = state.ChatJourney!;
        // A temporary routing view only. The persisted plan, pending events, assessments, consent,
        // completion keys and coordinates are untouched. Manual arrival never completes a quest.
        return state with
        {
            RequestedSteps = [], Advice = new(NextSteps: journey.Steps), NavigationNetwork = journey.Network with
                { ReservedCopper = Math.Max(journey.Network.ReservedCopper, state.NavigationNetwork?.ReservedCopper ?? 0) },
            NavigationAdviceContext = null, Plan = ObjectivePlan.Empty, AdviceMapPins = [],
            OpportunisticQuestIds = [], SuggestedAbandonQuestIds = [], PreferredObjectiveOrder = [],
            PendingEvents = [], PriorityNotice = null, QuestContextRevision = 0, UncertainBatchId = null, AssessedSections = [],
            AssessedAt = journey.Network.ResearchedAt, Conversation = [], BackgroundConversation = [],
            NavigationOptions = state.NavigationOptions with { CompletedStops = [] }
        };
    }
}
