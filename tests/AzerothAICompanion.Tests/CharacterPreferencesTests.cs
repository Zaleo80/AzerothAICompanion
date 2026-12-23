using AzerothAICompanion.Core;
using AzerothAICompanion.Bridge;
using System.Text.Json;
using System.Windows.Forms;

namespace AzerothAICompanion.Tests;

public sealed class CharacterPreferencesTests
{
    private sealed class Advisor : IAdvisor
    {
        internal readonly TaskCompletionSource Started=new();
        internal readonly TaskCompletionSource Finish=new();
        internal CharacterState? Captured;
        public async Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        {Captured=state; Started.SetResult(); await Finish.Task; return new("Done",[],"fake");}
    }
    [Fact]
    public async Task CharacterPreferencesSurviveRestartAndConcurrentReplyWithoutChangingCapturedContextOrOtherCharacters()
    {
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-prefs-"+Guid.NewGuid());
        try
        {
            var store=new SqliteCharacterStore(directory); var advisor=new Advisor();
            await store.SaveAsync(new(){CharacterId="one",SessionId="desktop"},default);
            await store.SaveAsync(new(){CharacterId="two",SessionId="desktop"},default);
            var engine=new ObservationEngine(store,advisor,TimeProvider.System);
            var question=engine.AskAsync("one","Hello",null,false,default); await advisor.Started.Task;
            var preferences=new CharacterPreferences(SoloRole:"Damage",GroupRole:"Healer",GroupMode:"Group")
                {Playstyle=new(Goals:"Learn to heal",PaceAndStory:"Keep meaningful lore")};
            await engine.SavePreferencesAsync("one",preferences,default);
            Assert.Equal("Unspecified",advisor.Captured!.Preferences.SoloRole);
            Assert.Equal("Unspecified",advisor.Captured.Preferences.GroupRole);
            Assert.Null(advisor.Captured.Preferences.Playstyle);
            advisor.Finish.SetResult(); await question;
            var restarted=new SqliteCharacterStore(directory);
            Assert.Equal("Damage",(await restarted.LoadAsync("one",default))!.Preferences.SoloRole);
            Assert.Equal("Healer",(await restarted.LoadAsync("one",default))!.Preferences.GroupRole);
            var restoredProfile=(await restarted.LoadAsync("one",default))!.Preferences.Playstyle!;
            Assert.Equal(preferences.Playstyle,restoredProfile with {SavedAt=0}); Assert.True(restoredProfile.SavedAt>0);
            Assert.Null((await restarted.LoadAsync("two",default))!.Preferences.Playstyle);
            Assert.Equal("Unspecified",(await restarted.LoadAsync("two",default))!.Preferences.SoloRole);
            Assert.Equal("Unspecified",(await restarted.LoadAsync("two",default))!.Preferences.GroupRole);
            var completed = (await restarted.LoadAsync("one",default))!;
            Assert.Empty(completed.Conversation);
            Assert.Single(completed.BackgroundConversation);
        }
        finally {if(Directory.Exists(directory)) Directory.Delete(directory,true);}
    }

    [Fact]
    public void LegacySharedRoleMigratesToBothRolesAndOnlyExplicitRolesAreSerialized()
    {
        var preferences=JsonSerializer.Deserialize<CharacterPreferences>("""
            {"role":"Healer","groupMode":"Group","spendingLimitCopper":2000,
             "sessionMinutes":45,"professionPriorities":["Blacksmithing"]}
            """,Protocol.Json)!;
        preferences.Validate();
        Assert.Equal("Healer",preferences.SoloRole);
        Assert.Equal("Healer",preferences.GroupRole);
        Assert.Equal("Group",preferences.GroupMode);
        var updated=preferences with {SoloRole="Damage",GroupRole="Unspecified"};
        using var document=JsonDocument.Parse(JsonSerializer.Serialize(updated,Protocol.Json));
        Assert.False(document.RootElement.TryGetProperty("role",out _));
        Assert.False(document.RootElement.TryGetProperty("sessionMinutes",out _));
        Assert.False(document.RootElement.TryGetProperty("professionPriorities",out _));
        Assert.False(document.RootElement.TryGetProperty("spendingLimitCopper",out _));
        Assert.Equal(updated,JsonSerializer.Deserialize<CharacterPreferences>(document.RootElement.GetRawText(),Protocol.Json));
        Assert.Throws<ProtocolException>(()=>(updated with {SoloRole="invalid"}).Validate());
        Assert.Throws<ProtocolException>(()=>(updated with {GroupRole="invalid"}).Validate());
    }

    [Fact]
    public void DialogSavesIndependentSoloAndGroupRoles()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                using var dialog=new CharacterPreferencesDialog(new(){CharacterId="test",Preferences=new(
                    SoloRole:"Damage",GroupRole:"Healer",GroupMode:"Group")
                    {Playstyle=new(Goals:"Keep my original words")}})
                    {Opacity=0,ShowInTaskbar=false};
                dialog.Show(); dialog.PerformLayout();
                var layout=dialog.Controls.OfType<TableLayoutPanel>().Single();
                ComboBox Role(string label)
                {
                    var row=layout.GetRow(layout.Controls.OfType<Label>().Single(control=>control.Text==label));
                    return (ComboBox)layout.GetControlFromPosition(1,row)!;
                }
                var solo=Role("Preferred solo role"); var group=Role("Preferred group role");
                Assert.Equal("Damage",solo.Text); Assert.Equal("Healer",group.Text);
                solo.SelectedItem="Tank"; Assert.Equal("Healer",group.Text);
                group.SelectedItem="Damage";
                dialog.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>().Single(b=>b.Text=="Save").PerformClick();
                Assert.Equal(DialogResult.OK,dialog.DialogResult);
                Assert.Equal("Tank",dialog.Value.SoloRole); Assert.Equal("Damage",dialog.Value.GroupRole);
                Assert.Equal("Group",dialog.Value.GroupMode);
                Assert.Single(layout.Controls.OfType<NumericUpDown>());
                Assert.DoesNotContain(layout.Controls.OfType<Label>(),label=>label.Text.Contains("spending",StringComparison.OrdinalIgnoreCase));
                Assert.Equal("Keep my original words",dialog.Value.Playstyle!.Goals);
            }
            catch(Exception error) {failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }
}
