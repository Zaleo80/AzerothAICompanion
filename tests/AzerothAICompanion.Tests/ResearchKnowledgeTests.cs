using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ResearchKnowledgeTests
{
    [Fact]
    public void CacheRequiresObservedSearchAndMatchingCitationAndIsIsolatedByBuildAndExpiry()
    {
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-knowledge-"+Guid.NewGuid());
        var state=new CharacterState { CharacterId="Player-test",Sections=new()
            { ["client"]=new("available",1000,JsonNode.Parse("""{"flavor":"Forever","version":"1.60.1","build":"71139"}""")!.AsObject()) }};
        var pin=new MapPoi("research",1432,"Objective","Quest",.4,.5,"Source","https://example.org/quest/1",QuestId:1);
        var recommendation=new Recommendation("Reply",[new("Source",pin.SourceUrl!)],"fake",MapPins:[pin]);
        try
        {
            var cache=new SqliteKnowledgeStore(directory);
            cache.Record(state,recommendation,1000); Assert.Empty(cache.Read(state,1001));
            cache.Record(state,recommendation with {WebResearchPerformed=true,Sources=[]},1000); Assert.Empty(cache.Read(state,1001));
            cache.Record(state,recommendation with {WebResearchPerformed=true},1000);
            var restored=new SqliteKnowledgeStore(directory).Read(state,1001);
            Assert.Equal(pin,Assert.Single(restored).Location);
            Assert.Empty(cache.Read(state,1000+7*86400));
            var newer=state with {Sections=new(state.Sections)};
            newer.Sections["client"]=new("available",1000,JsonNode.Parse("""{"flavor":"Forever","version":"1.60.1","build":"99999"}""")!.AsObject());
            Assert.Empty(cache.Read(newer,1001));
            cache.Record(newer,recommendation with {WebResearchPerformed=true,MapPins=[pin with {Personal=true}]},1000);
            Assert.Empty(cache.Read(newer,1001));
        }
        finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
    }
}
