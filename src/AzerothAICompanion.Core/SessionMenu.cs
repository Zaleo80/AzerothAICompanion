namespace AzerothAICompanion.Core;

public static class SessionMenu
{
    public const string Prompt = "What would you like to focus on this session?";

    // The collector identity survives both reloads and logins. Only a login opens a new menu.
    public static GameplayEvent? Login(CharacterState state) => state.History
        .Where(h => h.SessionId == state.SessionId && h.Event.Kind == "session_loaded")
        .MaxBy(h => h.Event.Sequence)?.Event;

    public static bool IsOpening(CharacterState state)
    {
        if (state.Preferences.IsBankAlt || Login(state) is not { } login || PriorityScheduling.IsUnloadedSnapshot(state)
            || SessionActivity.Current(state) is not null || state.NextStepChecks.Any(c => c.CompletedAt > login.ObservedAt))
            return false;
        return !state.History.Any(h => h.SessionId == state.SessionId && h.Event.Sequence > login.Sequence
            && h.Event.Kind is "quest_accepted" or "quest_turned_in" or "quest_objectives_completed" or "level_changed"
                or "dungeon_completed" or "encounter_result" or "match_finished" or "recipe_learned" or "spell_learned"
                or "mount_acquired" or "legacy_challenge_completed" or "hearthstone_used" or "zone_changed");
    }

    // Display labels only. The assessment supplies the domain and its relationship to player goals.
    private static AdventureChoice Topic(string domain)
    {
        var (label, icon) = domain switch
        {
            "Quests" => ("Quests, quest chains and storylines", "Quest"),
            "Dungeons" => ("Dungeons, bosses and preparation", "DungeonEntrance"),
            "Reputation" => ("Reputation and faction progress", "Tower"),
            "Gear" => ("Gear and upgrades", "Objective"),
            "Travel" => ("Travel and transport", "Gryphon"),
            "Talents" => ("Talents and builds", "Book"),
            "Inventory" => ("Inventory and supplies", "Coins"),
            "Professions" => ("Professions and crafting", "Ore"),
            "Raids" => ("Raids and preparation", "Skull"),
            "Outdoor" => ("Outdoor activities", "Herb"),
            "PvP" => ("Player versus player", "Skull"),
            "Mastery" => ("Skills and mastery", "Book"),
            "Social" => ("Social and group activities", "Tower"),
            "Maintenance" => ("Upkeep and restocking", "Hearthstone"),
            "CharacterDevelopment" => ("Character development", "Book"),
            "Exploration" => ("Exploration and discovery", "Boat"),
            "Economy" => ("Gold and trading", "Coins"),
            "Collections" => ("Collections and unlocks", "Objective"),
            _ => (domain, "Portal")
        };
        return new(label, icon) { Domain = domain };
    }

    public static List<AdventureChoice> Options(CharacterState state)
    {
        var profile = GameplayProgression.Planning(state);
        bool Allowed(string domain) => StrategicOpportunities.Domains.Contains(domain) &&
            !profile.HardConstraints.Any(rule => rule.Trim().TrimEnd('.').Equals("Avoid " + domain, StringComparison.OrdinalIgnoreCase));
        if (state.Advice.SessionChoices is { Count: > 0 } saved)
        {
            bool Applicable(AdventureChoice choice) => !choice.Label.Equals("Other", StringComparison.OrdinalIgnoreCase)
                && (choice.Domain is null || Allowed(choice.Domain))
                && (choice.GoalBenefits is not { Count: > 0 } benefits ||
                    benefits.Any(b => profile.Goals.Any(g => g.Id == b.GoalId && g.Weight > 0 && !g.Rejected)));
            if (!Applicable(saved[0])) return [];
            return saved.Where(Applicable).DistinctBy(c => c.Domain ?? c.Label).Take(3).ToList();
        }

        // Older plans have no menu. Reuse their domain links, never old instructions or readiness.
        var main = state.Strategy.Opportunities.Where(o => o.AdviceStep > 0 && Allowed(o.Domain))
            .OrderBy(o => o.AdviceStep).FirstOrDefault();
        if (main is null) return [];
        var result = new List<AdventureChoice> { Topic(main.Domain) };
        var weights = profile.Goals.Where(g => !g.Rejected && g.Weight > 0).ToDictionary(g => "weighted:" + g.Id, g => g.Weight);
        var objectives = state.Objectives.Items.Where(o => weights.ContainsKey(PlayerObjectives.SourceReference(o))
            && o.Status is ObjectiveStatus.Active or ObjectiveStatus.Accepted)
            .ToDictionary(o => o.Id, o => weights[PlayerObjectives.SourceReference(o)]);
        var alternatives = state.Strategy.Recommendations.Where(r => r.Category != main.Domain && Allowed(r.Category)
                && r.Status is not (RecommendationStatus.Dismissed or RecommendationStatus.Invalidated))
            .GroupBy(r => r.Category)
            .Select(group => (Domain: group.Key, Weight: group.SelectMany(r => r.ObjectiveIds).Distinct().Sum(id => objectives.GetValueOrDefault(id))))
            .Where(item => item.Weight > 0).OrderByDescending(item => item.Weight).Take(2);
        result.AddRange(alternatives.Select(item => Topic(item.Domain)));
        return result;
    }
}
