using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ReleaseETests
{
    private static CharacterState State(string id, int level = 60)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update() with { CharacterId=id });
        state.Sections["character"]=new("available",1000,new(){["level"]=level,["maximumLevel"]=60,
            ["name"]=id,["classToken"]="MAGE",["faction"]="Alliance",["moneyCopper"]=140});
        return state;
    }

    [Fact]
    public void AccountFlagDoesNotCompletePersonalGoalOrAnotherCharacter()
    {
        var state=State("first");
        foreach(var kind in new[]{"AccountLegacy","LegacyChallenge"})
        {
            var id="objective:"+kind;
            state=PlayerObjectives.Apply(state,new("Create",id,new(kind,Description:"Private detail "+kind,
                Criteria:[new("challenge","Finish",kind){Target="99"}])
                {Journey=kind=="AccountLegacy"?"Account ambition":"Character"}),998);
            state=PlayerObjectives.Apply(state,new("Accept",id),999);
        }
        state.Sections["legacy"]=new("partial",1001,JsonNode.Parse("""
            {"challenges":[{"id":99,"name":"Credit","completed":true,"earnedByMe":false}]}
            """)!.AsObject());
        state=PlayerObjectives.Observe(state,[],"fixture",1002);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items[0].Status);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items[1].Status);
        var view=CompactAdviceContext.Objectives(state,1002);
        Assert.DoesNotContain("Private detail AccountLegacy",view.ToJsonString());
        Assert.Contains("Private detail LegacyChallenge",view.ToJsonString());
        Assert.Equal("Private detail AccountLegacy",state.Objectives.Items[0].Definition.Description);
        Assert.Empty(State("second").Objectives.Items);
    }

    [Fact]
    public void ComparisonNeverPoolsOrExportsAnotherCharactersInventory()
    {
        var state=State("owner");
        var other=State("other",22);
        other.Sections["inventory"]=new("partial",1001,JsonNode.Parse("""{"contents":[{"itemId":55,"stackCount":23}]}""")!.AsObject());
        other.Sections["professions"]=new("partial",1001,JsonNode.Parse("""{"observedSkillLines":[{"name":"Alternate skill","skillId":9,"rank":100}]}""")!.AsObject());
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var result=ProgressionOverview.Compare(state,other,55);
        Assert.Contains("carried 23",result);
        Assert.Contains("Alternate skill",result);
        Assert.Contains("carried unconfirmed",result);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.DoesNotContain("Alternate skill",JsonSerializer.Serialize(GameDataSnapshot.CharacterRecords(state,1002),Protocol.Json));
        Assert.Empty(StrategicResources.Capture(state,1002).CarriedItems);
        Assert.Throws<ProtocolException>(()=>ProgressionOverview.Compare(state,state));
    }

    [Theory]
    [InlineData(1,"Levelling")]
    [InlineData(59,"Levelling")]
    [InlineData(60,"End-game")]
    public void OverviewAndCombinedValueUseOneCharacter(int level,string phase)
    {
        var state=State("owner",level) with { Preferences=new(){GoalPreferences=new(){
            Goals=[new("g1","Collect",5000,true),new("g2","Develop",5000,true)]}}};
        Assert.Contains(phase,ProgressionOverview.Describe(state,1001));
        var option=new StrategicOpportunity("one","Collections","A",[],[],[],[new("g1",5000)],[],"Outcome",60,10,1,1,[],[],[],
            new("Model","fixture","Forever/1.60.1/71139",1000,2000,new string('a',64)));
        var shared=option with {Id="both",Domain="Reputation",Contributions=[new("g1",5000),new("g2",5000)]};
        Assert.Equal("both",StrategicOpportunities.Rank(state,[option,shared],1001)[0].OpportunityId);
        Assert.Equal(140,StrategicResources.Capture(state,1001).SpendableCopper);
    }

    [Fact]
    public void OverviewRequiresExplicitLocalComparisonAndSupportsOneCharacter()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                var state=State("owner");
                using var single=new ProgressionOverviewForm(state,()=>[state]);
                Assert.False(single.Controls.Find("CompareCharacters",true).Single().Enabled);
                using var form=new ProgressionOverviewForm(state,()=>[state,State("alternate")]);
                form.Show();
                var tabs=form.Controls.OfType<TabControl>().Single();
                tabs.SelectedIndex=1;
                var picker=(ComboBox)form.Controls.Find("ComparisonCharacter",true).Single();
                var output=form.Controls.Find("LocalComparison",true).Single();
                Assert.Equal(-1,picker.SelectedIndex);
                picker.SelectedIndex=0;
                Assert.DoesNotContain("alternate",output.Text);
                ((Button)form.Controls.Find("CompareCharacters",true).Single()).PerformClick();
                Assert.Contains("alternate",output.Text);
                form.Close();
                using var editor=new ActivityPlanForm(new(){Kind="Raid",Feedback="Learning"});
                editor.Show();
                Assert.True(editor.Visible);
                editor.Close();
            }
            catch(Exception e){error=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
