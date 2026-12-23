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
        command.CommandText = "SELECT state FROM characters WHERE id = $id";
        command.Parameters.AddWithValue("$id", characterId);
        var json = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (json is not null)
        {
            var state = JsonSerializer.Deserialize<CharacterState>(json, Protocol.Json)
                ?? throw new ProtocolException("Invalid stored character.");
            if (state.CharacterId != characterId) throw new ProtocolException("Character identity mismatch.");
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
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO characters(id,state) VALUES($id,$state) ON CONFLICT(id) DO UPDATE SET state=$state";
        command.Parameters.AddWithValue("$id", state.CharacterId);
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state, Protocol.Json));
        await command.ExecuteNonQueryAsync(cancellationToken);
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
