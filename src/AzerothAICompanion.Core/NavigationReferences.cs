using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Versioned public reference connections augment research; they never select objectives or establish access.</summary>
public static class NavigationReferences
{
    public static NavigationNetwork? ProviderContext(CharacterState state,long now)
    {
        var graph=PlanningContext(state,now);
        return RouteSources.Available(state)&&graph is not null
            ? graph with{Edges=graph.Edges.Where(edge=>edge.Mode is not ("Walk" or "Mount")).ToList()} : graph;
    }
    private static readonly Lazy<NavigationNetwork> bundled = new(() =>
    {
        using var stream = GameFiles.Open("Travel.navigation-reference.json")
            ?? throw new InvalidDataException("Bundled navigation references are missing.");
        var graph = JsonSerializer.Deserialize<NavigationNetwork>(stream, Protocol.Json);
        return NavigationNetworks.Valid(graph) && graph!.Stops.Count == 0 && graph.ReservedCopper == 0
            && string.IsNullOrEmpty(graph.AdviceFingerprint) && string.IsNullOrEmpty(graph.GoalFingerprint)
            ? graph : throw new InvalidDataException("Bundled navigation references are invalid.");
    });

    public static NavigationNetwork? For(CharacterState state, long now)
    {
        if (!GameFiles.Forever || !state.NavigationOptions.Enabled) return null;
        if (GameProduct.Retail(state)) return null;
        var graph = bundled.Value;
        return graph.ClientKey == SqliteKnowledgeStore.ClientKey(state) && graph.ResearchedAt <= now + 300 && graph.ExpiresAt > now
            ? graph : null;
    }

    public static NavigationNetwork? PlanningContext(CharacterState state, long now, NavigationNetwork? reference = null)
    {
        if (!state.NavigationOptions.Enabled) return null;
        var key = SqliteKnowledgeStore.ClientKey(state);
        bool Usable(NavigationNetwork? graph) => graph is not null && graph.ClientKey == key && graph.ExpiresAt > now
            && graph.ResearchedAt <= now + 300 && NavigationNetworks.Valid(graph)
            && graph.Sources.All(s => Uri.TryCreate(s.Url, UriKind.Absolute, out var uri)
                && !GameProduct.ConflictingSource(uri, GameProduct.Retail(state)));
        reference ??= For(state, now);
        var current = Usable(state.NavigationNetwork) ? state.NavigationNetwork : Usable(reference) ? reference : null;
        return Usable(reference) && current is not null && !ReferenceEquals(reference, current)
            ? NavigationNetworkUpdates.Apply(reference, current, now) : current;
    }
}
