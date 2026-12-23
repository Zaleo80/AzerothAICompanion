using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed partial class RetailAtlas
{
    private sealed record Crossing(MapPoi From, MapPoi To, string? Faction, int? MinimumLevel);
    private readonly List<Crossing> walks = [];

    // Only the literal subset reviewed in Modern/Edges.lua. Unknown requirements fail closed.
    private void AddCrossing(MapPoi from, MapPoi to, string fields, GameDataProvenance source)
    {
        var match = Regex.Match(fields,
            """^(?:, cost = \d+)?(?:, loadingScreens = [01])?(?:, oneway = (?<one>true))?(?:, requirements = \{ (?:minLevel = (?<level>\d{1,3}), )?faction = "(?<side>Alliance|Horde)" \})? *$""",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (!match.Success || from.Id == to.Id) return;
        var side = match.Groups["side"].Success ? match.Groups["side"].Value : null;
        int? level = int.TryParse(match.Groups["level"].Value, out var minimum) ? minimum : null;
        void Add(MapPoi a, MapPoi b)
        {
            walks.Add(new(a, b, side, level));
            records.Add(new("transport", a.Id + "/" + b.Id, a.Name + " → " + b.Name,
                new { method = "walk", from = a, to = b, faction = side, minimumLevel = level,
                    availability = "Public crossing only. Verify access, phase and travel mode. No terrain geometry." },
                source, a.MapId, Category: "walk"));
        }
        Add(from, to);
        // Reverse semantics depend on the reviewed graph implementation.
        if (!match.Groups["one"].Success && SourceCommit == Commit) Add(to, from);
    }

    // Fewest public transitions, never a distance or time estimate.
    public IEnumerable<IReadOnlyList<MapPoi>> WalksFrom(MapPoi origin, CharacterState? state)
    {
        if (!GameProduct.Retail(state)) yield break;
        var seen = new HashSet<string> { origin.Id };
        var queue = new Queue<(MapPoi Point, List<MapPoi> Path)>();
        queue.Enqueue((origin, []));
        while (queue.TryDequeue(out var current))
        {
            foreach (var edge in walks)
            {
                if (edge.From.Id != current.Point.Id || edge.From.MapId != current.Point.MapId ||
                    seen.Contains(edge.To.Id) || !MapRelevance.Includes(edge.To with
                        { Faction = edge.Faction, MinimumLevel = edge.MinimumLevel }, state)) continue;
                seen.Add(edge.To.Id);
                List<MapPoi> path = [..current.Path, edge.To];
                queue.Enqueue((edge.To, path));
                yield return path;
            }
        }
    }
}
