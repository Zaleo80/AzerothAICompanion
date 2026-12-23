namespace AzerothAICompanion.Bridge;

// Local to one character and window. Never retain images or objective attachments here.
internal sealed class ChatInputHistory
{
    internal readonly record struct Entry(string Text, string? Channel);
    private readonly List<Entry> entries = [];
    private int index;
    private Entry draft;

    internal void Remember(Entry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.Text))
        {
            if (entries.Count == 100) entries.RemoveAt(0);
            entries.Add(entry);
        }
        index = entries.Count;
        draft = default;
    }

    internal Entry? Move(Entry current, bool older)
    {
        if (entries.Count == 0) return null;
        // An edited recall becomes the new draft without modifying the original entry.
        if (index == entries.Count || current != entries[index])
        {
            draft = current;
            index = entries.Count;
        }
        index = (index + (older ? entries.Count : 1)) % (entries.Count + 1);
        return index == entries.Count ? draft : entries[index];
    }
}
