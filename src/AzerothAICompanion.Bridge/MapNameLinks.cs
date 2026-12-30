using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// A map name opens the whole map. Only a uniquely located point gets a highlight.
internal sealed class MapNameLinks
{
    private readonly Dictionary<string, (int MapId, MapPoi? Pin)> names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<int, MapPoi?> show;
    private readonly Func<MapPoi, bool> visible;
    private readonly ILookup<string, string> byFirstWord;
    private static readonly Regex Words = new(@"\[[^\[\]\r\n]{1,300}\]|[\p{L}\p{N}]+");
    internal Func<CharacterState?> ReadCharacter { get; init; } = () => null;
    internal readonly Guid Revision = Guid.NewGuid();

    internal MapNameLinks(IEnumerable<MapDefinition> maps, PublicPoiSnapshot? snapshot,
        Func<MapPoi, bool> visible, Action<int, MapPoi?> show)
    {
        this.show = show;
        this.visible = visible;
        var catalog = maps.ToList();
        var points = catalog.SelectMany(map => map.Points)
            .Where(p => snapshot?.UpdatedMaps.Contains(p.MapId) != true
                || !p.Source.StartsWith("Forever reference · Undying", StringComparison.Ordinal))
            .Concat(snapshot?.Points.Where(p => p.Category is "Landmark" or "Dungeon") ?? []);
        foreach (var group in points.Where(p => p.Valid && !p.Personal && p.Geometry == "Point"
            && p.Category is not ("Mining" or "Herbalism")).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
        {
            var unique = group.DistinctBy(p => (p.MapId, p.X, p.Y)).Take(2).ToList();
            if (unique.Count == 1) names[group.Key] = (unique[0].MapId, unique[0]);
        }
        foreach (var group in catalog.GroupBy(m => m.Instance?.Name ?? m.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Select(m => m.Instance?.Slug ?? m.Id.ToString()).Distinct().Count() != 1) continue;
            // Prefer a sourced outdoor entrance over the interior floor for a dungeon name.
            if (names.TryGetValue(group.Key, out var existing) && existing.Pin?.Category == "Dungeon") continue;
            names[group.Key] = (group.OrderBy(m => m.Instance?.Floor).First().Id, null);
        }
        byFirstWord = names.Keys.Where(n => n.Length > 0 && char.IsUpper(n[0]))
            .OrderByDescending(n => n.Length).ToLookup(n => Words.Match(n).Value);
    }

    internal IEnumerable<InlineTextAction> Find(string text)
    {
        var end = 0;
        foreach (Match match in Words.Matches(text))
        {
            if (match.Index < end) continue;
            var bracketed = match.Value[0] == '[';
            var name = bracketed ? match.Value[1..^1] : byFirstWord[match.Value].FirstOrDefault(candidate =>
                text.AsSpan(match.Index).StartsWith(candidate, StringComparison.Ordinal)
                && (match.Index + candidate.Length == text.Length || !char.IsLetterOrDigit(text[match.Index + candidate.Length])));
            if (name is null || !names.TryGetValue(name, out var target) || target.Pin is { } pin && !visible(pin)) continue;
            var length = bracketed ? match.Length : name.Length;
            end = match.Index + length;
            yield return new(match.Index, length, name, "map:" + name, () =>
            {
                if (target.Pin is null || visible(target.Pin)) show(target.MapId, target.Pin);
            }, "Show on the map.");
        }
    }

    internal static bool SameAdvicePoint(MapPoi first, MapPoi second) =>
        first.Id == second.Id && first.MapId == second.MapId && first.X == second.X && first.Y == second.Y &&
        first.QuestId == second.QuestId && first.QuestPhase == second.QuestPhase && first.SourceUrl == second.SourceUrl &&
        first.Geometry == second.Geometry;

    internal bool OpenAdviceLocation(CharacterState owner, int step, MapPoi source, MapPoi target)
    {
        if (ReadCharacter() is not { } current || current.CharacterId != owner.CharacterId ||
            current.SessionId != owner.SessionId || current.AssessedAt != owner.AssessedAt ||
            current.LastAdviceBatchId != owner.LastAdviceBatchId ||
            SqliteKnowledgeStore.ClientKey(current) != SqliteKnowledgeStore.ClientKey(owner)) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var locations = MainAdvice.StepLocations(current, now);
        if (!locations.TryGetValue(step, out var candidates) ||
            candidates.Where(location => SameAdvicePoint(location.Point, source)).Take(2).ToArray() is not [var matched])
            return false;

        var point = matched.Point with { AdviceAvailability = matched.Availability };
        if (point.MapId != target.MapId)
        {
            if (!GameProduct.Retail(current) ||
                RetailAtlas.For(current).ProjectAdviceLocation(current, point, target.MapId) is not { } projected)
                return false;
            point = point with { MapId = target.MapId, X = projected.X, Y = projected.Y, AdviceSourceMapId = source.MapId };
        }
        if (!SameAdvicePoint(point, target) || !visible(point)) return false;
        show(point.MapId, point);
        return true;
    }

    internal bool Open(DisplayDestination destination)
    {
        var state = ReadCharacter();
        if (destination.LocationKey is null)
        {
            if (!names.TryGetValue(destination.Name, out var target) || target.Pin is { } point && !visible(point)) return false;
            show(target.MapId, target.Pin);
            return true;
        }
        if (state is null) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (destination.ExpiresAt <= now) return false;
        var pin = ResearchMapPins.Resolve(state, now).FirstOrDefault(p => p.Valid && !p.Personal
            && p.Geometry != "Path" && p.Name.Equals(destination.Name, StringComparison.OrdinalIgnoreCase)
            && p.SourceUrl == destination.Url.OriginalString
            && FormattableString.Invariant($"{p.MapId}/{p.X:R}/{p.Y:R}") == destination.LocationKey && visible(p));
        if (pin is null) return false;
        show(pin.MapId, pin);
        return true;
    }
}
