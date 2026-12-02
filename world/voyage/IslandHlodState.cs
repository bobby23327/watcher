using Godot;

internal enum IslandVisualTier { None, Far, Mid, Near }

internal readonly record struct IslandHlodStatus(
    IslandVisualTier Desired, IslandVisualTier Displayed, bool NearReady, bool MidReady, bool FarReady,
    bool IsTransitioning, float MidCoverage);

internal readonly record struct IslandHlodAvailability(bool Near, bool Mid, bool Far)
{
    internal bool Contains(IslandVisualTier tier) => tier switch
    {
        IslandVisualTier.Near => Near,
        IslandVisualTier.Mid => Mid,
        IslandVisualTier.Far => Far,
        _ => false,
    };
}

internal sealed class IslandHlodState
{
    internal const float PromotePixels = 1.5f;
    internal const float DemotePixels = 1f;
    internal const float TransitionSeconds = 0.12f;

    internal IslandVisualTier Desired { get; private set; }
    internal IslandVisualTier Displayed { get; private set; }
    internal float MidCoverage { get; private set; }
    internal bool IsTransitioning => MidCoverage is > 0f and < 1f;

    internal void Select(float farError, float middleError, bool nearRequired, bool nearReady)
    {
        float nearThreshold = Desired == IslandVisualTier.Near ? DemotePixels : PromotePixels;
        float middleThreshold = Desired is IslandVisualTier.Mid or IslandVisualTier.Near ? DemotePixels : PromotePixels;
        if (nearRequired || (nearReady && middleError > nearThreshold))
            Desired = IslandVisualTier.Near;
        else
            Desired = farError > middleThreshold ? IslandVisualTier.Mid : IslandVisualTier.Far;
    }

    internal void Step(IslandHlodAvailability available, float seconds)
    {
        var target = Resolve(available);
        if (!ShouldBlend(available, target))
        {
            Commit(target);
            return;
        }
        float endpoint = target == IslandVisualTier.Mid ? 1f : 0f;
        MidCoverage = Mathf.MoveToward(MidCoverage, endpoint, seconds / TransitionSeconds);
        if (MidCoverage == endpoint) Commit(target);
    }

    internal bool NeedsPublication(IslandHlodAvailability available, float seconds)
    {
        var target = Resolve(available);
        if (!ShouldBlend(available, target))
            return target != IslandVisualTier.None && (target != Displayed || IsTransitioning);
        if (seconds == 0f) return false;
        float endpoint = target == IslandVisualTier.Mid ? 1f : 0f;
        return !IsTransitioning || Mathf.MoveToward(MidCoverage, endpoint, seconds / TransitionSeconds) == endpoint;
    }

    internal IslandHlodStatus Status(IslandHlodAvailability ready) =>
        new(Desired, Displayed, ready.Near, ready.Mid, ready.Far, IsTransitioning, MidCoverage);

    private IslandVisualTier Resolve(IslandHlodAvailability available)
    {
        if (available.Contains(Desired)) return Desired;
        if (available.Contains(Displayed)) return Displayed;
        if (available.Far) return IslandVisualTier.Far;
        if (available.Mid) return IslandVisualTier.Mid;
        return available.Near ? IslandVisualTier.Near : IslandVisualTier.None;
    }

    private bool ShouldBlend(IslandHlodAvailability ready, IslandVisualTier target) =>
        ready.Far && ready.Mid && IsProxy(Displayed) && IsProxy(target) && (target != Displayed || IsTransitioning);

    private static bool IsProxy(IslandVisualTier tier) => tier is IslandVisualTier.Mid or IslandVisualTier.Far;

    private void Commit(IslandVisualTier target)
    {
        Displayed = target;
        MidCoverage = target == IslandVisualTier.Mid ? 1f : 0f;
    }
}
