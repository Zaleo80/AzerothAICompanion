namespace AzerothAICompanion.Core;

public sealed record PlayerMemoryReviewRow(string Id,string Scope,string Text,string Original,string Status,long CreatedAt,long ExpiresAt,string ProfileField);

/// <summary>Reviewable local edits use the same validated intent ledger as explicit Chat.</summary>
public static class PlayerMemoryReview
{
    public static List<PlayerMemoryReviewRow> Rows(CharacterState state,long now)
    {
        var current=PlayerMemory.Current(state,now).Select(entry=>entry.Id).ToHashSet();
        var replaced=state.PlayerMemory.Where(entry=>entry.Scope!="session"||PlayerMemory.Active(entry,state,now)).SelectMany(entry=>entry.Replaces).ToHashSet();
        var rows=state.PlayerNotes.Select(note=>new PlayerMemoryReviewRow("note:"+note.Id,"durable",note.Text,note.Text,
            replaced.Contains("note:"+note.Id)?"superseded":"active",note.CreatedAt,0,"")).ToList();
        if(state.Preferences.Playstyle is {} profile)
            rows.AddRange(PlayerMemory.ProfileFields.Select(field=>new PlayerMemoryReviewRow("profile:"+profile.SavedAt+":"+field,"durable",
                PlayerMemory.Field(profile,field),PlayerMemory.Field(profile,field),replaced.Contains("profile:"+profile.SavedAt+":"+field)?"superseded":"active",profile.SavedAt,0,field))
                .Where(row=>row.Text.Length>0));
        rows.AddRange(state.PlayerMemory.Select(entry=>new PlayerMemoryReviewRow(entry.Id,entry.Scope,entry.Text,entry.SourceText,
            current.Contains(entry.Id)?"active":entry.Scope=="retired"?"retired":entry.Status!="active"?entry.Status:entry.Scope=="session"?"expired":"superseded",entry.CreatedAt,entry.ExpiresAt,entry.ProfileField)));
        return rows;
    }
    public static CharacterState Preview(CharacterState state,string expected,PlayerMemoryChange change,long now,string requestId)
    {
        if(PlayerMemory.Fingerprint(state)!=expected)throw new ProtocolException("Memory changed while this review was open. Reopen the review before saving.");
        var (updated,notice)=PlayerMemory.Apply(state,state,new([change]),change.SourceQuote,requestId,now);
        if(ReferenceEquals(updated,state))throw new ProtocolException(notice.Length>0?notice:"No memory change was supplied.");
        return updated;
    }
}
