using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Keeps a plotted journey stable between meaningful observations, including intermediate transport zones.</summary>
public sealed class NavigationSession
{
    private string? characterId,revision,clientKey;
    private string? restoreRevision;
    private int? originMap,transportDestination;
    private NavigationPresentation? plotted;
    private MapPoint? attemptedPosition;
    private readonly Dictionary<string, (string? Client, NavigationPresentation Plan)> published = [];
    private bool observedCarrier;
    private int? boardingMap,boardingDestination;

    public NavigationPresentation Update(CharacterState? state,PlayerMapSnapshot snapshot,long now,bool locationIsCurrent=true)
    {
        if(state is null || !state.NavigationOptions.Enabled || state.CharacterId == ObservationEngine.GeneralChat)
        { plotted=null;characterId=null;transportDestination=null;boardingMap=null;boardingDestination=null;observedCarrier=false;return NavigationPlanner.Build(state,snapshot,null,now); }
        var currentClient = SqliteKnowledgeStore.ClientKey(state);
        if(characterId!=state.CharacterId || clientKey!=currentClient)
        {plotted=null;attemptedPosition=null;restoreRevision=null;transportDestination=null;boardingMap=null;boardingDestination=null;observedCarrier=false;characterId=state.CharacterId;clientKey=currentClient;}
        NavigationPresentation Present(NavigationPresentation candidate)
        {
            candidate = NavigationDirections.Present(state, candidate, now);
            var client = SqliteKnowledgeStore.ClientKey(state);
            var hasPrevious = published.TryGetValue(state.CharacterId, out var previous) && previous.Client == client;
            if (hasPrevious && ReferenceEquals(candidate, previous.Plan)) return candidate;
            if (candidate.Complete || !hasPrevious && candidate.Paths.Count > 0)
            {
                // A first sourced prefix can be displayed when no complete journey has ever been
                // available. Once published, it too remains until a complete replacement is ready.
                published[state.CharacterId] = (client, candidate);
                return candidate;
            }
            // A completed directions result belongs to the current captured advice even when
            // its geometry is incomplete. Do not mix it with an older journey's hidden paths.
            if (candidate.DirectionsCurrent && !NavigationPlanner.AwaitingAssessment(state))
            {
                candidate = candidate.Retained ? candidate with { Retained = false } : candidate;
                published[state.CharacterId] = (client, candidate);
                return candidate;
            }
            if (!hasPrevious) return candidate;
            // This is a historical display, not a current arrival/completion or ability instruction.
            return NavigationDirections.Present(state, previous.Plan with
            {
                NextStop = null, CompletionKey = null, Hearthstone = null,
                NeedsResearch = candidate.NeedsResearch || previous.Plan.NeedsResearch, Complete = false, Retained = true,
                DirectionsCurrent = false
            }, now);
        }
        if (NavigationPlanner.AwaitingAssessment(state))
        {
            // After a restart there is no in-memory plot to retain. Rebuild historical display
            // geometry from the assessed baseline, never by treating pending context as assessed.
            var restore = JsonSerializer.Serialize(new { state.Version, state.AssessedAt, state.Advice.NextSteps,
                Goals = NavigationNetworks.Goals(state), state.NavigationNetwork?.ResearchedAt, state.NavigationNetwork?.UpdatedAt,
                state.NavigationNetwork?.ExpiresAt, Expired = state.NavigationNetwork?.ExpiresAt <= now,
                state.Telemetry?.ObservedAt }, Protocol.Json);
            if ((!published.TryGetValue(state.CharacterId, out var saved) || saved.Client != currentClient)
                && restoreRevision != restore)
            {
                restoreRevision = restore;
                if (RestorePrevious(state, now) is { Paths.Count: > 0 } previous)
                    published[state.CharacterId] = (currentClient, previous);
            }
            return Present(NavigationPlanner.Build(state, snapshot, null, now));
        }
        // An older SavedVariables fallback cannot establish a reverse walking/transport handoff.
        // Context changes can still invalidate a plan, but no expired visual coordinates are reused.
        // A positive final logout snapshot is a saved planning origin. It cannot establish
        // a live arrival, but closing the game must not erase the origin of its queued route.
        if(!locationIsCurrent && !PriorityScheduling.IsUnloadedSnapshot(state))
            snapshot=snapshot with{MapId=null,Position=null,Facing=null};
        bool Flag(string name) => (state.Telemetry is {Status:"available" or "partial"} telemetry
            && now-telemetry.ObservedAt is >=0 and <=180 && telemetry.Data?[name]?.ToString()=="true")
            || (state.Sections.GetValueOrDefault("travel") is {Status:"available" or "partial"} travel
            && now-travel.ObservedAt is >=0 and <=180 && travel.Data?["transport"]?[name]?.ToString()=="true");
        var carried=Flag("onTaxi") || Flag("inVehicle");
        if(carried) observedCarrier=true;
        var transfer=plotted?.Route.Legs.FirstOrDefault(l=>l.Edge.Mode is "Flight" or "Boat" or "Zeppelin" or "Tram");
        if(transfer is not null)
        {
            var destination=plotted!.Route.Legs.Last(l=>l.AdviceStep==transfer.AdviceStep).To.MapId;
            if(carried) transportDestination ??= destination;
            else if(transfer.Edge.Mode is "Boat" or "Zeppelin" or "Tram")
            {
                if(snapshot.MapId==transfer.From.MapId && snapshot.Position is { } point)
                {
                    if(NavigationNetworks.Distance(point,transfer.From.Position)<.02)
                    { boardingMap=transfer.From.MapId;boardingDestination=destination; }
                    else if(NavigationNetworks.Distance(point,transfer.From.Position)>.05)
                    { boardingMap=null;boardingDestination=null; }
                }
                if(boardingMap is not null && snapshot.MapId is not null && snapshot.MapId!=boardingMap) transportDestination ??= boardingDestination;
            }
        }
        if(transportDestination is not null)
        {
            if(carried || snapshot.MapId!=transportDestination || !observedCarrier && !Flag("moving"))
                return Present(plotted ?? NavigationPlanner.Build(state,snapshot,null,now));
            transportDestination=null;
            boardingMap=null;boardingDestination=null;
            observedCarrier=false;
            plotted=null; // Supported movement in the destination area permits the arrival handoff.
        }
        var major=state.History.LastOrDefault(h=>h.Event.Kind is not ("zone_changed" or "position_changed" or "coordinates_changed" or "telemetry"));
        var learned=TravelEvidence.Merge(state).Flights.Where(f=>f.Undiscovered is not null).OrderBy(f=>f.Id)
            .Select(f=>new{f.Id,f.Undiscovered});
        var fares=TravelEvidence.CurrentFares(state,now).OrderBy(f=>f.From).ThenBy(f=>f.To)
            .Select(f=>new{f.From,f.To,f.CostCopper});
        var stone=TravelNavigation.HearthstoneContext(state,now);
        var ceiling=TravelNavigation.PlanningContext(state).MoneyCopper ?? 0;
        var current=JsonSerializer.Serialize(new{state.AssessedAt,advice=MainAdvice.DestinationKey(state),state.NavigationNetwork?.ResearchedAt,state.NavigationNetwork?.UpdatedAt,
            referenceExpiry=NavigationReferences.For(state,now)?.ExpiresAt,
            state.NavigationNetwork?.ExpiresAt,expired=state.NavigationNetwork?.ExpiresAt<=now,goals=NavigationNetworks.Goals(state),state.NavigationOptions.CompletedStops,
            major?.SessionId,major?.Event.Sequence,learned,fares,
            budget=ceiling, hearthstone=new{stone.BindName,stone.BindMapId,stone.ItemId,stone.Owned,stone.ReadyAt,stone.CooldownStatus,
                Ready=stone.RemainingSeconds==0}},Protocol.Json);
        var remaining=Math.Max(0,ceiling-(state.NavigationNetwork?.ReservedCopper ?? 0));
        var becameUnaffordable=!carried && plotted?.Route.KnownCostCopper>remaining;
        if(plotted is null || current!=revision || becameUnaffordable || !carried && snapshot.MapId is not null && originMap!=snapshot.MapId
            || !carried && plotted.Paths.Count == 0 && snapshot.Position is not null && snapshot.Position != attemptedPosition)
        {
            plotted=NavigationDirections.Present(state,NavigationPlanner.Build(state,snapshot,null,now),now);revision=current;originMap=snapshot.MapId;
            attemptedPosition=snapshot.Position;
            boardingMap=null;boardingDestination=null;
        }
        return Present(plotted);
    }

    private static NavigationPresentation? RestorePrevious(CharacterState state, long now)
    {
        if (state.AssessedAt <= 0 || state.AssessedSections.Count == 0 || string.IsNullOrWhiteSpace(RequestedSteps.Text(state))) return null;
        var historical = state with { Sections = state.AssessedSections, PendingEvents = [], PriorityNotice = null, QuestContextRevision = 0, UncertainBatchId = null };
        var client = SqliteKnowledgeStore.ClientKey(state);
        if (client is null || SqliteKnowledgeStore.ClientKey(historical) != client) return null;
        historical = ObjectivePlanner.Refresh(historical, now);
        // Only timestamped persisted observations may seed a historical route. The caller's
        // decoded visual snapshot must not become a retained historical start position.
        var previous = NavigationPlanner.Build(historical, PlayerMapSnapshot.From(state), null, now);
        if (previous.Paths.Count == 0) return null;
        var savedDirections = state.Advice.Navigation.Trim();
        return previous with { Text = savedDirections.Length > 0 ? savedDirections : previous.Text,
            LocalDirections = savedDirections.Length == 0 && previous.LocalDirections };
    }
}
