using System.Globalization;
using System.Text;

namespace AzerothAICompanion.Bridge;

internal sealed partial class ChatLogText
{
    private sealed record EmojiSpan(int Start, int Length, string Text, string Description);
    private readonly List<EmojiSpan> emojiSpans = [];
    private string emojiAccessibilitySuffix = "";
    internal int EmojiCount => emojiSpans.Count;

    internal void AppendMessageText(string value)
    {
        using var font = SelectionFont ?? new Font(Font, Font.Style);
        var color = SelectionColor;
        var elements = StringInfo.GetTextElementEnumerator(value);
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            SelectionStart = TextLength; SelectionLength = 0;
            SelectionFont = font; SelectionColor = color;
            AppendText(plain.ToString()); plain.Clear();
        }
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (!ChatEmoji.TryGet(element, out var entry)) { plain.Append(element); continue; }
            Flush();
            var start = TextLength;
            Select(start, 0);
            // Rich Edit rejects embedded pictures in a read-only control, even on programmatic
            // insertion. Temporarily unlock only this synchronous insertion of bundled artwork.
            var readOnly = ReadOnly;
            try { ReadOnly = false; SelectedRtf = ChatEmoji.Picture(entry, font.SizeInPoints); }
            finally { ReadOnly = readOnly; }
            emojiSpans.Add(new(start, TextLength - start, element, entry.Description));
        }
        Flush();
        Select(TextLength, 0); SelectionFont = font; SelectionColor = color;
        UpdateEmojiAccessibility();
    }

    private void UpdateEmojiAccessibility()
    {
        var description = AccessibleDescription ?? "";
        if (emojiAccessibilitySuffix.Length > 0 && description.EndsWith(emojiAccessibilitySuffix, StringComparison.Ordinal))
            description = description[..^emojiAccessibilitySuffix.Length];
        emojiAccessibilitySuffix = emojiSpans.Count == 0 ? "" : " Emoji: "
            + string.Join(", ", emojiSpans.Select(span => span.Description).Distinct(StringComparer.Ordinal)) + ".";
        AccessibleDescription = description + emojiAccessibilitySuffix;
    }

    // Rich Edit exposes a picture as a space in plain text. Reconstruct the original emoji even
    // when a mouse selection includes only its visible picture rather than its hidden source.
    internal string CopyText(int start, int length)
    {
        var text = Text;
        var end = Math.Min(text.Length, start + length);
        var result = new StringBuilder(); var cursor = start;
        foreach (var span in emojiSpans)
        {
            if (span.Start + span.Length <= start || span.Start >= end) continue;
            if (span.Start > cursor) result.Append(text.AsSpan(cursor, span.Start - cursor));
            result.Append(span.Text); cursor = Math.Min(end, span.Start + span.Length);
        }
        if (cursor < end) result.Append(text.AsSpan(cursor, end - cursor));
        return result.ToString();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        if (Text.Length == 0)
        {
            emojiSpans.Clear(); mapActions.Clear(); codeActions.Clear(); codeRanges.Clear(); CodeCopyStatus = null;
            codeCopyTip.Hide(this); UpdateEmojiAccessibility();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x301 && SelectionLength > 0) // WM_COPY, including Ctrl+C and native context-menu Copy.
        {
            Clipboard.SetText(CopyText(SelectionStart, SelectionLength));
            return;
        }
        base.WndProc(ref m);
    }
}
