namespace AzerothAICompanion.Core;

/// <summary>Manual conversation and bounded background work have independent retention.</summary>
public static class ConversationHistory
{
    public const string UpdateAdviceQuestion = "Review the latest exported context and all pending gameplay changes. Update my next steps and preparation, retaining valid recommendations.";

    private static bool IsBackground(ConversationTurn turn) => turn.Purpose is { } purpose
        ? purpose != RequestPurpose.Chat
        // Only recognize built-in request templates in untagged legacy history; never infer intent from gameplay subjects.
        : turn.Question == AutomaticRefresh.AssessmentQuestion || turn.Question == UpdateAdviceQuestion
            || turn.Question == "Update my assessment."
            || turn.Question.StartsWith(NavigationRequests.Question, StringComparison.Ordinal)
            || turn.Question.StartsWith("Research navigation for my next three or four advice actions as one coherent journey.", StringComparison.Ordinal);

    public static CharacterState Separate(CharacterState state)
    {
        var background = state.Conversation.Where(IsBackground).ToList();
        if (background.Count > 0 || state.ConversationSchemaVersion < 1) state = state with
        {
            Conversation = state.Conversation.Where(turn => !IsBackground(turn)).ToList(),
            BackgroundConversation = [.. state.BackgroundConversation, .. background.Select(turn => turn with { Purpose = RequestPurpose.Assessment })],
            ConversationSchemaVersion = Math.Max(1, state.ConversationSchemaVersion),
            // A legacy provider chain may contain manual questions as if they were planning instructions.
            ProviderResponseId = null, RequestsSinceRefresh = background.Count > 0 ? 0 : state.RequestsSinceRefresh
        };
        if (state.ConversationSchemaVersion >= 2) return state;
        // Older turns did not retain the checkbox choice. Recover only a unique exact
        // note/message match, once; later unchecked messages with the same text stay unmarked.
        var notes = state.PlayerNotes.GroupBy(note => note.Text, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var questions = state.Conversation.GroupBy(turn => turn.Question, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        return state with
        {
            Conversation = state.Conversation.Select(turn => turn.PlayerNoteId is null && questions[turn.Question] == 1
                && notes.TryGetValue(turn.Question, out var note) ? turn with { PlayerNoteId = note.Id } : turn).ToList(),
            ConversationSchemaVersion = 2
        };
    }

    public static List<ConversationTurn> Manual(CharacterState state) => Separate(state).Conversation;
    public static List<ConversationTurn> ManualProviderContext(CharacterState state) =>
        RecentManual(Manual(state));
    private static List<ConversationTurn> RecentManual(List<ConversationTurn> turns)
    {
        // Preserve the most recent exchange intact, including literal code blocks.
        var result = new List<ConversationTurn>();
        var remaining = 6000;
        foreach (var turn in turns.AsEnumerable().Reverse())
        {
            remaining -= turn.Question.Length + turn.Answer.Length;
            if (remaining < 0 && result.Count > 0) break;
            result.Add(turn with { ChatJourney = null, Advice = null });
        }
        result.Reverse();
        return result;
    }
    public static List<ConversationTurn> Background(CharacterState state) => Separate(state).BackgroundConversation;
    public static List<ConversationTurn> BackgroundProviderContext(CharacterState state) => Background(state)
        .TakeLast(2).Select(turn => turn with { Advice = null, ChatJourney = null,
            Answer = turn.Answer.Length <= 1000 ? turn.Answer : turn.Answer[..1000] }).ToList();
}
