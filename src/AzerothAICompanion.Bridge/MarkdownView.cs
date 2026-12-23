using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Small native Markdown presentation; no HTML, navigation or executable content.</summary>
internal static class MarkdownView
{
    private static readonly Regex Inline = new(@"(\*\*(?<bold>.+?)\*\*|__(?<bold>.+?)__|`(?<code>[^`]+)`|(?<!\*)\*(?<italic>[^*\n]+)\*(?!\*))", RegexOptions.Compiled);
    internal static void Set(RichTextBox box, string? markdown, bool questDialog = false)
    {
        var source=AdviceFormat.DisplayText(markdown);
        if (Equals(box.Tag,source)) return;
        box.Tag=source;
        box.SuspendLayout(); box.Clear();
        Append(box, source, questDialog: questDialog);
        box.Select(0,0); box.ResumeLayout();
    }

    internal static void Append(RichTextBox box, string? markdown, Color? foreground = null, bool questDialog = false)
    {
        var source = AdviceFormat.DisplayText(markdown);
        var blocks = MarkdownCode.Blocks(source).ToDictionary(block => block.Start);
        bool wroteLine=false;
        for (var offset = 0; offset <= source.Length;)
        {
            if (blocks.TryGetValue(offset, out var block))
            {
                if (wroteLine || box.TextLength > 0 && box.Text[^1] != '\n') box.AppendText("\n");
                wroteLine = true;
                if (box is ChatLogText chat) chat.AppendCodeHeader(block.Language, block.Content);
                var content = block.Content;
                if (content.EndsWith("\r\n", StringComparison.Ordinal)) content = content[..^2];
                else if (content.EndsWith('\n')) content = content[..^1];
                box.Select(box.TextLength, 0);
                using var codeFont = new Font("Consolas", box.Font.Size);
                box.SelectionFont = codeFont; box.SelectionColor = foreground ?? box.ForeColor;
                box.SelectionBackColor = box is ChatLogText ? Color.FromArgb(37, 37, 35) : box.BackColor;
                var start = box.TextLength;
                box.AppendText(content.Replace("\r\n", "\n"));
                if (box is ChatLogText codeLog) codeLog.RegisterCodeRange(start, box.TextLength - start);
                box.Select(box.TextLength, 0); box.SelectionBackColor = box.BackColor;
                offset += block.Length;
                if (offset < source.Length && source[offset] == '\r') offset++;
                if (offset < source.Length && source[offset] == '\n') offset++;
                else if (offset == source.Length) offset++;
                continue;
            }
            var end = source.IndexOf('\n', offset);
            if (end < 0) end = source.Length;
            var raw = source[offset..end].TrimEnd('\r');
            offset = end + 1;
            if(wroteLine) box.AppendText("\n");
            wroteLine=true;
            var line=raw;
            var heading=Regex.Match(line,@"^#{1,6}\s+(.+)$");
            if(heading.Success) line=heading.Groups[1].Value;
            line=Regex.Replace(line,@"^(\s*)[-*+]\s+","$1• ");
            var baseline=heading.Success ? FontStyle.Bold : FontStyle.Regular;
            void Append(string value,FontStyle style,bool monospace=false)
            {
                box.SelectionStart=box.TextLength;
                box.SelectionLength=0; box.SelectionBackColor=box.BackColor;
                var size = questDialog && heading.Success ? (raw.StartsWith("# ") ? 18 : 13) : box.Font.Size;
                using var font=questDialog && !monospace
                    ? heading.Success ? QuestTypography.Heading(size) : QuestTypography.Body(size, style)
                    : new Font(monospace ? "Consolas" : box.Font.FontFamily.Name,size,style);
                box.SelectionFont=font;
                box.SelectionColor=foreground ?? (questDialog && heading.Success ? Color.FromArgb(91, 49, 22) : box.ForeColor);
                if (box is ChatLogText chat && !monospace) chat.AppendMessageText(value);
                else box.AppendText(value);
            }
            {
                int at=0;
                foreach(Match match in Inline.Matches(line))
                {
                    Append(line[at..match.Index],baseline);
                    var bold=match.Groups["bold"]; var italic=match.Groups["italic"]; var literal=match.Groups["code"];
                    Append(bold.Success?bold.Value:italic.Success?italic.Value:literal.Value,
                        baseline|(bold.Success?FontStyle.Bold:italic.Success?FontStyle.Italic:FontStyle.Regular),literal.Success);
                    at=match.Index+match.Length;
                }
                Append(line[at..],baseline);
            }
        }
    }
}
