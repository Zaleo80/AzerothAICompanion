namespace AzerothAICompanion.Core;

public enum AdviceWorkKind { None, Advice, Navigation }

public static class AdviceWorkStatus
{
    public static string Reason(CharacterState state, AdviceWorkKind kind, bool automatic)
    {
        if (!automatic) return "Requested update";
        if (state.UncertainBatchId is not null) return "Resuming interrupted work";
        if (kind == AdviceWorkKind.Navigation) return "Missing travel facts";
        var changes = SessionScheduling.Events(state).Select(e=>e.Event.Kind).ToArray();
        if (changes.Any(PriorityScheduling.IsQuestChange)) return "Quest changes";
        if (changes.Any(k=>!PriorityScheduling.IsCharacterLifecycle(k))) return "Character changes";
        return changes.Length > 0 ? "Changes after reload" : "Planning next steps";
    }
    public static string Text(AdviceWorkKind kind) => kind == AdviceWorkKind.Navigation ? "Updating navigation" : "Updating advice";
}
