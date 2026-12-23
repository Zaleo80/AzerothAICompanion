using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

/// <summary>Removes the retired personal-pin table without touching character data or researched pins.</summary>
internal static class RetiredMapPins
{
    internal static void Clear(string directory)
    {
        var path = SqliteCharacterStore.DatabasePath(directory);
        if (!File.Exists(path)) return;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DROP TABLE IF EXISTS map_pins";
        command.ExecuteNonQuery();
    }
}
