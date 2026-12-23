using System.Text;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Literal Markdown ranges shared by native rendering and prose cleanup.</summary>
public static class MarkdownCode
{
    public sealed record Block(int Start, int Length, string Language, string Content);
    private static readonly Regex Opening = new(@"^ {0,3}(?<fence>`{3,}|~{3,})(?<info>[^\r\n]*)(?:\r?\n|\z)", RegexOptions.Multiline);
    private static readonly Regex Inline = new(@"(`+)(?!`)[^\r\n]*?\1(?!`)");

    public static IEnumerable<Block> Blocks(string text)
    {
        var offset = 0;
        while (Opening.Match(text, offset) is { Success: true } open)
        {
            var fence = open.Groups["fence"].Value;
            var info = open.Groups["info"].Value.Trim();
            if (fence[0] == '`' && info.Contains('`')) { offset = open.Index + open.Length; continue; }
            var contentStart = open.Index + open.Length;
            var close = Regex.Match(text[contentStart..], @"^ {0,3}" + Regex.Escape(fence[..1])
                + "{" + fence.Length + @",}[ \t]*(?=\r?$)", RegexOptions.Multiline);
            var contentEnd = close.Success ? contentStart + close.Index : text.Length;
            var end = close.Success ? contentEnd + close.Length : text.Length;
            yield return new(open.Index, end - open.Index, info, text[contentStart..contentEnd]);
            if (!close.Success) yield break;
            offset = end;
        }
    }

    public static string TransformProse(string text, Func<string, string> transform, bool trim = false)
    {
        var result = new StringBuilder();
        void Prose(int start, int end)
        {
            var value = transform(text[start..end]);
            if (trim && start == 0) value = value.TrimStart();
            if (trim && end == text.Length) value = value.TrimEnd();
            result.Append(value);
        }
        void InlineProse(int start, int end)
        {
            var at = start;
            foreach (Match literal in Inline.Matches(text[start..end]))
            {
                var index = start + literal.Index;
                Prose(at, index); result.Append(literal.Value); at = index + literal.Length;
            }
            Prose(at, end);
        }
        var at = 0;
        foreach (var block in Blocks(text))
        {
            InlineProse(at, block.Start);
            result.Append(text.AsSpan(block.Start, block.Length));
            at = block.Start + block.Length;
        }
        InlineProse(at, text.Length);
        return result.ToString();
    }
}
