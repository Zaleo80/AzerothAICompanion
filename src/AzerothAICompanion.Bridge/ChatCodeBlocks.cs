namespace AzerothAICompanion.Bridge;

internal sealed partial class ChatLogText
{
    internal const string CopyCodeTag = "[⧉\u00a0Copy\u00a0code]";
    private readonly List<(int Anchor, int Length, string Title, bool Enabled, Action Apply)> codeActions = [];
    private readonly List<(int Start, int Length)> codeRanges = [];
    private readonly ToolTip codeCopyTip = new();
    internal Action<string> WriteCodeClipboard = Clipboard.SetText;
    internal string? CodeCopyStatus { get; private set; }
    internal void RegisterCodeRange(int start, int length) => codeRanges.Add((start, length));
    internal bool IntersectsCode(int start, int length) => codeRanges.Any(range => start < range.Start + range.Length && range.Start < start + length);

    internal void AppendCodeHeader(string language, string content)
    {
        Select(TextLength, 0); SelectionFont = Font; SelectionColor = ChatSurface.Muted;
        SelectionBackColor = BackColor;
        var label = language.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Code";
        AppendText(label[..Math.Min(label.Length, 40)] + "  ");
        var anchor = TextLength;
        AppendText(CopyCodeTag);
        codeActions.Add((anchor, CopyCodeTag.Length, "Copy code", content.Length > 0, () => CopyCode(content, anchor)));
        ApplyActionLinks(codeActions.TakeLast(1));
        AppendText("\n");
    }

    private void CopyCode(string content, int anchor)
    {
        try { WriteCodeClipboard(content); CodeCopyStatus = "Code copied."; }
        catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or ThreadStateException)
        { CodeCopyStatus = "Could not copy code. Try again."; }
        if (Visible && IsHandleCreated)
        {
            var position = GetPositionFromCharIndex(anchor);
            codeCopyTip.Show(CodeCopyStatus, this, position.X, position.Y + Font.Height, 1800);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) codeCopyTip.Dispose();
        base.Dispose(disposing);
    }
}
