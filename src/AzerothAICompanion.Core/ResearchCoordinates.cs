using System.Runtime.CompilerServices;

namespace AzerothAICompanion.Core;

/// <summary>Validate the coordinate frame without moving a point or changing its evidence.</summary>
internal static class ResearchCoordinates
{
    private static readonly ConditionalWeakTable<IReadOnlyList<MapLink>, Index> indexes = new();

    internal static bool Accepts(CharacterState state, MapPoi pin)
    {
        if (!pin.Valid) return false;
        // Instance floors use their own identifiers and reference catalog.
        if (pin.MapId >= 1_000_000_000) return true;
        var maps = NavigationLocations.ReferenceMaps(state);
        return indexes.GetValue(maps, static links => new Index(links)).Matches(pin);
    }

    private sealed class Index(IReadOnlyList<MapLink> links)
    {
        private readonly Dictionary<int, MapLink> byId = links.ToDictionary(m => m.MapId);
        private readonly ILookup<string, MapLink> byName = links.Where(m => !string.IsNullOrWhiteSpace(m.Name))
            .ToLookup(m => m.Name.Trim(), StringComparer.OrdinalIgnoreCase);

        internal bool Matches(MapPoi pin)
        {
            if (pin.SourceMapName is { } source && (!byId.TryGetValue(pin.MapId, out var map)
                || !source.Trim().Equals(map.Name, StringComparison.OrdinalIgnoreCase))) return false;

            // Older replies often prefix a search area with the zone. Avoid interpreting
            // directions, source titles, or unrelated quest phases as coordinate labels.
            if (pin.Geometry == "Path" || !byId.ContainsKey(pin.MapId)) return true;
            var label = pin.Name.Trim();
            for (var end = label.Length; end > 0; end--)
            {
                if (end < label.Length && char.IsLetterOrDigit(label[end])) continue;
                var prefix = label[..end];
                if (!byName.Contains(prefix)) continue;
                var candidates = byName[prefix].ToArray();
                if (candidates.Length != 1) return true;
                var named = candidates[0].MapId;
                return Ancestor(named, pin.MapId) || Ancestor(pin.MapId, named);
            }
            return true;
        }

        private bool Ancestor(int id, int ancestor)
        {
            for (var depth = 0; depth < 16; depth++)
            {
                if (id == ancestor) return true;
                if (byId.GetValueOrDefault(id)?.ParentMapId is not int parent) break;
                id = parent;
            }
            return false;
        }
    }
}
