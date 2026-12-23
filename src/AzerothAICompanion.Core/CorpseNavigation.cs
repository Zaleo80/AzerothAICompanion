namespace AzerothAICompanion.Core;

/// <summary>A temporary walking path. Ghost movement never enters either itinerary's arrival tracking.</summary>
internal sealed class CorpseNavigation : IDisposable
{
    private readonly HashSet<string> waiting = [];
    private (string Character, string Revision, CorpseLocation Body, int Map)? target;
    private TerrainPoint? origin;
    private Task<NavigationPresentation>? search;
    private CancellationTokenSource? cancellation;
    private long started;

    private static NavigationPresentation Message(string text) =>
        new(NavigationRoute.Empty(text), [], text, [], LocalOnly:true, LocalDirections:true);

    public NavigationPresentation? Update(CharacterState? state, VisualLocationPacket? packet, long now, out bool resumed)
    {
        resumed = false;
        if (state is null) { Reset(); return null; }
        var id = state.CharacterId;
        if (packet is not null && (!packet.Fresh(now) || packet.CharacterHash != VisualLocationPacket.HashCharacter(id)))
            packet = null;
        if (packet?.Dead == true) waiting.Add(id);
        if (packet?.Dead == false) resumed = waiting.Remove(id);
        if (!waiting.Contains(id) || !state.NavigationOptions.Enabled) { Reset(); return null; }
        if (packet?.Dead != true || packet.Corpse is not { } body)
        {
            Reset();
            return Message(packet?.Dead == true ? "Return to your corpse. Waiting for its map position."
                : "Next steps paused. Waiting for your current life status.");
        }

        using var scope = RouteSources.Pin(state);
        var key = (id, RouteSources.Revision(state), body, packet.MapId);
        var terrain = RouteSources.Available(state) ? RouteSources.Terrain(state) : null;
        if (terrain==null || terrain.World(packet.MapId, new(packet.X, packet.Y)) is not { } from
            || terrain.World(body.MapId, body.Position) is not { } to || from.Map != to.Map)
        {
            Reset();
            return Unavailable();
        }
        // Keep a finished line visible while the next short walking segment is recalculated.
        if (target != key) Reset();
        var moved = origin is not null && Math.Pow(from.X-origin.X,2) + Math.Pow(from.Y-origin.Y,2) >= 12*12;
        if (search is null || search.IsCompleted && moved && now-started >= 2)
        {
            if (search?.IsCompletedSuccessfully == true) previous = search.Result;
            cancellation?.Dispose();
            cancellation = new();
            var token = cancellation.Token;
            target = key;
            started = now;
            origin = from;
            search = Task.Run(() => Walk(id, terrain, from, to, token), token);
        }
        if (search.IsCompletedSuccessfully) return search.Result;
        if (search.IsFaulted) { _ = search.Exception; return Unavailable(); }
        return previous ?? Message("Finding a walking route to your corpse…");
    }

    private NavigationPresentation? previous;
    private static NavigationPresentation Unavailable() =>
        Message("Return to the coffin marker. No verified walking path is available.");

    private static NavigationPresentation Walk(string id, IRouteTerrain terrain, TerrainPoint from, TerrainPoint to, CancellationToken token)
    {
        if (terrain.Find(from, to, token) is not { } walk || terrain.OnMap(from) is not { } frame)
            return Unavailable();
        var points = new List<MapPoint>();
        foreach (var point in walk.Points)
        {
            if (terrain.OnMap(point, frame.Map) is not { } mapped) return Unavailable();
            points.Add(mapped.Point);
        }
        if (points.Count < 2) return Message("Use the coffin marker to locate your body. Next steps resume after resurrection.");
        NavigationNode Node(string key, string name, MapPoint p) => new(key, name, frame.Map, p.X, p.Y, terrain.SourceUrl);
        var start = Node("ghost", "Ghost", points[0]);
        var end = Node("corpse", "Corpse", points[^1]);
        const string text = "Follow the path to the coffin. Next steps resume after resurrection.";
        var edge = new NavigationEdge("corpse:walk", start.Id, end.Id, "Walk", Math.Max(.01, walk.Yards/7),
            0, "Any", [], points, terrain.SourceUrl, text, GeometryKind:"Access");
        var route = new NavigationRoute([new(edge, start, end, 0)], edge.Seconds, 0, 0, 0, text);
        return new(route, LocalNavigationPlanner.GroundPaths(route, id), text,
            [new(terrain.SourceTitle, terrain.SourceUrl)], LocalOnly:true, LocalDirections:true){LocalRouteNotice=terrain.AccessNotice};
    }

    public void Reset()
    {
        if (search is null) return;
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
        search = null;
        previous = null;
        origin = null;
        target = null;
    }

    public void Dispose() => Reset();
}
