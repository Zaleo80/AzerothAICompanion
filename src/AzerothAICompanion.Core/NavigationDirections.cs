namespace AzerothAICompanion.Core;

public sealed record NavigationAdviceContext(string DestinationKey, string GoalKey, string ClientKey, string TextFingerprint,
    long UpdatedAt, long ExpiresAt, List<Citation> Sources, string RequestId);

/// <summary>Publishes completed directions independently of sourced map-geometry completeness.</summary>
public static class NavigationDirections
{
    public static NavigationAdviceContext? Capture(CharacterState state, Recommendation answer, string requestId, long now)
    {
        if (string.IsNullOrWhiteSpace(answer.Advice?.Navigation) || answer.Advice.Navigation.Trim() == "[clear]"
            || string.IsNullOrWhiteSpace(state.Advice.Navigation) || answer.Advice.Navigation.Trim() != state.Advice.Navigation.Trim()
            || SqliteKnowledgeStore.ClientKey(state) is not { } client) return null;
        var expires = now + 7 * 86400;
        var sources = answer.WebResearchPerformed ? Sources(answer.Sources) : [];
        if (sources.Count == 0)
        {
            var route = NavigationPlanner.Build(state, null, null, now);
            if (!route.Complete) return null;
            sources = Sources(route.Sources);
            if (NavigationReferences.PlanningContext(state, now) is { } reference) expires = Math.Min(expires, reference.ExpiresAt);
        }
        if (sources.Count == 0) return null;
        return new(MainAdvice.DestinationKey(state), NavigationNetworks.Goals(state), client,
            NavigationNetworks.Fingerprint(state.Advice.Navigation), now, expires, sources, requestId);
    }

    private static List<Citation> Sources(IEnumerable<Citation> sources) => sources.Where(source =>
        Uri.TryCreate(source.Url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http").DistinctBy(source => source.Url).ToList();

    public static NavigationAdviceContext? Current(CharacterState state, long now) => state.NavigationAdviceContext is { } context
        && !string.IsNullOrWhiteSpace(state.Advice.Navigation) && context.Sources is { Count: > 0 }
        && context.UpdatedAt <= now + 300 && context.ExpiresAt > now
        && context.ClientKey == SqliteKnowledgeStore.ClientKey(state) && context.GoalKey == NavigationNetworks.Goals(state)
        && context.DestinationKey == MainAdvice.DestinationKey(state)
        && context.TextFingerprint == NavigationNetworks.Fingerprint(state.Advice.Navigation) ? context : null;

    public static NavigationPresentation Present(CharacterState state, NavigationPresentation plan, long now)
    {
        if (plan.LocalOnly || plan.Complete && plan.NextStop is null && plan.Paths.Count == 0
            || NavigationReferences.PlanningContext(state, now) is { Stops.Count: > 0 } network
                && network.AdviceFingerprint == NavigationNetworks.Fingerprint(RequestedSteps.Text(state))
                && network.Stops.All(stop => state.NavigationOptions.CompletedStops?.Contains(NavigationPlanner.CompletionKey(network, stop)) == true)
            || Current(state, now) is not { } context) return plan;
        // Once the local route exists, its prose and plotted legs share the same decisions,
        // including actual fares, retained cooldowns and available transport. Keep a retained
        // local route's prose stable until a replacement is ready for these destinations.
        if (plan.LocalDirections && plan.RouteDestinationKey == context.DestinationKey && !string.IsNullOrWhiteSpace(plan.Text))
            return plan.Retained ? plan with { DirectionsCurrent = false } : plan with { DirectionsCurrent = true, UpdatedAt = Math.Max(plan.UpdatedAt, context.UpdatedAt),
                Sources = context.Sources.Concat(plan.Sources).DistinctBy(source => source.Url).ToList() };
        if (plan.DirectionsCurrent && plan.Text == state.Advice.Navigation && plan.UpdatedAt == context.UpdatedAt
            && context.Sources.All(plan.Sources.Contains)) return plan;
        return plan with { Text = state.Advice.Navigation, DirectionsCurrent = true, Retained = NavigationPlanner.AwaitingAssessment(state), UpdatedAt = context.UpdatedAt, LocalDirections = false,
            Sources = context.Sources.Concat(plan.Sources).DistinctBy(source => source.Url).ToList() };
    }
}
