using Row = System.Collections.Generic.Dictionary<string, string>;

namespace AzerothAICompanion.Core;

public sealed partial class RetailAtlas
{
    // App display identifiers. Talebound has no published UiMap assignments.
    private const int TaleboundDisplayBase = 1_490_000_000;
    internal const int TaleboundHubMapId = TaleboundDisplayBase + 16533;
    internal const int TaleboundFinaleMapId = TaleboundDisplayBase + 16862;
    internal const int TaleboundArtEntryLimit = 14;
    internal const int TaleboundArtByteLimit = 4 * 1024 * 1024;
    private const string TaleboundReference =
        "https://news.blizzard.com/en-us/article/24316569/now-live-talebounds-twisted-tales-and-deadly-fates-await";
    private readonly Dictionary<int, TerrainDetail> standaloneTerrain = [];

    internal TerrainDetail? StandaloneTerrain(int id) => standaloneTerrain.GetValueOrDefault(id);

    private IEnumerable<MapDefinition> LoadTaleboundMaps(IReadOnlyDictionary<int, Row> gameMaps,
        IReadOnlyDictionary<int, Row>? areas, ILookup<int, int> assignments, List<MapLink> links)
    {
        if (SourceClient != Client || areas is null || !MatchesWorld(2863, 6393147, "Quillgrave", 0) ||
            !MatchesArea(areas, 16533, 2863, "Quillgrave")) yield break;

        var storiesAvailable = MatchesWorld(2910, 6663599, "Tales of the Storyteller", 2);
        foreach (var (areaId, name, world, wdt) in new (int, string, int, int)[]
        {
            (16533, "Quillgrave", 2863, 6393147), (16621, "Red Hollow", 2863, 6393147),
            (16402, "Darkhaven", 2910, 6663599), (16391, "Greenthistle Wood", 2910, 6663599),
            (16409, "Greywake's Expedition", 2910, 6663599), (16387, "Grove of the Night Court", 2910, 6663599),
            (16862, "Quillgrave", 2910, 6663599)
        })
        {
            if (world == 2910 && !storiesAvailable || !MatchesArea(areas, areaId, world, name)) continue;

            var id = TaleboundDisplayBase + areaId;
            var hub = id == TaleboundHubMapId;
            if (id == TaleboundFinaleMapId)
            {
                MapVersion[] choices = [new(TaleboundHubMapId, name), new(id, "The Final Confrontation")];
                geographicMapIds.Add(id, TaleboundHubMapId);
                mapVersions.Add(TaleboundHubMapId, choices);
                mapVersions.Add(id, choices);
            }
            standaloneTerrain.Add(id, new(areaId, id, null, name, new(null, world, wdt, false), Positioned: false));
            links.Add(new(id, hub ? null : TaleboundHubMapId, name, null, hub ? "World" : "Region"));
            yield return new(id, name, "", TaleboundReference, "", []);
        }

        bool MatchesWorld(int id, int wdt, string name, int type) =>
            !assignments[id].Any() && gameMaps.TryGetValue(id, out var world) &&
            world["Directory"] == world["ID"] && world["MapName_lang"] == name &&
            Int(world, "InstanceType") == type && Int(world, "WdtFileDataID") == wdt;

        static bool MatchesArea(IReadOnlyDictionary<int, Row> rows, int id, int world, string name) =>
            rows.TryGetValue(id, out var area) && Int(area, "ContinentID") == world &&
            Int(area, "ParentAreaID") == 0 && area["AreaName_lang"] == name;
    }
}
