namespace AzerothAICompanion.Core;

/// <summary>Explicit local fresh start for player context and derived guidance, never a game-observation reset.</summary>
public static class CharacterGuidance
{
    public static CharacterState Reset(CharacterState state) => state with
    {
        Preferences = new() { NeedsOnboarding = true }, PlayerNotes = [], PlayerMemory = [], Conversation = [], BackgroundConversation = [],
        ConversationSchemaVersion = 2, ChatWindows = [ChatWindow.Default], ActiveChatWindow = ChatWindow.Default.Id, ChatHistoryCleared = false,
        Receipts = [], ProviderResponseId = null, RequestsSinceRefresh = 0,
        Advice = new(), AdviceMapPins = [], ChatMapPins = [], ChatMapReferences = [], ChatPinsAt = 0, ChatPinsClientKey = null,
        Research = [], ItemReferences = [], Plan = ObjectivePlan.Empty, Objectives = new(), Strategy = new(), NextStepChecks = [], RequestedSteps = [],
        PreferredObjectiveOrder = [], OpportunisticQuestIds = [], SuggestedAbandonQuestIds = [],
        NavigationNetwork = null, ChatJourney = null, NavigationAdviceContext = null, TravelKnowledge = null,
        NavigationOptions = new() { Enabled = state.NavigationOptions.Enabled },
        NavigationRefresh = null, PendingAutomaticRefresh = null, CompletedAutomaticRefreshKey = null,
        ChecklistRefresh = null, AssessedChecklistWindow = null,
        AssessedAt = 0, AssessedVersion = 0, AssessedSections = [], LastAdviceBatchId = null
        // Observation timestamps/history, pending events, request uncertainty and automatic attempt budgets survive.
    };
}
