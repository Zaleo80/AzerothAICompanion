using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

/// <summary>Embedded persistence; legacy JSON state is imported on first access without deletion.</summary>
public sealed partial class SqliteCharacterStore(string directory, string? legacyDirectory = null) : ICharacterStore, IPlayerStrategyStore
{
    // Keep an existing SQLite database together with its WAL and shared-memory files.
    internal static string DatabasePath(string folder)
    {
        var current = Path.Combine(folder, "AzerothAICompanion.db");
        var legacy = Path.Combine(folder, "AIAssistant.db");
        return !File.Exists(current) && File.Exists(legacy) ? legacy : current;
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = SqliteCharacterStore.DatabasePath(directory), Pooling = false
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS characters (id TEXT PRIMARY KEY, state TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS character_interests (id TEXT PRIMARY KEY, format INTEGER NOT NULL, profile TEXT NOT NULL, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS retail_player_strategy (id INTEGER PRIMARY KEY CHECK(id=1), version INTEGER NOT NULL, state TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS player_strategy (id INTEGER PRIMARY KEY CHECK(id=1), version INTEGER NOT NULL, state TEXT NOT NULL);
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    public async Task<CharacterState?> LoadAsync(string characterId, CancellationToken cancellationToken)
    {
        using var measurement=RuntimeMeasurements.Measure("Character load");
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.state, i.format, i.profile, i.value FROM characters c
            LEFT JOIN character_interests i ON i.id = c.id WHERE c.id = $id
            """;
        command.Parameters.AddWithValue("$id", characterId);
        using var row = await command.ExecuteReaderAsync(cancellationToken);
        if (await row.ReadAsync(cancellationToken))
        {
            var state = JsonSerializer.Deserialize<CharacterState>(row.GetString(0), Protocol.Json)
                ?? throw new ProtocolException("Invalid stored character.");
            if (state.CharacterId != characterId) throw new ProtocolException("Character identity mismatch.");
            // A pre-interest writer omits unfamiliar JSON fields on a routine save. Recover
            // only when the rest of this exact character's preferences are still identical.
            if (state.Preferences.GoalPreferences.Interests.Count == 0 && !row.IsDBNull(1) && row.GetInt32(1) == 1
                && row.GetString(2) == ProfileIdentity(state.Preferences))
            {
                var interests = JsonSerializer.Deserialize<List<GameplayInterest>>(row.GetString(3), Protocol.Json)
                    ?? throw new ProtocolException("Invalid saved interest list.");
                state = state with { Preferences = state.Preferences with
                    { GoalPreferences = state.Preferences.GoalPreferences with { Interests = interests } } };
            }
            PlayerObjectives.Validate(state);
            state.Preferences.Validate(); StrategicValidation.State(state);
            return CharacterResearch.Separate(ConversationHistory.Separate(state));
        }
        var legacy = await new JsonCharacterStore(legacyDirectory ?? directory).LoadAsync(characterId, cancellationToken);
        if (legacy is not null) await SaveAsync(legacy, cancellationToken);
        return legacy;
    }

    public async Task SaveAsync(CharacterState state, CancellationToken cancellationToken)
    {
        PlayerObjectives.Validate(state);
        state.Preferences.Validate(); StrategicValidation.State(state);
        using var measurement=RuntimeMeasurements.Measure("Character save");
        state = CharacterResearch.Separate(ConversationHistory.Separate(state));
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        await WriteCharacterAsync(connection, transaction, state, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static string ProfileIdentity(CharacterPreferences profile) => NavigationNetworks.Fingerprint(
        JsonSerializer.Serialize(profile with { GoalPreferences = profile.GoalPreferences with { Interests = [] } }, Protocol.Json));

    private static async Task WriteCharacterAsync(SqliteConnection connection, SqliteTransaction transaction,
        CharacterState state, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO characters(id,state) VALUES($id,$state) ON CONFLICT(id) DO UPDATE SET state=$state";
        command.Parameters.AddWithValue("$id", state.CharacterId);
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state, Protocol.Json));
        await command.ExecuteNonQueryAsync(cancellationToken);
        using var backup = connection.CreateCommand();
        backup.Transaction = transaction;
        backup.Parameters.AddWithValue("$id", state.CharacterId);
        if (state.Preferences.GoalPreferences.Interests is { Count: > 0 } interests)
        {
            backup.CommandText = """
                INSERT INTO character_interests(id,format,profile,value) VALUES($id,1,$profile,$value)
                ON CONFLICT(id) DO UPDATE SET format=1,profile=$profile,value=$value
                WHERE format=1 AND (profile<>$profile OR value<>$value)
                """;
            backup.Parameters.AddWithValue("$profile", ProfileIdentity(state.Preferences));
            backup.Parameters.AddWithValue("$value", JsonSerializer.Serialize(interests, Protocol.Json));
        }
        else backup.CommandText = "DELETE FROM character_interests WHERE id=$id AND format=1";
        await backup.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<string>> CharacterIdsAsync(CancellationToken cancellationToken)
    {
        // Only legacy SHA-256 character filenames; never enumerate or read OAuth profile contents.
        var source = legacyDirectory ?? directory;
        if (Directory.Exists(source))
            foreach (var file in Directory.EnumerateFiles(source, "*.json", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Length != 64 || !name.All(Uri.IsHexDigit) || new FileInfo(file).Length > 32_000_000) continue;
                var old = JsonSerializer.Deserialize<CharacterState>(await File.ReadAllTextAsync(file, cancellationToken), Protocol.Json);
                if (old is not null && !string.IsNullOrWhiteSpace(old.CharacterId))
                    _ = await LoadAsync(old.CharacterId, cancellationToken);
            }
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id FROM characters ORDER BY id";
        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<string>();
        while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetString(0));
        return result;
    }
}
