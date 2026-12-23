using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PlayerMemoryReviewTests
{
    private sealed class NeverAdvisor:IAdvisor
    {public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)=>throw new InvalidOperationException("Local review must not request AI.");}
    [Fact]
    public async Task PreviewCorrectionRetirementAndRestartPreserveSettingsEvidenceAndItinerary()
    {
        var directory=Path.Combine(Path.GetTempPath(),"local-memory-"+Guid.NewGuid().ToString("N"));
        try
        {
            var state=ContextMerger.Apply(null,ContextTests.Update()) with{PlayerNotes=[new("old",900,"I prefer short sessions.")],Advice=new(NextSteps:"1. Keep this plan.")};
            var store=new SqliteCharacterStore(directory);await store.SaveAsync(state,default);
            var engine=new ObservationEngine(store,new NeverAdvisor(),TimeProvider.System);
            const string text="I prefer exploring at a relaxed pace.";
            var change=new PlayerMemoryChange("remember","durable","Playstyle",text,text,"",["note:old"]);
            var preview=PlayerMemoryReview.Preview(state,PlayerMemory.Fingerprint(state),change,1001,"preview");
            Assert.Equal(text,Assert.Single(PlayerMemory.Current(preview,1001)).Text);Assert.Empty(state.PlayerMemory);
            var saved=await engine.SaveMemoryReviewAsync(state.CharacterId,PlayerMemory.Fingerprint(state),change,default);
            Assert.Equal(state.Advice,saved.Advice);Assert.Equal(state.Preferences,saved.Preferences);
            Assert.Equal(JsonSerializer.Serialize(state.Sections,Protocol.Json),JsonSerializer.Serialize(saved.Sections,Protocol.Json));Assert.Equal(state.PendingEvents,saved.PendingEvents);
            await Assert.ThrowsAsync<ProtocolException>(()=>engine.SaveMemoryReviewAsync(state.CharacterId,PlayerMemory.Fingerprint(state),change,default));
            var restored=(await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId,default))!;
            Assert.Contains(PlayerMemoryReview.Rows(restored,DateTimeOffset.UtcNow.ToUnixTimeSeconds()),row=>row.Id=="note:old"&&row.Status=="superseded"&&row.Original=="I prefer short sessions.");
            var id=Assert.Single(restored.PlayerMemory).Id;const string retire="Retire this intention.";
            var retired=await engine.SaveMemoryReviewAsync(state.CharacterId,PlayerMemory.Fingerprint(restored),new("retire","durable","", "",retire,"",[id]),default);
            Assert.Empty(PlayerMemory.Current(retired,DateTimeOffset.UtcNow.ToUnixTimeSeconds()));Assert.Equal(state.Advice,retired.Advice);
        }
        finally{if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public void ActualReviewButtonsRequirePreviewAndCancelDoesNotApplyChanges()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{PlayerNotes=[new("old",900,"Old wish")]};
        using var dialog=new PlayerMemoryReviewForm(state);dialog.Show();
        Assert.False(dialog.SaveButton.Enabled);dialog.Correction.Text="New wish";dialog.PreviewButton.PerformClick();
        Assert.True(dialog.SaveButton.Enabled);Assert.Equal("New wish",dialog.Change!.Text);Assert.Empty(state.PlayerMemory);
        var preview=dialog.Controls.Find("EffectiveMemoryPreview",true).Single().Text;
        Assert.Contains("Current wishes and goals",preview);Assert.Contains("New wish",preview);Assert.DoesNotContain("local-preview",preview);Assert.DoesNotContain("\"references\"",preview);
        dialog.Correction.Text="Changed again";Assert.False(dialog.SaveButton.Enabled);Assert.Null(dialog.Change);dialog.Close();Assert.Empty(state.PlayerMemory);
    }
}
