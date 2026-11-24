using Godot;
using static GullHabitat;

public partial class Gulls
{
    private const float ApproachRadius = 21;
    private const float WingClearance = 2 * GullModel.HalfSpan + 0.35f;

    private void SeekPerch(PhysicsDirectSpaceState3D space, Bird b, Vector3 wind)
    {
        b.RetryIn = 1 + (b.Pace - 5) * 0.5f;
        float best = ApproachRadius;
        foreach (var site in _habitat.Sites)
        {
            var outwards = site.Support == GullSupport.Rail || wind.LengthSquared() < 1
                ? site.Outward : wind.Normalized();
            var runway = site.Seat + outwards * 4 + Vector3.Up * 2.5f;
            var delta = runway - b.Position;
            float cost = delta.Length() + Mathf.Max(0, wind.Dot(-outwards)) * 0.75f
                + (1 - delta.Normalized().Dot(b.Heading)) * 2;
            if (cost >= best || Busy(site, b) || !Reachable(space, b, site, runway)) continue;
            b.Perch = site;
            b.Runway = runway;
            b.Mode = Activity.Entering;
            best = cost;
        }
    }

    private bool Busy(GullPerch site, Bird bird)
    {
        foreach (var other in _birds)
        {
            if (other == bird || other.Mode == Activity.Offshore) continue;
            if (other.Position.DistanceSquaredTo(site.Seat) < WingClearance * WingClearance) return true;
            if ((OnSupport(other.Mode) || other.Mode is Activity.Landing or Activity.Entering) &&
                other.Perch.Seat.DistanceSquaredTo(site.Seat) < WingClearance * WingClearance) return true;
        }
        return false;
    }

    private bool Reachable(PhysicsDirectSpaceState3D space, Bird b, GullPerch site, Vector3 runway)
    {
        var basis = Facing(Flat(site.Seat - runway).Normalized());
        return Flat(runway - b.Position).Normalized().Dot(basis.Z) > 0.25f
            && Clear(space, site.Seat, basis, _levelWings)
            && Sweep(space, b.Position, runway - b.Position, Basis.Identity, _wings) >= 1
            && Clear(space, runway, Basis.Identity, _wings)
            && Sweep(space, runway, site.Seat - runway, basis, _levelWings) >= 1;
    }

    private static void Launch(Bird b)
    {
        if (b.Mode == Activity.PushOff)
            b.Velocity = (b.Runway - b.Position).Normalized() * 1.4f;
        b.Mode = Activity.Launching;
        b.RestIn = b.Endurance;
    }

    private static void TurnForLaunch(Bird b, float dt)
    {
        var outward = Flat(b.Runway - b.Perch.Seat).Normalized();
        b.Heading = TurnLevel(b.Heading, outward, dt * 3.8f);
        if (b.Heading.Dot(outward) > 0.995f) b.Mode = Activity.PushOff;
    }

    private static Vector3 TurnLevel(Vector3 from, Vector3 toward, float maxAngle)
    {
        float yaw = Mathf.RotateToward(Mathf.Atan2(from.X, from.Z), Mathf.Atan2(toward.X, toward.Z), maxAngle);
        float pitch = Mathf.MoveToward(Mathf.Asin(Mathf.Clamp(from.Y, -1, 1)), 0, maxAngle);
        return new(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch));
    }

    private void Manoeuvre(PhysicsDirectSpaceState3D space, Bird b, float dt)
    {
        bool final = b.Mode == Activity.Landing;
        var target = final ? b.Perch.Seat : b.Runway;
        var offset = target - b.Position;
        float speed = final ? Mathf.Clamp(offset.Length() * 1.4f, 0.35f, 4) : b.Pace;
        var desired = offset.Normalized() * speed;
        var velocity = b.Velocity.MoveToward(desired, (final ? 7 : 9) * dt);
        var motion = b.Mode == Activity.Launching ? velocity * dt : (velocity * dt).LimitLength(offset.Length());
        var level = Flat(final ? b.Perch.Seat - b.Runway : b.Heading).Normalized();
        var basis = Facing(level.LengthSquared() > 0.5f ? level : Vector3.Back);
        var shape = b.Mode == Activity.Entering ? (Shape3D)_wings : _levelWings;
        float safe = Sweep(space, b.Position, motion, basis, shape);
        b.Position += motion * safe;
        if (safe < 1 || final && Busy(b.Perch, b)) { GoAround(b, space); return; }
        PoseManoeuvre(b, velocity, basis.Z, dt);
        bool cleared = b.Mode == Activity.Launching && (target - b.Position).Dot(offset) <= 0;
        if (cleared || b.Position.DistanceTo(target) < (final ? 0.025f : 0.22f)) Arrive(space, b);
    }

    private static void PoseManoeuvre(Bird b, Vector3 velocity, Vector3 level, float dt)
    {
        if (b.Mode == Activity.Launching)
        {
            float climb = Mathf.SmoothStep(0, 1.4f, b.Position.Y - b.Perch.Seat.Y);
            var airborne = Flat(velocity) + Vector3.Up * velocity.Y * climb;
            if (airborne.LengthSquared() > 0.01f)
                b.Heading = b.Heading.Slerp(airborne.Normalized(), 1 - Mathf.Exp(-5 * dt)).Normalized();
            b.Velocity = velocity;
        }
        else if (b.Mode == Activity.Landing)
        {
            b.Heading = TurnLevel(b.Heading, level, dt * 3);
            b.Bank = Mathf.MoveToward(b.Bank, 0, dt * 2);
            b.Velocity = velocity;
        }
        else Orient(b, velocity, dt);
    }

    private void Arrive(PhysicsDirectSpaceState3D space, Bird b)
    {
        switch (b.Mode)
        {
            case Activity.Entering:
                b.Mode = Activity.Landing;
                b.Velocity *= 0.35f;
                break;
            case Activity.Landing:
                b.Mode = Activity.Settling;
                b.Position = b.Perch.Seat;
                b.Velocity = Vector3.Zero;
                b.RestIn = b.Endurance * 0.4f;
                break;
            case Activity.Launching:
                if (Clear(space, b.Position, Basis.Identity, _wings)) ResumeFlight(b);
                else b.Runway += (b.Runway - b.Perch.Seat).Normalized() * GullModel.HalfSpan;
                break;
        }
    }

    private void GoAround(Bird b, PhysicsDirectSpaceState3D space)
    {
        if (!Clear(space, b.Position, Basis.Identity, _wings))
        {
            Launch(b);
            return;
        }
        ResumeFlight(b);
    }

    private static void ResumeFlight(Bird b)
    {
        b.Mode = Activity.Soaring;
        b.Cruise = b.Velocity.LengthSquared() > 0.01f ? b.Velocity : b.Heading * b.Pace;
        b.YawRate = 0;
        b.RetryIn = 4;
    }

    private static void Animate(Bird b, float dt)
    {
        b.Model.GripRail(OnSupport(b.Mode) && b.Perch.Support == GullSupport.Rail, dt);
        if (b.Mode == Activity.Landing)
        {
            float approach = b.Perch.Seat.DistanceTo(b.Runway);
            b.Model.Land(1 - b.Position.DistanceTo(b.Perch.Seat) / approach);
            return;
        }
        var clip = b.Mode switch
        {
            Activity.Settling => GullClip.Settle,
            Activity.Perched => GullClip.Perch,
            Activity.Turning => GullClip.Turn,
            Activity.PushOff => GullClip.Takeoff,
            _ when b.Model.Clip == GullClip.Takeoff && !b.Model.Finished => GullClip.Takeoff,
            Activity.Launching => GullClip.Flap,
            _ => CruiseClip(b, dt)
        };
        b.Model.Advance(clip, dt);
    }

    private static GullClip CruiseClip(Bird b, float dt)
    {
        float demand = Mathf.Max(0, b.Pace - b.Velocity.Length()) + Mathf.Max(0, b.Cruise.Y - b.Lift);
        b.LiftDebt += dt * Mathf.Clamp(0.19f - 0.12f * b.Lift + 0.55f * demand + 0.3f * Mathf.Abs(b.Bank), 0.025f, 2);
        if (b.BeatTime <= 0 && b.LiftDebt >= 1)
        {
            int beats = demand > 1.5f ? 3 : 2;
            b.BeatTime = beats * (float)b.Model.Length(GullClip.Flap);
            b.LiftDebt = 0;
        }
        var clip = b.BeatTime > 0 ? GullClip.Flap : GullClip.Glide;
        b.BeatTime -= dt;
        return clip;
    }
}
