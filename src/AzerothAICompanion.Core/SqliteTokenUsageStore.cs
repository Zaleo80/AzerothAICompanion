using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

/// <summary>Local application consumption only. Never reads account tokens or provider allowance.</summary>
public sealed class SqliteTokenUsageStore(string directory)
{
    private SqliteConnection Open()
    {
        Directory.CreateDirectory(directory);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = SqliteCharacterStore.DatabasePath(directory), Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS token_usage (
                provider TEXT NOT NULL, scope TEXT NOT NULL, observed_at INTEGER NOT NULL,
                input_tokens INTEGER, output_tokens INTEGER, total_tokens INTEGER,
                cached_input_tokens INTEGER, reasoning_output_tokens INTEGER,
                PRIMARY KEY(provider, scope));
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    public void Record(TokenUsageReport report)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO token_usage VALUES ($provider, $scope, $at, $input, $output, $total, $cached, $reasoning)
            ON CONFLICT(provider, scope) DO UPDATE SET
                input_tokens = excluded.input_tokens, output_tokens = excluded.output_tokens,
                total_tokens = excluded.total_tokens, cached_input_tokens = excluded.cached_input_tokens,
                reasoning_output_tokens = excluded.reasoning_output_tokens
            WHERE excluded.total_tokens IS NOT NULL
                AND (token_usage.total_tokens IS NULL OR excluded.total_tokens >= token_usage.total_tokens);
            """;
        command.Parameters.AddWithValue("$provider", report.Provider);
        command.Parameters.AddWithValue("$scope", report.Scope);
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        command.Parameters.AddWithValue("$input", (object?)report.Usage?.InputTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$output", (object?)report.Usage?.OutputTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$total", (object?)report.Usage?.TotalTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$cached", (object?)report.Usage?.CachedInputTokens ?? DBNull.Value);
        command.Parameters.AddWithValue("$reasoning", (object?)report.Usage?.ReasoningOutputTokens ?? DBNull.Value);
        command.ExecuteNonQuery();
        if (report.Usage is not null && report.ResolvesScope is not null)
        {
            command.CommandText = "DELETE FROM token_usage WHERE provider = $provider AND scope = $resolved AND total_tokens IS NULL";
            command.Parameters.AddWithValue("$resolved", report.ResolvesScope);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public TokenUsageSnapshot Read()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(input_tokens),0), COALESCE(SUM(output_tokens),0), COALESCE(SUM(total_tokens),0),
                COALESCE(SUM(cached_input_tokens),0), COALESCE(SUM(reasoning_output_tokens),0),
                COUNT(*) - COUNT(total_tokens), MIN(observed_at) FROM token_usage
            """;
        using var reader = command.ExecuteReader();
        reader.Read();
        return new(new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)),
            reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetInt64(6));
    }
}
