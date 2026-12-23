using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Projects saved advice against its assessed baseline without editing historical replies.</summary>
public sealed record BriefingPresentation(AdviceSections Advice, string Update, bool AwaitingAssessment)
{
    public static BriefingPresentation From(AdviceSections? advice, CharacterState? state)
    {
        var shown = advice ?? new();
        if (state is null) return new(shown, "", false);
        if (state.Preferences.IsBankAlt)
            return new(ItemRetention.Current(new(Inventory:shown.Inventory),state), "", false);
        shown = ItemRetention.Current(ClassTraining.Present(shown, state), state);
        if (state.Strategy.PendingPresentation is not null)
            return new(shown, "Following your previous journey until the new plan can be shown.", true);
        if (PlayerObjectives.PlanChanged(state))
            return new(shown, "Following the previous journey. Your changes will be included in the next advice.", true);
        if (PriorityScheduling.ContextPending(state))
            return new(shown,
                "Showing the previous advice while waiting for complete context for a major game change.", true);
        bool Changed(string name)
        {
            if (state.AssessedSections.Count == 0) return false;
            var assessed = state.AssessedSections.GetValueOrDefault(name);
            var current = state.Sections.GetValueOrDefault(name);
            return name=="quests" ? !ObservationComparison.AdviceQuestsEquivalent(assessed,current)
                : !ObservationComparison.Equivalent(name, assessed, current);
        }
        var questsChanged = Changed("quests") || Changed("completedQuests");
        var equipmentChanged = Changed("equipment");
        var travelChanged = TravelNavigation.NeedsReassessment(state);
        if (!travelChanged && (!equipmentChanged || !questsChanged) && ChecklistPlanning.LocalProgress(state)) return new(shown, "", false);
        if (PriorityScheduling.DeferredLogout(state)) return new(shown, "Following current steps.", false);
        var navigationRecovery = state.UncertainWorkKind == AdviceWorkKind.Navigation;
        var recovery = navigationRecovery
            ? "Navigation research needs recovery review because its earlier request did not finish reliably. Current advice and pending changes are retained; review Recovery before requesting more research."
            : "Advice refresh is paused because an earlier AI request did not finish reliably. Choose ChatGPT → Update advice to review recovery and retry. Pending changes are retained.";
        if (questsChanged || equipmentChanged || travelChanged)
        {
            return new(shown, state.UncertainBatchId is not null ? recovery
                : "Showing the previous advice until an updated assessment is complete. Quest, equipment or travel observations changed. Automatic advice refreshes this when enabled and ready; ChatGPT → Update advice is also available.", true);
        }
        if (state.UncertainBatchId is not null) return new(shown, recovery,
            !navigationRecovery || SessionScheduling.HasWork(state));
        if (SessionScheduling.HasWork(state))
            return new(shown, "Showing the previous advice; major game context is ready and advice is queued or updating.", true);
        // Unrelated chat must not replace the latest gameplay acknowledgement.
        var turn = state.Conversation.Where(t => t.Purpose is null).Concat(ConversationHistory.Background(state)).LastOrDefault(t => t.Advice is { } a
            && new[] { a.NextSteps, a.Quests, a.Professions, a.Gear, a.Inventory, a.Navigation }.Any(s => !string.IsNullOrWhiteSpace(s)));
        var acknowledgement = AdviceFormat.DisplayText(turn?.Answer);
        return new(shown, acknowledgement.Contains('?') ? "" : acknowledgement, false);
    }
}
