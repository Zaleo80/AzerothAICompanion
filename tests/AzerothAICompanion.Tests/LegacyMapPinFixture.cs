using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Tests;

internal static class LegacyMapPinFixture
{
    internal static void Seed(string directory)
    {
        Directory.CreateDirectory(directory);
        using var connection = Open(directory);
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE map_pins (id TEXT PRIMARY KEY, map_id INTEGER NOT NULL, data TEXT NOT NULL);
            INSERT INTO map_pins VALUES ('old-city',1455,'{}'),('old-zone',1432,'{}');
            """;
        command.ExecuteNonQuery();
    }
    internal static bool TableExists(string directory)
    {
        using var connection = Open(directory);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='map_pins'";
        return (long)command.ExecuteScalar()! > 0;
    }
    private static SqliteConnection Open(string directory)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "AzerothAICompanion.db"), Pooling = false }.ToString());
        connection.Open(); return connection;
    }
}
