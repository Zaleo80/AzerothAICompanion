using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Identity of the original stop, independent of symbol offsets and map projections.</summary>
internal sealed record MapStopHelp(string Owner, string Client, long AssessedAt, int Step, string Id, string Name,
    int MapId, double X, double Y, int? QuestId, string Phase, AdviceLocationAvailability Availability, bool Approximate)
{
    internal static MapStopHelp? Capture(CharacterState state, int step, MapPoi pin,
        AdviceLocationAvailability availability, bool approximate)
    {
        if (!state.Preferences.LlmRequestsEnabled || state.Preferences.IsBankAlt || state.CharacterId == ObservationEngine.GeneralChat
            || !pin.Valid || pin.CharacterId is {} owner && owner != state.CharacterId
            || SqliteKnowledgeStore.ClientKey(state) is not {} client) return null;
        return new(state.CharacterId, client, state.AssessedAt, step, pin.Id, pin.Name, pin.MapId,
            pin.X, pin.Y, pin.QuestId, pin.QuestPhase, availability, approximate);
    }

    internal ChatObjectiveContext? Resolve(CharacterState state, long now)
    {
        if (state.CharacterId != Owner || state.AssessedAt != AssessedAt || state.ChatUncertainBatchId != null
            || SqliteKnowledgeStore.ClientKey(state) != Client
            || !MainAdvice.StepLocations(state, now).TryGetValue(Step, out var visits)
            || !visits.Any(v => Capture(state, Step, v.Point, v.Availability, v.Approximate) == this)) return null;
        var check = NextStepChecklist.Current(state, now).FirstOrDefault(c => c.Number == Step && c.CompletedAt == null);
        if (check == null) return null;
        return new(Owner, Step, check.Text, NavigationNetworks.Fingerprint(RequestedSteps.Text(state)), AssessedAt,
            [.. check.Requirements.Where(r => r.QuestId > 0)]);
    }

    internal string Question(CharacterState state)
    {
        var map = MapCatalog.For(state).FirstOrDefault(m => m.Id == MapId)?.Name;
        var place = string.IsNullOrWhiteSpace(map) ? Name : $"{Name} in {map}";
        var condition = Availability == AdviceLocationAvailability.Current && !Approximate
            ? "" : $" ({MainAdvice.LocationLabel(Availability, Approximate)})";
        return $"How do I find {place}{condition}? Please check my game version and quest phase. " +
            "Give short directions from my position, focusing on nearby landmarks, the entrance and any verified " +
            "stairs, floor or access requirements. Flag uncertain details.";
    }
}
