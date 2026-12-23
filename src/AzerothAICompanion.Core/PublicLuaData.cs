using System.Globalization;
using System.Text;

namespace AzerothAICompanion.Core;

// Reads literal generated tables only. It is not a Lua interpreter and never executes source.
internal sealed class PublicLuaTable
{
    internal readonly Dictionary<string,object> Fields=[];
    internal readonly List<object> Items=[];
    internal double Number(string key)=>Fields.GetValueOrDefault(key) is double value&&double.IsFinite(value)?value:throw new InvalidDataException("Missing public numeric field: "+key);
    internal string Text(string key,string fallback="")=>Fields.GetValueOrDefault(key) as string??fallback;
    internal PublicLuaTable Table(string key)=>Fields.GetValueOrDefault(key) as PublicLuaTable??throw new InvalidDataException("Missing public table: "+key);
}
internal sealed class PublicLuaData(string source)
{
    private int at,values;
    internal PublicLuaTable Read(string name)
    {
        at=source.IndexOf(name+" = {",StringComparison.Ordinal);
        if(at<0)throw new InvalidDataException("Public data table not found: "+name);
        at+=name.Length+3;return (PublicLuaTable)Value(0);
    }
    private void Space()
    {
        while(at<source.Length)
        {
            if(char.IsWhiteSpace(source[at])){at++;continue;}
            if(source.AsSpan(at).StartsWith("--")){var end=source.IndexOf('\n',at);at=end<0?source.Length:end+1;continue;}
            break;
        }
    }
    private bool Take(char c){Space();if(at<source.Length&&source[at]==c){at++;return true;}return false;}
    private void Require(char c){if(!Take(c))throw new InvalidDataException("Unsupported public table syntax.");}
    private object Value(int depth)
    {
        Space();if(depth>24||++values>2000000||at>=source.Length)throw new InvalidDataException("Public table exceeds its limits.");
        if(Take('{'))
        {
            var table=new PublicLuaTable();
            while(!Take('}'))
            {
                Space();string? key=null;var save=at;
                if(Take('[')){var literal=Value(depth+1);key=literal is double n?n.ToString(CultureInfo.InvariantCulture):(string)literal;Require(']');Require('=');}
                else if(at<source.Length&&(char.IsAsciiLetter(source[at])||source[at]=='_'))
                {var start=at;while(at<source.Length&&(char.IsAsciiLetterOrDigit(source[at])||source[at]=='_'))at++;var word=source[start..at];if(Take('='))key=word;else at=save;}
                var value=Value(depth+1);if(key is null)table.Items.Add(value);else if(!table.Fields.TryAdd(key,value))throw new InvalidDataException("Duplicate public table key.");
                if(!Take(',')&&!Take(';')){Require('}');break;}
            }
            return table;
        }
        if(source[at] is '\'' or '"')
        {
            var quote=source[at++];var result=new StringBuilder();
            while(at<source.Length&&source[at]!=quote)
            {
                var c=source[at++];if(c=='\\')
                {if(at>=source.Length)throw new InvalidDataException("Incomplete public string.");c=source[at++];c=c switch{'n'=>'\n','r'=>'\r','t'=>'\t','\\'=>'\\','\''=>'\'','"'=>'"',_=>throw new InvalidDataException("Unsupported public string escape.")};}
                result.Append(c);if(result.Length>200000)throw new InvalidDataException("Oversized public string.");
            }
            if(at>=source.Length)throw new InvalidDataException("Incomplete public string.");at++;return result.ToString();
        }
        var begin=at;while(at<source.Length&&(char.IsAsciiDigit(source[at])||source[at] is '-' or '+' or '.' or 'e' or 'E'))at++;
        if(at>begin&&double.TryParse(source[begin..at],NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number))return number;
        if(source.AsSpan(at).StartsWith("true")){at+=4;return true;}if(source.AsSpan(at).StartsWith("false")){at+=5;return false;}
        throw new InvalidDataException("Public data contains an expression instead of a literal.");
    }
}
