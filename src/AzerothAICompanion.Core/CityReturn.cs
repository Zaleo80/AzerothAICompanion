namespace AzerothAICompanion.Core;

// A unique city bind can identify the transfer before its landing is known.
// Keep it out of the costed graph. A new location supplies the next walk.
internal sealed record CityReturn(int Stop, int MapId, string City, NavigationNode Departure)
{
    internal string Title => $"Use Hearthstone → {City} if ready";
    internal string Instruction => Title+". Continue from your arrival position.";
    internal NavigationAbility Marker => new(Departure.MapId,Departure.Position,Title);

    internal static CityReturn? Find(CharacterState state,long now,int originMap,MapPoint origin,
        IReadOnlyList<LocalDestination> destinations,NavigationRoute route)
    {
        if (route.Legs.Any(l=>l.Edge.Mode=="Hearthstone") ||
            TravelNavigation.HearthstoneContext(state,now) is not
                {Owned:true,ItemId:not null,BindName:{} name,RemainingSeconds:0,CooldownStatus:"observed" or "retained"} stone)
            return null;
        var matches=NavigationLocations.ReferenceMaps(state).Where(m=>m.Kind=="City"
            && string.Equals(m.Name,name.Trim(),StringComparison.OrdinalIgnoreCase)
            && (stone.BindMapId==null || stone.BindMapId==m.MapId)).Take(2).ToList();
        if (matches.Count!=1) return null;
        var city=matches[0];
        for (int i=0;i<destinations.Count && i<=route.CompletedStops;i++)
        {
            int from=i==0?originMap:destinations[i-1].MapId;
            if (from==city.MapId || destinations[i].MapId!=city.MapId) continue;
            var point=i==0?origin:destinations[i-1].Position;
            var legs=route.Legs.Where(l=>l.AdviceStep==i+1).ToList();
            // Avoid recommending a cast over a short local walk or a known
            // faster transfer. Never attach a speculative duration to the inn.
            if (legs.Count!=0 && legs.Sum(l=>l.Edge.Seconds+l.WaitSeconds)<120) continue;
            var anchor=new NavigationNode("local:home-departure",i==0?"Your location":destinations[i-1].Name,
                from,point.X,point.Y,destinations[i].SourceUrl);
            return new(i+1,city.MapId,city.Name,anchor);
        }
        return null;
    }

    internal bool Ready(CharacterState state,long now) =>
        TravelNavigation.HearthstoneContext(state,now) is
            {Owned:true,ItemId:not null,BindName:{} name,RemainingSeconds:0,CooldownStatus:"observed" or "retained"} stone
        && (stone.BindMapId==null || stone.BindMapId==MapId)
        && string.Equals(name.Trim(),City,StringComparison.OrdinalIgnoreCase);
}
