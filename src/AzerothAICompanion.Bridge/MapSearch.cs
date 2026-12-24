using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record Place(string Name, int MapId, string Detail, MapPoint? Center = null,
    double Width = 0, double Height = 0, bool Fuzzy = false)
{
    internal IReadOnlyList<MapPoi> Sources { get; init; } = [];
    internal bool SeparateSites { get; init; }
    internal string? AreaSource { get; init; }
    internal IReadOnlyList<MapBounds> TerrainParts { get; init; } = [];
    internal RetailAtlas.JournalEntry? Journal { get; init; }
    internal bool InstanceOnly { get; init; }

    internal static IEnumerable<Place> Unplaced(IEnumerable<MapDefinition> maps)
    {
        foreach (var group in maps.Where(m=>m.Instance?.UnplacedBosses?.Count>0).GroupBy(m=>m.Instance!.Slug))
        {
            var first=group.OrderBy(m=>m.Instance!.Floor).ThenBy(m=>m.Id).First();
            foreach (var name in group.SelectMany(m=>m.Instance!.UnplacedBosses!).Distinct())
                yield return new(name,first.Id,$"Boss · {first.Instance!.Name} (instance only, floor unknown)")
                    { InstanceOnly=true, AreaSource=first.SourceUrl };
        }
    }

    internal static IEnumerable<Place> JournalEntries(RetailAtlas atlas,CharacterState state)
    {
        if (!GameProduct.Retail(state) || atlas.SourceClient!=SqliteKnowledgeStore.ClientKey(state)) yield break;
        foreach (var entry in atlas.UnmappedJournal)
            yield return new(entry.Name,0,$"Journal · {entry.Journal} (no map)") { Journal=entry };
    }

    internal static IEnumerable<Place> FlightMaps(RetailAtlas atlas,CharacterState state,IEnumerable<MapPoi> visible)
    {
        foreach (var flight in atlas.LearnedFlights(state,visible))
            if (atlas.FlightMapOnly.TryGetValue(flight.Id,out var id) && atlas.Maps.FirstOrDefault(m=>m.Id==id) is {} map)
                yield return new(flight.Name,id,$"Flight · {map.Name} (map only)");
    }

    internal static IEnumerable<Place> Catches(FishingReferenceCatalogue? catalogue)
    {
        if (catalogue==null) yield break;
        var seen=new HashSet<(int,string)>();
        foreach (var spot in catalogue.Spots)
        {
            if (spot.MapId is not {} map) continue;
            foreach (var item in spot.Catches)
                if (seen.Add((map,item.Name)))
                    yield return new(item.Name,map,$"Fishing · {spot.Zone} (zone only) · The Salty Bobber");
        }
    }

    internal static IEnumerable<Place> Areas(RetailAtlas atlas)
    {
        foreach (var area in atlas.SearchAreas)
        {
            var terrain = atlas.TerrainFocus(area);
            var bounds = area.SearchBounds ?? terrain?.View;
            var label = area.InteriorMap!=null ? " (interior map extent)" : terrain!=null ? " (terrain region)" : bounds==null ? " (zone only)" : " (map region)";
            yield return new(area.Name,area.MapId,area.Zone + label,
                bounds?.Apply(new(.5,.5)),bounds?.Width ?? 0,bounds?.Height ?? 0)
                { TerrainParts=terrain?.Parts ?? [],
                  AreaSource=terrain==null ? area.Source : area.Source+"\nMainline terrain · "+atlas.SourceClient };
        }
    }

    public override string ToString() => (Fuzzy ? "Did you mean " + Name + "?" : Name) + "   ·   " + Detail;

    internal static IEnumerable<Place> Locations(IEnumerable<MapPoi> points, CharacterState? state)
    {
        var maps = MapCatalog.For(state).ToDictionary(m => m.Id);
        var eligible = points.Where(p => maps.ContainsKey(p.MapId) && p.Valid && !p.Personal &&
            p.Geometry != "Path" && p.Category != "Route" && MapRelevance.Includes(p, state, explicitSearch: true));
        foreach (var group in eligible.GroupBy(p => (p.MapId, p.Category, Key: Key(p.Name))))
        {
            var first = group.First();
            var coordinates = group.SelectMany(Extent).ToArray();
            var left = coordinates.Min(p => p.X);
            var right = coordinates.Max(p => p.X);
            var top = coordinates.Min(p => p.Y);
            var bottom = coordinates.Max(p => p.Y);
            yield return new(first.Name, first.MapId, first.Category + " · " + maps[first.MapId].Name,
                new((left + right) / 2, (top + bottom) / 2), right - left, bottom - top)
                {
                    Sources = group.ToArray(),
                    SeparateSites = group.Skip(1).Any() && group.All(p=>p.Geometry=="Point" && p.Radius==null &&
                        (p.Category is "Mining" or "Herbalism" || p.Category=="Landmark" && p.RequiredSkillId==356))
                };
        }
    }

    private static IEnumerable<MapPoint> Extent(MapPoi pin)
    {
        if (pin.ShapePoints is { Count: >= 3 }) return pin.ShapePoints;
        var radius = pin.Radius ?? (pin.Geometry == "Area" ? .02 : 0);
        return [new(pin.X - radius, pin.Y - radius), new(pin.X + radius, pin.Y + radius)];
    }

    internal bool Reached(int mapId, MapPoint position) => MapId == mapId && Center is { } c &&
        (SeparateSites ? Sources.Any(p=>Math.Abs(position.X-p.X)<=.004 && Math.Abs(position.Y-p.Y)<=.004) :
         TerrainParts.Count>0 ? TerrainParts.Any(part=>part.Contains(position)) :
         Math.Abs(position.X - c.X) <= Math.Max(.004, Width / 2) &&
         Math.Abs(position.Y - c.Y) <= Math.Max(.004, Height / 2));

    private static string Key(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    internal static List<Place> Find(IEnumerable<Place> places, string text)
    {
        var query = Key(text);
        if (query.Length == 0) return [];
        int Rank(string name)
        {
            if (name == query) return 0;
            if (name.StartsWith(query, StringComparison.Ordinal)) return 1;
            if (name.Contains(query, StringComparison.Ordinal)) return 2;
            var limit = Math.Min(3, query.Length / 4);
            if (limit == 0 || Math.Abs(name.Length - query.Length) > limit) return 99;
            Span<int> row = stackalloc int[query.Length + 1];
            for (int j = 0; j <= query.Length; j++) row[j] = j;
            for (int i = 1; i <= name.Length; i++)
            {
                var diagonal = row[0]++;
                var best = i;
                for (int j = 1; j <= query.Length; j++)
                {
                    var previous = row[j];
                    row[j] = Math.Min(Math.Min(previous, row[j - 1]) + 1,
                        diagonal + (query[j - 1] == name[i - 1] ? 0 : 1));
                    diagonal = previous;
                    best = Math.Min(best, row[j]);
                }
                if (best > limit) return 99;
            }
            return row[^1] <= limit ? 2 + row[^1] : 99;
        }
        return places.Select(p => (Place: p, Score: Rank(Key(p.Name)))).Where(x => x.Score < 99)
            .OrderBy(x => x.Score).ThenBy(x => x.Place.Name.Length).ThenBy(x => x.Place.Name)
            .Take(8).Select(x => x.Place with { Fuzzy = x.Score > 2 }).ToList();
    }
}
