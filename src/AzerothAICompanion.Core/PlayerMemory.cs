using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record PlayerMemoryChange(string Action, string Scope, string Topic, string Text,
    string SourceQuote, string ProfileField, List<string> Replaces, long ExpiresAt = 0)
{
    public string ActivityPreference { get; init; } = "";
}
public sealed record PlayerMemoryUpdate(List<PlayerMemoryChange> Changes, string Clarification = "", bool Invalid = false);
public sealed record PlayerMemoryEntry(string Id, string Topic, string Text, string Scope, long CreatedAt,
    string SourceRequestId, string SourceText, string SourceQuote, string SessionId, long ExpiresAt,
    string ProfileField, long ProfileSavedAt, List<string> Replaces, string Status = "active")
{
    public string ActivityPreference { get; init; } = "";
}
public sealed record CharacterSetupContext(CharacterPreferences Draft);

/// <summary>Player intentions have explicit scope and provenance, independently of observations and plans.</summary>
public static class PlayerMemory
{
    public const long MaximumSessionSeconds = 12 * 60 * 60;
    public static readonly string[] ProfileFields = ["experience", "paceAndStory", "soloPlay", "groupPlay", "contentInterests", "goals", "otherPreferences"];

    public static string Fingerprint(CharacterState state) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { state.Preferences, state.PlayerNotes, state.PlayerMemory }, Protocol.Json))));

    public static bool Active(PlayerMemoryEntry entry, CharacterState state, long now) => entry.Status == "active"
        && (entry.Scope != "session" || SessionActive(entry, state, now));

    private static bool SessionActive(PlayerMemoryEntry entry, CharacterState state, long now) => entry.SessionId == state.SessionId
        && entry.ExpiresAt > now && !state.History.Any(item => item.SessionId == entry.SessionId
            && item.Event.Kind == "session_ended" && item.Event.ObservedAt >= entry.CreatedAt);

    private static HashSet<string> Replaced(CharacterState state, long now) => state.PlayerMemory
        .Where(entry => entry.Scope != "session" || SessionActive(entry, state, now))
        .SelectMany(entry => entry.Replaces).ToHashSet(StringComparer.Ordinal);

    public static List<PlayerMemoryEntry> Current(CharacterState state, long now)
    {
        var replaced = Replaced(state, now);
        return state.PlayerMemory.Where(entry => Active(entry, state, now) && entry.Scope != "retired"
            && !replaced.Contains(entry.Id)).ToList();
    }

    public static CharacterPlaystyle SetField(CharacterPlaystyle profile, string field, string text) => field switch
    {
        "experience" => profile with { Experience = text }, "paceAndStory" => profile with { PaceAndStory = text },
        "soloPlay" => profile with { SoloPlay = text }, "groupPlay" => profile with { GroupPlay = text },
        "contentInterests" => profile with { ContentInterests = text }, "goals" => profile with { Goals = text },
        "otherPreferences" => profile with { OtherPreferences = text }, _ => throw new ProtocolException("Unknown profile field.")
    };

    public static string Field(CharacterPlaystyle profile, string field) => field switch
    {
        "experience" => profile.Experience, "paceAndStory" => profile.PaceAndStory, "soloPlay" => profile.SoloPlay,
        "groupPlay" => profile.GroupPlay, "contentInterests" => profile.ContentInterests, "goals" => profile.Goals,
        "otherPreferences" => profile.OtherPreferences, _ => ""
    };

    private static string ProfileId(CharacterState state, string field) => "profile:" + (state.Preferences.Playstyle?.SavedAt ?? 0) + ":" + field;

    public static CharacterState Project(CharacterState state, long now)
    {
        var replaced = Replaced(state, now);
        var profile = state.Preferences.Playstyle;
        if (profile is not null)
            foreach (var field in ProfileFields)
                if (replaced.Contains(ProfileId(state, field))) profile = SetField(profile, field, "");
        foreach (var entry in Current(state, now).Where(entry => entry.ProfileField.Length > 0
            && entry.ProfileSavedAt == (state.Preferences.Playstyle?.SavedAt ?? 0)))
            profile = SetField(profile ?? new(), entry.ProfileField, entry.Text);
        return state with
        {
            Preferences = state.Preferences with { Playstyle = profile },
            PlayerNotes = state.PlayerNotes.Where(note => !replaced.Contains("note:" + note.Id)).ToList()
        };
    }

    public static object Context(CharacterState state, long now)
    {
        var replaced = Replaced(state, now);
        return new
        {
        Current = Current(state, now).Select(entry => new
            { entry.Id, entry.Topic, entry.Text, entry.Scope, entry.CreatedAt, entry.ExpiresAt, entry.ProfileField, entry.ActivityPreference }).ToList(),
        References = state.PlayerNotes.Select(note => new { Id = "note:" + note.Id, note.Text }).Concat(
            state.Preferences.Playstyle is { } profile ? ProfileFields.Select(field => new { Id = ProfileId(state, field), Text = Field(profile, field) }) : [])
            .Concat(Current(state, now).Select(entry => new { entry.Id, entry.Text }))
            .Where(item => !string.IsNullOrWhiteSpace(item.Text) && !replaced.Contains(item.Id)).ToList(),
        CurrentTime = now, LocalTimeZone = TimeZoneInfo.Local.Id, SessionMaximumSeconds = MaximumSessionSeconds
        };
    }

    public static PlayerMemoryUpdate? Read(JsonNode? response)
    {
        if (response?["memory"] is not { } memory) return null; // Legacy providers can omit additive output.
        try
        {
            var result = memory.Deserialize<PlayerMemoryUpdate>(Protocol.Json);
            return result is { Changes: not null } && result.Changes.Count <= 8 && result.Clarification is { Length: <= 2000 }
                ? result : new([], Invalid: true);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NotSupportedException)
        { return new([], Invalid: true); }
    }

    public static string ReplyText(Recommendation answer) => answer.Memory is { Invalid: false, Clarification.Length: > 0 and <= 2000 } update
        && !answer.Text.Contains(update.Clarification, StringComparison.Ordinal)
        ? answer.Text + "\n\n" + update.Clarification : answer.Text;

    public static JsonObject Schema()
    {
        var schema = JsonNode.Parse("""
        {"type":"object","additionalProperties":false,"properties":{
          "changes":{"type":"array","maxItems":8,"items":{"type":"object","additionalProperties":false,
            "properties":{"action":{"type":"string","enum":["remember","retire"]},
              "scope":{"type":"string","enum":["durable","session","goal"]},
              "topic":{"type":"string","maxLength":100},"text":{"type":"string","maxLength":4000},
              "sourceQuote":{"type":"string","maxLength":4000},"profileField":{"type":"string","enum":["","experience","paceAndStory","soloPlay","groupPlay","contentInterests","goals","otherPreferences"]},
              "replaces":{"type":"array","maxItems":16,"items":{"type":"string","maxLength":200}},
              "expiresAt":{"type":"integer","minimum":0}},
            "required":["action","scope","topic","text","sourceQuote","profileField","replaces","expiresAt"]}},
          "clarification":{"type":"string","maxLength":2000}},"required":["changes","clarification"]}
        """)!.AsObject();
        var item = schema["properties"]!["changes"]!["items"]!;
        item["properties"]!["activityPreference"] = new JsonObject
        {
            ["type"] = "string", ["enum"] = JsonSerializer.SerializeToNode(ActivityPreferences.Choices),
            ["description"] = "Use Avoid or Prefer for explicitly lower or higher enjoyment of any game element. Put the specific element and conditions in topic. Preserve its narrow meaning. Use Neutral to withdraw it. Reuse the same topic or preference element for corrections. Use remember, a literal quote, no profileField, and durable or session scope. Use empty string for other memory, prohibitions, retirements and questions."
        };
        item["required"]!.AsArray().Add("activityPreference");
        return schema;
    }

    public static (CharacterState State, string Notice) Apply(CharacterState current, CharacterState captured,
        PlayerMemoryUpdate? update, string question, string requestId, long now)
    {
        if (update is null || update is { Changes.Count: 0, Invalid: false }) return (current, "");
        if (current.CharacterId == ObservationEngine.GeneralChat) return (current, "Character memory was not changed in General chat.");
        if (update.Invalid || update.Changes.Count > 8) return (current, "Memory changes were not saved: the response was invalid.");
        if (current.CharacterId != captured.CharacterId || Fingerprint(current) != Fingerprint(captured) || current.SessionId != captured.SessionId)
            return (current, "Memory changes were not saved because the character context changed during this reply. Please repeat the correction.");
        // Validate the entire change set before applying any of it.
        var references = current.PlayerNotes.Select(note => "note:" + note.Id)
            .Concat(ProfileFields.Select(field => ProfileId(current, field)))
            .Concat(Current(current, now).Select(entry => entry.Id)).ToHashSet(StringComparer.Ordinal);
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in update.Changes)
        {
            if (change is null || change.Action is not ("remember" or "retire") || change.Scope is not ("durable" or "session" or "goal")
                || string.IsNullOrWhiteSpace(change.SourceQuote) || change.SourceQuote.Length > 4000
                || !question.Contains(change.SourceQuote, StringComparison.Ordinal) || change.Replaces is null || change.Replaces.Count > 16
                || change.Replaces.Any(id => !references.Contains(id) || !touched.Add(id))
                || change.Topic is null || change.Topic.Length > 100 || change.Text is null || change.Text.Length > 4000
                || !ActivityPreferences.Choices.Contains(change.ActivityPreference)
                || change.ActivityPreference.Length > 0 && (change.Action != "remember" || change.Scope == "goal"
                    || change.ProfileField != "" || change.Topic.Any(char.IsControl) || !touched.Add("activity:" + change.Topic.Trim().ToUpperInvariant()))
                || change.ProfileField is null || change.ProfileField.Length > 0 && !ProfileFields.Contains(change.ProfileField)
                || change.ExpiresAt < 0 || change.Scope != "session" && change.ExpiresAt != 0
                || change.Action == "remember" && (string.IsNullOrWhiteSpace(change.Text) || string.IsNullOrWhiteSpace(change.Topic))
                || change.Action == "retire" && (change.Replaces.Count == 0 || change.ProfileField.Length > 0 || change.Text.Length > 0)
                || change.ProfileField.Length > 0 && (change.Scope != "durable" || !touched.Add("field:" + change.ProfileField))
                || change.Scope == "session" && (change.ProfileField.Length > 0 || change.Replaces.Any(id =>
                    !current.PlayerMemory.Any(entry => entry.Id == id && entry.Scope == "session" && Active(entry, current, now))))
                || change.Scope == "session" && change.ExpiresAt > 0 && change.ExpiresAt <= now)
                return (current, "Memory changes were not saved: their scope, source or replacement references were invalid.");
        }
        var entries = current.PlayerMemory.ToList();
        var notices = new List<string>();
        for (var index = 0; index < update.Changes.Count; index++)
        {
            var change = update.Changes[index];
            var replaces = change.Replaces.ToList();
            if (change.ActivityPreference.Length > 0)
                replaces.AddRange(Current(current, now).Where(e => e.Scope == change.Scope && e.ActivityPreference.Length > 0
                    && e.Topic.Trim().Equals(change.Topic.Trim(), StringComparison.OrdinalIgnoreCase)).Select(e => e.Id));
            if (change.ProfileField.Length > 0)
            {
                replaces.Add(ProfileId(current, change.ProfileField));
                replaces.AddRange(Current(current, now).Where(entry => entry.ProfileField == change.ProfileField).Select(entry => entry.Id));
            }
            entries = entries.Select(entry => replaces.Contains(entry.Id) ? entry with { Status = "superseded" } : entry).ToList();
            var expires = change.Scope == "session" ? Math.Min(change.ExpiresAt > 0 ? change.ExpiresAt : now + MaximumSessionSeconds, now + MaximumSessionSeconds) : 0;
            entries.Add(new("memory:" + requestId + ":" + index, change.Topic, change.Text,
                change.Action == "retire" ? "retired" : change.Scope, now, requestId, question, change.SourceQuote,
                current.SessionId, expires, change.ProfileField, current.Preferences.Playstyle?.SavedAt ?? 0, replaces.Distinct().ToList())
                { ActivityPreference = change.ActivityPreference });
            notices.Add(change.Action == "retire" ? "Retired the previous intention."
                : (change.Scope == "session" ? "For this session: " : change.Scope == "goal" ? "Goal saved: " : "Remembered: ")
                    + (change.Text.Length <= 240 ? change.Text : change.Text[..237] + "..."));
        }
        if (entries.Count > 512 || entries.Sum(entry => entry.Text.Length + entry.SourceText.Length) > 250000)
            return (current, "Memory changes were not saved: the character memory limit was reached.");
        var remembered = current with { PlayerMemory = entries, ProviderResponseId = null, RequestsSinceRefresh = 0 };
        try { Project(remembered, now).Preferences.Validate(); }
        catch (ProtocolException) { return (current, "Memory changes were not saved: the corrected profile exceeded its limits."); }
        return (remembered, string.Join("\n", notices));
    }

    public static CharacterState ProfileSaved(CharacterState state, CharacterPreferences preferences, long now)
    {
        var changed = preferences.Playstyle != state.Preferences.Playstyle;
        var edited = GoalSuggestions.Avoided(state.Preferences.GoalPreferences).ToHashSet(StringComparer.OrdinalIgnoreCase);
        edited.SymmetricExceptWith(GoalSuggestions.Avoided(preferences.GoalPreferences));
        edited.UnionWith(GameplayInterests.EditedTopics(state.Preferences.GoalPreferences, preferences.GoalPreferences));
        var saved = state with { Preferences = preferences, PlayerMemory = changed || edited.Count > 0 ? state.PlayerMemory.Select(entry =>
            entry.Status == "active" && (changed && entry.ProfileField.Length > 0
                || entry.Scope == "durable" && entry.ActivityPreference.Length > 0 && edited.Contains(entry.Topic.Trim()))
                ? entry with { Status = "superseded" } : entry).ToList() : state.PlayerMemory };
        return PlayerObjectives.RefreshGoalDescriptions(state, saved, now);
    }
}
