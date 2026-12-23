namespace AzerothAICompanion.Core;

public enum ChatWindowAction { Select, Create, Rename, Close, Clear }
public sealed record ChatWindowCommand(ChatWindowAction Action, string Id, string? Name = null);

// The selected window uses the existing conversation fields, including legacy history.
// Inactive windows are local storage only and are excluded from advisor snapshots.
public sealed record ChatWindow(string Id, string Name, ChatWindowHistory? History = null)
{
    public const int Limit = 4;
    public static readonly ChatWindow Default = new("main", "ChatGPT");

    private static string WindowName(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 40 || name.Any(char.IsControl))
            throw new ProtocolException("Use a single line of 1–40 characters for the window name.");
        return name;
    }

    internal static CharacterState Apply(CharacterState state, ChatWindowCommand command)
    {
        var windows = state.ChatWindows.ToList();
        var index = windows.FindIndex(w => w.Id == command.Id);
        var active = windows.FindIndex(w => w.Id == state.ActiveChatWindow);
        if (index < 0 || active < 0) throw new ProtocolException("Chat window unavailable.");
        var target = windows[index];
        switch (command.Action)
        {
            case ChatWindowAction.Rename:
                windows[index] = target with { Name = WindowName(command.Name) };
                return state with { ChatWindows = windows };
            case ChatWindowAction.Create:
                if (windows.Count >= Limit) throw new ProtocolException("Four chat windows are already open.");
                var title = command.Name is null
                    ? Enumerable.Range(1, Limit).Select(n => n == 1 ? "ChatGPT" : $"ChatGPT {n}")
                        .First(candidate => windows.All(w => w.Name != candidate))
                    : WindowName(command.Name);
                target = new(Guid.NewGuid().ToString("N"), title);
                windows.Add(target);
                break;
            case ChatWindowAction.Close:
                if (windows.Count == 1) throw new ProtocolException("Keep at least one chat window open.");
                windows.RemoveAt(index);
                if (index != active) return state with { ChatWindows = windows };
                target = windows[Math.Min(index, windows.Count - 1)];
                break;
            case ChatWindowAction.Clear:
                if (index != active) throw new ProtocolException("Select the window before clearing its history.");
                target = target with { History = new() { Cleared = true } };
                break;
            case ChatWindowAction.Select:
                if (index == active) return state;
                break;
            default: throw new ProtocolException("Unknown chat action.");
        }
        if (command.Action is ChatWindowAction.Select or ChatWindowAction.Create)
            windows[active] = windows[active] with { History = ChatWindowHistory.Capture(state) };
        windows[windows.FindIndex(w => w.Id == target.Id)] = target with { History = null };
        var next = target.History ?? new();
        var receipts = state.Receipts.Where(pair => pair.Value.Receipt.Purpose != RequestPurpose.Chat)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (var pair in next.Receipts.TakeLast(Math.Max(0, 64 - receipts.Count)))
            receipts.TryAdd(pair.Key, pair.Value);
        return state with
        {
            ChatWindows = windows, ActiveChatWindow = target.Id, Conversation = next.Turns,
            ChatUncertainBatchId = next.UncertainBatchId, ChatHistoryCleared = next.Cleared, ChatJourney = next.Journey, Receipts = receipts,
            ChatMapPins = next.Pins, ChatMapReferences = next.References,
            ChatPinsAt = next.PinsAt, ChatPinsClientKey = next.ClientKey
        };
    }
}

public sealed record ChatWindowHistory
{
    public List<ConversationTurn> Turns { get; init; } = [];
    public Dictionary<string, CachedReceipt> Receipts { get; init; } = [];
    public string? UncertainBatchId { get; init; }
    public bool Cleared { get; init; }
    public ChatJourney? Journey { get; init; }
    public List<MapPoi> Pins { get; init; } = [];
    public List<ResearchKnowledge> References { get; init; } = [];
    public long PinsAt { get; init; }
    public string? ClientKey { get; init; }

    internal static ChatWindowHistory Capture(CharacterState state) => new()
    {
        UncertainBatchId = state.ChatUncertainBatchId, Turns = state.Conversation, Cleared = state.ChatHistoryCleared, Journey = state.ChatJourney,
        Pins = state.ChatMapPins, References = state.ChatMapReferences,
        PinsAt = state.ChatPinsAt, ClientKey = state.ChatPinsClientKey,
        Receipts = state.Receipts.Where(pair => pair.Value.Receipt.Purpose == RequestPurpose.Chat)
            .ToDictionary(pair => pair.Key, pair => pair.Value)
    };
}
