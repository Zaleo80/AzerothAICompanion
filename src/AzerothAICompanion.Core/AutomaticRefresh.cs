using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record PendingAutomaticRefresh(string Key, string Question, long FirstPendingAt, long LastPendingAt);
public sealed record NavigationRefreshTicket(string DestinationKey, long CreatedAt, string? GoalKey = null);

/// <summary>Schedules missing assessment/research work without using position or display state.</summary>
public static class AutomaticRefresh
{
    public const string AssessmentQuestion = "Reassess the pending gameplay changes. Keep existing recommendations if still valid.";

    public static bool HasMatchingNavigationTicket(CharacterState state) => state.NavigationOptions.Enabled
        && !string.IsNullOrWhiteSpace(RequestedSteps.Text(state)) && state.NavigationRefresh is { } ticket
        && ticket.DestinationKey == MainAdvice.DestinationKey(state)
        && (ticket.GoalKey is null || ticket.GoalKey == NavigationNetworks.Goals(state));

    public static PendingAutomaticRefresh? Required(CharacterState state, long now)
    {
        if (PriorityScheduling.IsUnloadedSnapshot(state) || state.CharacterId is "" or ObservationEngine.GeneralChat || state.Sections.Count == 0) return null;
        var stale = SessionScheduling.HasWork(state);
        if (state.Preferences.IsBankAlt && !stale) return null;
        if (!state.Preferences.IsBankAlt && ChecklistPlanning.LocalProgress(state)) return null;
        if (!stale && ChecklistPlanning.Pending(state, now)) return SessionScheduling.AllowsTicket(state,state.ChecklistRefresh!.FirstPendingAt)
            ? state.ChecklistRefresh : null;
        if (!stale && state.NavigationRefresh is {} ticket && !SessionScheduling.AllowsTicket(state,ticket.CreatedAt)) return null;
        if (!stale && (!HasMatchingNavigationTicket(state) || NavigationPlanner.AwaitingAssessment(state))) return null;
        if (!stale && NavigationScope.For(state, now) != NavigationMapScope.CrossMap) return null;
        // A positionless snapshot stops before local projection/route solving. Moving, zooming and
        // changing map layers cannot turn a coverage check into an AI request.
        if (!stale && !(RouteSources.Available(state) ? LocalNavigationPlanner.NeedsFactResearch(state,now) : NavigationPlanner.Build(state, new(null, null, null, null, 0, [], ""), null, now).NeedsResearch)) return null;
        var question = stale ? AssessmentQuestion : NavigationRequests.Question;
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            question, BankEvent = state.Preferences.IsBankAlt || state.Preferences.BankAlt?.HasBankAlt == true
                ? PriorityScheduling.BatchFingerprint(state) : null, Assessment = stale ? state.AssessedAt : 0, Route = MainAdvice.DestinationKey(state), Client = SqliteKnowledgeStore.ClientKey(state),
            Advice = stale ? RequestedSteps.Text(state) : "", Goals = NavigationNetworks.Goals(state),
            // Only assessment-relevant changes matter; timestamps, coordinates and map controls do not.
            Observations = state.Sections.Where(pair => stale && pair.Key is ("quests" or "completedQuests" or "equipment"))
                .OrderBy(pair => pair.Key).Select(pair => new { pair.Key, pair.Value.Status, pair.Value.Data }),
            Character = new[] { "level", "faction", "classToken", "moneyCopper", "money" }.Select(field => state.Sections.GetValueOrDefault("character")?.Data?[field]),
            Zone = new[] { "mapId", "zone", "hearthstone" }.Select(field => state.Sections.GetValueOrDefault("zone")?.Data?[field]),
            Reference = state.NavigationNetwork?.ResearchedAt,
            Expired = state.NavigationNetwork is { } graph && graph.ExpiresAt <= now
        }, Protocol.Json))));
        if (key == state.CompletedAutomaticRefreshKey) return null;
        var previous = state.PendingAutomaticRefresh;
        return previous?.Key == key ? previous : new(key, question, previous?.FirstPendingAt ?? now, now);
    }
}
