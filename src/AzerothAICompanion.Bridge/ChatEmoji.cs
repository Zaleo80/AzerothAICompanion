using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace AzerothAICompanion.Bridge;

/// <summary>Versioned, offline Unicode emoji artwork; no system-font or browser dependency.</summary>
internal static class ChatEmoji
{
    internal sealed record Entry(string Text, string Asset, string Description);
    private static readonly Lazy<Assets> assets = new(() => new());
    internal static IReadOnlyCollection<Entry> Entries => assets.Value.Entries.Values;
    internal static bool TryGet(string text, out Entry entry) => assets.Value.Entries.TryGetValue(text, out entry!);

    internal static string Picture(Entry entry, float points)
    {
        var twips = (int)Math.Round(points * 20 * 1.15);
        // Keep the exact Unicode text hidden beside its picture for native text/accessibility APIs.
        return "{\\rtf1\\ansi\\uc1{\\v " + Unicode(entry.Text) + "}\\v0{\\pict\\pngblip\\picw72\\pich72\\picwgoal" + twips
            + "\\pichgoal" + twips + " " + assets.Value.Hex(entry.Asset) + "}\\v0}";
    }

    private static string Unicode(string value) => string.Concat(value.Select(character => "\\u"
        + ((short)character).ToString(CultureInfo.InvariantCulture) + "?"));

    private sealed class Assets
    {
        private readonly ZipArchive pictures;
        private readonly Dictionary<string, string> cache = new(StringComparer.Ordinal);
        internal Dictionary<string, Entry> Entries { get; }
        internal Assets()
        {
            var assembly = typeof(ChatEmoji).Assembly;
            using var catalog = assembly.GetManifestResourceStream("Emoji.catalog.json")
                ?? throw new InvalidOperationException("The bundled Unicode emoji catalog is missing.");
            Entries = JsonSerializer.Deserialize<List<Entry>>(catalog, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!
                .ToDictionary(entry => entry.Text, StringComparer.Ordinal);
            pictures = new ZipArchive(assembly.GetManifestResourceStream("Emoji.twemoji-17.0.3.zip")
                ?? throw new InvalidOperationException("The bundled Unicode emoji artwork is missing."), ZipArchiveMode.Read);
        }
        internal string Hex(string name)
        {
            lock (cache)
            {
                if (cache.TryGetValue(name, out var value)) return value;
                using var input = (pictures.GetEntry(name) ?? throw new InvalidOperationException("Missing emoji: " + name)).Open();
                using var bytes = new MemoryStream(); input.CopyTo(bytes);
                value = Convert.ToHexString(bytes.ToArray());
                // Bound the decoded cache independently of the number of characters/chat turns.
                if (cache.Count >= 256) cache.Clear();
                cache.Add(name, value); return value;
            }
        }
    }
}
