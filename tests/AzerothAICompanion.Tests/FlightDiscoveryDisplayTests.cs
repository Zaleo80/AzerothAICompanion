using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class FlightDiscoveryDisplayTests
{
    [Fact]
    public void TheramoreFlightAppearsOnOverlappingBarrensArtworkWithoutChangingItsSource()
    {
        var state = State(false);
        var hierarchy = MapCatalog.Hierarchy(state);
        var barrens = MapCatalog.WorldMaps.Single(map => map.Id == 1413);
        var native = FlightReferences.MapPoints(1445).Single(p => p.Id == "flight:32");
        var display = MapCatalog.DisplayMap(barrens, hierarchy);
        var pin = Assert.Single(display.Points, p => p.Id == native.Id);
        Assert.Equal(1413, pin.MapId);
        Assert.InRange(pin.X, .704, .706);
        Assert.InRange(pin.Y, .804, .806);
        Assert.Equal(native with { MapId = 1413, X = pin.X, Y = pin.Y }, pin);
        Assert.DoesNotContain(barrens.Points, p => p.Id == native.Id);
        Assert.DoesNotContain(MapCatalog.DisplayMap(barrens, new([])).Points, p => p.Id == native.Id);
        Assert.True(MapRelevance.Includes(pin, state));
        state.Sections["character"].Data!["faction"] = "Horde";
        Assert.False(MapRelevance.Includes(pin, state));
    }

    [Fact]
    public void GryphonBesidePlayerRemainsClickableAndReturnsToAnchorAfterMovement()
    {
        using var canvas = new MapCanvas { Size = new(800, 600), Points = [Pin] };
        using var frame = new Bitmap(canvas.Width, canvas.Height);
        var anchor = canvas.IconPosition(Pin, canvas.Points);
        canvas.UpdatePlayer(new(Pin.X, Pin.Y), 0, Pin.MapId, false);
        canvas.DrawToBitmap(frame, canvas.ClientRectangle);
        var icon = canvas.IconPosition(Pin, canvas.Points);
        Assert.True(Math.Abs(icon.X - anchor.X) >= canvas.PoiIconSize / 2 + 19);
        Assert.Equal(Pin, canvas.HitTest(Point.Round(icon)));
        canvas.UpdatePlayer(new(.8, .8), 0, Pin.MapId, false);
        canvas.DrawToBitmap(frame, canvas.ClientRectangle);
        Assert.Equal(anchor, canvas.IconPosition(Pin, canvas.Points));
    }

    [Fact]
    public void FlightDetailsAndHoverKeepLocationAndLeaveBuildInCatalogue()
    {
        var catalogue = FlightReferences.Catalogue;
        var flight = catalogue.Flights.First(f => f.MapId.HasValue && f.X.HasValue && f.Y.HasValue && f.FlightMaster.Length > 0);
        var pin = FlightReferences.MapPoints(flight.MapId!.Value).Single(p => p.Id == flight.Id);
        var details = SelectedPoiContext.From(pin, null, 1000);
        Assert.Equal($"Flight master for {flight.Name}.", details.Action);
        var hover = MapPoiTooltip.Format(pin, null);
        Assert.Contains(details.Action, hover);
        Assert.DoesNotContain("Source build", hover);
        Assert.DoesNotContain("Public reference", hover);
        Assert.Equal(flight.CoordinateSourceUrl ?? flight.SourceUrl, pin.SourceUrl);
        Assert.False(string.IsNullOrWhiteSpace(catalogue.SourceBuild));
    }

    private static MapPoi Pin=>new("flight:8",1432,"Fixture flight master","Flight",.3,.5,"Forever reference · flight catalogue",
        "https://example.com/flight",Faction:"Alliance");
    private static CharacterState State(bool? unlearned,string evidence="TaxiWindow")
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        state.Sections["character"]=new("available",1000,new(){["faction"]="Alliance",["classToken"]="PALADIN"});
        return state with{TravelKnowledge=new(SqliteKnowledgeStore.ClientKey(state)!,
            [new(Pin.Id,Pin.Name,1432,unlearned,1000,evidence)],[]),
            Telemetry=new("available",1000,new(){["mapId"]=1432,["x"]=.3,["y"]=.4})};
    }

    [Theory]
    [InlineData(true,"TaxiWindow","UnlearnedGryphon","Flight point not yet learned")]
    [InlineData(true,"MapHint","UnlearnedGryphon","Flight point not yet learned")]
    [InlineData(false,"TaxiWindow","Gryphon","Flight point learned")]
    [InlineData(false,"TaxiQuote","Gryphon","Flight point learned")]
    [InlineData(false,"MapHint","UnknownGryphon","Flight point learning status unknown")]
    [InlineData(null,"MapHint","UnknownGryphon","Flight point learning status unknown")]
    public void MarkersHoverAndDetailsUseTheSameCharacterEvidence(bool? unlearned,string evidence,string symbol,string text)
    {
        var state=State(unlearned,evidence);var before=JsonSerializer.Serialize(state,Protocol.Json);
        var pin=Assert.Single(FlightDiscoveryDisplay.Project([Pin],state));
        Assert.Equal(Enum.Parse<MapPoiSymbol>(symbol),MapPoiIcons.SymbolFor(pin));
        Assert.Contains(text,MapPoiTooltip.Format(pin,state));Assert.Contains(text,SelectedPoiContext.From(pin,state,1001).Facts);
        Assert.Equal(Pin.Id,pin.Id);Assert.Equal(Pin.SourceUrl,pin.SourceUrl);Assert.Equal(Pin.X,pin.X);Assert.Equal(Pin.Y,pin.Y);
        Assert.Null(Pin.FlightUndiscovered);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(state.AutomaticAttempts);Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void RetainedLearningOverridesNewerPassiveUnlearnedHintsAndDetailsRefreshWithoutMutatingPins()
    {
        var state=State(false);var old=Assert.Single(FlightDiscoveryDisplay.Project([Pin],State(true)));
        state=state with{MapObservation=new("available",1100,new(){["mapId"]=1432,["layers"]=new JsonObject{["flights"]="available"},
            ["points"]=JsonSerializer.SerializeToNode(new[]{Pin with{FlightUndiscovered=true}},Protocol.Json)})};
        Assert.False(Assert.Single(FlightDiscoveryDisplay.Project([old],state)).FlightUndiscovered);
        Assert.Contains("Flight point learned",MapPoiTooltip.Format(old,state));
        Assert.Contains("Flight point learned",SelectedPoiContext.From(old,state,1101).Facts);
        Assert.True(old.FlightUndiscovered);Assert.Equal(1000,Assert.Single(state.TravelKnowledge!.Flights).ObservedAt);
    }

    [Theory]
    [InlineData("other-character")]
    [InlineData("missing-client")]
    [InlineData("different-client")]
    [InlineData("same-name")]
    public void UnknownOrInapplicableEvidenceNeverBecomesLearnedOrUnlearned(string invalid)
    {
        var state=State(true);var pin=Pin;
        if(invalid=="other-character")state=state with{CharacterId="other",TravelKnowledge=null};
        if(invalid=="missing-client")state.Sections.Remove("client");
        if(invalid=="different-client")state.Sections["client"].Data!["version"]="2.0.0";
        if(invalid=="same-name")pin=pin with{Id="different-flight"};
        Assert.Null(Assert.Single(FlightDiscoveryDisplay.Project([pin],state)).FlightUndiscovered);
        Assert.Null(FlightDiscoveryDisplay.Unlearned(Pin,null));
        Assert.Null(FlightDiscoveryDisplay.Unlearned(Pin with{CharacterId="other"},State(true)));
    }

    [Fact]
    public void LearnedAccessSurvivesCompatibleBuildChangesWithoutRenewingItsEvidence()
    {
        var state=State(false);state.Sections["client"].Data!["build"]="71427";
        Assert.False(Assert.Single(FlightDiscoveryDisplay.Project([Pin],state)).FlightUndiscovered);
        Assert.Equal(1000,Assert.Single(state.TravelKnowledge!.Flights).ObservedAt);
        var unlearned=State(true);unlearned.Sections["client"].Data!["build"]="71427";
        Assert.Null(Assert.Single(FlightDiscoveryDisplay.Project([Pin],unlearned)).FlightUndiscovered);
    }

    [Theory]
    [InlineData(true,"TaxiWindow")]
    [InlineData(true,"MapHint")]
    [InlineData(null,"TaxiWindow")]
    [InlineData(null,"MapHint")]
    [InlineData(false,"MapHint")]
    public void LaterObservationsCannotRevokeConfirmedLearning(bool? flag,string evidence)
    {
        var state=State(false);
        state.Sections["travel"]=new("available",1100,new(){["flights"]=JsonSerializer.SerializeToNode(
            new[]{new FlightObservation(Pin.Id,Pin.Name,1432,flag,1100,evidence)},Protocol.Json)});
        var merged=TravelEvidence.Merge(state);
        var flight=Assert.Single(merged.Flights);
        Assert.False(flight.Undiscovered);Assert.Equal("TaxiWindow",flight.Evidence);Assert.Equal(1000,flight.ObservedAt);
        Assert.False(Assert.Single(FlightDiscoveryDisplay.Project([Pin],state)).FlightUndiscovered);
        var restored=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state with{TravelKnowledge=merged},Protocol.Json),Protocol.Json)!;
        Assert.False(FlightDiscoveryDisplay.Unlearned(Pin,restored));
        Assert.Contains("Flight point learned",SelectedPoiContext.From(Pin,restored,1101).Facts);
    }

    [Fact]
    public void ReferenceMapMarkersRefreshTheirBadgesLocallyWhenTheFlightIsLearned()
    {
        Exception? failure=null;var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-flight-display-"+Guid.NewGuid());
        var thread=new Thread(()=>
        {
            try
            {
                var state=State(true);
                using var form=new MapForm(()=>[state],directory,state.CharacterId);
                var pin=Assert.Single(form.Canvas.Points,pin=>pin.Id==Pin.Id);
                Assert.True(pin.FlightUndiscovered);Assert.Equal(MapPoiSymbol.UnlearnedGryphon,MapPoiIcons.SymbolFor(pin));
                state=State(false);
                typeof(MapForm).GetMethod("RefreshMap",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                pin=Assert.Single(form.Canvas.Points,pin=>pin.Id==Pin.Id);
                Assert.False(pin.FlightUndiscovered);Assert.Equal(MapPoiSymbol.Gryphon,MapPoiIcons.SymbolFor(pin));
                state=state with{TravelKnowledge=null};
                typeof(MapForm).GetMethod("RefreshMap",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(form,null);
                pin=Assert.Single(form.Canvas.Points,pin=>pin.Id==Pin.Id);
                Assert.Null(pin.FlightUndiscovered);Assert.Equal(MapPoiSymbol.UnknownGryphon,MapPoiIcons.SymbolFor(pin));
                Assert.Empty(state.AutomaticAttempts);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        try{Assert.Null(failure);}
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
