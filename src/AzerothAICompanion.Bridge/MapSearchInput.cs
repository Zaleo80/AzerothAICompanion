namespace AzerothAICompanion.Bridge;

// The suffix is painted only. The native edit control owns the typed text, caret and undo history.
internal sealed class MapSearchInput : TextBox
{
    private string? candidate;
    internal string Completion => Focused && SelectionLength == 0 && SelectionStart == TextLength &&
        TextLength > 0 && candidate is { } name && name.StartsWith(Text, StringComparison.OrdinalIgnoreCase)
        ? name[TextLength..] : "";

    internal void SuggestName(string? name)
    {
        candidate = name;
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData is Keys.Tab or Keys.Right && Completion.Length > 0) || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyData is Keys.Right or Keys.Tab && Completion is { Length: > 0 } suffix)
        {
            SelectedText = suffix;
            e.SuppressKeyPress = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int paint = 0x000F, keyUp = 0x0101, mouseUp = 0x0202;
        if (m.Msg is keyUp or mouseUp && candidate != null) Invalidate();
        if (m.Msg != paint || Completion is not { Length: > 0 } suffix) return;
        using var graphics = CreateGraphics();
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        var origin = GetPositionFromCharIndex(0);
        var x = origin.X + TextRenderer.MeasureText(graphics, Text, Font, Size.Empty, flags).Width + 1;
        if (x >= ClientSize.Width) return;
        TextRenderer.DrawText(graphics, suffix, Font, new Rectangle(x, origin.Y, ClientSize.Width - x, ClientSize.Height),
            Color.FromArgb(158, 152, 141), flags | TextFormatFlags.EndEllipsis);
    }
}
