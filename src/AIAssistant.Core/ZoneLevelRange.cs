namespace AIAssistant.Core;

/// <summary>Public Forever leveling references, reviewed 2026-12-17. Publisher builds unknown.</summary>
public sealed record ZoneLevelRange(int Minimum, int Maximum, string SourceUrl)
{
    private const string Mobalytics = "https://mobalytics.gg/wow-forever/guides/zone-map-level-ranges";
    private const string Undying = "https://undying.app/zones";

    public static ZoneLevelRange? For(int mapId) => Ranges.GetValueOrDefault(mapId);
    public bool Includes(int level) => Minimum <= level && level <= Maximum;

    private static readonly Dictionary<int, ZoneLevelRange> Ranges = new()
    {
        [1411] = new(1, 10, Mobalytics), // Durotar
        [1412] = new(1, 10, Mobalytics), // Mulgore
        [1413] = new(10, 25, Mobalytics), // The Barrens
        [1416] = new(30, 40, Mobalytics), // Alterac Mountains
        [1417] = new(30, 40, Mobalytics), // Arathi Highlands
        [1418] = new(35, 45, Mobalytics), // Badlands
        [1419] = new(45, 55, Mobalytics), // Blasted Lands
        [1420] = new(1, 10, Mobalytics), // Tirisfal Glades
        [1421] = new(10, 20, Mobalytics), // Silverpine Forest
        [1422] = new(51, 58, Mobalytics), // Western Plaguelands
        [1423] = new(53, 60, Mobalytics), // Eastern Plaguelands
        [1424] = new(20, 30, Mobalytics), // Hillsbrad Foothills
        [1425] = new(40, 50, Mobalytics), // The Hinterlands
        [1426] = new(1, 10, Mobalytics), // Dun Morogh
        [1427] = new(43, 50, Mobalytics), // Searing Gorge
        [1428] = new(48, 60, Undying), // Burning Steppes
        [1429] = new(1, 10, Mobalytics), // Elwynn Forest
        [1430] = new(55, 60, Mobalytics), // Deadwind Pass
        [1431] = new(18, 30, Mobalytics), // Duskwood
        [1432] = new(10, 20, Mobalytics), // Loch Modan
        [1433] = new(15, 25, Mobalytics), // Redridge Mountains
        [1434] = new(30, 45, Mobalytics), // Stranglethorn Vale
        [1435] = new(35, 45, Mobalytics), // Swamp of Sorrows
        [1436] = new(10, 20, Mobalytics), // Westfall
        [1437] = new(20, 30, Mobalytics), // Wetlands
        [1438] = new(1, 10, Mobalytics), // Teldrassil
        [1439] = new(10, 20, Mobalytics), // Darkshore
        [1440] = new(18, 30, Mobalytics), // Ashenvale
        [1441] = new(25, 35, Mobalytics), // Thousand Needles
        [1442] = new(15, 27, Mobalytics), // Stonetalon Mountains
        [1443] = new(30, 40, Mobalytics), // Desolace
        [1444] = new(40, 50, Mobalytics), // Feralas
        [1445] = new(35, 45, Mobalytics), // Dustwallow Marsh
        [1446] = new(40, 50, Mobalytics), // Tanaris
        [1447] = new(45, 55, Mobalytics), // Azshara
        [1448] = new(48, 55, Mobalytics), // Felwood
        [1449] = new(48, 55, Mobalytics), // Un'Goro Crater
        [1451] = new(55, 60, Mobalytics), // Silithus
        [1452] = new(55, 60, Mobalytics), // Winterspring
        [2482] = new(60, 60, Mobalytics), // Mount Hyjal
        [2521] = new(1, 12, Undying), // Zephras Isle
        [2548] = new(35, 45, Undying), // Riverglades
    };
}
