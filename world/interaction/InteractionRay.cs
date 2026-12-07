using Godot;
using System;

internal sealed class InteractionRay
{
    [ThreadStatic] private static InteractionRay _scratch;
    private readonly PhysicsRayQueryParameters3D _query = new();
    private readonly Godot.Collections.Array<Rid> _exclude = new();
    private Rid _observer;

    internal static Godot.Collections.Dictionary Cast(PatrolPlayer player, Vector3 from, Vector3 to,
        bool hitFromInside, uint extraLayer = 0)
    {
        var scratch = _scratch ??= new();
        scratch.ExcludeObserver(player.GetRid());
        var query = scratch._query;
        query.From = from;
        query.To = to;
        query.CollisionMask = player.CollisionMask | extraLayer;
        query.HitFromInside = hitFromInside;
        return player.GetWorld3D().DirectSpaceState.IntersectRay(query);
    }

    private void ExcludeObserver(Rid observer)
    {
        if (_observer == observer) return;
        _observer = observer;
        _exclude.Clear();
        _exclude.Add(observer);
        _query.Exclude = _exclude;
    }
}
