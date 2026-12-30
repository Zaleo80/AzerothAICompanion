using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

public sealed record ResearchKnowledge(string ClientKey, long ResearchedAt, long ExpiresAt, MapPoi Location,
    string Evidence = "Observed web research and matching citation; reference location, not a live sighting",
    string? OwnerCharacterId = null);

/// <summary>Sourced locations scoped to the requesting character and exact client/build.</summary>
public sealed partial class SqliteKnowledgeStore(string directory)
{
    internal IReadOnlyList<GameDataRecord> ReadQuestLeads(CharacterState state, long now) =>
        QuestLeadSources.Read(directory, state, now);
    public static string? ClientKey(CharacterState state)
    {
        var client=state.Sections.GetValueOrDefault("client");
        if(client is not {Status:"available",Data:{ } data}) return null;
        var flavor=data["flavor"]?.ToString(); var version=data["version"]?.ToString(); var build=data["build"]?.ToString();
        return GameProduct.Valid(state.CharacterId, data, state.Sections.GetValueOrDefault("character")?.Data)
            && !string.IsNullOrWhiteSpace(version) && !string.IsNullOrWhiteSpace(build)
            ? string.Join("/",flavor,version,build) : null;
    }
    private SqliteConnection Open()
    {
        Directory.CreateDirectory(directory);
        var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=SqliteCharacterStore.DatabasePath(directory),Pooling=false}.ToString());
        db.Open(); using var command=db.CreateCommand();
        command.CommandText="CREATE TABLE IF NOT EXISTS research_locations(client TEXT NOT NULL,subject TEXT NOT NULL,data TEXT NOT NULL,expires INTEGER NOT NULL,PRIMARY KEY(client,subject))";
        command.ExecuteNonQuery();
        // Keep the legacy shared table intact. Its rows have no reliable character ownership.
        command.CommandText="CREATE TABLE IF NOT EXISTS character_research_locations(character TEXT NOT NULL,client TEXT NOT NULL,subject TEXT NOT NULL,data TEXT NOT NULL,expires INTEGER NOT NULL,PRIMARY KEY(character,client,subject))";
        command.ExecuteNonQuery(); return db;
    }
    public List<ResearchKnowledge> Read(CharacterState state,long now)
    {
        var key=ClientKey(state); if(key is null) return [];
        using var db=Open(); using var command=db.CreateCommand();
        command.CommandText="SELECT data FROM character_research_locations WHERE character=$character AND client=$client AND expires>$now ORDER BY expires DESC LIMIT 256";
        command.Parameters.AddWithValue("$character",state.CharacterId);
        command.Parameters.AddWithValue("$client",key); command.Parameters.AddWithValue("$now",now);
        using var rows=command.ExecuteReader(); var result=new List<ResearchKnowledge>();
        while(rows.Read())
        {
            try { if(JsonSerializer.Deserialize<ResearchKnowledge>(rows.GetString(0),Protocol.Json) is { } entry
                && entry.OwnerCharacterId==state.CharacterId && entry.ClientKey==key && entry.Location.Valid
                && entry.ResearchedAt<=now && entry.ExpiresAt>now) result.Add(entry); }
            catch(JsonException) { /* A corrupt optional cache entry is not a game observation. */ }
        }
        // Recover legacy research only from this character's own cited receipts, without renewing it.
        return ResearchMapPins.Latest(result.Concat(CharacterResearch.Read(state)
            .Where(entry=>entry.ClientKey==key && entry.ResearchedAt<=now && entry.ExpiresAt>now))
            .Where(entry=>ResearchCoordinates.Accepts(state, entry.Location) && Uri.TryCreate(entry.Location.SourceUrl,UriKind.Absolute,out var source)
                && !GameProduct.ConflictingSource(source,GameProduct.Retail(state))));
    }
    public void Record(CharacterState state,Recommendation answer,long now)
    {
        var key=ClientKey(state);
        if(key is null || !answer.WebResearchPerformed || answer.MapPins is null) return;
        var cited=answer.Sources.Select(s=>s.Url).ToHashSet(StringComparer.Ordinal);
        using var db=Open(); using var transaction=db.BeginTransaction();
        foreach(var pin in answer.MapPins.Take(128))
        {
            if(!ResearchCoordinates.Accepts(state, pin) || pin.Personal || pin.CharacterId is not null || !cited.Contains(pin.SourceUrl??"")
                || !Uri.TryCreate(pin.SourceUrl,UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https")
                || GameProduct.ConflictingSource(uri,GameProduct.Retail(state))) continue;
            var entry=new ResearchKnowledge(key,now,now+7*86400,pin,OwnerCharacterId:state.CharacterId);
            using var command=db.CreateCommand(); command.Transaction=transaction;
            command.CommandText="INSERT INTO character_research_locations(character,client,subject,data,expires) VALUES($character,$client,$subject,$data,$expires) ON CONFLICT(character,client,subject) DO UPDATE SET data=$data,expires=$expires";
            command.Parameters.AddWithValue("$character",state.CharacterId);
            command.Parameters.AddWithValue("$client",key);
            command.Parameters.AddWithValue("$subject",JsonSerializer.Serialize(new{pin.QuestId,pin.MapId,pin.QuestPhase,pin.Name,pin.SourceUrl,pin.X,pin.Y,pin.Geometry},Protocol.Json));
            command.Parameters.AddWithValue("$data",JsonSerializer.Serialize(entry,Protocol.Json));
            command.Parameters.AddWithValue("$expires",entry.ExpiresAt); command.ExecuteNonQuery();
        }
        using var prune=db.CreateCommand(); prune.Transaction=transaction;
        prune.CommandText="DELETE FROM character_research_locations WHERE character=$character AND (expires<=$now OR rowid NOT IN (SELECT rowid FROM character_research_locations WHERE character=$character ORDER BY expires DESC LIMIT 2048))";
        prune.Parameters.AddWithValue("$character",state.CharacterId);
        prune.Parameters.AddWithValue("$now",now); prune.ExecuteNonQuery(); transaction.Commit();
    }
}

public sealed class ResearchCachingAdvisor(IAdvisor inner,SqliteKnowledgeStore store,TimeProvider clock) : IAdvisor, INavigationRepairPolicy
{
    public bool Available => inner.Available;
    public bool CanRepairNavigation(bool automatic) => inner is INavigationRepairPolicy policy && policy.CanRepairNavigation(automatic);
    public async Task<Recommendation> RecommendAsync(CharacterState context,ContextUpdate update,CancellationToken token)
    {
        if(context.CharacterId!=update.CharacterId) throw new ProtocolException("Character identity mismatch.");
        context=CharacterResearch.Separate(context);
        var now=clock.GetUtcNow().ToUnixTimeSeconds();
        try { context=context with {Research=store.Read(context,now), ItemReferences=store.ReadItems(context,now)}; }
        catch(Exception error) when(error is SqliteException or IOException or UnauthorizedAccessException) { }
        if(update.CharacterSetup is null && context.CharacterId!=ObservationEngine.GeneralChat
            && SqliteKnowledgeStore.ClientKey(context) is not null
            && (update.Purpose==RequestPurpose.Chat || !NavigationRequests.IsNavigationOnly(update.Question,context)))
        {
            try { context=context with {WorldFacts=store.ReadFacts(context,now), QuestLeads=store.ReadQuestLeads(context,now)}; }
            catch(Exception error) when(error is SqliteException or IOException or UnauthorizedAccessException) { }
        }
        var answer=await inner.RecommendAsync(context,update,token);
        if (update.CharacterSetup is not null) return answer;
        // Selection runs outside this advisor. Keep each draft's own local evidence
        // view before writing new research learned during the request to the store.
        if (update.Purpose == RequestPurpose.Assessment && (update.RevisionRequest is not null || answer.ReviewGaps.Length > 0
            || answer.Advice?.Itinerary?.Actions.Any(a => a.RequiresDestination && a.DestinationKeys.Count > 0) == true))
            answer = answer with { CapturedResearch = [..context.Research] };
        try
        {
            if (update.Purpose != RequestPurpose.Chat) store.Record(context,answer,now);
            store.RecordItems(context,ItemReferences.FromResearch(context,answer,now),now);
        }
        catch(Exception error) when(error is SqliteException or IOException or UnauthorizedAccessException) { }
        return answer;
    }
}
