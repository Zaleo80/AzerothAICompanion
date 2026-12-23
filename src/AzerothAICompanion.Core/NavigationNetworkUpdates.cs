namespace AzerothAICompanion.Core;

/// <summary>Replaces the itinerary while retaining compatible, unexpired sourced connections.</summary>
public static class NavigationNetworkUpdates
{
    public static NavigationNetwork? Apply(NavigationNetwork? previous, NavigationNetwork? incoming, long now)
    {
        if (incoming is null) return previous;
        if (!NavigationNetworks.Valid(incoming)) return previous;
        if (!NavigationNetworks.Valid(previous) || previous!.ClientKey != incoming.ClientKey
            || previous.ExpiresAt <= now || previous.ResearchedAt > now + 300) return incoming;

        // New identifiers must not leave obsolete duplicate locations behind. Ambiguous locations stay separate.
        string CurrentId(NavigationNode old)
        {
            var exact = incoming.Nodes.FirstOrDefault(n => n.Id == old.Id);
            if (exact is not null) return exact.Id;
            var matching = incoming.Nodes.Where(n => n.MapId == old.MapId && n.AccessToken == old.AccessToken
                && (n.Name.Equals(old.Name, StringComparison.OrdinalIgnoreCase)
                    || old.AccessToken.Length > 0 && NavigationNetworks.Distance(n.Position, old.Position) <= .0001)).ToList();
            return matching.Count == 1 ? matching[0].Id : old.Id;
        }
        var aliases = previous.Nodes.ToDictionary(n => n.Id, CurrentId);
        var nodes = incoming.Nodes.Concat(previous.Nodes.Where(n => !incoming.Nodes.Any(current => current.Id == aliases[n.Id])))
            .DistinctBy(n => n.Id).ToList();
        var indexed = nodes.ToDictionary(n => n.Id);
        var retained = previous.Edges.Where(edge =>
        {
            // Changed reference locations invalidate their old incident edges, including transport endpoints.
            bool Unchanged(string id)
            {
                var old = previous.Nodes.First(n => n.Id == id); var current = indexed[aliases[id]];
                return old.MapId == current.MapId && old.AccessToken == current.AccessToken
                    && NavigationNetworks.Distance(old.Position, current.Position) <= .0001;
            }
            return Unchanged(edge.From) && Unchanged(edge.To);
        }).Select(edge => edge with { From = aliases[edge.From], To = aliases[edge.To] }).ToList();
        NavigationEdge PreserveGeometry(NavigationEdge edge)
        {
            // Missing geometry is not new evidence that an established street ceased to exist.
            var known = retained.FirstOrDefault(old => old.Id == edge.Id && old.HasGroundGeometry && old.Mode == edge.Mode
                && old.From == edge.From && old.To == edge.To && old.Faction == edge.Faction && old.CostCopper == edge.CostCopper
                && old.Bidirectional == edge.Bidirectional && old.Requirements.SequenceEqual(edge.Requirements));
            return edge.Mode is "Walk" or "Mount" && !edge.HasGroundGeometry && known is not null ? known : edge;
        }
        var merged = incoming with
        {
            Nodes = nodes, Edges = incoming.Edges.Select(PreserveGeometry).Concat(retained).DistinctBy(e => e.Id).ToList(),
            Sources = incoming.Sources.Concat(previous.Sources).DistinctBy(s => s.Url).ToList(),
            // Retaining evidence must never renew its lifetime. New evidence may conservatively expire earlier.
            ResearchedAt = Math.Min(previous.ResearchedAt, incoming.ResearchedAt),
            ExpiresAt = Math.Min(previous.ExpiresAt, incoming.ExpiresAt),
            UpdatedAt = Math.Max(incoming.ResearchedAt, incoming.UpdatedAt)
        };
        return NavigationNetworks.Valid(merged) ? merged : incoming;
    }
}
