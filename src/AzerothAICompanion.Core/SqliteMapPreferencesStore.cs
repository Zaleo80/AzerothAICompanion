using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

public sealed record MapPreferences(Dictionary<string, bool> Categories, Dictionary<string, bool> Sources,
    bool FollowPlayer = true, int? MapId = null, MapViewSettings? View = null,
    bool AdviceMuted = false, MapArtworkPreference? LocalArtwork = null);

// An empty path uses a verified atlas from the configured installation.
public sealed record MapArtworkPreference(int MapId, string Path, bool ShowIllustration = true);

public sealed record MapViewSettings(int Left, int Top, int Width, int Height, string Monitor,
    int MonitorLeft, int MonitorTop, bool Maximized = false, bool FullScreen = false,
    double MapFraction = .64, string? SelectedTab = null, double ChatFraction = MapViewSettings.DefaultChatFraction,
    PanelLayout? Layout = null)
{
    public const double DefaultChatFraction = .28;
}

public enum WorkspacePane { Map, Advice, Chat }
public enum WorkspaceEdge { Right, Left, Top, Bottom }

// One pane spans an edge. The other two share the remaining space.
public sealed record PanelLayout(WorkspacePane Outer = WorkspacePane.Map, WorkspaceEdge Edge = WorkspaceEdge.Right,
    WorkspacePane First = WorkspacePane.Advice, double OuterFraction = .64,
    double SecondFraction = MapViewSettings.DefaultChatFraction, bool Parallel = false);

public sealed class SqliteMapPreferencesStore
{
    private readonly string connectionString;
    public SqliteMapPreferencesStore(string directory)
    {
        Directory.CreateDirectory(directory);
        connectionString = new SqliteConnectionStringBuilder { DataSource = SqliteCharacterStore.DatabasePath(directory) }.ToString();
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS map_preferences(character_id TEXT PRIMARY KEY, data TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }
    private SqliteConnection Open() { var connection = new SqliteConnection(connectionString); connection.Open(); return connection; }
    public MapPreferences? Read(string characterId)
    {
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM map_preferences WHERE character_id=$id"; command.Parameters.AddWithValue("$id", characterId);
        var value = command.ExecuteScalar() as string;
        try { return value is null ? null : JsonSerializer.Deserialize<MapPreferences>(value, Protocol.Json); }
        catch (JsonException) { return null; }
    }
    public void Save(string characterId, MapPreferences preferences)
    {
        if (string.IsNullOrWhiteSpace(characterId) || characterId.Length > 200) throw new ArgumentException("Invalid character preferences key.");
        using var connection = Open(); using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO map_preferences(character_id,data) VALUES($id,$data) ON CONFLICT(character_id) DO UPDATE SET data=$data";
        command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(preferences, Protocol.Json));
        command.ExecuteNonQuery();
    }
}
