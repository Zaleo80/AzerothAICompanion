using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed partial class SqliteKnowledgeStore
{
    private static void EnsureItems(Microsoft.Data.Sqlite.SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS research_items(client TEXT NOT NULL,item INTEGER NOT NULL,data TEXT NOT NULL,expires INTEGER NOT NULL,PRIMARY KEY(client,item))";
        command.ExecuteNonQuery();
    }
    public List<ItemReference> ReadItems(CharacterState state, long now)
    {
        var key = ClientKey(state); if (key is null) return [];
        using var db = Open(); EnsureItems(db); using var command = db.CreateCommand();
        command.CommandText = "SELECT data FROM research_items WHERE client=$client AND expires>$now ORDER BY expires DESC LIMIT 512";
        command.Parameters.AddWithValue("$client", key); command.Parameters.AddWithValue("$now", now);
        using var rows = command.ExecuteReader(); var result = new List<ItemReference>();
        while (rows.Read())
            try
            {
                if (JsonSerializer.Deserialize<ItemReference>(rows.GetString(0), Protocol.Json) is { } item && item.ClientKey == key
                    && item.ResearchedAt <= now && item.ExpiresAt > now && ItemReferences.TryId(item.SourceUrl, out var id, GameProduct.Retail(state)) && id == item.ItemId)
                    result.Add(item);
            }
            catch (JsonException) { }
        return result;
    }
    public void RecordItems(CharacterState state, IEnumerable<ItemReference> items, long now)
    {
        var key = ClientKey(state); if (key is null) return;
        using var db = Open(); EnsureItems(db); using var transaction = db.BeginTransaction();
        foreach (var item in items.Take(128))
        {
            if (item.ClientKey != key || item.ItemId <= 0 || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 250
                || item.ResearchedAt > now || item.ExpiresAt <= now || item.ExpiresAt > now + 7 * 86400
                || !ItemReferences.TryId(item.SourceUrl, out var id, GameProduct.Retail(state)) || id != item.ItemId) continue;
            using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "INSERT INTO research_items(client,item,data,expires) VALUES($client,$item,$data,$expires) ON CONFLICT(client,item) DO UPDATE SET data=$data,expires=$expires";
            command.Parameters.AddWithValue("$client", key); command.Parameters.AddWithValue("$item", item.ItemId);
            command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(item, Protocol.Json));
            command.Parameters.AddWithValue("$expires", item.ExpiresAt); command.ExecuteNonQuery();
        }
        using var prune = db.CreateCommand(); prune.Transaction = transaction;
        prune.CommandText = "DELETE FROM research_items WHERE expires<=$now; DELETE FROM research_items WHERE rowid NOT IN (SELECT rowid FROM research_items ORDER BY expires DESC LIMIT 4096)";
        prune.Parameters.AddWithValue("$now", now); prune.ExecuteNonQuery(); transaction.Commit();
    }
}
