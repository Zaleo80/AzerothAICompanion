using System.Text.Json;
using static AzerothAICompanion.Core.GameplayCoverage;

namespace AzerothAICompanion.Core;

/// <summary>Public lookup leads for an existing authorized assessment. No availability, evidence or request authority.</summary>
internal static class GameplayResearch
{
    private const int ContextBytes = 3500;

    // docs/gameplay-gap-audit.csv, reviewed 2027-01-01. The client pins identify the audit scope.
    // Publisher builds are unknown. Retain even held and excluded keys for audit only.
    private static readonly Dictionary<string, string> Sources = new(StringComparer.Ordinal)
    {
        ["F1"] = "https://news.blizzard.com/en-us/article/24315820/world-of-warcraft-forever-now-live",
        ["F2"] = "https://www.wowhead.com/forever/news/dual-spec-costs-50-gold-at-level-40-unlock-secondary-talent-tree-383835?page=2",
        ["F3"] = "https://www.wowhead.com/forever/guide/professions/engineering-overview-trainer-locations-recipes",
        ["F4"] = "https://www.wowhead.com/forever/guide/durotar-supply-and-logistics-reputation-professions",
        ["F5"] = "https://www.wowhead.com/forever/guide/azeroth-commerce-authority-reputation-professions",
        ["F6"] = "https://www.wowhead.com/forever/guide/pvp-overview-ranking-rewards",
        ["F7"] = "https://news.blizzard.com/en-us/article/24302070/choose-your-ruleset-in-world-of-warcraft-forever",
        ["F8"] = "https://news.blizzard.com/en-us/article/24315280/new-players-starter-guide-welcome-to-world-of-warcraft-forever",
        ["F9"] = "https://news.blizzard.com/en-gb/article/24303313/world-of-warcraft-forever-deep-dive-panel-recap",
        ["F10"] = "https://news.blizzard.com/en-us/article/24307383/get-to-know-the-world-of-warcraft-forever-legacy-system",
        ["F11"] = "https://www.wowhead.com/forever/guide/darkmoon-faire-event-overview-guide",
        ["F12"] = "https://news.blizzard.com/en-us/article/24315750/the-festive-feast-of-winter-veil-fun-has-begun",
        ["F13"] = "https://www.wowhead.com/forever/event=301/stranglethorn-fishing-extravaganza",
        ["F14"] = "https://www.wowhead.com/forever/guide/dawn-waker-secret-walkthrough",
        ["F15"] = "https://www.wowhead.com/forever/guide/the-wow-forever-completionists-guide-quests-zones-rares-lore-35389",
        ["F16"] = "https://www.wowhead.com/forever/object=629472/admirals-treasure-chest",
        ["F17"] = "https://www.wowhead.com/forever/guide/legacy-system-overview-rewards",
        ["F18"] = "https://www.wowhead.com/forever/guide/phase-one-overview-features-rewards",
        ["R1"] = "https://news.blizzard.com/en-us/article/24223778/take-up-arms-with-midnights-pvp-updates",
        ["R2"] = "https://www.wowhead.com/guide/collections/midnight-pvp-rewards-season-2",
        ["R3"] = "https://news.blizzard.com/en-gb/article/24266320/hotfixes-april-17-2026",
        ["R4"] = "https://news.blizzard.com/en-us/article/24223776/get-a-glow-up-with-transmog-updates-in-midnight",
        ["R5"] = "https://news.blizzard.com/en-us/article/24115313/get-the-band-together-for-warbands",
        ["R6"] = "https://www.wowhead.com/guide/collections/midnight-battle-pets-locations-sources",
        ["R7"] = "https://www.wowhead.com/guide/midnight/eversong-woods-rares-treasures-locations-tips-rewards",
        ["R8"] = "https://www.wowhead.com/guide/midnight/world-and-zone-events-locations-rewards",
        ["R9"] = "https://www.wowhead.com/guide/world-events/recurring/darkmoon-faire-guide",
        ["R10"] = "https://www.wowhead.com/guide/collections/wow-secret-finding-discord-guides",
        ["R11"] = "https://news.blizzard.com/en-us/article/24244457/come-home-to-azeroth-with-housing-in-midnight",
        ["R12"] = "https://www.wowhead.com/guide/professions/patron-work-orders",
        ["R13"] = "https://worldofwarcraft.blizzard.com/en-gb/news/10057897/stranglethorn-fishing-extravagan",
        ["R14"] = "https://www.wowhead.com/achievement=1157/duel-icious",
        ["R15"] = "https://news.blizzard.com/en-us/article/24225580/hunt-or-be-hunted-with-the-prey-system-in-midnight",
    };

    private sealed record Mapping(string Keys, string? Check = null, bool Research = false);
    private sealed record Lead(string ElementId, string[] Sources, string Verify);

    private static Mapping? Lookup(string clientKey, string elementId) => (clientKey, elementId) switch
    {
        (Forever, "Specializations") => new("F2", "Active talent group and unlock requirements"),
        (Forever, "Alts") => new("F10", "Account versus character scope of credit"),
        (Forever, "Secrets") => new("F14", "Specific puzzle steps, spoiler limits and matching quest or item IDs", Research: true),
        (Forever, "RareCreatures") => new("F15", "NPC ID, zone, phase and reset. Spawn and kill remain unknown", Research: true),
        (Forever, "Treasures") => new("F16", "Object ID, prerequisites, quest flags and repeatability", Research: true),
        (Forever, "Campaigns") => new("F1 F15"),
        (Forever, "Lore") => new("F1 F15", "Story arc and ordered quest IDs. Reading requires player confirmation", Research: true),
        (Forever, "Outdoor") => new("F15", "Phase, target ID and quest objective"),
        (Forever, "Elites") => new("F15", "NPC ID, classification, level, phase, location and group requirements", Research: true),
        (Forever, "WorldPvP") => new("F6 F7", "Ruleset, zone and access restrictions"),
        (Forever, "RatedArenas") => new("F6"),
        (Forever, "RatedBattlegrounds") => new("F6"),
        (Forever, "ProfessionSpecializations") => new("F3", "Branch identity, prerequisites and exclusive recipes"),
        (Forever, "SupplyCrates") => new("F4 F5", "Exact crate, delivery requirements and faction. Distinguish writs"),
        (Forever, "SeasonalProgress") => new("F6 F18", "Season, quest IDs, reset, cap and actual season window", Research: true),
        (Forever, "Collections") => new("F10", "Collectible ID, source and ownership scope"),
        (Forever, "Transmog") => new("F9", "Slot, item type, access and cost. Verify Forever appearance rules", Research: true),
        (Forever, "Appearances") => new("F9", "Appearance ID, item source and scope of credit"),
        (Forever, "Toys") => new("F10", "Toy ID, reward and usage restrictions"),
        (Forever, "Achievements") => new("F10 F17", "Legacy challenge ID and personal versus account credit"),
        (Forever, "Currencies") => new("F6 F11", "Currency ID and merchant costs"),
        (Forever, "CraftingServices") => new("F3", "Recipe, inputs, current costs and order restrictions"),
        (Forever, "Social") => new("F8", "Group access and participation rules"),
        (Forever, "Guilds") => new("F8", "Membership requirements and guild access rules"),
        (Forever, "Friendship") => new("F8", "Grouping restrictions only. Friendship requires player intent"),
        (Forever, "Creativity") => new("F9", "Outfit rules only. Player chooses the theme"),
        (Forever, "Roleplay") => new("F7", "Ruleset restrictions only. Player chooses the scene"),
        (Forever, "Holidays") => new("F12", "Forever section only, regional occurrence and quest IDs", Research: true),
        (Forever, "DarkmoonFaire") => new("F11", "Rotating site, tickets, quests and actual regional occurrence", Research: true),
        (Forever, "WorldEvents") => new("F18", "Event ID, quest IDs and active window. Roadmaps alone are insufficient", Research: true),
        (Forever, "Competitions") => new("F13", "Contest ID, regional occurrence and entry rules", Research: true),
        (Forever, "ChallengeRuns") => new("F10", "Separate personal rules from Legacy criteria"),
        (Retail, "Alts") => new("R5", "Account versus character scope of credit"),
        (Retail, "Secrets") => new("R10", "Specific puzzle steps, spoiler limits and matching quest or item IDs", Research: true),
        (Retail, "RareCreatures") => new("R7", "NPC ID, zone, phase and reset. Spawn and kill remain unknown", Research: true),
        (Retail, "Treasures") => new("R7", "Object ID, prerequisites, quest flags and repeatability", Research: true),
        (Retail, "Outdoor") => new("R15", "Open-world target and prerequisites. Verify hunt access separately"),
        (Retail, "Elites") => new("R7", "NPC ID, classification, level, phase, location and group requirements", Research: true),
        (Retail, "PvP") => new("R1", "Mode and match eligibility"),
        (Retail, "WorldPvP") => new("R1", "Ruleset, zone and access restrictions"),
        (Retail, "Duels") => new("R14", "Verify criterion separately from participation and result"),
        (Retail, "Battlegrounds") => new("R1", "Match type, bracket and access"),
        (Retail, "PvPRanks") => new("R2", "Current season, bracket and threshold"),
        (Retail, "RatedArenas") => new("R2", "Rated arena mode, season, team size and bracket"),
        (Retail, "RatedBattlegrounds") => new("R2", "Rated battleground format, season and bracket"),
        (Retail, "SupplyCrates") => new("R3"),
        (Retail, "Collections") => new("R5", "Collectible ID, source and ownership scope"),
        (Retail, "PetBattles") => new("R6", "Eligible species and battle access. Collection alone is insufficient"),
        (Retail, "Transmog") => new("R4", "Outfit slots, appearance eligibility, changes and cost", Research: true),
        (Retail, "Appearances") => new("R4 R5", "Appearance ID, item source and scope of credit"),
        (Retail, "Achievements") => new("R5", "Criterion ID and personal versus shared credit"),
        (Retail, "CraftingServices") => new("R12", "Order type, requirements, current rules and expiry"),
        (Retail, "Social") => new("R11", "Group access and participation rules"),
        (Retail, "Creativity") => new("R4 R11", "Outfit or decoration access. Player chooses the theme"),
        (Retail, "DarkmoonFaire") => new("R9", "Entry route, activities, calendar window and reset", Research: true),
        (Retail, "WorldEvents") => new("R8", "Event ID, matching world quests, area and active window", Research: true),
        (Retail, "Competitions") => new("R13", "Historical lead only. Verify a current regional occurrence and entry rules independently", Research: true),
        _ => null
    };

    internal static string? Reference(string clientKey, string elementId) => Lookup(clientKey, elementId)?.Keys;

    internal static bool IsResearchCase(string clientKey, string elementId) => Lookup(clientKey, elementId)?.Research == true;

    internal static object? Context(string clientKey, IEnumerable<string> elementIds)
    {
        if (clientKey is not (Forever or Retail)) return null;
        var requested = elementIds.Distinct(StringComparer.Ordinal)
            .Select(id => (Id: id, Row: Lookup(clientKey, id)))
            .Where(item => item.Row?.Check is not null)
            .OrderByDescending(item => item.Row!.Research).ToArray();
        if (requested.Length == 0) return null;

        var leads = new List<Lead>();
        var urls = new Dictionary<string, string>(StringComparer.Ordinal);
        object Projection() => new
        {
            clientKey, reviewed = "2027-01-01", publisherBuild = "Unknown",
            policy = "Lookup leads only. Require observed search and citations for new public facts. Verify exact build, content ID, phase, rules and prerequisites. Older guides and examples cannot establish current facts. Check region, start, end, reset and expiry per occurrence. Preserve source expiry. Never infer private eligibility, access or completion from public material.",
            leads, urls, omitted = requested.Length - leads.Count
        };
        // Preserve caller order within each priority. Never split a multi-source lead.
        foreach (var (id, mapping) in requested)
        {
            var keys = mapping!.Keys.Split(' ');
            if (keys.Any(key => key[0] != clientKey[0] || !Sources.TryGetValue(key, out var url)
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || GameProduct.ConflictingSource(uri, clientKey == Retail))) continue;
            var additions = keys.Where(key => !urls.ContainsKey(key)).ToArray();
            foreach (var key in additions) urls.Add(key, Sources[key]);
            leads.Add(new(id, keys, mapping.Check!));
            if (JsonSerializer.SerializeToUtf8Bytes(Projection(), Protocol.Json).Length <= ContextBytes) continue;
            leads.RemoveAt(leads.Count - 1);
            foreach (var key in additions) urls.Remove(key);
        }
        return leads.Count == 0 ? null : Projection();
    }
}
