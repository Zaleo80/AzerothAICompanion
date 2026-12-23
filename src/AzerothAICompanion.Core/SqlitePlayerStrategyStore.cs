using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed partial class SqliteCharacterStore
{
    private static string StrategyTable(bool retail) => retail ? "retail_player_strategy" : "player_strategy";

    public async Task<PlayerStrategyProfile> LoadPlayerStrategyAsync(CancellationToken token, bool retail = false)
    {
        using var connection = Open();
        using var insert = connection.CreateCommand();
        insert.CommandText = $"INSERT OR IGNORE INTO {StrategyTable(retail)}(id,version,state) VALUES(1,0,$state)";
        insert.Parameters.AddWithValue("$state", JsonSerializer.Serialize(new PlayerStrategyProfile((retail ? "player:retail:" : "player:") + Guid.NewGuid().ToString("N"),
            0, "", new() { Scope = "player" }), Protocol.Json));
        await insert.ExecuteNonQueryAsync(token);
        using var read = connection.CreateCommand(); read.CommandText = $"SELECT state FROM {StrategyTable(retail)} WHERE id=1";
        var profile = JsonSerializer.Deserialize<PlayerStrategyProfile>((string)(await read.ExecuteScalarAsync(token))!, Protocol.Json)
            ?? throw new ProtocolException("Invalid shared player profile.");
        ValidatePlayerStrategy(profile); return profile;
    }

    public async Task SavePlayerStrategyAsync(PlayerStrategyProfile profile, long expectedVersion, CancellationToken token)
    {
        ValidatePlayerStrategy(profile);
        var retail = profile.Id.StartsWith("player:retail:", StringComparison.Ordinal);
        var current = await LoadPlayerStrategyAsync(token, retail);
        if (profile.Id != current.Id || current.Version != expectedVersion || profile.Version != expectedVersion + 1)
            throw new ProtocolException("The shared player profile changed. Reopen the profile before saving.");
        using var connection = Open(); using var write = connection.CreateCommand();
        write.CommandText = $"UPDATE {StrategyTable(retail)} SET version=$next,state=$state WHERE id=1 AND version=$expected";
        write.Parameters.AddWithValue("$next", profile.Version); write.Parameters.AddWithValue("$expected", expectedVersion);
        write.Parameters.AddWithValue("$state", JsonSerializer.Serialize(profile, Protocol.Json));
        if (await write.ExecuteNonQueryAsync(token) != 1) throw new ProtocolException("The shared player profile changed during this edit.");
    }

    private static void ValidatePlayerStrategy(PlayerStrategyProfile profile)
    {
        if (profile.Id is not { Length: > 0 and <= 100 } || !profile.Id.StartsWith("player:", StringComparison.Ordinal)
            || profile.Version < 0 || profile.Description is null || profile.Description.Length > 8000 || profile.Preferences.Scope != "player" || profile.Preferences.HardConstraints.Count > 32)
            throw new ProtocolException("Invalid shared player profile.");
        GoalPreferences.Validate(profile.Preferences);
    }

    public async Task SaveStrategicStateAsync(CharacterState state, PlayerStrategyProfile profile, long expectedVersion, CancellationToken token)
    {
        ValidatePlayerStrategy(profile); PlayerObjectives.Validate(state); state.Preferences.Validate(); StrategicValidation.State(state);
        var retail = GameProduct.Retail(state);
        if (retail != profile.Id.StartsWith("player:retail:", StringComparison.Ordinal))
            throw new ProtocolException("Shared profile edition mismatch.");
        if (profile.Version != expectedVersion + 1) throw new ProtocolException("Invalid shared profile version.");
        using var connection = Open(); using var transaction = connection.BeginTransaction();
        using var write = connection.CreateCommand(); write.Transaction = transaction;
        write.CommandText = $"UPDATE {StrategyTable(retail)} SET version=$next,state=$state WHERE id=1 AND version=$expected AND json_extract(state,'$.id')=$id";
        write.Parameters.AddWithValue("$next", profile.Version); write.Parameters.AddWithValue("$expected", expectedVersion); write.Parameters.AddWithValue("$id", profile.Id);
        write.Parameters.AddWithValue("$state", JsonSerializer.Serialize(profile, Protocol.Json));
        if (await write.ExecuteNonQueryAsync(token) != 1) throw new ProtocolException("The shared profile changed. Reopen before saving.");
        using var character = connection.CreateCommand(); character.Transaction = transaction;
        character.CommandText = "INSERT INTO characters(id,state) VALUES($id,$state) ON CONFLICT(id) DO UPDATE SET state=$state";
        character.Parameters.AddWithValue("$id", state.CharacterId); character.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state, Protocol.Json));
        await character.ExecuteNonQueryAsync(token); await transaction.CommitAsync(token);
    }
}
