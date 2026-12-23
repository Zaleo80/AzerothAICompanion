using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Reads only a WoW-serialized string. Never evaluates Lua or arbitrary tables.</summary>
public static partial class LuaExchange
{
    [GeneratedRegex(@"(?m)^(?:AzerothAICompanion|AIAssistant)Export\s*=\s*", RegexOptions.CultureInvariant)]
    private static partial Regex ExportAssignment();
    [GeneratedRegex(@"(?m)^[ \t]*\[""visualBaseline""\][ \t]*=[ \t]*", RegexOptions.CultureInvariant)]
    private static partial Regex BaselineAssignment();

    public static IEnumerable<string> ReadVisualBaselines(string lua)
    {
        int total = 0;
        foreach (var match in BaselineAssignment().Matches(lua).Take(7))
        {
            string json;
            try { json = ReadString(lua, match.Index + match.Length); }
            catch (ProtocolException) { continue; }
            total += Encoding.UTF8.GetByteCount(json);
            if (total > 4_000_000) yield break;
            yield return json;
        }
    }

    public static string ReadExport(string lua)
    {
        var match = ExportAssignment().Match(lua);
        if (!match.Success) throw new ProtocolException("No AzerothAICompanionExport string in SavedVariables.");
        return ReadString(lua, match.Index + match.Length);
    }

    private static string ReadString(string lua, int position)
    {
        if (position >= lua.Length || lua[position++] != '"')
            throw new ProtocolException("Expected a quoted SavedVariables string.");
        var bytes = new List<byte>();
        while (position < lua.Length)
        {
            var c = lua[position++];
            if (c == '"') return Encoding.UTF8.GetString(bytes.ToArray());
            if (c != '\\')
            {
                var length = char.IsHighSurrogate(c) && position < lua.Length
                    && char.IsLowSurrogate(lua[position]) ? 2 : 1;
                bytes.AddRange(Encoding.UTF8.GetBytes(lua.Substring(position - 1, length)));
                position += length - 1;
            }
            else
            {
                if (position >= lua.Length) break;
                c = lua[position++];
                if (c is >= '0' and <= '9')
                {
                    var start = position - 1;
                    while (position < lua.Length && position - start < 3 && char.IsAsciiDigit(lua[position])) position++;
                    if (!byte.TryParse(lua.AsSpan(start, position - start), CultureInfo.InvariantCulture, out var value))
                        throw new ProtocolException("Invalid Lua byte escape.");
                    bytes.Add(value);
                }
                else bytes.Add(c switch
                {
                    'n' => 10, 'r' => 13, 't' => 9, '\\' => 92, '"' => 34, '\n' => 10,
                    _ => throw new ProtocolException("Unsupported Lua string escape.")
                });
            }
            if (bytes.Count > Protocol.MaximumExchangeBytes) throw new ProtocolException("Export exceeds 2 MB.");
        }
        throw new ProtocolException("Incomplete SavedVariables export; waiting for a complete write.");
    }

}
