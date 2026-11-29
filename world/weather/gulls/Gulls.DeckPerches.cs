using Godot;
using System;
using Activity = Watcher.Domain.Environment.GullActivity;
using static GullHabitat;

public partial class Gulls
{
    private const float MaxGullLandingSpeed = 0.65f;
    private const float LaunchDepartureSpeed = 0.90f;
    private const float HornAlarmRadius = 24f;
    private const float BoatAlarmSeconds = 0.12f;
    private const float HornReactionSeconds = 0.10f;
    private const float StartledRetrySeconds = 8f;
    private const float HarbourApproachRange = 76f;
    private const int NoBird = -1;
    private GullPerch _bowPerch, _buoyPerch;
    private Func<float> _launchSpeed;
    private float _sampledLaunchSpeed;
    private int _bowApproach = NoBird, _buoyApproach = NoBird;

    internal void BindLaunchPerch(Marker3D bow, Func<float> speed)
    {
        ArgumentNullException.ThrowIfNull(bow);
        ArgumentNullException.ThrowIfNull(speed);
        _launchSpeed = speed;
        _bowPerch = new(bow, Vector3.Zero, Vector3.Forward, GullSupport.Rail, Tilts: true);
    }

    internal void BindBuoyPerch(Node3D floatingHull)
    {
        ArgumentNullException.ThrowIfNull(floatingHull);
        var cap = floatingHull.GetNode<CollisionShape3D>("GlassSleeve");
        if (cap.Shape is not CylinderShape3D sleeve)
            throw new InvalidOperationException("The buoy perch requires the cylindrical beacon sleeve.");
        _buoyPerch = new(cap, Vector3.Up * (sleeve.Height * 0.5f), Vector3.Back, GullSupport.Rail, Tilts: true);
    }

    internal void StartleNearHorn(Vector3 source)
    {
        if (!source.IsFinite()) throw new ArgumentOutOfRangeException(nameof(source));
        if (!_spawned) return;
        foreach (ref var bird in _birds.AsSpan())
        {
            if (bird.Mode is not (Activity.Perched or Activity.Settling or Activity.Entering or Activity.Landing)) continue;
            var offset = bird.Position - source;
            if (offset.LengthSquared() > HornAlarmRadius * HornAlarmRadius) continue;
            float delay = HornReactionSeconds + offset.Length() / StormThunder.SoundSpeed;
            if (bird.AlarmIn <= delay) continue;
            bird.AlarmAway = Flat(offset).Normalized();
            ScheduleAlarm(ref bird, delay);
        }
    }

    internal void Rebase(Vector3 shift)
    {
        if (!_spawned || shift == Vector3.Zero) return;
        foreach (ref var bird in _birds.AsSpan())
        {
            bird.Position += shift;
            if (bird.LaunchDirection != Vector3.Zero) bird.LaunchTarget += shift;
        }
    }

    private void SampleLaunchSpeed()
    {
        if (!_bowPerch.Available) return;
        _sampledLaunchSpeed = _launchSpeed();
        if (!float.IsFinite(_sampledLaunchSpeed) || _sampledLaunchSpeed < 0)
            throw new InvalidOperationException("The bow perch requires a finite hull speed in m/s.");
    }

    private void SelectMobileApproaches()
    {
        _buoyApproach = ChooseHarbourBird(_buoyPerch, NoBird);
        _bowApproach = _sampledLaunchSpeed <= MaxGullLandingSpeed ? ChooseHarbourBird(_bowPerch, _buoyApproach) : NoBird;
    }

    private int ChooseHarbourBird(GullPerch site, int excluded)
    {
        if (!site.Available) return NoBird;
        int chosen = NoBird;
        float mostTired = 0;
        var feet = site.Feet;
        // Send one resting bird per free support. The rest of the flock keeps its normal ridge flight.
        for (int i = 0; i < _birds.Length; i++)
        {
            ref readonly var bird = ref _birds[i];
            if (RequiresPerch(bird.Mode) && bird.Mode != Activity.Launching && bird.Perch.Surface == site.Surface)
                return NoBird;
            if (i == excluded || bird.Mode != Activity.Soaring || bird.RestIn >= mostTired || IsDeparting(bird) ||
                bird.Position.DistanceSquaredTo(feet) > HarbourApproachRange * HarbourApproachRange) continue;
            chosen = i;
            mostTired = bird.RestIn;
        }
        return chosen;
    }

    private GullPerch MobileApproach(int bird) => bird == _bowApproach && _sampledLaunchSpeed <= MaxGullLandingSpeed ? _bowPerch
        : bird == _buoyApproach ? _buoyPerch : default;

    private Vector3? MobilePerchCourse(in Bird bird, int index)
    {
        var site = MobileApproach(index);
        if (!site.Available) return null;
        var outward = site.Outward;
        var feet = site.Feet;
        bool onSeawardSide = (bird.Position - feet).Dot(outward) > 8f;
        var gate = feet + (onSeawardSide ? outward * 4 + Vector3.Up * 5 : outward * 15 + Vector3.Up * 12);
        return (gate - bird.Position).Normalized() * bird.Pace - Flat(bird.Wind);
    }

    private void SearchMobilePerches(PhysicsDirectSpaceState3D space, ref Bird bird, ReadOnlySpan<Occupant> occupants, ref float best)
    {
        if (_bowPerch.Available && _sampledLaunchSpeed <= MaxGullLandingSpeed)
            SearchPerch(space, ref bird, _bowPerch, _bowPerch.Surface.GlobalTransform, occupants, ref best);
        if (_buoyPerch.Available)
            SearchPerch(space, ref bird, _buoyPerch, _buoyPerch.Surface.GlobalTransform, occupants, ref best);
    }

    private void RespondToPerchDisturbance(PhysicsDirectSpaceState3D space, ref Bird bird, float delta)
    {
        bool bow = bird.Perch.Surface == _bowPerch.Surface;
        if (bird.Mode is Activity.Entering or Activity.Landing)
        {
            bird.AlarmIn -= delta;
            if (bird.AlarmIn > 0 && (!bow || _sampledLaunchSpeed <= MaxGullLandingSpeed)) return;
            GoAround(space, ref bird);
            bird.RestIn = Mathf.Max(bird.RestIn, StartledRetrySeconds);
            return;
        }
        if (bow && _sampledLaunchSpeed >= LaunchDepartureSpeed && bird.Mode is Activity.Perched or Activity.Settling)
            ScheduleAlarm(ref bird, BoatAlarmSeconds);
    }
}
