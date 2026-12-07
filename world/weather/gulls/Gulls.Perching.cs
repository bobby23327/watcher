using Godot;
using System;
using System.Runtime.InteropServices;
using Watcher.Domain.Environment;
using Activity = Watcher.Domain.Environment.GullActivity;
using static Watcher.Domain.Environment.GullFlightDecisions;
using static GullHabitat;

public partial class Gulls
{
    private enum ApproachKind { LowFlare, HighDescent }
    private enum TakeoffKind { Drop, WindLift, Climb, Recovery }

    private const float ApproachRadius = 22;
    private const float WingClearance = 2.27f;
    private const float LowRunwayDistance = 4.5f, LowRunwayHeight = -0.65f;
    private const float HighRunwayDistance = 4, HighRunwayHeight = 2.5f;
    private const float EntryTolerance = 0.28f;
    private const float DropClearance = 1.25f, DropDistance = 3.4f;
    private const float DropHeight = 0.46f;
    private const float WindLiftSpeed = 4.5f;
    private const int CurveClearanceSamples = 8;
    private const float RecoveryLookAhead = 3;
    private static readonly Vector3[] LaunchRecoveryOffsets = {
        Vector3.Up, new(0.8f, 1, 0), new(-0.8f, 1, 0), new(0, 1, -0.8f), new(0, 1, 0.8f) };

    private static Vector3 Seat(GullPerch perch, float size) => perch.Feet + perch.Up * (GullModel.FootHeight * size);

    private void SeekPerch(PhysicsDirectSpaceState3D space, int index)
    {
        ref var bird = ref _birds[index];
        bird.RetryIn = 1 + (bird.Pace - 5) * 0.5f;
        float best = ApproachRadius;
        Span<Occupant> occupants = stackalloc Occupant[FlockSize];
        int count = CaptureOccupants(index, occupants);
        var goal = MobileApproach(index);
        if (goal.Available)
        {
            SearchPerch(space, ref bird, goal, goal.Surface.GlobalTransform, occupants[..count], ref best);
            return;
        }
        var sites = CollectionsMarshal.AsSpan(_habitat.Sites);
        foreach (var range in _habitat.PerchGroups)
            SearchSupport(space, ref bird, sites[range], occupants[..count], ref best);
        SearchMobilePerches(space, ref bird, occupants[..count], ref best);
    }

    private void SearchSupport(PhysicsDirectSpaceState3D space, ref Bird bird, ReadOnlySpan<GullPerch> sites,
        ReadOnlySpan<Occupant> occupants, ref float best)
    {
        if (!sites[0].Available) return;
        var frame = sites[0].Surface.GlobalTransform;
        foreach (var site in sites) SearchPerch(space, ref bird, site, frame, occupants, ref best);
    }

    private void SearchPerch(PhysicsDirectSpaceState3D space, ref Bird bird, GullPerch site, Transform3D frame,
        ReadOnlySpan<Occupant> occupants, ref float best)
    {
        var feet = frame * site.LocalFeet;
        var rise = (site.Tilts ? frame.Basis.Y.Normalized() : Vector3.Up) * GullModel.FootHeight;
        var seat = feet + rise * bird.Size;
        const float searchRadius = ApproachRadius + LowRunwayDistance;
        if (bird.Position.DistanceSquaredTo(seat) > searchRadius * searchRadius || Busy(feet + rise, occupants, out float company)) return;
        var outward = Flat(frame.Basis * site.LocalOutward).Normalized();
        if (outward.LengthSquared() < 0.5f) return;
        if (TryApproach(space, ref bird, site, seat, outward, company, ApproachKind.LowFlare, ref best)) return;
        TryApproach(space, ref bird, site, seat, outward, company, ApproachKind.HighDescent, ref best);
    }

    private bool TryApproach(PhysicsDirectSpaceState3D space, ref Bird bird, GullPerch site, Vector3 seat, Vector3 outward,
        float company, ApproachKind kind, ref float best)
    {
        bool low = kind == ApproachKind.LowFlare;
        var runway = seat + outward * (low ? LowRunwayDistance : HighRunwayDistance)
            + Vector3.Up * (low ? LowRunwayHeight : HighRunwayHeight);
        var delta = runway - bird.Position;
        float cost = ApproachCost(delta.Length(), Flat(bird.Wind).Dot(-outward), delta.Normalized().Dot(bird.Heading));
        cost += (low ? -1.1f : 0) - company;
        if (cost >= best || !Reachable(space, bird.Position, runway, seat, outward, kind)) return false;
        bird.Perch = site;
        bird.LocalRunway = site.Surface.ToLocal(runway);
        bird.Approach = kind;
        bird.Mode = Activity.Entering;
        best = cost;
        return true;
    }

    private readonly record struct Occupant(Vector3 Position, Vector3 Reservation, bool Reserved, bool Perched);

    private int CaptureOccupants(int index, Span<Occupant> occupants)
    {
        int count = 0;
        for (int i = 0; i < FlockSize; i++)
        {
            ref readonly var other = ref _birds[i];
            if (i == index || other.Mode == Activity.Offshore) continue;
            bool reserved = RequiresPerch(other.Mode) && other.Mode != Activity.Launching && other.Perch.Available;
            occupants[count++] = new(other.Position, reserved ? other.Perch.Seat : default, reserved, other.Mode == Activity.Perched);
        }
        return count;
    }

    private static bool Busy(Vector3 seat, ReadOnlySpan<Occupant> occupants, out float company)
    {
        company = 0;
        foreach (var other in occupants)
        {
            float distance = other.Position.DistanceSquaredTo(seat);
            if (distance < WingClearance * WingClearance) return true;
            if (other.Reserved && other.Reservation.DistanceSquaredTo(seat) < WingClearance * WingClearance) return true;
            if (other.Perched && distance >= 3 * 3 && distance <= 8 * 8)
                company = Mathf.Min(1.25f, company + 0.45f);
        }
        return false;
    }

    private bool LandingOccupied(GullPerch perch, int index)
    {
        Span<Occupant> occupants = stackalloc Occupant[FlockSize];
        int count = CaptureOccupants(index, occupants);
        return Busy(perch.Seat, occupants[..count], out _);
    }

    private bool Reachable(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 runway, Vector3 seat,
        Vector3 outward, ApproachKind kind)
    {
        var basis = Facing(-outward);
        var entry = runway - from;
        return Flat(entry).Normalized().Dot(-outward) > 0.2f
            && Clear(space, seat, basis, _levelWings)
            && Clear(space, runway, Basis.Identity, _wingEnvelope)
            && ExactWingTravel(space, from, entry) >= 1
            && ClearApproach(space, runway, seat, outward, basis, kind);
    }

    private bool ClearApproach(PhysicsDirectSpaceState3D space, Vector3 start, Vector3 seat,
        Vector3 outward, Basis basis, ApproachKind kind)
    {
        var from = start;
        for (int i = 1; i <= CurveClearanceSamples; i++)
        {
            var to = ApproachPoint(start, seat, outward, kind, i / (float)CurveClearanceSamples);
            if (Sweep(space, from, to - from, basis, _levelWings) < 1
                || !Clear(space, to, basis, _levelWings)) return false;
            from = to;
        }
        return true;
    }

    private static Vector3 ApproachPoint(Vector3 start, Vector3 seat, Vector3 outward, ApproachKind kind, float u)
    {
        var first = FirstControl(start, seat, outward, kind);
        var second = kind == ApproachKind.LowFlare ? seat + outward * 1.35f + Vector3.Up * 1.35f
            : seat + outward * 0.65f + Vector3.Up * 0.25f;
        return start.BezierInterpolate(first, second, seat, u);
    }

    private static Vector3 FirstControl(Vector3 start, Vector3 seat, Vector3 outward, ApproachKind kind) =>
        kind == ApproachKind.LowFlare ? seat + outward * 3.05f - Vector3.Up * 0.72f : start.Lerp(seat, 0.33f);

    private void Manoeuvre(PhysicsDirectSpaceState3D space, int index, float dt)
    {
        ref var bird = ref _birds[index];
        if (bird.Mode == Activity.Landing) Land(space, index, dt);
        else if (bird.Mode == Activity.Launching) FlyLaunch(space, ref bird, dt);
        else FlyEntry(space, ref bird, dt);
    }

    private void FlyEntry(PhysicsDirectSpaceState3D space, ref Bird bird, float dt)
    {
        var runway = bird.Runway;
        var offset = runway - bird.Position;
        var ground = bird.GroundVelocity.MoveToward(offset.Normalized() * bird.Pace, 9 * dt);
        var motion = (ground * dt).LimitLength(offset.Length());
        if (ExactWingTravel(space, bird.Position, motion) < 1) { GoAround(space, ref bird); return; }
        bird.Position += motion;
        Orient(ref bird, ground - bird.Wind, dt);
        if (bird.Position.DistanceSquaredTo(runway) <= EntryTolerance * EntryTolerance) StartLanding(ref bird);
    }

    private static void StartLanding(ref Bird bird)
    {
        var seat = Seat(bird.Perch, bird.Size);
        var outward = Flat(bird.Runway - seat).Normalized();
        var tangent = FirstControl(bird.Position, seat, outward, bird.Approach) - bird.Position;
        float speed = Mathf.Clamp(bird.GroundVelocity.Dot(tangent.Normalized()), 2.8f, 8.5f);
        bird.LandingRate = speed / (6 * Mathf.Max(0.55f, tangent.Length()));
        bird.LandingEnergy = speed * speed;
        bird.LandingStart = bird.Perch.Surface.ToLocal(bird.Position);
        bird.LandingPhase = 0;
        bird.Mode = Activity.Landing;
    }

    private void Land(PhysicsDirectSpaceState3D space, int index, float dt)
    {
        ref var bird = ref _birds[index];
        var seat = Seat(bird.Perch, bird.Size);
        var outward = Flat(bird.Runway - seat).Normalized();
        var basis = Facing(-outward);
        var start = bird.Perch.Surface.ToGlobal(bird.LandingStart);
        float phase = Mathf.Min(1, bird.LandingPhase + dt * ApproachRate(bird, start));
        float u = 1 - (1 - phase) * (1 - phase);
        var position = ApproachPoint(start, seat, outward, bird.Approach, u);
        var motion = position - bird.Position;
        if (LandingOccupied(bird.Perch, index) || Sweep(space, bird.Position, motion, basis, _levelWings) < 1)
        {
            GoAround(space, ref bird);
            return;
        }
        bird.LandingPhase = phase;
        bird.Position = position;
        bird.AirVelocity = motion / dt - bird.Wind;
        PoseLanding(ref bird, basis.Z, u, dt);
        if (phase >= 1) TouchDown(index, motion.Y / dt);
    }

    private static float ApproachRate(in Bird bird, Vector3 start)
    {
        if (bird.Approach != ApproachKind.LowFlare) return bird.LandingRate;
        const float minimumPoweredShare = 0.55f;
        float potential = 2 * Gravity * (bird.Position.Y - start.Y);
        float retained = Mathf.Clamp(1 - potential / bird.LandingEnergy, minimumPoweredShare, 1.1f);
        return bird.LandingRate * Mathf.Sqrt(retained);
    }

    private static void PoseLanding(ref Bird bird, Vector3 level, float u, float dt)
    {
        bird.Flare = Mathf.SmoothStep(0.17f, 0.56f, u) * (1 - Mathf.SmoothStep(0.78f, 1, u));
        float pitch = bird.Approach == ApproachKind.LowFlare ? 0.42f : 0.20f;
        var heading = (level + Vector3.Up * (pitch * bird.Flare)).Normalized();
        bird.Heading = TurnToward(bird.Heading, heading, 4.3f * dt);
        bird.Bank = Mathf.MoveToward(bird.Bank, 0, dt * 2.5f);
        bird.Motion.Approach(u);
    }

    private void TouchDown(int index, float verticalSpeed)
    {
        ref var bird = ref _birds[index];
        _touchdownVerticalSpeed = Mathf.Max(_touchdownVerticalSpeed, Mathf.Abs(verticalSpeed));
        if (bird.Approach == ApproachKind.LowFlare) _lowApproachLandings++;
        bird.Mode = Activity.Settling;
        if (bird.Perch.Tilts) bird.SupportBasis = bird.Perch.Surface.GlobalBasis.Orthonormalized();
        bird.Heading = Flat(bird.Runway - bird.Position).Normalized() * -1;
        bird.Bank = bird.Flare = 0;
        bird.AirVelocity = -bird.Wind;
        if (float.IsPositiveInfinity(bird.AlarmIn)) bird.RestIn = bird.Endurance * 0.4f;
        if (bird.CallIn < 5) Call(ref bird, GullCall.Perch);
    }

    private void PrepareLaunch(PhysicsDirectSpaceState3D space, ref Bird bird, Vector3 awayFromPlayer = default)
    {
        var seat = Seat(bird.Perch, bird.Size);
        var outward = Flat(bird.Runway - seat).Normalized();
        var upwind = -Flat(bird.Wind).Normalized();
        float wind = -outward.Dot(bird.Wind);
        var direction = outward.Lerp(upwind, Mathf.SmoothStep(1, 8, Mathf.Max(0, wind)) * 0.42f).Normalized();
        if (awayFromPlayer.LengthSquared() > 0.5f)
            direction = LateralLaunch(space, seat, direction, awayFromPlayer);
        var basis = Facing(direction);
        bool clearDrop = AllowsDrop(space, seat, direction, basis);
        bird.Takeoff = wind > WindLiftSpeed ? TakeoffKind.WindLift : clearDrop ? TakeoffKind.Drop : TakeoffKind.Climb;
        bird.LaunchDirection = direction;
        bird.LaunchTarget = seat + direction * 4.6f + Vector3.Up * 1.35f;
    }

    private Vector3 LateralLaunch(PhysicsDirectSpaceState3D space, Vector3 seat, Vector3 outward, Vector3 away)
    {
        const float sideKickAngle = 0.53f;
        var left = outward.Rotated(Vector3.Up, sideKickAngle);
        var right = outward.Rotated(Vector3.Up, -sideKickAngle);
        var first = left.Dot(away) > right.Dot(away) ? left : right;
        var second = first == left ? right : left;
        if (Sweep(space, seat, first * DropClearance, Facing(first), _levelWings) >= 1) return first;
        if (Sweep(space, seat, second * DropClearance, Facing(second), _levelWings) >= 1) return second;
        return outward;
    }

    private bool AllowsDrop(PhysicsDirectSpaceState3D space, Vector3 seat, Vector3 direction, Basis basis)
    {
        var clearance = direction * DropClearance;
        var drop = direction * DropDistance - Vector3.Up * DropHeight;
        return Clear(space, seat + drop, basis, _levelWings) &&
            Sweep(space, seat, clearance, basis, _levelWings) >= 1 &&
            Sweep(space, seat + clearance, drop - clearance, basis, _levelWings) >= 1;
    }

    private void TurnForLaunch(PhysicsDirectSpaceState3D space, ref Bird bird, float dt)
    {
        if (bird.LaunchDirection == Vector3.Zero) PrepareLaunch(space, ref bird);
        bird.Heading = TurnToward(bird.Heading, bird.LaunchDirection, dt * 3.8f);
        if (bird.Heading.Dot(bird.LaunchDirection) > 0.995f) bird.Mode = Activity.PushOff;
    }

    private void Launch(PhysicsDirectSpaceState3D space, ref Bird bird)
    {
        if (bird.LaunchDirection == Vector3.Zero) PrepareLaunch(space, ref bird);
        float vertical = bird.Takeoff switch { TakeoffKind.Drop => 0, TakeoffKind.WindLift => 0.8f, _ => 0.22f };
        bird.AirVelocity = bird.LaunchDirection * 1.65f + Vector3.Up * vertical - bird.Wind;
        bird.Mode = Activity.Launching;
        bird.RestIn = bird.Endurance;
        bird.LaunchAge = 0;
        if (bird.CallPose <= 0 && bird.CallIn < 6) Call(ref bird, GullCall.Launch);
    }

    private void FlyLaunch(PhysicsDirectSpaceState3D space, ref Bird bird, float dt)
    {
        bird.LaunchAge += dt;
        var toExit = bird.LaunchTarget - bird.Position;
        var target = LaunchVelocity(bird, toExit);
        var ground = bird.GroundVelocity.MoveToward(target, 8 * dt);
        var basis = Facing(bird.LaunchDirection);
        var motion = ground * dt;
        if (Sweep(space, bird.Position, motion, basis, _levelWings) < 1)
        {
            RedirectLaunch(space, ref bird, basis);
            return;
        }
        bird.Position += motion;
        PoseLaunch(ref bird, ground, dt);
        if (bird.Takeoff == TakeoffKind.Recovery)
        {
            if (ClearDeparture(space, ref bird, ground)) return;
            if (toExit.LengthSquared() <= 0.25f || toExit.Dot(ground) <= 0) RedirectLaunch(space, ref bird, basis);
        }
        else if (toExit.Dot(bird.LaunchDirection) <= 0 || bird.LaunchAge > 1.25f && ground.Y >= 0)
            TryClearDeparture(space, ref bird, ground);
    }

    private void TryClearDeparture(PhysicsDirectSpaceState3D space, ref Bird bird, Vector3 ground)
    {
        if (ClearDeparture(space, ref bird, ground)) return;
        bird.Takeoff = TakeoffKind.Climb;
        bird.LaunchTarget.Y = Mathf.Max(bird.LaunchTarget.Y, bird.Position.Y + 2.2f);
    }

    private bool ClearDeparture(PhysicsDirectSpaceState3D space, ref Bird bird, Vector3 ground)
    {
        if (!Clear(space, bird.Position, Basis.Identity, _wingEnvelope) ||
            ExactWingTravel(space, bird.Position, ground * 0.8f) < 1) return false;
        ResumeFlight(ref bird);
        return true;
    }

    private void RedirectLaunch(PhysicsDirectSpaceState3D space, ref Bird bird, Basis basis)
    {
        var best = Vector3.Up;
        float bestSpan = 0;
        foreach (var offset in LaunchRecoveryOffsets)
        {
            var direction = (basis * offset).Normalized();
            float span = Sweep(space, bird.Position, direction * RecoveryLookAhead, basis, _levelWings);
            if (span <= bestSpan) continue;
            best = direction;
            bestSpan = span;
            if (span >= 1) break;
        }
        bird.Takeoff = TakeoffKind.Recovery;
        bird.LaunchTarget = bird.Position + best * RecoveryLookAhead * Mathf.Max(0.4f, bestSpan);
        bird.AirVelocity = -bird.Wind;
    }

    private static Vector3 LaunchVelocity(in Bird bird, Vector3 toExit)
    {
        if (bird.Takeoff == TakeoffKind.Recovery) return toExit.Normalized() * (bird.Pace * 0.7f);
        if (bird.Takeoff == TakeoffKind.Drop)
        {
            var offset = bird.Position - Seat(bird.Perch, bird.Size);
            float progress = offset.Dot(bird.LaunchDirection);
            if (progress < DropDistance)
            {
                float descent = progress < DropClearance || offset.Y <= -DropHeight ? 0 : 1.08f;
                return bird.LaunchDirection * (bird.Pace * 0.85f) - Vector3.Up * descent;
            }
        }
        var direction = (bird.LaunchDirection * 2.5f + Vector3.Up * Mathf.Clamp(toExit.Y, 0, 2.5f)).Normalized();
        return direction * bird.Pace;
    }

    private static void PoseLaunch(ref Bird bird, Vector3 ground, float dt)
    {
        bird.Bank = Mathf.MoveToward(bird.Bank, 0, 2.5f * dt);
        var air = ground - bird.Wind;
        var direction = Flat(ground) + Vector3.Up * (ground.Y * Mathf.SmoothStep(0.3f, 1.3f, bird.LaunchAge));
        if (direction.LengthSquared() > 0.01f)
            bird.Heading = TurnToward(bird.Heading, direction.Normalized(), 2.4f * dt);
        bird.AirVelocity = air;
    }

    private void GoAround(PhysicsDirectSpaceState3D space, ref Bird bird)
    {
        bird.Flare = bird.LandingPhase = 0;
        if (Clear(space, bird.Position, Basis.Identity, _wingEnvelope))
        {
            ResumeFlight(ref bird);
            return;
        }
        bird.Mode = Activity.Launching;
        bird.LaunchDirection = Flat(bird.Runway - Seat(bird.Perch, bird.Size)).Normalized();
        bird.LaunchTarget = bird.Position + bird.LaunchDirection * 4 + Vector3.Up * 2.1f;
        bird.Takeoff = TakeoffKind.Climb;
        bird.LaunchAge = 0;
    }

    private static void ResumeFlight(ref Bird bird)
    {
        bird.Mode = Activity.Soaring;
        bird.CruiseAir = bird.AirVelocity.LengthSquared() > 0.01f ? bird.AirVelocity : bird.Heading * bird.Pace;
        bird.YawRate = bird.Flare = 0;
        bird.RetryIn = 4;
        bird.AlarmIn = float.PositiveInfinity;
        bird.AlarmAway = Vector3.Zero;
        bird.LaunchDirection = Vector3.Zero;
    }

    private void Animate(ref Bird bird, float dt)
    {
        bool rail = OnSupport(bird.Mode) && bird.Perch.Support == GullSupport.Rail;
        bird.RailGrip = Mathf.MoveToward(bird.RailGrip, rail ? 1 : 0, 6 * dt);
        if (bird.Mode == Activity.Landing) return;
        var clip = bird.Mode switch
        {
            Activity.Settling => GullClip.Settle,
            Activity.Perched => GullClip.Perch,
            Activity.Turning => GullClip.Turn,
            _ when bird.Motion.Clip == GullClip.Takeoff && !bird.Motion.Finished => GullClip.Takeoff,
            Activity.Launching when bird.Takeoff == TakeoffKind.WindLift && bird.LaunchAge > 0.65f => GullClip.Glide,
            Activity.Launching => GullClip.Flap,
            _ => CruiseClip(ref bird, dt)
        };
        float rate = clip == GullClip.Flap ? (IsDeparting(bird) ? DeadCalm ? 1.36f : 1.52f : 1) / bird.Size : 1;
        bird.Motion.Advance(clip, dt * rate);
    }

    private GullClip CruiseClip(ref Bird bird, float dt)
    {
        if (IsDeparting(bird)) return GullClip.Flap;
        float demand = Mathf.Max(0, bird.Pace - bird.AirVelocity.Length()) + Mathf.Max(0, bird.CruiseAir.Y - bird.Lift);
        bird.LiftDebt += dt * Mathf.Clamp(0.19f - 0.12f * bird.Lift + 0.55f * demand + 0.3f * Mathf.Abs(bird.Bank), 0.025f, 2);
        if (bird.BeatTime <= 0 && bird.LiftDebt >= 1)
        {
            int beats = demand > 1.5f ? 3 : 2;
            bird.BeatTime = beats * (float)bird.Motion.Duration(GullClip.Flap) * bird.Size;
            bird.LiftDebt = 0;
        }
        var clip = bird.BeatTime > 0 ? GullClip.Flap : GullClip.Glide;
        bird.BeatTime -= dt;
        return clip;
    }
}
