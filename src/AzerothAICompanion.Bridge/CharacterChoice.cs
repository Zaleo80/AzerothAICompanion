using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>A friendly label; all conversation/state operations still use the immutable GUID.</summary>
internal sealed record CharacterChoice(string Id, string Label)
{
    internal string? Realm { get; init; }
    internal string? BankRecipient { get; init; }
    public override string ToString() => Id == ObservationEngine.GeneralChat ? Label
        : Label + (string.IsNullOrWhiteSpace(Realm) ? "" : " · " + Realm) + (GameProduct.RetailId(Id) ? " · Retail" : " · Forever");

    // Directory names supply suggestions only. Never register characters or read their saved data.
    internal static IEnumerable<string> LocalNames(string game)
    {
        if (game.StartsWith(@"\\", StringComparison.Ordinal) || !BundledAssets.Supported(game)) yield break;
        foreach (var account in Folders(Path.Combine(game, "WTF", "Account")))
        foreach (var realm in Folders(account))
        {
            if (Path.GetFileName(realm).Equals("SavedVariables", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var character in Folders(realm))
            {
                if (!File.Exists(Path.Combine(character, "AddOns.txt"))
                    && !Directory.Exists(Path.Combine(character, "SavedVariables"))
                    && !File.Exists(Path.Combine(character, "config-cache.wtf"))) continue;
                var name = Path.GetFileName(character).Replace('-', ' ').Trim();
                if (name.Length is > 0 and <= BankAltPreference.NameLimit && !name.Any(char.IsControl))
                    yield return name;
            }
        }

        static string[] Folders(string path)
        {
            try
            {
                if (!Directory.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return [];
                return Directory.GetDirectories(path, "*", new EnumerationOptions
                    { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
        }
    }

    public static CharacterChoice From(CharacterState state)
    {
        if (state.CharacterId == ObservationEngine.GeneralChat) return new(state.CharacterId, "General chat");
        var data = state.Sections.GetValueOrDefault("character")?.Data;
        string? Text(string key) => data?[key] is JsonValue value && value.TryGetValue<string>(out var text)
            && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
        var first = Text("firstName") ?? Text("name");
        var family = Text("familyName");
        var label = Text("fullName") ?? (first is not null && family is not null ? first + " " + family : first)
            ?? "Character name unavailable";
        return new(state.CharacterId, label)
        {
            Realm = Text("realm"),
            BankRecipient = state.Preferences.BankAlt is { HasBankAlt: true } recipient ? recipient.Name : null
        };
    }
}
