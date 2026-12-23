using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record MilestoneReadiness(string State, List<string> Evidence, List<string> Unknowns);
public static class StrategicDevelopment
{
    public static void Validate(IReadOnlyList<DevelopmentMilestone> milestones)
    {
        foreach (var milestone in milestones)
        {
            if (milestone.RequirementCriteria is null || milestone.RequirementCriteria.Count > 32 || milestone.RequirementCriteria.Any(value => value is null
                || string.IsNullOrWhiteSpace(value.Id) || value.Id.Length > 100 || value.Kind is not ("Level" or "Quest" or "Equipment" or "Item" or "Gold" or "Talent" or "Recipe" or "Flight" or "Profession" or "Spell")
                || value.Target is null || value.Target.Length > 100 || value.Minimum is < 1 or > 1_000_000_000_000 || string.IsNullOrWhiteSpace(value.Description) || value.Description.Length > 2000))
                throw new ProtocolException("Invalid development requirement.");
            StrategicValidation.Unique(milestone.RequirementCriteria.Select(value => value.Id));
        }
        var index = milestones.ToDictionary(value => value.Id, StringComparer.Ordinal); var visited = new HashSet<string>(); var path = new HashSet<string>();
        void Visit(DevelopmentMilestone value)
        {
            if (visited.Contains(value.Id)) return;
            if (!path.Add(value.Id)) throw new ProtocolException("Development milestones contain a prerequisite cycle.");
            foreach (var dependency in value.Dependencies)
                if (!index.TryGetValue(dependency, out var parent)) throw new ProtocolException("A development milestone has an unknown prerequisite.");
                else Visit(parent);
            path.Remove(value.Id); visited.Add(value.Id);
        }
        foreach (var value in milestones) Visit(value);
    }

    public static MilestoneReadiness Assess(CharacterState state, DevelopmentMilestone milestone, long now)
    {
        var proof = new List<string>(); var unknown = new List<string>(); var blocked = false;
        if (milestone.Status == "Completed") return new("Completed", ["Objective completion; inspect its original Manual or Observed attribution."], []);
        if (!StrategicSources.Current(milestone.Source, state, now) || milestone.Source.Origin == "Model")
            return new("Unknown", [], ["Requirements need current applicable sourced evidence; model reasoning is a forecast."]);
        foreach (var dependency in milestone.Dependencies)
            if (!state.Strategy.Milestones.Any(value => value.Id == dependency && value.Status == "Completed")) { blocked = true; unknown.Add("Waiting for milestone " + dependency); }
        var facts = OutcomeFacts.Capture(state); var items = StrategicResources.CarriedItems(state);
        foreach (var requirement in milestone.RequirementCriteria)
        {
            long? value = null;
            if (requirement.Kind == "Level" && state.Sections.GetValueOrDefault("character") is { Status: "available" or "partial" } character
                && long.TryParse(character.Data?["level"]?.ToString(), out var level)) value = level;
            else if (requirement.Kind == "Gold") value = StrategicResources.CarriedMoney(state);
            else if (requirement.Kind == "Item" && int.TryParse(requirement.Target, out var item))
                value = items.TryGetValue(item, out var count) ? count : state.Sections.GetValueOrDefault("inventory")?.Status == "available" ? 0 : null;
            else if (requirement.Kind == "Profession" && state.Sections.GetValueOrDefault("professions") is { Status: "available" or "partial" } professions
                && (professions.Data?["observedSkillLines"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(row => row["skillId"]?.ToString() == requirement.Target) is { } skill
                && long.TryParse(skill["rank"]?.ToString(), out var rank)) value = rank;
            else if (requirement.Kind == "Spell" && state.Sections.GetValueOrDefault("spells") is { Status: "available" or "partial" } spells
                && (spells.Data?["known"] as JsonArray ?? []).OfType<JsonObject>().Any(row => row["spellId"]?.ToString() == requirement.Target)) value = 1;
            else if (requirement.Kind == "Quest" && state.Sections.GetValueOrDefault("completedQuests") is { Status: "available" or "partial" } completed
                && (completed.Data?["historicalCompletedIds"] as JsonArray ?? []).Any(id => id?.ToString() == requirement.Target)) value = 1;
            else if (facts.TryGetValue(requirement.Kind + ":" + requirement.Target, out var fact)) value = fact;
            if (value is null) unknown.Add(requirement.Description + " — unknown");
            else if (value < requirement.Minimum) { blocked = true; unknown.Add(requirement.Description + " — prerequisite not yet observed at the required amount"); }
            else proof.Add(requirement.Description + " — supported by retained character observations");
        }
        if (milestone.RequirementCriteria.Count == 0) unknown.Add("No independently measurable requirements were supplied.");
        return new(blocked ? "Blocked" : unknown.Count > 0 ? "Unknown" : "Ready", proof, unknown);
    }
}
