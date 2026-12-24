using System.Drawing;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ChatJourneyTests
{
    private const string Source="https://example.com/sourced-roads";
    private static readonly long Now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
        {
            Advice=new(NextSteps:"1. Visit Progression destination.",Navigation:"Follow the progression journey."),
            Telemetry=new("available",Now,new(){["mapId"]=1432,["x"]=.2,["y"]=.3}),
            AssessedAt=Now, AssessedVersion=1, ProviderResponseId="original-provider", RequestsSinceRefresh=3,
            ConversationSchemaVersion=2,
            PlayerNotes=[new("goal",Now,"Keep progressing")]
        };
        state.Sections["character"].Data!["moneyCopper"]=10000;
        state.Sections["character"].Data!["faction"]="Alliance";
        var a=new NavigationNode("a","Start",1432,.2,.3,Source);
        var b=new NavigationNode("b","Chat destination",1432,.4,.3,Source);
        var c=new NavigationNode("c","Exit",1432,.7,.3,Source);
        var d=new NavigationNode("d","Arrival",1455,.2,.3,Source);
        var e=new NavigationNode("e","Progression destination",1455,.7,.3,Source);
        NavigationEdge Road(NavigationNode from,NavigationNode to)=>new(from.Id+to.Id,from.Id,to.Id,"Walk",100,0,"Any",[],
            [from.Position,to.Position],Source,"Sourced fixture road",true,GeometryKind:"Road");
        var graph=new NavigationNetwork(SqliteKnowledgeStore.ClientKey(state)!,Now-100,Now+1000,[a,b,c,d,e],
            [Road(a,b),Road(b,c),new("cross",c.Id,d.Id,"Transition",10,0,"Any",[],[],Source,"Sourced crossing",true),Road(d,e)],
            [new(1,e.Id)],[new("Road source",Source)],ReservedCopper:500,
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps),GoalFingerprint:NavigationNetworks.Goals(state));
        return state with{NavigationNetwork=graph,AssessedSections=new(state.Sections)};
    }
    private static ChatJourney Journey(CharacterState state,string id="chat-one")=>new(id,"Visit Chat destination",
        "1. Visit Chat destination.","Follow the road to Chat destination.",state.NavigationNetwork! with
        {Stops=[new(1,"b")],AdviceFingerprint=NavigationNetworks.Fingerprint("1. Visit Chat destination.")});

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitBankChatRouteWorksWithoutProgressionSteps(bool search)
    {
        var state = State() with { Preferences = new() { IsBankAlt = true }, Advice = new(Inventory:"Keep cloth.") };
        var journey = Journey(state);
        state = state with { NavigationNetwork = null };
        var response = new JsonObject {
            ["text"] = "", ["navigationAdvice"] = journey.Directions,
            ["sources"] = JsonSerializer.SerializeToNode(journey.Network.Sources,Protocol.Json),
            ["navigationNetwork"] = JsonSerializer.SerializeToNode(journey.Network,Protocol.Json)
        };
        var rpc = new ChatGptAdvisorTests.FakeRpc { IncludeStrategicReview = false, WebSearch = search, Response = response.ToJsonString() };
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "/nav Chat destination" };
        var answer = await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        var turn = Assert.Single(rpc.Calls,call => call.Method == "turn/start");
        Assert.NotNull(turn.Parameters["outputSchema"]!["properties"]!["navigationNetwork"]);
        Assert.Contains(journey.Directions,answer.Text);
        Assert.Null(answer.Advice);
        Assert.Empty(answer.StepEdits);
        if (!search)
        {
            Assert.Null(answer.ChatJourney);
            Assert.Contains("No verified route",answer.Text);
            return;
        }
        Assert.True(ChatJourneys.Accept(state,answer,Now+1));
        using var display = new NavigationDisplay();
        var shown = display.Update(state with { ChatJourney = answer.ChatJourney },PlayerMapSnapshot.From(state),Now+1);
        Assert.True(shown.ShowingChat);
        Assert.NotEmpty(shown.Active.Paths);
        Assert.Empty(shown.Progression.Paths);
    }

    [Fact]
    public void RequestedProgressionStepsStayOutsideIndependentChatRoutes()
    {
        var state = State() with { RequestedSteps = [new("requested:test","Pick up a parcel","Add it",Now,true,null,null)] };
        var journey = Journey(state);
        var parsed = ChatJourneys.Read(Response(journey),state,journey.Network.Sources,true,Now);
        Assert.NotNull(parsed);
        var projected = ChatJourneys.Projection(state with { ChatJourney = parsed },Now)!;
        Assert.Empty(projected.RequestedSteps);
        Assert.Equal(journey.Steps, RequestedSteps.Text(projected));
        Assert.Single(state.RequestedSteps);
    }

    [Fact]
    public void PrivateDungeonFloorAnnotationsCannotBePromotedIntoAnOutdoorJourney()
    {
        var state=State();var journey=Journey(state);
        Assert.True(ChatJourneys.Current(state,journey,Now));
        foreach(var origin in new[]{false,true})
        {
            var nodes=journey.Network.Nodes.Select(node=>origin?node with{OriginMapId=1_000_000_001}
                :node with{MapId=1_000_000_001}).ToList();
            Assert.False(ChatJourneys.Current(state,journey with{Network=journey.Network with{Nodes=nodes}},Now));
        }
    }

    [Fact]
    public void PreviousProgressionTextStaysReadableAndDrawRestoresGeometryWithoutMutatingState()
    {
        var state=State(); var display=new NavigationDisplay(); var snapshot=PlayerMapSnapshot.From(state);
        var original=display.Update(state,snapshot,Now); Assert.NotEmpty(original.Active.Paths);
        state=state with{PendingEvents=[new(state.SessionId,new(1,"equipment_changed","gear",Now+1))]};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var pending=display.Update(state,snapshot,Now+1);
        Assert.Empty(pending.Active.Paths); Assert.Equal(original.Active.Text, pending.Active.Text);
        Assert.True(pending.Active.Retained); Assert.Null(pending.Active.CompletionKey); Assert.True(pending.CanDrawProgression);
        display.Select(state.CharacterId,false);
        var restored=display.Update(state,snapshot,Now+1);
        Assert.Equal(original.Active.Paths,restored.Active.Paths); Assert.Null(restored.Active.CompletionKey);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        state=state with{NavigationOptions=state.NavigationOptions with{Enabled=false}};
        var disabled=display.Update(state,snapshot,Now+2);
        Assert.Empty(disabled.Active.Paths); Assert.False(disabled.CanDrawProgression);
    }

    [Fact]
    public void ChatArrivalClearsDirectionsAndPathUntilDrawRestoresThem()
    {
        var state=State(); state=state with{ChatJourney=Journey(state),
            MapObservation=new("available",Now,new(){["mapId"]=1432,
                ["worldSize"]=new JsonObject{["width"]=4000,["height"]=3000}})};
        var before=JsonSerializer.Serialize(state,Protocol.Json); var display=new NavigationDisplay();
        var snapshot=PlayerMapSnapshot.From(state);
        var previous=display.Update(state,snapshot,Now).Active;
        Assert.NotEmpty(previous.Paths);
        snapshot=snapshot with{Position=new(.4,.3)};
        var arrived=display.Update(state,snapshot,Now);
        Assert.Empty(arrived.Active.Paths); Assert.Empty(arrived.Active.Text); Assert.True(arrived.CanDrawChat);
        Assert.Empty(display.Update(state,snapshot with{Position=new(.2,.3)},Now).Active.Paths);
        var refreshed=state with{AssessedAt=Now+1,Advice=state.Advice with{NextSteps="1. Visit another progression destination."}};
        Assert.Empty(display.Update(refreshed,snapshot,Now).Active.Paths);
        display.Select(state.CharacterId,true);
        var restored=display.Update(state,snapshot,Now);
        Assert.NotEmpty(restored.Active.Paths); Assert.Equal(state.ChatJourney.Directions,restored.Active.Text);
        Assert.Null(restored.Active.CompletionKey); Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.True(display.Replay(state,state.ChatJourney,Now));
        Assert.NotEmpty(display.Update(state,snapshot,Now).Active.Paths);
    }

    [Fact]
    public void CompletingProgressionDoesNotRepublishSavedDirectionsAndCanStillDrawTheJourney()
    {
        var state=State(); var display=new NavigationDisplay(); var snapshot=PlayerMapSnapshot.From(state);
        var original=display.Update(state,snapshot,Now);
        var context=new NavigationAdviceContext(MainAdvice.DestinationKey(state),NavigationNetworks.Goals(state),
            SqliteKnowledgeStore.ClientKey(state)!,NavigationNetworks.Fingerprint(state.Advice.Navigation),Now,Now+1000,
            [new("Fixture",Source)],"fixture");
        state=state with{NavigationAdviceContext=context,
            NavigationOptions=state.NavigationOptions with{CompletedStops=[original.Active.CompletionKey!]}};
        var completed=display.Update(state,snapshot,Now);
        Assert.Empty(completed.Active.Paths); Assert.Empty(completed.Active.Text); Assert.True(completed.CanDrawProgression);
        var pending=state with{PendingEvents=[new(state.SessionId,new(1,"equipment_changed","gear",Now+1))]};
        var afterEvent=display.Update(pending,snapshot,Now+1).Active;
        Assert.Empty(afterEvent.Text);
        display.Update(state,snapshot,Now);
        display.Select(state.CharacterId,false);
        Assert.Equal(original.Active.Paths,display.Update(state,snapshot,Now).Active.Paths);
        // The same-map rule clears automatic drawing after arrival, while explicit drawing remains available.
        snapshot=snapshot with{MapId=1455,Position=new(.7,.3)};
        Assert.Empty(display.Update(state,snapshot,Now).Active.Paths);
        display.Select(state.CharacterId,false);
        Assert.NotEmpty(display.Update(state,snapshot,Now).Active.Paths);
    }

    [Fact]
    public void NewVerifiedDirectionsCannotDrawADifferentPreviousJourney()
    {
        var state=State();var display=new NavigationDisplay();var snapshot=PlayerMapSnapshot.From(state);
        var previous=display.Update(state,snapshot,Now).Active;
        Assert.NotEmpty(previous.Paths);
        state=state with{Advice=new(NextSteps:"1. Visit Another destination.",Navigation:"Follow the newly researched journey."),
            NavigationOptions=state.NavigationOptions with{CompletedStops=[previous.CompletionKey!]},
            AdviceMapPins=[new("new",1455,"Another destination","Landmark",.8,.4,"Fixture",Source,NextStep:true)]};
        var answer=new Recommendation("Done.",[new("Fixture",Source)],"fake",WebResearchPerformed:true,Advice:state.Advice);
        state=state with{NavigationAdviceContext=NavigationDirections.Capture(state,answer,"new-route",Now+1)};
        var current=display.Update(state,snapshot,Now+1);
        Assert.True(current.Active.DirectionsCurrent);Assert.Equal(state.Advice.Navigation,current.Active.Text);
        Assert.Empty(current.Active.Paths);Assert.Null(current.Active.CompletionKey);
        Assert.False(current.CanDrawProgression);
        display.Select(state.CharacterId,false);
        var restored=display.Update(state,snapshot,Now+1).Active;
        Assert.Empty(restored.Paths);Assert.Equal(state.Advice.Navigation,restored.Text);
    }
    private static JsonObject Response(ChatJourney journey,bool requested=true)=>new()
    {
        ["text"]="Follow the road to Chat destination.", ["sources"]=JsonSerializer.SerializeToNode(journey.Network.Sources,Protocol.Json),
        ["replaceMapPins"]=false,["mapPins"]=new JsonArray(),["chatRoute"]=new JsonObject
        {
            ["requested"]=requested,["title"]=journey.Title,["steps"]=journey.Steps,["directions"]=journey.Directions,
            ["network"]=JsonSerializer.SerializeToNode(journey.Network,Protocol.Json)
        }
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubscriptionParsesIndependentRoutesAndReusesExactCachedGeometryWithoutRenewingIt(bool search)
    {
        var state=State();var journey=Journey(state);
        state=state with{ConversationSchemaVersion=2,Conversation=[new("Earlier guidance","Earlier directions",Purpose:RequestPurpose.Chat,ChatJourney:journey)]};
        var reply = Response(journey);
        reply["researchCheck"] = search ? "Live" : "Cached";
        var rpc=new ChatGptAdvisorTests.FakeRpc{WebSearch=search,Response=reply.ToJsonString()};
        var update=ContextTests.Update() with{Purpose=RequestPurpose.Chat,Question="Guide me to Chat destination"};
        var answer=await new ChatGptAdvisor(rpc,"fixture","fixture").RecommendAsync(state,update,default);
        Assert.NotNull(answer.ChatJourney);Assert.Null(answer.Advice);Assert.Null(answer.NavigationNetwork);
        Assert.Equal(search,answer.WebResearchPerformed);
        Assert.True(ChatJourneys.Accept(state,answer,Now+1));
        if(!search)
        {
            var cached=NavigationReferences.PlanningContext(state,Now)!;
            Assert.Equal(cached.ResearchedAt,answer.ChatJourney.Network.ResearchedAt);
            Assert.Equal(cached.ExpiresAt,answer.ChatJourney.Network.ExpiresAt);
        }
        var schema=rpc.Calls.Single(call=>call.Method=="turn/start").Parameters["outputSchema"]!["properties"]!;
        Assert.NotNull(schema["chatRoute"]);Assert.Null(schema["nextSteps"]);Assert.Null(schema["navigationNetwork"]);
        Assert.DoesNotContain("chatRoute",answer.Text);
        var input=JsonNode.Parse(rpc.Calls.Single(call=>call.Method=="turn/start").Parameters["input"]![0]!["text"]!.ToString())!;
        Assert.Null(input["recentConversation"]![0]!["chatJourney"]);
        var instructions=rpc.Calls.Single(call=>call.Method=="thread/start").Parameters["baseInstructions"]!.ToString();
        if (EngineFixture.Official)
        {
            Assert.Contains("Never expose JSON, drawing commands",instructions);
        }
        Assert.Contains("EULA",instructions);
    }

    [Fact]
    public void MissingSearchCannotAuthorizeInventedGeometryAndDisabledOrInvalidRoutesHaveNoDrawAction()
    {
        var state=State();var journey=Journey(state);var sources=journey.Network.Sources;
        var response=Response(journey);
        response["chatRoute"]!["network"]!["edges"]![0]!["seconds"]=99;
        Assert.Null(ChatJourneys.Read(response,state,sources,false,Now));
        Assert.NotNull(ChatJourneys.Read(response,state,sources,true,Now));
        Assert.Null(ChatJourneys.Read(Response(journey,false),state,sources,true,Now));
        Assert.Null(ChatJourneys.Read(Response(journey),state with{NavigationOptions=new(Enabled:false)},sources,true,Now));
        Assert.Null(ChatJourneys.Read(Response(journey),state,[],true,Now));
        Assert.False(ChatJourneys.Current(state,journey with{Network=journey.Network with{ExpiresAt=Now}},Now));
        Assert.False(ChatJourneys.Current(state,journey with{Network=journey.Network with{ClientKey="other-build"}},Now));
        Assert.False(ChatJourneys.Current(state,journey with{Network=journey.Network with{Stops=[new(1,"b",123)]}},Now));
        Assert.False(ChatJourneys.Current(state,journey with{Steps="1. Go.\n3. Go."},Now));
        Assert.Null(ChatFormat.Schema(false)["properties"]!["chatRoute"]);
    }

    private sealed class Advisor : IAdvisor
    {
        public Recommendation Answer=new("Reply",[],"fixture");
        public int Calls;
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        {Calls++;return Task.FromResult(Answer);}
    }

    [Fact]
    public async Task ChatRoutePersistsWithItsReplyAndNeverReplacesPlanAcknowledgesEventsOrCreatesAutomaticWork()
    {
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-chat-journey-"+Guid.NewGuid());
        try
        {
            var original=State() with {PendingEvents=[new("session-1",new(2,"quest_accepted","quest",Now))]};
            var store=new SqliteCharacterStore(directory);await store.SaveAsync(original,default);
            var journey=Journey(original);
            var advisor=new Advisor{Answer=new("Here is your journey.",journey.Network.Sources,"chat",WebResearchPerformed:true,
                Advice:new(NextSteps:"Must be ignored"),NavigationNetwork:journey.Network,ChatJourney:journey)};
            var engine=new ObservationEngine(store,advisor,TimeProvider.System);
            var receipt=await engine.AskAsync(original.CharacterId,"Guide me to Chat destination",null,false,default,chat:true);
            var state=(await store.LoadAsync(original.CharacterId,default))!;
            Assert.Equal(journey,receipt.ChatJourney);
            Assert.Equal(journey.Id,state.ChatJourney!.Id);
            Assert.Equal(journey.Id,Assert.Single(state.Conversation).ChatJourney!.Id);
            Assert.Equal(JsonSerializer.Serialize(original.Advice,Protocol.Json),JsonSerializer.Serialize(state.Advice,Protocol.Json));
            Assert.Equal(JsonSerializer.Serialize(original.NavigationNetwork,Protocol.Json),JsonSerializer.Serialize(state.NavigationNetwork,Protocol.Json));
            Assert.Equal(JsonSerializer.Serialize(original.Plan,Protocol.Json),JsonSerializer.Serialize(state.Plan,Protocol.Json));
            Assert.Equal(original.PendingEvents,state.PendingEvents);
            Assert.Equal(original.AssessedAt,state.AssessedAt);Assert.Equal(original.ProviderResponseId,state.ProviderResponseId);
            Assert.Equal(original.RequestsSinceRefresh,state.RequestsSinceRefresh);Assert.Null(state.NavigationRefresh);
            advisor.Answer=new("Unrelated conversation",[],"chat-two");
            await engine.AskAsync(state.CharacterId,"Tell me about the story",null,false,default,chat:true);
            state=(await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId,default))!;
            Assert.Equal(journey.Id,state.ChatJourney!.Id);Assert.Equal(2,state.Conversation.Count);
            Assert.NotNull(state.Conversation[0].ChatJourney);Assert.Null(state.Conversation[1].ChatJourney);
            advisor.Answer=new("Progression directions refreshed.",[],"work",Advice:new(Navigation:"Updated progression directions."));
            await engine.AskAsync(state.CharacterId,NavigationRequests.Question,null,false,default);
            state=(await store.LoadAsync(state.CharacterId,default))!;
            Assert.Equal(journey.Id,state.ChatJourney!.Id);
        }
        finally {Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }

    [Fact]
    public void LocalRouteSwitchingAndReplayingEarlierChatNeverMutatesProgressionOrRenewsEvidence()
    {
        var state=State();var first=Journey(state);var second=Journey(state,"chat-two") with{Title="Another Chat trip"};
        state=state with{ChatJourney=first};
        var before=JsonSerializer.Serialize(state,Protocol.Json);var snapshot=PlayerMapSnapshot.From(state);
        var display=new NavigationDisplay();var result=display.Update(state,snapshot,Now);
        Assert.True(result.ShowingChat);Assert.NotEmpty(result.Active.Paths);Assert.Null(result.Active.CompletionKey);
        Assert.NotNull(result.Progression.CompletionKey);
        Assert.EndsWith("Chat destination",result.Active.Paths.Single(pin=>pin.RouteDestination).Name);
        display.Select(state.CharacterId,false);result=display.Update(state,snapshot,Now);
        Assert.False(result.ShowingChat);Assert.EndsWith("Progression destination",result.Active.Paths.Single(pin=>pin.RouteDestination).Name);
        display.Select(state.CharacterId,true);Assert.True(display.Update(state,snapshot,Now).ShowingChat);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        state=state with{ChatJourney=second};Assert.Equal(second.Title,display.Update(state,snapshot,Now).ChatTitle);
        Assert.True(display.Replay(state,first,Now));Assert.Equal(first.Title,display.Update(state,snapshot,Now).ChatTitle);
        display.Select(state.CharacterId,false);Assert.False(display.Update(state,snapshot,Now).ShowingChat);
        display.Select(state.CharacterId,true);Assert.Equal(first.Title,display.Update(state,snapshot,Now).ChatTitle);
        Assert.False(display.Replay(state,first,Now+1000));
        Assert.Null(display.Update(state,snapshot,Now+1000).Chat);
        Assert.Equal(first.Network.ExpiresAt,state.ChatJourney!.Network.ExpiresAt);
    }

    [Fact]
    public void NativeReplyTagAndNavigationButtonSwitchBothWaysWithoutDrawingCommandsInChat()
    {
        Exception? failure=null;
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-chat-route-ui-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var state=State();
                state=state with{NavigationAdviceContext=NavigationDirections.Capture(state,
                    new("Progression directions.",state.NavigationNetwork!.Sources,"fixture",true,Advice:state.Advice),"progression",Now)};
                var journey=Journey(state);
                var newer=journey with{Id="newer-chat",Title="Visit Exit",Steps="1. Visit Exit.",
                    Network=journey.Network with{Stops=[new(1,"c")],AdviceFingerprint=NavigationNetworks.Fingerprint("1. Visit Exit.")}};
                state=state with{ChatJourney=newer,Conversation=[
                    new("Guide me to Chat destination","Follow the road to Chat destination.",Purpose:RequestPurpose.Chat,ChatJourney:journey),
                    new("Guide me to Exit","Follow the road to Exit.",Purpose:RequestPurpose.Chat,ChatJourney:newer)]};
                var calls=0;
                using var view=new AdviceView(()=> (null,"Fixture"),(id,question,keep)=>{calls++;return Task.FromResult("work");},states:()=>[state],compact:true);
                using var map=new MapForm(()=>[state],directory,state.CharacterId,companion:view,useLocalRouting:false){Opacity=0,ShowInTaskbar=false};
                map.Show();view.SelectCharacter(state.CharacterId);Application.DoEvents();
                var text=Children(view).OfType<RichTextBox>().Single(box=>box.Name=="GeneralChat");
                Assert.DoesNotContain("chatRoute",text.Text);Assert.DoesNotContain("navigationNetwork",text.Text);
                Assert.DoesNotContain("Draw this",text.Text);
                Assert.DoesNotContain(Children(view).OfType<Button>(),button=>button.Name=="DrawChatRoute");
                var redraw=text.Text.IndexOf("Draw\u00a0on\u00a0map",StringComparison.Ordinal);
                Assert.True(redraw>=0);ChatEmojiTests.Click((ChatLogText)text,redraw+2);
                Assert.Contains(map.Canvas.Points,pin=>pin.RouteDestination && pin.Name.EndsWith("Chat destination"));
                map.ViewItem("Dock panel", "Map", "Left").PerformClick(); Application.DoEvents();
                Assert.Contains(map.Canvas.Points,pin=>pin.RouteDestination && pin.Name.EndsWith("Chat destination"));
                map.ViewItem("Reset layout").PerformClick(); Application.DoEvents();
                Assert.Contains(map.Canvas.Points,pin=>pin.RouteDestination && pin.Name.EndsWith("Chat destination"));
                Assert.DoesNotContain(Children(view).OfType<ComboBox>(), box=>box.Name=="NavigationRouteChoice");
                Assert.DoesNotContain(Children(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
                var drawProgression=Children(map).OfType<Button>().Single(button=>button.Name=="RefreshRoute");
                Assert.Equal("Refresh route locally",drawProgression.AccessibleName);
                var expectedRoads=state.NavigationNetwork!.Edges.Where(edge=>edge.Id is "ab" or "bc")
                    .Select(edge=>JsonSerializer.Serialize(edge.ShapePoints,Protocol.Json)).OrderBy(shape=>shape).ToList();
                void VerifyProgressionDrawing()
                {
                    var actualRoads=map.Canvas.Points.Where(pin=>pin.Category=="Route" && pin.Geometry=="Path")
                        .Select(pin=>JsonSerializer.Serialize(pin.ShapePoints,Protocol.Json)).OrderBy(shape=>shape).ToList();
                    Assert.Equal(expectedRoads,actualRoads);
                    Assert.Equal(0,calls);
                }
                drawProgression.PerformClick();
                VerifyProgressionDrawing();
                Assert.Contains(map.Canvas.Points,pin=>pin.Geometry=="Path" && pin.ShapePoints!.Any(point=>point.X==.7));
                Assert.DoesNotContain(map.Canvas.Points,pin=>pin.RouteDestination && pin.Name.EndsWith("Chat destination"));
                ChatEmojiTests.Click((ChatLogText)text,redraw+2);
                Assert.Contains(map.Canvas.Points,pin=>pin.RouteDestination && pin.Name.EndsWith("Chat destination"));
                Application.DoEvents();
                Assert.DoesNotContain(Children(view),control=>control.Name=="NavigationInstructions");
                drawProgression.PerformClick();
                VerifyProgressionDrawing();
                Assert.Contains(map.Canvas.Points,pin=>pin.Geometry=="Path" && pin.ShapePoints!.Any(point=>point.X==.7));
                Assert.Equal(0,calls);Assert.Equal("1. Visit Progression destination.",state.Advice.NextSteps);
                Assert.Empty(state.NavigationOptions.CompletedStops??[]);
                if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is {} preview)
                {
                    Directory.CreateDirectory(preview);using var bitmap=new Bitmap(map.Width,map.Height);
                    map.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));bitmap.Save(Path.Combine(preview,"chat-route-button.png"));
                    Application.DoEvents();map.DrawToBitmap(bitmap,new(Point.Empty,bitmap.Size));
                    bitmap.Save(Path.Combine(preview,"navigation-route-switch.png"));
                }
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    private static IEnumerable<Control> Children(Control parent)=>parent.Controls.Cast<Control>()
        .SelectMany(child=>new[]{child}.Concat(Children(child)));
}
