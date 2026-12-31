namespace AzerothAICompanion.Core;

public sealed record NavigationDisplayResult(NavigationPresentation Progression, NavigationPresentation? Chat,
    bool ShowingChat, string? ChatTitle, bool CanDrawProgression = false, bool CanDrawChat = false)
{
    public NavigationPresentation Active => ShowingChat && Chat is not null ? Chat : Progression;
}

/// <summary>Local route selection. Neither drawing nor restoring a route creates provider work.</summary>
public sealed class NavigationDisplay(bool useLocal = false) : IDisposable
{
    private readonly CorpseNavigation corpse = new();
    private readonly LocalNavigationSession local = new();
    private LocalNavigationSession localChat=new();
    public void RefreshLocal(string? characterId=null)
    {
        corpse.Reset();
        local.Refresh(drawPrevious:true);
        if(characterId is not null)requested.Add(characterId+":progression");
    }
    public void Dispose(){corpse.Dispose();local.Dispose();localChat.Dispose();}
    private readonly NavigationSession progression = new();
    private NavigationSession chat = new();
    private readonly Dictionary<string, (string Journey, bool Selected)> choices = [];
    private readonly Dictionary<string, ChatJourney> replayed = [];
    private readonly Dictionary<string, string?> latest = [];
    private readonly Dictionary<string, (string Client, string? Journey, NavigationPresentation Plan)> saved = [];
    private readonly Dictionary<string, string> drawn = [];
    private readonly Dictionary<string, string> revisions = [];
    private readonly HashSet<string> requested = [];
    private readonly NavigationArrivalDisplay progressionArrival = new(), chatArrival = new();

    private NavigationPresentation Present(CharacterState state, NavigationPresentation plan, PlayerMapSnapshot snapshot,
        long now, bool locationIsCurrent, bool isChat, out bool canDraw)
    {
        var key = state.CharacterId + (isChat ? ":chat" : ":progression");
        var client = SqliteKnowledgeStore.ClientKey(state) ?? "";
        var revision = System.Text.Json.JsonSerializer.Serialize(new { client, state.AssessedAt,
            Destinations = MainAdvice.DestinationKey(state), Journey = isChat ? state.ChatJourney?.Id : null, plan.Text, plan.Paths, plan.UpdatedAt,
            plan.LocalOnly, state.NavigationOptions.Enabled }, Protocol.Json);
        revisions[key] = revision;
        var journey = isChat ? state.ChatJourney?.Id : null;
        if (saved.TryGetValue(key, out var previous) && (previous.Client != client || previous.Journey != journey)) saved.Remove(key);
        if (plan.Paths.Count > 0 && (!plan.Retained || !saved.ContainsKey(key) || useLocal&&plan.LocalDirections)) saved[key] = (client, journey, plan);
        canDraw = state.NavigationOptions.Enabled && saved.TryGetValue(key, out var stored)
            && (!plan.DirectionsCurrent || string.IsNullOrWhiteSpace(plan.Text) || stored.Plan.Text == plan.Text);
        // Native retained paths come from a warm published route or an explicit local refresh.
        // A cold session still cannot draw historical geometry without that refresh.
        if(useLocal&&!isChat&&plan.Retained&&plan.LocalDirections&&plan.Paths.Count>0)drawn[key]=revision;
        if (canDraw && (!useLocal || plan.Paths.Count>0) && requested.Remove(key)) drawn[key] = revision;
        if (canDraw && drawn.GetValueOrDefault(key) == revision)
            return saved[key].Plan with { NextStop = null, CompletionKey = null, Hearthstone = null };

        // Keep the last published prose readable while its replacement is pending. Historical
        // geometry cannot establish arrival for the pending journey or erase its retained prose.
        if (plan.Retained)
            return plan with { Paths = [],
                NextStop = null, CompletionKey = null, Join = null, Hearthstone = null };
        var visible = (isChat ? chatArrival : progressionArrival).Apply(state, plan, snapshot, now, locationIsCurrent, journey);
        var arrived = plan.Paths.Count > 0 && visible.Paths.Count == 0;
        if (arrived)
            visible = visible with { Text = "", DirectionsCurrent = false };
        return visible;
    }

    public bool Replay(CharacterState state, ChatJourney journey, long now)
    {
        if (!ChatJourneys.Current(state, journey, now)) return false;
        latest[state.CharacterId] = state.ChatJourney?.Id;
        replayed[state.CharacterId] = journey;
        choices[state.CharacterId] = (journey.Id, true);
        requested.Add(state.CharacterId + ":chat");
        chat = new();
        localChat.Dispose();localChat=new();localChat.Refresh(drawPrevious:true);
        return true;
    }

    public void Select(string characterId, bool showChat)
    {
        var previous = choices.GetValueOrDefault(characterId);
        choices[characterId] = (previous.Journey, showChat);
        var key = characterId + (showChat ? ":chat" : ":progression");
        if (revisions.TryGetValue(key, out var revision)) drawn[key] = revision;
    }

    public NavigationDisplayResult Update(CharacterState? state, PlayerMapSnapshot snapshot, long now, bool locationIsCurrent = true,
        VisualLocationPacket? visual = null)
    {
        var resumed = false;
        if (state?.Preferences.IsBankAlt != true && corpse.Update(state, visual, now, out resumed) is { } recovery)
            return new(recovery, null, false, null);
        if (resumed && state is not null)
        {
            // Resume progression at the resurrection point without treating ghost travel as progress.
            local.Rebase();
            if (choices.TryGetValue(state.CharacterId, out var selected))
                choices[state.CharacterId] = (selected.Journey, false);
            drawn.Remove(state.CharacterId + ":progression");
        }
        if(state?.NavigationOptions.Enabled==false)
        {
            // Cancel native searches and clear drawn projections immediately, while retaining
            // the independent sourced itineraries in character state for a later explicit draw.
            local.Refresh();localChat.Refresh();chat.Update(state,snapshot,now,locationIsCurrent);
            foreach(var suffix in new[]{":progression",":chat"})
            {var key=state.CharacterId+suffix;saved.Remove(key);drawn.Remove(key);requested.Remove(key);}
            return new(progression.Update(state,snapshot,now,locationIsCurrent),null,false,null);
        }
        var bankWithoutRoute = state?.Preferences.IsBankAlt == true && string.IsNullOrWhiteSpace(RequestedSteps.Text(state));
        var plan = bankWithoutRoute ? new NavigationPresentation(NavigationRoute.Empty(""), [], "", [])
            : useLocal && RouteSources.Available(state) ? local.Update(state!,snapshot,now,locationIsCurrent) : state?.NavigationOptions.Enabled == true
            && NavigationScope.For(state, now, locationIsCurrent ? snapshot.MapId : null) == NavigationMapScope.SameMap
            ? NavigationScope.LocalPresentation() : progression.Update(state, snapshot, now, locationIsCurrent);
        if (state is null) return new(plan, null, false, null);
        var canDrawPlan = false;
        if (!bankWithoutRoute) plan = Present(state, plan, snapshot, now, locationIsCurrent, false, out canDrawPlan);
        if (latest.TryGetValue(state.CharacterId, out var seen) && seen != state.ChatJourney?.Id)
            replayed.Remove(state.CharacterId);
        latest[state.CharacterId] = state.ChatJourney?.Id;
        if (replayed.TryGetValue(state.CharacterId, out var restored))
            state = state with { ChatJourney = restored };
        var projection = ChatJourneys.Projection(state, now);
        if (projection is null)
        {
            chat = new();
            return new(plan, null, false, null, canDrawPlan);
        }
        var choice = choices.GetValueOrDefault(state.CharacterId);
        if (choice.Journey != state.ChatJourney!.Id)
        {
            choices[state.CharacterId] = choice = (state.ChatJourney.Id, !resumed);
            chat = new();
        }
        var manual = (useLocal&&RouteSources.Available(projection)?localChat.Update(projection,snapshot,now,locationIsCurrent):chat.Update(projection, snapshot, now, locationIsCurrent)) with
        {
            // These controls belong to progression. A Chat trip cannot complete its stops.
            NextStop = null, CompletionKey = null
        };
        if ((!useLocal||!RouteSources.Available(projection))&&!string.IsNullOrWhiteSpace(state.ChatJourney!.Directions))
            manual = manual with { Text = state.ChatJourney.Directions, DirectionsCurrent = true };
        else manual = manual with { Text = manual.Text.Replace("advice action", "journey stop", StringComparison.Ordinal) };
        manual = Present(projection, manual, snapshot, now, locationIsCurrent, true, out var canDrawChat);
        return new(plan, manual, choice.Selected, state.ChatJourney.Title, canDrawPlan, canDrawChat);
    }
}
