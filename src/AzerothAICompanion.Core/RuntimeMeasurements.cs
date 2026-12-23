using System.Diagnostics;
using System.Text;

namespace AzerothAICompanion.Core;

/// <summary>Bounded aggregate timings only: no player text, coordinates, credentials or automatic uploads.</summary>
public static class RuntimeMeasurements
{
    private sealed class Aggregate{internal long Count;internal double Milliseconds,Maximum;internal long MaximumBytes;}
    private static readonly object gate=new();
    private static readonly Dictionary<string,Aggregate> values=[];
    public static IDisposable Measure(string name)=>new Measurement(name);
    private sealed class Measurement(string name):IDisposable
    {
        private readonly long started=Stopwatch.GetTimestamp();
        public void Dispose()=>Record(name,Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }
    public static void Record(string name,double milliseconds,long bytes=0)
    {
        if(name is not ("Map refresh" or "Local route solve" or "Character load" or "Character save" or "Provider input"))return;
        lock(gate)
        {
            if(!values.TryGetValue(name,out var value))values[name]=value=new();
            value.Count++;value.Milliseconds+=Math.Max(0,milliseconds);value.Maximum=Math.Max(value.Maximum,milliseconds);value.MaximumBytes=Math.Max(value.MaximumBytes,bytes);
        }
    }
    public static string Report()
    {
        var text=new StringBuilder("Aggregate local measurements since launch. No gameplay text or credentials retained.\n\n");
        lock(gate)foreach(var pair in values.OrderBy(pair=>pair.Key))text.AppendLine($"{pair.Key}: {pair.Value.Count} samples · mean {pair.Value.Milliseconds/pair.Value.Count:F2} ms · max {pair.Value.Maximum:F2} ms"+(pair.Value.MaximumBytes>0?$" · largest {pair.Value.MaximumBytes:N0} bytes":""));
        return text.Append("\nProvider input measures UTF-8 bytes, not billed tokens. Token usage remains in subscription diagnostics. A missing path or slow operation does not request AI.").ToString();
    }
}
