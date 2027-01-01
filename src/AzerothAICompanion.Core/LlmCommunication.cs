using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

public sealed record LlmCommunication(string Provider, string Model, string CharacterId, string RequestId,
    string Activity, string Stage, string Detail, long Id = 0, long RecordedAt = 0)
{
    internal static string ActivityFor(CharacterState? state, bool chat, bool navigation, bool setup, bool search, string? question) =>
        setup ? "Onboarding" : search ? "Map search" : navigation ? "Navigation" :
        chat && NavigationRequests.HasChatDestination(question) ? "Chat route" :
        state?.Preferences.IsBankAlt == true ? (chat ? "Bank chat" : "Bank advice") : chat ? "Chat" : "Advice";
}

/// <summary>Bounded local monitoring of inference traffic. Authentication traffic is never submitted here.</summary>
public sealed class SqliteLlmDebugStore(string directory)
{
    public const int MaximumEntries = 500, MaximumDetailLength = 1_000_000;
    private SqliteConnection Open()
    {
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = SqliteCharacterStore.DatabasePath(directory), Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS llm_debug (id INTEGER PRIMARY KEY AUTOINCREMENT, recorded_at INTEGER NOT NULL, entry TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    public void Record(LlmCommunication entry)
    {
        try
        {
            var detail = Sanitize(entry.Detail);
            if (detail.Length > MaximumDetailLength) detail = detail[..MaximumDetailLength] + "\n[Monitoring entry truncated.]";
            entry = entry with { Detail = detail, RecordedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO llm_debug(recorded_at,entry) VALUES($at,$entry)";
            command.Parameters.AddWithValue("$at", entry.RecordedAt);
            command.Parameters.AddWithValue("$entry", JsonSerializer.Serialize(entry, Protocol.Json));
            command.ExecuteNonQuery();
            command.Parameters.Clear();
            command.CommandText = $"""
                DELETE FROM llm_debug WHERE id NOT IN (SELECT id FROM llm_debug ORDER BY id DESC LIMIT {MaximumEntries});
                DELETE FROM llm_debug WHERE id IN (SELECT id FROM (
                    SELECT id, SUM(LENGTH(CAST(entry AS BLOB))) OVER (ORDER BY id DESC) AS bytes FROM llm_debug
                ) WHERE bytes > 32000000);
                """;
            command.ExecuteNonQuery(); transaction.Commit();
        }
        catch (Exception error) when (error is SqliteException or IOException or UnauthorizedAccessException)
        { /* Monitoring must not prevent an otherwise valid AI request. */ }
    }

    public List<LlmCommunication> Read()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT id,recorded_at,entry FROM llm_debug ORDER BY id DESC LIMIT {MaximumEntries}";
        using var rows = command.ExecuteReader();
        var result = new List<LlmCommunication>();
        while (rows.Read())
            if (JsonSerializer.Deserialize<LlmCommunication>(rows.GetString(2), Protocol.Json) is { } entry)
                result.Add(entry with { Id = rows.GetInt64(0), RecordedAt = rows.GetInt64(1) });
        return result;
    }

    // Keep detail, model, account and request identifiers out of the public report path.
    internal List<(long At, string Activity, string Stage)> RecentStages(string characterId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT recorded_at, entry ->> '$.activity', entry ->> '$.stage'
            FROM llm_debug WHERE entry ->> '$.characterId' = $character
            ORDER BY id DESC LIMIT 20
            """;
        command.Parameters.AddWithValue("$character", characterId);
        using var rows = command.ExecuteReader();
        var result = new List<(long, string, string)>();
        while (rows.Read())
            result.Add((rows.GetInt64(0), rows[1].ToString() ?? "", rows[2].ToString() ?? ""));
        return result;
    }

    public long LatestId()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(id),0) FROM llm_debug";
        return (long)command.ExecuteScalar()!;
    }

    internal static string Sanitize(string detail)
    {
        try
        {
            var value = JsonNode.Parse(detail);
            void Clean(JsonNode? node)
            {
                if (node is JsonObject obj)
                    foreach (var key in obj.Select(pair => pair.Key).ToArray())
                    {
                        var normalized = key.Replace("_", "").Replace("-", "").ToLowerInvariant();
                        if (normalized is "authorization" or "apikey" or "xgoogapikey" or "accesstoken" or "refreshtoken"
                            or "idtoken" or "codeverifier" or "authurl" or "encryptedcontent" or "reasoning") obj[key] = "[Not retained]";
                        else if (normalized is "pngbase64" || normalized == "data" && obj["mimeType"]?.ToString().StartsWith("image/", StringComparison.Ordinal) == true)
                            obj[key] = "[Image data not retained]";
                        else if (obj[key] is JsonValue imageValue && imageValue.TryGetValue<string>(out var imageText)
                            && imageText.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) obj[key] = "[Image data not retained]";
                        else if (normalized == "currentlocation" && obj[key] is JsonObject location
                            && location["source"]?.ToString().StartsWith("Visible location observation", StringComparison.Ordinal) == true)
                            obj[key] = "[Transient captured Chat location is not retained]";
                        else if (obj[key] is JsonValue text && text.TryGetValue<string>(out var nested)
                            && nested.TrimStart().StartsWith('{'))
                        {
                            try { var parsed = JsonNode.Parse(nested); Clean(parsed); obj[key] = parsed?.ToJsonString(); }
                            catch (JsonException) { }
                        }
                        else Clean(obj[key]);
                    }
                else if (node is JsonArray array)
                    for (var index = array.Count - 1; index >= 0; index--)
                    {
                        var item = array[index];
                        if (item is JsonObject content && (content["type"]?.ToString() == "reasoning"
                            || content["thought"]?.ToString().Equals("true", StringComparison.OrdinalIgnoreCase) == true))
                            array.RemoveAt(index);
                        else Clean(item);
                    }
            }
            Clean(value); detail = value?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? detail;
        }
        catch (JsonException) { }
        detail = Regex.Replace(detail, @"(?i)\bBearer\s+[^\s""\\]+", "Bearer [REDACTED]");
        return Regex.Replace(detail, @"\b(?:sk-[A-Za-z0-9_-]{12,}|AIza[A-Za-z0-9_-]{20,})\b", "[REDACTED]");
    }
}
