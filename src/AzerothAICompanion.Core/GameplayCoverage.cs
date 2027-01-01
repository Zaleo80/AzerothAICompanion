using System.Globalization;

namespace AzerothAICompanion.Core;

public enum GameplayRoute { Standard, PlayerIntent, ReuseData, PublicResearch, ApiProbe, Hold, Exclude }

internal sealed record GameplaySignal(string ElementId, string Kind, string Evidence, long ObservedAt, string? Target = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Manual { get; init; }
}

// Coverage describes where to verify a lead. It never grants access or creates an observation.
public sealed record GameplayCapability(string ClientKey, string DomainId, string ElementId,
    IReadOnlyList<GameplayActivityType> Activities, string Availability, string? ObservationSection,
    string Verification, string? Reference, string Prerequisites, string Timing)
{
    public string FixtureId => $"{ClientKey}/{ElementId}";
    public string? Lookup => ObservationSection is null ? null : "observations/" + ObservationSection;
    public GameplayRoute Route => GameplayCoverage.Route(ClientKey, ElementId);
    public string Owner => Route == GameplayRoute.PlayerIntent ? "Player" : ObservationSection is null ? "Research" : "Collector";
    public DateOnly CheckedAt => GameplayCoverage.Reviewed;
    public long? RecheckAt => Availability == "Planned" ? GameplayCoverage.HardcoreAnnouncementEnds : null;
    public string NextCheck => Route switch
    {
        GameplayRoute.PlayerIntent => "Use explicit scoped intent and confirm personal outcomes separately",
        GameplayRoute.ApiProbe => "Verify a loaded, unrestricted observation for this client, target and occurrence",
        GameplayRoute.Hold or GameplayRoute.Exclude => Timing + ". Recheck on a relevant ruleset update",
        _ when Verification == "Blocked" => Timing,
        _ when Verification == "Unverified" => "Identify an exact-client source and a supported observation path",
        _ => "Verify the current public facts and character prerequisites before proposing work"
    };
}

public static class GameplayCoverage
{
    // API declaration snapshots pinned by Test-WowApi.ps1. Publisher builds of editorial sources are unknown.
    public const string Forever = "Forever/1.60.1/71619";
    public const string Retail = "Retail/12.1.7/71586";
    public static readonly DateOnly Reviewed = new(2027, 1, 1);
    public static readonly long HardcoreAnnouncementEnds = new DateTimeOffset(2027, 2, 4, 23, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    // These identities denote specific implementations on the supported client lines. A new mechanic
    // with a similar name needs independent validation. Unknown editorial builds cannot yield live facts.
    private static readonly HashSet<string> ForeverSystems =
        ["Legacy", "LegacyPoints", "LegacyPerks", "LegacyRewards", "Camping", "Hardcore", "SelfFound"];
    private static readonly HashSet<string> RetailSystems =
        ["Housing", "Decor", "Neighborhoods", "Warbands", "Renown", "MythicPlus", "WorldQuests",
         "Delves", "Labyrinths", "Prey", "TradingPost", "Timewalking"];

    internal static bool? IsRetail(string? clientKey)
    {
        if (clientKey?.Split('/') is not [var product, var version, var build] ||
            !int.TryParse(build, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0)
            return null;
        return (product, version) switch
        {
            ("Forever", "1.60.1") => false,
            ("Retail", GameProduct.RetailVersion) => true,
            _ => null
        };
    }

    // Classification follows the edition. Actual references and negative evidence are revision-specific.
    internal static GameplayRoute Route(string? clientKey, string elementId)
    {
        if (IsRetail(clientKey) is not { } retail) return GameplayRoute.Standard;
        return elementId switch
        {
            "RatedArenas" or "RatedBattlegrounds" when !retail => GameplayRoute.Exclude,
            "Campaigns" or "PetBattles" when !retail => GameplayRoute.Hold,
            "SupplyCrates" when retail => GameplayRoute.Hold,
            "Mastery" or "Alts" or "Trading" or "Mail" or "Social" or "Friendship" or "Mentoring"
                or "Creativity" or "Roleplay" or "CommunityEvents" or "ChallengeRuns" or "VoluntaryRules"
                => GameplayRoute.PlayerIntent,
            "Speedruns" when !retail => GameplayRoute.PlayerIntent,
            "Outdoor" or "Collections" => GameplayRoute.ReuseData,
            "Specializations" or "ProfessionSpecializations" or "SupplyCrates" or "Achievements" or "CraftingServices"
                when !retail => GameplayRoute.ReuseData,
            "Speedruns" or "PvP" when retail => GameplayRoute.ReuseData,
            "WorldPvP" or "Duels" or "Appearances" or "Toys" or "Guilds" => GameplayRoute.ApiProbe,
            "Currencies" when !retail => GameplayRoute.ApiProbe,
            "Battlegrounds" or "PvPRanks" or "RatedArenas" or "RatedBattlegrounds" or "PetBattles"
                or "Achievements" or "CraftingServices" when retail => GameplayRoute.ApiProbe,
            _ when GameplayResearch.IsResearchCase(retail ? Retail : Forever, elementId) => GameplayRoute.PublicResearch,
            _ => GameplayRoute.Standard
        };
    }

    internal static bool Restricted(string? clientKey, string elementId, long now) =>
        Availability(clientKey, elementId, now) is "Unavailable" or "Planned" or "OnHold"
        || IsRetail(clientKey) is null && (Route(Forever, elementId) is GameplayRoute.Hold or GameplayRoute.Exclude
            || Route(Retail, elementId) is GameplayRoute.Hold or GameplayRoute.Exclude);

    // Generic topics remain selectable without a known client. Edition-specific topics need a matching client.
    internal static bool FocusTopic(string? clientKey, string elementId, long now) =>
        (IsRetail(clientKey) is not null || !ForeverSystems.Contains(elementId) && !RetailSystems.Contains(elementId))
        && !Restricted(clientKey, elementId, now);

    internal static string Availability(string? clientKey, string elementId, long now)
    {
        if (IsRetail(clientKey) is not { } retail) return "Unknown";
        if (retail ? ForeverSystems.Contains(elementId) : RetailSystems.Contains(elementId)) return "Unavailable";
        var route = Route(clientKey, elementId);
        if (route == GameplayRoute.Hold) return "OnHold";
        if (route == GameplayRoute.Exclude) return clientKey == Forever ? "Unavailable" : "OnHold";
        if (elementId is "Hardcore" or "SelfFound" && now > 0 && now < HardcoreAnnouncementEnds) return "Planned";
        return "Unknown";
    }

    /// <summary>Local audit register. Do not send the full catalog to the provider.</summary>
    public static IEnumerable<GameplayCapability> Register(string clientKey, long now)
    {
        if (IsRetail(clientKey) is not { } retail) yield break;
        var activities = GameplayCatalog.Activities.ToLookup(a => a.ElementId, StringComparer.Ordinal);
        foreach (var element in GameplayCatalog.Elements)
        {
            var id = element.Id;
            var availability = Availability(clientKey, id, now);
            var excluded = availability is "Planned" or "Unavailable";
            var route = Route(clientKey, id);
            var section = excluded || availability == "OnHold" ? null :
                route == GameplayRoute.ApiProbe ? "activities" : Section(id, retail);
            var reference = GameplayResearch.Reference(clientKey, id) ?? (availability == "Unavailable" ? null : Source(id, retail));
            var verification = excluded ? "Blocked" : availability == "OnHold" ? "Unverified" :
                section is not null || reference is not null || route == GameplayRoute.PlayerIntent ? "Conditional" : "Unverified";
            yield return new(clientKey, element.DomainId, id, Array.AsReadOnly(activities[id].ToArray()),
                availability, section, verification, reference, Requirements(element), Window(element, availability));
        }
    }

    // Only the specific collector section that can contribute information. A collector may be absent,
    // restricted, partial, filtered, or contain older observations. Its existence is not feature proof.
    private static string? Section(string id, bool retail) => id switch
    {
        "CharacterDevelopment" or "Identity" or "Leveling" or "Classes" or "Economy" => "character",
        "Talents" => "talents",
        "Specializations" when retail => "character",
        "Specializations" => "talents",
        "Outdoor" => "quests",
        "ProfessionSpecializations" when !retail => "recipes",
        "SupplyCrates" when !retail => "inventory",
        "Collections" => "mounts",
        "Achievements" when !retail => "legacy",
        "CraftingServices" when !retail => "recipes",
        "PvP" when retail => "activities",
        "Speedruns" when retail => "mythicPlus",
        "Skills" or "WeaponSkills" or "Professions" or "Gathering" or "Cooking" or "Fishing" or "FirstAid"
            or "Archaeology" or "Inscription" or "Jewelcrafting" or "Blacksmithing" => "professions",
        "Crafting" or "Recipes" => "recipes",
        "Exploration" => "discovery",
        "Travel" or "FlightPaths" => "travel",
        "Mounts" or "Riding" or "Flying" => "mounts",
        "Quests" or "RepeatableQuests" or "QuestChains" or "RegionalStories" or "Attunements" => "quests",
        "Dungeons" or "Raids" => "progression",
        "Honor" => "activities",
        "EquipmentSets" => "equipmentSets",
        "Upgrades" when retail => "itemUpgrade",
        "Gear" or "Upgrades" or "Repairs" or "Maintenance" or "Enchants" or "Gems" => "equipment",
        "Stats" => "statistics",
        "Reputation" => "reputation",
        "Companions" => "companions",
        "Titles" => "titles",
        "Bank" => "bank",
        "AuctionHouse" => "auctions",
        "Inventory" or "Consumables" or "ResourceFarming" => "inventory",
        "Parties" or "Cooperation" => "party",
        "Legacy" or "LegacyPoints" or "LegacyPerks" when !retail => "legacy",
        "Campaigns" when retail => "campaigns",
        "WorldQuests" when retail => "worldQuests",
        "Renown" when retail => "renown",
        "Currencies" when retail => "currencies",
        "MythicPlus" when retail => "mythicPlus",
        "Delves" when retail => "delves",
        "ProfessionSpecializations" when retail => "professionSpecializations",
        "TradingPost" or "SeasonalProgress" when retail => "activities",
        _ => null
    };

    // Reference IDs resolve in docs/gameplay-catalog.md. They identify verification leads only.
    private static string? Source(string id, bool retail) => (retail, id) switch
    {
        (false, "Camping") => "F-Camp",
        (false, "Hardcore" or "SelfFound") => "F-Rules",
        (false, "Legacy" or "LegacyPoints" or "LegacyPerks" or "LegacyRewards") => "F-Legacy",
        (false, "PvP" or "Honor" or "PvPRanks" or "Battlegrounds") => "F-Combat",
        (false, "Exploration" or "Quests" or "Classes" or "Leveling" or "CharacterDevelopment") => "F-Launch",
        (false, "Dungeons" or "Raids") => "F-Roadmap",
        (true, "Housing" or "Decor" or "Neighborhoods") => "R-Home",
        (true, "Warbands") => "R-Warband",
        (true, "Prey") => "R-Hunt",
        (true, "Delves" or "MythicPlus" or "Labyrinths" or "SeasonalProgress") => "R-Season",
        (true, "Campaigns" or "Lore" or "Holidays" or "Timewalking") => "R-Patch",
        _ => null
    };

    private static string Requirements(GameplayElement element) => element.DomainId switch
    {
        "G01" => "Class, level, training and personal role",
        "G02" => "Zone, unlock evidence, transport access and costs",
        "G03" => "Quest phase, chain, level and personal credit",
        "G04" => "Mode, access, group, lockout and readiness",
        "G05" => "Mode, level, group and reward eligibility",
        "G06" => "Skill line, training, learned recipes and materials",
        "G07" => "Slot, usability, item state, reservations and costs",
        "G08" => "Faction, ruleset, character and account scope",
        "G09" => "Ownership, source, reward conditions and credit scope",
        "G10" => "Carried and reserved amounts, market and trade permissions",
        "G11" => "Player intent, party access and willingness",
        "G12" => "Access, ownership, prerequisites and creative intent",
        "G13" => "Event access, region, phase and active window",
        "G14" => "Ruleset, personal restrictions and actual enrollment",
        _ => throw new InvalidDataException("Missing gameplay eligibility review.")
    };

    private static string Window(GameplayElement element, string availability) => availability switch
    {
        "Unavailable" => "Unsupported implementation for this edition",
        "OnHold" => "Keep intent only until the specific implementation is verified",
        "Planned" => "Recheck the live ruleset after the announced start",
        _ when element.DomainId == "G13" || element.Id is "WorldQuests" or "SeasonalProgress" or "TradingPost" =>
            "Verify actual dates, region, phase, reset and expiry",
        _ => "Verify current phase and applicable resets"
    };
}
