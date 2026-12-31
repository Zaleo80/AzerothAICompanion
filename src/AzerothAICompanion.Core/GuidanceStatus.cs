namespace AzerothAICompanion.Core;

/// <summary>Operational hints only. Reading status never queues work or edits advice.</summary>
public static class GuidanceStatus
{
    public const string AdviceFailed = "Advice update failed.";
    public const string DestinationPending = "No new destination verified.";

    public static string For(CharacterState state,NavigationPresentation navigation,long now,
        AdviceWorkKind activeWork = AdviceWorkKind.None, bool automaticRecovery = false)
    {
        if(activeWork != AdviceWorkKind.None)return AdviceWorkStatus.Text(activeWork);
        if(state.Preferences.NeedsOnboarding)return "Complete Character → Preferences";
        if(PriorityScheduling.ContextPending(state))return PriorityScheduling.PendingContextStatus;
        if(automaticRecovery && PriorityScheduling.DeferredLogout(state))return "Following current steps";
        if(automaticRecovery && state.UncertainBatchId is not null && state.Preferences.LlmRequestsEnabled)
            return state.UncertainWorkKind == AdviceWorkKind.Navigation
                ? "Navigation interrupted · ChatGPT → Research navigation" : "Advice interrupted · ChatGPT → Update advice";
        if(PriorityScheduling.FailedBatchUnchanged(state))
        {
            if(state.AdviceAwaitingDestination && state.UncertainBatchId is null) return DestinationPending;
            return state is { UncertainBatchId: null, UncertainWorkKind: AdviceWorkKind.Advice }
                ? AdviceFailed : PriorityScheduling.FailedBatchMessage(state);
        }
        if(state.AutomaticAttempts.Count(at=>at>now-3600&&at<=now)>=PriorityScheduling.RequestsPerHour)return "Automatic request budget reached · manual actions available";
        if(state.UncertainBatchId is not null)return "Request paused · ChatGPT → Recovery";
        if(!state.NavigationOptions.Enabled)return "Pathfinding disabled · View → Map → Enable pathfinding";
        if(state.Strategy.PendingPresentation is not null)return "Previous guidance · new plan ready";
        if(!ChecklistPlanning.LocalProgress(state) && SessionScheduling.HasWork(state))return automaticRecovery
            ?PriorityScheduling.QueueStatus(state,now):"Advice awaiting assessment · ChatGPT → Update advice";
        if(PlayerObjectives.PlanChanged(state))return automaticRecovery && state.Preferences.LlmRequestsEnabled
            && GoalPreferences.Effective(state).Companion != CompanionMode.OnDemand
            ? "Previous journey · changes apply with the next advice"
            : "Previous journey · ChatGPT → Update advice";
        if(navigation.Retained)return automaticRecovery ? "Previous journey" : "Previous journey · ChatGPT → Update advice";
        if(navigation.WalkingGap||navigation.UnresolvedOriginApproach&&(!navigation.NeedsResearch||navigation.OnlyMissingBind)&&navigation.LocalRouteNotice.Length>0
            ||navigation.UnresolvedApproach&&navigation.Paths.Any(pin=>pin.Geometry=="Path"))return navigation.LocalRouteNotice;
        if(navigation.LocalDirections&&!navigation.Complete&&navigation.Paths.Count==0&&navigation.Route.RequestedStops>0)
            return navigation.LocalRouteNotice.Length>0?navigation.LocalRouteNotice:"Walking route unavailable locally · destination known";
        if(navigation.NeedsResearch&&navigation.OnlyMissingBind&&navigation.Route.CompletedStops>0
            &&navigation.Paths.Any(pin=>pin.Geometry=="Path"))return "Route shown without Hearthstone";
        if(navigation.NeedsResearch)return navigation.Route.CompletedStops>0&&navigation.Paths.Any(pin=>pin.Geometry=="Path")
            ? "Route shown · later destinations unresolved · ChatGPT → Research navigation"
            : "Destination facts incomplete · ChatGPT → Research navigation";
        if(!navigation.Complete&&navigation.Paths.Count==0&&ProgressionItineraries.For(state).Actions.Any(action=>action.RequiresDestination))
            return navigation.LocalDirections?navigation.Route.Status:"No local path · use route refresh";
        return "";
    }
}
