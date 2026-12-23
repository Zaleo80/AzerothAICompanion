namespace AzerothAICompanion.Core;

/// <summary>The selected checklist entry, separate from the player's question and game observations.</summary>
public sealed record ChatObjectiveContext(string CharacterId, int Number, string Text, string AdviceFingerprint,
    long AssessedAt, List<StepQuestRequirement> QuestRequirements)
{
    public string Label => $"About step {Number}: " + AdviceFormat.DisplayText(Text)
        .Replace("**", "").Replace("__", "").Replace("`", "");

    public static ChatObjectiveContext? Capture(ChatObjectiveContext? objective, string characterId, bool chat)
    {
        if (objective is null) return null;
        if (!chat || objective.CharacterId != characterId || objective.Number is < 1 or > RequestedSteps.CombinedMaximum
            || string.IsNullOrWhiteSpace(objective.Text) || objective.Text.Length > 4000
            || string.IsNullOrWhiteSpace(objective.AdviceFingerprint) || objective.AdviceFingerprint.Length > 128
            || objective.AssessedAt < 0 || objective.QuestRequirements is null || objective.QuestRequirements.Count > 32
            || objective.QuestRequirements.Any(requirement => requirement is null || requirement.QuestId <= 0
                || string.IsNullOrWhiteSpace(requirement.Phase) || requirement.Phase.Length > 40))
            throw new ProtocolException("Select an objective for this character before asking about it in Chat.");
        return objective with { QuestRequirements = [.. objective.QuestRequirements] };
    }
}
