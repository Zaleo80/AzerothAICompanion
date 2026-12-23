namespace AzerothAICompanion.Core;

public sealed record MapMarkerFrame(MapPoint? Position, double? Facing);

/// <summary>Presentation-only interpolation. Never predicts movement or changes an observed location.</summary>
public sealed class MapMarkerAnimation
{
    public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300);
    private MapMarkerFrame origin = new(null, null), target = new(null, null);
    private TimeSpan started;
    private int? mapId;
    public bool Active { get; private set; }

    public void SetTarget(MapPoint? position, double? facing, int? nextMapId, bool smooth, TimeSpan now)
    {
        var current = Read(now);
        var next = new MapMarkerFrame(position?.Valid == true ? position : null,
            facing is { } angle && double.IsFinite(angle) ? Normalize(angle) : null);
        if (next == target && mapId == nextMapId) { if (!smooth) Active = false; return; }
        var distanceSquared = current.Position is { } from && next.Position is { } to
            ? Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2) : double.PositiveInfinity;
        Active = smooth && mapId == nextMapId && distanceSquared <= .04 && current != next;
        mapId = nextMapId; origin = current; target = next; started = now;
    }
    public MapMarkerFrame Read(TimeSpan now)
    {
        if (!Active) return target;
        var progress = Math.Clamp((now - started).TotalMilliseconds / Duration.TotalMilliseconds, 0, 1);
        if (progress >= 1) { Active = false; return target; }
        var weight = progress * progress * (3 - 2 * progress);
        var from = origin.Position!; var to = target.Position!;
        var facing = origin.Facing is { } start && target.Facing is { } end
            ? Normalize(start + Math.IEEERemainder(end - start, Math.PI * 2) * weight) : target.Facing;
        return new(new(from.X + (to.X - from.X) * weight, from.Y + (to.Y - from.Y) * weight), facing);
    }
    private static double Normalize(double angle) => (angle % (Math.PI * 2) + Math.PI * 2) % (Math.PI * 2);
}
