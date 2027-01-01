namespace AzerothAICompanion.Core;

public sealed record GameplayDomain(string Id, string Name);
public sealed record GameplayElement(string Id, string Name, string DomainId, string ReviewKey,
    string? ParentId, IReadOnlyList<string> RelatedDomains);
public sealed record GameplayActivityType(string Id, string Name, string ElementId, string ContentType);

/// <summary>Versioned vocabulary only. A definition cannot establish availability, access or completion.</summary>
public static class GameplayCatalog
{
    public const int Version = 1;

    // Keep the original order for saved assessments, model comparisons and history readers.
    public static IReadOnlyList<string> LegacyKeys { get; } = Array.AsReadOnly<string>(
        ["Quests", "Gear", "Dungeons", "Travel", "Talents", "Inventory", "Professions", "Raids", "Outdoor",
         "PvP", "Mastery", "Social", "Maintenance", "CharacterDevelopment", "Exploration", "Economy",
         "Reputation", "Legacy", "Collections"]);
    public static IReadOnlyList<string> ReviewKeys { get; } =
        Array.AsReadOnly<string>([.. LegacyKeys, "Lifestyle", "Events", "Challenges", "PvE"]);

    public static IReadOnlyList<GameplayDomain> Domains { get; } = Array.AsReadOnly<GameplayDomain>(
    [
        new("G01", "Character Development"), new("G02", "World Exploration"),
        new("G03", "Questing & Storytelling"), new("G04", "PvE"), new("G05", "PvP"),
        new("G06", "Professions & Tradeskills"), new("G07", "Equipment & Optimization"),
        new("G08", "Reputation & Progression"), new("G09", "Collecting & Completionism"),
        new("G10", "Economy & Trading"), new("G11", "Social & Community"),
        new("G12", "Lifestyle & Creativity"), new("G13", "Events & Special Activities"),
        new("G14", "Challenges & Alternative Playstyles")
    ]);
    public static IReadOnlyList<GameplayElement> Elements { get; }
    public static IReadOnlyList<GameplayActivityType> Activities { get; }

    private static readonly Dictionary<string, GameplayElement> Index;
    private static readonly Dictionary<string, string> ReviewDomains;

    static GameplayCatalog()
    {
        var elements = new List<GameplayElement>();
        var activities = new List<GameplayActivityType>();

        void Element(string domain, string id, string name, string review, string action, string label,
            string target, string? parent = null, params string[] related)
        {
            elements.Add(new(id, name, domain, review, parent, Array.AsReadOnly(related)));
            activities.Add(new(action, label, id, target));
        }

        Element("G01", "CharacterDevelopment", "Character development", "CharacterDevelopment", "DevelopCharacter", "Develop character", "Character");
        Element("G01", "Identity", "Character identity", "CharacterDevelopment", "PersonalizeCharacter", "Customize character", "Character");
        Element("G01", "Leveling", "Leveling", "CharacterDevelopment", "GainLevel", "Gain a level", "Level");
        Element("G01", "Classes", "Class development", "CharacterDevelopment", "LearnAbility", "Learn an ability", "Spell");
        Element("G01", "Specializations", "Specializations", "CharacterDevelopment", "DevelopSpecialization", "Develop a specialization", "Specialization", "Classes");
        Element("G01", "Talents", "Talents and builds", "Talents", "ChooseTalent", "Choose a talent", "Talent");
        Element("G01", "Mastery", "Player mastery", "Mastery", "PracticeRole", "Practice a role", "Role");
        Element("G01", "Skills", "Character skills", "CharacterDevelopment", "TrainSkill", "Train a skill", "Skill");
        Element("G01", "WeaponSkills", "Weapon skills", "CharacterDevelopment", "TrainWeapon", "Train a weapon skill", "Skill", "Skills");
        Element("G01", "Alts", "Alternate characters", "CharacterDevelopment", "DevelopAlt", "Develop an alternate character", "Character");

        Element("G02", "Exploration", "World discovery", "Exploration", "ExploreZone", "Explore a zone", "Zone");
        Element("G02", "Travel", "Transportation", "Travel", "TravelTo", "Travel to a destination", "Destination");
        Element("G02", "FlightPaths", "Flight paths", "Travel", "UnlockFlightPath", "Unlock a flight path", "FlightPoint", "Travel");
        Element("G02", "Riding", "Ground travel", "Travel", "RideMount", "Ride a mount", "Mount", "Travel");
        Element("G02", "Flying", "Flying", "Travel", "FlyTo", "Fly to a destination", "Destination", "Travel");
        Element("G02", "Secrets", "Secrets", "Exploration", "FindSecret", "Find a secret", "Point");
        Element("G02", "RareCreatures", "Rare creatures", "Exploration", "FindRare", "Find a rare creature", "Creature", null, "G04");
        Element("G02", "Treasures", "Treasures", "Exploration", "FindTreasure", "Find treasure", "Object", null, "G09");

        Element("G03", "Quests", "Quests", "Quests", "CompleteQuest", "Complete a quest", "Quest");
        activities.Add(new("AcceptQuest", "Accept a quest", "Quests", "Quest"));
        activities.Add(new("TurnInQuest", "Turn in a quest", "Quests", "Quest"));
        Element("G03", "QuestChains", "Quest chains", "Quests", "CompleteChain", "Complete a quest chain", "Chain", "Quests");
        Element("G03", "RegionalStories", "Regional stories", "Quests", "FollowStory", "Follow a regional story", "Zone");
        Element("G03", "Campaigns", "Campaigns", "Quests", "AdvanceCampaign", "Advance a campaign", "Campaign");
        Element("G03", "RepeatableQuests", "Repeatable quests", "Quests", "RepeatQuest", "Repeat a quest", "Quest", "Quests");
        Element("G03", "WorldQuests", "World quests", "Quests", "CompleteWorldQuest", "Complete a world quest", "Quest", "Quests");
        Element("G03", "Lore", "Lore", "Quests", "ExploreLore", "Explore a story", "Story");

        Element("G04", "Outdoor", "Open-world combat", "Outdoor", "DefeatCreature", "Defeat a creature", "Creature");
        Element("G04", "Elites", "Elite encounters", "Outdoor", "DefeatElite", "Defeat an elite", "Creature", "Outdoor");
        Element("G04", "Dungeons", "Dungeons", "Dungeons", "CompleteDungeon", "Complete a dungeon", "Dungeon");
        Element("G04", "Raids", "Raids", "Raids", "CompleteRaid", "Complete a raid", "Raid");
        activities.Add(new("DefeatBoss", "Defeat a raid boss", "Raids", "Boss"));
        activities.Add(new("DefeatDungeonBoss", "Defeat a dungeon boss", "Dungeons", "Boss"));
        Element("G04", "Attunements", "Attunements", "PvE", "UnlockInstance", "Unlock instance access", "Instance");
        Element("G04", "MythicPlus", "Mythic+", "Dungeons", "CompleteKeystone", "Complete a keystone dungeon", "Dungeon", "Dungeons");
        Element("G04", "Delves", "Delves", "PvE", "CompleteDelve", "Complete a delve", "Delve");
        Element("G04", "Labyrinths", "Labyrinths", "PvE", "CompleteLabyrinth", "Complete a labyrinth", "Labyrinth");
        Element("G04", "Prey", "Prey", "PvE", "CompleteHunt", "Complete a hunt", "Hunt");

        Element("G05", "PvP", "Player versus player", "PvP", "CompleteMatch", "Complete a match", "Match");
        Element("G05", "WorldPvP", "World PvP", "PvP", "JoinWorldPvP", "Participate in world PvP", "Zone");
        Element("G05", "Duels", "Duels", "PvP", "Duel", "Play a duel", "Duel");
        Element("G05", "Battlegrounds", "Battlegrounds", "PvP", "PlayBattleground", "Play a battleground", "Battleground");
        Element("G05", "Honor", "Honor", "PvP", "EarnHonor", "Earn honor", "Currency");
        Element("G05", "PvPRanks", "PvP ranks", "PvP", "EarnRank", "Earn a rank", "Rank");
        Element("G05", "RatedArenas", "Rated arenas", "PvP", "PlayArena", "Play a rated arena", "Arena");
        Element("G05", "RatedBattlegrounds", "Rated battlegrounds", "PvP", "PlayRatedBattleground", "Play a rated battleground", "Battleground", "Battlegrounds");

        Element("G06", "Professions", "Profession progression", "Professions", "IncreaseSkill", "Increase profession skill", "Skill");
        Element("G06", "Gathering", "Gathering", "Professions", "GatherResource", "Gather a resource", "Material", null, "G10");
        Element("G06", "Crafting", "Crafting", "Professions", "CraftItem", "Craft an item", "Recipe", null, "G07", "G10");
        Element("G06", "Recipes", "Recipes", "Professions", "LearnRecipe", "Learn a recipe", "Recipe", null, "G09");
        Element("G06", "Cooking", "Cooking", "Professions", "CookMeal", "Cook a meal", "Recipe");
        Element("G06", "Fishing", "Fishing", "Professions", "GoFishing", "Go fishing", "Fish", null, "G10", "G12", "G13");
        Element("G06", "FirstAid", "First aid", "Professions", "PracticeFirstAid", "Practice first aid", "Skill");
        Element("G06", "Archaeology", "Archaeology", "Professions", "SurveySite", "Survey a site", "Site");
        Element("G06", "Inscription", "Inscription", "Professions", "PracticeInscription", "Practice inscription", "Skill");
        Element("G06", "Jewelcrafting", "Jewelcrafting", "Professions", "CutGem", "Cut a gem", "Recipe");
        Element("G06", "Blacksmithing", "Blacksmithing", "Professions", "ForgeItem", "Forge an item", "Recipe");
        Element("G06", "ProfessionSpecializations", "Profession specializations", "Professions", "DevelopTrade", "Develop a profession specialization", "Specialization");
        Element("G06", "SupplyCrates", "Trading supply crates", "Professions", "SupplyCrate", "Supply a crate", "Crate", null, "G10");

        Element("G07", "Gear", "Equipment", "Gear", "AcquireGear", "Acquire equipment", "Item");
        Element("G07", "EquipmentSets", "Equipment sets", "Gear", "AssembleSet", "Assemble a set", "Set");
        Element("G07", "Enchants", "Enchantments", "Gear", "EnchantItem", "Enchant an item", "Item");
        Element("G07", "Upgrades", "Equipment upgrades", "Gear", "UpgradeItem", "Upgrade an item", "Item");
        Element("G07", "Gems", "Gems", "Gear", "SocketGem", "Socket a gem", "Item");
        Element("G07", "Stats", "Statistics", "Gear", "CompareStats", "Compare equipment stats", "Item");
        Element("G07", "Consumables", "Consumables", "Maintenance", "Restock", "Restock consumables", "Item");
        Element("G07", "Maintenance", "Upkeep and preparation", "Maintenance", "PrepareEquipment", "Prepare equipment", "Equipment");
        Element("G07", "Repairs", "Repairs", "Maintenance", "RepairEquipment", "Repair equipment", "Equipment", "Maintenance");

        Element("G08", "Reputation", "Faction reputation", "Reputation", "EarnReputation", "Earn reputation", "Faction");
        Element("G08", "Renown", "Renown", "Reputation", "EarnRenown", "Earn renown", "Faction");
        Element("G08", "Warbands", "Warbands", "Reputation", "AdvanceWarband", "Advance a Warband objective", "Objective");
        Element("G08", "Legacy", "Legacy challenges", "Legacy", "CompleteLegacyChallenge", "Complete a Legacy challenge", "Challenge");
        Element("G08", "LegacyPoints", "Legacy points", "Legacy", "EarnLegacyPoints", "Earn Legacy points", "Currency", "Legacy");
        Element("G08", "LegacyPerks", "Legacy perks", "Legacy", "UnlockLegacyPerk", "Unlock a Legacy perk", "Perk", "Legacy");
        Element("G08", "LegacyRewards", "Legacy rewards", "Legacy", "AcquireLegacyReward", "Acquire a Legacy reward", "Reward", "Legacy", "G09");
        Element("G08", "SeasonalProgress", "Seasonal progression", "Reputation", "ProgressSeason", "Advance seasonal progress", "Season");

        Element("G09", "Collections", "Collections", "Collections", "CollectItem", "Collect an item", "Item");
        Element("G09", "Mounts", "Mounts", "Collections", "AcquireMount", "Acquire a mount", "Mount", null, "G02");
        Element("G09", "Companions", "Companions", "Collections", "AcquireCompanion", "Acquire a companion", "Pet");
        Element("G09", "PetBattles", "Pet battles", "Collections", "BattlePets", "Play a pet battle", "Pet");
        Element("G09", "Transmog", "Transmogrification", "Collections", "DesignOutfit", "Design an outfit", "Outfit", null, "G12");
        Element("G09", "Appearances", "Appearances", "Collections", "UnlockAppearance", "Unlock an appearance", "Appearance", null, "G12");
        Element("G09", "Toys", "Toys", "Collections", "CollectToy", "Collect a toy", "Item");
        Element("G09", "Titles", "Titles", "Collections", "EarnTitle", "Earn a title", "Title");
        Element("G09", "Achievements", "Achievements", "Collections", "EarnAchievement", "Earn an achievement", "Achievement", null, "G14");
        Element("G09", "TradingPost", "Trading Post", "Collections", "CompleteTradingPostActivity", "Complete a Trading Post activity", "Objective");

        Element("G10", "Economy", "Gold", "Economy", "EarnGold", "Earn gold", "Currency");
        Element("G10", "Currencies", "Currencies", "Economy", "EarnCurrency", "Earn currency", "Currency");
        Element("G10", "AuctionHouse", "Auction House", "Economy", "AuctionItem", "Auction an item", "Item");
        Element("G10", "Trading", "Player trades", "Economy", "TradeItem", "Trade an item", "Item");
        Element("G10", "CraftingServices", "Crafting services", "Economy", "OfferCraft", "Offer a crafting service", "Recipe", null, "G06");
        Element("G10", "Inventory", "Inventory and storage", "Inventory", "ManageInventory", "Manage inventory", "Item");
        Element("G10", "Bank", "Bank", "Inventory", "StoreItem", "Store an item", "Item", "Inventory");
        Element("G10", "Mail", "Mail", "Inventory", "MailItem", "Mail an item", "Item");
        Element("G10", "ResourceFarming", "Resource farming", "Economy", "FarmMaterial", "Farm a material", "Material", null, "G06");

        Element("G11", "Social", "Social activities", "Social", "MeetPlayers", "Meet other players", "Community");
        Element("G11", "Guilds", "Guilds", "Social", "JoinGuild", "Join a guild", "Guild");
        Element("G11", "Parties", "Parties", "Social", "FormGroup", "Form a group", "Group");
        Element("G11", "Cooperation", "Cooperation", "Social", "HelpGroup", "Help a group", "Group");
        Element("G11", "Friendship", "Friendship", "Social", "PlayTogether", "Play with friends", "Group");
        Element("G11", "Mentoring", "Mentoring", "Social", "Mentor", "Mentor a player", "Role");

        Element("G12", "Housing", "Housing", "Lifestyle", "DecorateHouse", "Decorate a house", "Decor");
        Element("G12", "Decor", "Decor", "Lifestyle", "CollectDecor", "Collect decor", "Decor", "Housing", "G09");
        Element("G12", "Neighborhoods", "Neighborhoods", "Lifestyle", "JoinNeighborhood", "Join a neighborhood", "Neighborhood", "Housing", "G11");
        Element("G12", "Camping", "Camping", "Lifestyle", "ContributeCampFeature", "Contribute a camp feature", "CampFeature", null, "G06", "G11");
        Element("G12", "Creativity", "Creative expression", "Lifestyle", "CreateTheme", "Create a theme", "Theme");
        Element("G12", "Roleplay", "Roleplaying", "Lifestyle", "RoleplayScene", "Play a scene", "Scene", null, "G11");

        Element("G13", "Holidays", "Holidays", "Events", "JoinHoliday", "Join a holiday activity", "Event");
        Element("G13", "DarkmoonFaire", "Darkmoon Faire", "Events", "VisitFaire", "Visit the faire", "Event");
        Element("G13", "WorldEvents", "World events", "Events", "JoinWorldEvent", "Join a world event", "Event");
        Element("G13", "Competitions", "Competitions", "Events", "EnterCompetition", "Enter a competition", "Event");
        Element("G13", "CommunityEvents", "Community events", "Events", "JoinCommunityEvent", "Join a community event", "Event", null, "G11");
        Element("G13", "Timewalking", "Timewalking", "Events", "JoinTimewalking", "Join a Timewalking event", "Event", null, "G04");

        Element("G14", "Hardcore", "Hardcore", "Challenges", "PlayHardcore", "Play under Hardcore rules", "Ruleset");
        Element("G14", "SelfFound", "Self-Found", "Challenges", "PlaySelfFound", "Play under Self-Found rules", "Ruleset", "Hardcore");
        Element("G14", "Speedruns", "Speedruns", "Challenges", "CompleteSpeedrun", "Complete a timed run", "Challenge");
        Element("G14", "ChallengeRuns", "Challenge runs", "Challenges", "FinishChallenge", "Complete a challenge run", "Challenge");
        Element("G14", "VoluntaryRules", "Self-imposed restrictions", "Challenges", "FollowPersonalRule", "Follow a voluntary rule", "Rule");

        Elements = elements.AsReadOnly();
        Activities = activities.AsReadOnly();
        Index = Elements.ToDictionary(element => element.Id, StringComparer.Ordinal);
        ReviewDomains = Elements.GroupBy(element => element.ReviewKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(element => element.DomainId).Distinct().Single(),
                StringComparer.Ordinal);
        Validate(Domains, Elements, Activities);
    }

    // Only the original keys with an exact element identity are aliases. Preserve the raw key in storage.
    public static string? DomainFor(string legacyKey) => ReviewDomains.GetValueOrDefault(legacyKey);
    public static string? ElementFor(string legacyKey) => LegacyKeys.Contains(legacyKey) ? legacyKey : null;

    public static string? LegacyKey(string domainId, string? elementId)
    {
        if (!string.IsNullOrEmpty(elementId))
            return Index.TryGetValue(elementId, out var item) && item.DomainId == domainId ? item.ReviewKey : null;

        // A broad category has no implicit narrow preference for one of its children.
        return domainId switch
        {
            "G03" => "Quests", "G04" => "PvE", "G05" => "PvP", "G06" => "Professions",
            "G09" => "Collections", "G11" => "Social",
            "G12" => "Lifestyle", "G13" => "Events", "G14" => "Challenges", _ => null
        };
    }

    public static string Availability(string? clientKey, string elementId, long now) =>
        GameplayCoverage.Availability(clientKey, elementId, now);

    internal static void Validate(IReadOnlyList<GameplayDomain> domains, IReadOnlyList<GameplayElement> elements,
        IReadOnlyList<GameplayActivityType> activities)
    {
        var ids = domains.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        var index = elements.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var activityElements = activities.Select(a => a.ElementId).ToHashSet(StringComparer.Ordinal);
        if (domains.Count != ids.Count || !ids.SetEquals(elements.Select(e => e.DomainId))
            || !activityElements.SetEquals(index.Keys)
            || !ReviewKeys.ToHashSet(StringComparer.Ordinal).SetEquals(elements.Select(e => e.ReviewKey))
            || domains.Any(d => string.IsNullOrWhiteSpace(d.Id) || string.IsNullOrWhiteSpace(d.Name))
            || activities.Select(a => a.Id).Distinct().Count() != activities.Count
            || activities.Any(a => string.IsNullOrWhiteSpace(a.Id) || string.IsNullOrWhiteSpace(a.Name)
                || string.IsNullOrWhiteSpace(a.ContentType)))
            throw new InvalidDataException("Incomplete or duplicate gameplay definitions.");
        foreach (var element in elements)
        {
            if (string.IsNullOrWhiteSpace(element.Id) || string.IsNullOrWhiteSpace(element.Name)
                || element.RelatedDomains.Any(d => d == element.DomainId || !ids.Contains(d))
                || element.RelatedDomains.Distinct().Count() != element.RelatedDomains.Count
                || DomainFor(element.ReviewKey) != element.DomainId)
                throw new InvalidDataException("Invalid gameplay identity or domain relationship.");
            var seen = new HashSet<string>(StringComparer.Ordinal) { element.Id };
            for (var parent = element.ParentId; parent is not null; parent = index[parent].ParentId)
                if (!seen.Add(parent) || !index.TryGetValue(parent, out var row) || row.DomainId != element.DomainId)
                    throw new InvalidDataException("Invalid gameplay element ancestry.");
        }
        foreach (var key in LegacyKeys)
            if (!index.TryGetValue(key, out var item) || item.ReviewKey != key)
                throw new InvalidDataException("Missing legacy review alias.");
    }
}
