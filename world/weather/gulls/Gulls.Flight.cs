using Godot;
using System;
using Watcher.Domain.Environment;
using Activity = Watcher.Domain.Environment.GullActivity;
using static GullHabitat;

public partial class Gulls
{
    private const float Gravity = 9.81f;
    private const float MaxBank = 0.68f;
    private const float WindResponse = 2.5f;
    private const float MaxGroundAcceleration = 11.3f;
    private const float MaxGroundTurnRate = 2.2f;
    private const float ShadowClearance = 10;
    private const float StallAirspeed = 3.8f;
    private const float SlopeSurveyDistance = 4;
    private const float CalmEscapeAltitude = 11;
    private const float StormEscapeAltitude = 43;
    private const float StrongLift = 0.65f;
    private const float BlockedGroundSpeed = 0.1f;
    private const float ObstacleEscapeDistance = 2 * GullModel.HalfSpan;
    private const float ObstacleRetrySeconds = 0.25f;
    private readonly FastNoiseLite _turbulence = new() { Seed = (int)FlockSeed, Frequency = 0.085f, FractalOctaves = 1 };

    private Vector3 UpdateAirField(ref Bird bird)
    {
        var air = _weather?.SampleAt(bird.Position) ?? default;
        var regional = new Vector3(air.Velocity.X, 0, air.Velocity.Y);
        var slope = TerrainSlope(bird.Position);
        float slopeWind = regional.Dot(slope);
        float clearance = Mathf.Max(0, bird.Position.Y - Height(bird.Position));
        float exposure = Mathf.SmoothStep(0, 30, clearance);
        float lee = Mathf.Clamp(-slopeWind * 0.12f, 0, 0.45f) * (1 - exposure);
        bird.Lift = Mathf.Clamp(slopeWind * 0.29f, -1.65f, 2.1f) * (1 - exposure * 0.55f);
        var sample = bird.Position - regional * (_simulatedSeconds * 0.32f);
        var noise = new Vector3(_turbulence.GetNoise3Dv(sample), _turbulence.GetNoise3Dv(sample + Vector3.Up * 39),
            _turbulence.GetNoise3Dv(sample + Vector3.Right * 53));
        float front = air.Wind.GustAt(bird.Position, _simulatedSeconds);
        bird.Gust = Mathf.Clamp((noise.Length() * 0.56f + front * 0.12f) * air.WindSpeed / 12, 0, 1);
        bird.WindTarget = regional * (0.72f + 0.28f * exposure - lee) + Vector3.Up * bird.Lift
            + noise * (air.WindSpeed * 0.10f);
        return slope;
    }

    private Vector3 TerrainSlope(Vector3 p)
    {
        const float sample = SlopeSurveyDistance;
        return new Vector3(Height(p + Vector3.Right * sample) - Height(p - Vector3.Right * sample), 0,
            Height(p + Vector3.Back * sample) - Height(p - Vector3.Back * sample)) / (2 * sample);
    }

    private Vector3 RidgeFlight(in Bird bird, Vector3 radial, Vector3 slope)
    {
        var contour = slope.Cross(Vector3.Up).Normalized();
        if (contour.Dot(bird.Heading) < 0) contour = -contour;
        var tangent = radial.Normalized().Cross(Vector3.Up);
        if (tangent.Dot(bird.Heading) < 0) tangent = -tangent;
        var aim = Flat(bird.Heading) * 2 + tangent * 2 + contour * Mathf.Min(slope.Length() * 3, 4);
        float correction = Mathf.Clamp((radial.Length() - 26) * 0.25f, -4, 12);
        aim -= radial.Normalized() * correction;
        var intoWind = -Flat(bird.Wind).Normalized();
        float kite = Mathf.SmoothStep(0.3f, 1.6f, bird.Lift) * Mathf.SmoothStep(3, 8, bird.Wind.Length());
        aim = aim.Normalized().Lerp(intoWind, kite * 0.83f);
        var groundAim = aim.Normalized() * bird.Pace;
        var airAim = groundAim - Flat(bird.Wind) * (1 - kite * 0.85f);
        float lookAheadHeight = Height(bird.Position + groundAim.Normalized() * 5);
        float level = Accelerated ? Mathf.Max(Home.Y + 20, lookAheadHeight + 7.5f)
            : Mathf.Max(Home.Y + 15, lookAheadHeight + 3.5f);
        float climb = Mathf.Clamp((level - bird.Position.Y) * 0.48f, -2.3f, 2.8f);
        float speed = Mathf.Clamp(airAim.Length(), bird.Pace - 1.1f, bird.Pace + 2.2f);
        return airAim.Normalized() * speed + Vector3.Up * (climb - bird.Lift * 0.4f);
    }

    private Vector3 EscapeFlight(ref Bird bird, Vector3 radial)
    {
        bool calm = DeadCalm;
        var outward = radial.Normalized();
        if (outward == Vector3.Zero) outward = Flat(bird.Heading).Normalized();
        float distance = radial.Length();
        var downwind = Flat(bird.Wind).Normalized();
        if (calm) outward = CalmEscapeCourse(ref bird, radial, outward);
        else if (distance > 35 && outward.Dot(downwind) < -0.4f)
            outward = (outward + Vector3.Up.Cross(outward) * 0.35f).Normalized();
        float targetAltitude = Home.Y + (calm ? CalmEscapeAltitude : StormEscapeAltitude);
        float aboveTerrain = calm ? 4.4f : 9;
        targetAltitude = Mathf.Max(targetAltitude, Height(bird.Position + outward * 10) + aboveTerrain);
        float climb = Mathf.Clamp((targetAltitude - bird.Position.Y) * 0.5f, calm ? -3.4f : -1.5f, calm ? 2.2f : 3.5f);
        float speed = bird.Pace + (calm ? 3.8f : 1.8f);
        var air = outward * speed + Vector3.Up * climb - bird.Wind;
        return air.LimitLength(calm ? 13 : 26);
    }

    private Vector3 CalmEscapeCourse(ref Bird bird, Vector3 radial, Vector3 outward)
    {
        if (bird.CalmExit == Vector3.Zero)
        {
            var axis = _habitat?.OffshoreAxis ?? Vector3.Back;
            bird.CalmExit = radial.Dot(axis) >= 0 ? axis : -axis;
        }
        var gate = bird.CalmExit * (OffshoreRadius + 24) - radial;
        float converge = Mathf.SmoothStep(4, 42, radial.Length()) * 0.67f;
        return outward.Lerp(gate.Normalized(), converge).Normalized();
    }

    private Vector3 Avoid(PhysicsDirectSpaceState3D space, in Bird bird, Vector3 desired)
    {
        var ground = bird.GroundVelocity;
        float look = Mathf.Max(6, ground.Length() * 1.45f);
        var desiredGround = (desired + bird.Wind).Normalized();
        var direction = ground.Normalized() + desiredGround;
        var route = (direction.LengthSquared() > 0.001f ? direction.Normalized() : desiredGround) * look;
        if (CanSkipSweep(space, bird.Position, route)) return desired;
        var wings = WingSweepAt(space, bird.Position);
        if (CastWingMotion(space, wings, route) >= 1) return desired;
        var course = BestClearCourse(space, bird.Heading, desiredGround, look, wings);
        return (course * Mathf.Max(bird.Pace, ground.Length()) - bird.Wind).LimitLength(26);
    }

    private readonly record struct Course(Vector3 Direction, float Alignment, int AuthoredOrder)
    {
        internal const float ClearanceWeight = 5;
        internal float MaximumScore => ClearanceWeight + Alignment;
    }

    private Vector3 BestClearCourse(PhysicsDirectSpaceState3D space, Vector3 heading, Vector3 desiredGround,
        float look, PhysicsShapeQueryParameters3D wings)
    {
        var offsets = Accelerated ? FastAvoidanceDirections : AvoidanceDirections;
        Span<Course> courses = stackalloc Course[offsets.Length];
        RankCourses(courses, offsets, heading, desiredGround);
        float bestScore = float.NegativeInfinity;
        Course best = default;
        var start = wings.Transform.Origin;
        foreach (var course in courses)
        {
            if (course.MaximumScore < bestScore) break;
            if (course.MaximumScore == bestScore && course.AuthoredOrder >= best.AuthoredOrder) continue;
            var motion = course.Direction * look;
            bool clear = _inFlightStep && _habitat?.OverlapsEmptyFlightCells(space, start, motion) == true;
            float safe = clear ? 1f : CastWingMotion(space, wings, motion);
            if (clear) _broadPhaseSweeps++;
            float score = safe * Course.ClearanceWeight + course.Alignment;
            if (score > bestScore || score == bestScore && course.AuthoredOrder < best.AuthoredOrder)
                (best, bestScore) = (course, score);
            // A clear direction reaches its upper bound. Equal bounds are visited in authored order.
            if (score == course.MaximumScore) break;
        }
        return best.Direction;
    }

    private static void RankCourses(Span<Course> courses, Vector3[] offsets, Vector3 heading, Vector3 desiredGround)
    {
        var forward = Flat(heading).Normalized();
        var side = Vector3.Up.Cross(forward);
        for (int i = 0; i < offsets.Length; i++)
        {
            var offset = offsets[i];
            var direction = (forward * offset.Z + side * offset.X + Vector3.Up * offset.Y).Normalized();
            var course = new Course(direction, direction.Dot(desiredGround), i);
            int slot = i;
            while (slot > 0 && course.MaximumScore > courses[slot - 1].MaximumScore)
            {
                courses[slot] = courses[slot - 1];
                slot--;
            }
            courses[slot] = course;
        }
    }

    private static readonly Vector3[] AvoidanceDirections = {
        new(-0.9f, 0.15f, 0.7f), new(0.9f, 0.15f, 0.7f), new(0, 0.9f, 0.7f),
        new(-1, 0.4f, 0), new(1, 0.4f, 0), Vector3.Up };
    private static readonly Vector3[] FastAvoidanceDirections = { new(0, 0.9f, 0.7f), Vector3.Up };

    private void Fly(PhysicsDirectSpaceState3D space, ref Bird bird, Vector3 previousGround, float dt)
    {
        if (bird.ObstacleEscape != Vector3.Zero)
        {
            FlyOutOfContact(space, ref bird, previousGround, dt);
            return;
        }
        var air = Steer(ref bird, dt);
        float stroke = bird.Motion.StrokeLift();
        air += (Vector3.Up * 1.4f + Flat(bird.Heading) * 0.65f) * stroke * dt;
        var ground = SmoothGroundTravel(previousGround, air + bird.Wind, dt);
        air = ground - bird.Wind;
        var motion = ground * dt;
        float safe = WingTravelFraction(space, bird.Position, motion);
        bird.Position += motion * safe;
        Orient(ref bird, air, dt);
        if (safe < 1)
            HandleFlightContact(space, ref bird, ground, safe);
        bird.StrongLiftTime = bird.Lift >= StrongLift && bird.GroundVelocity.Y > 0.35f
            ? bird.StrongLiftTime + dt : 0;
    }

    private void HandleFlightContact(PhysicsDirectSpaceState3D space, ref Bird bird, Vector3 attempted, float safe)
    {
        var accepted = attempted * safe;
        bool blocked = accepted.LengthSquared() <= BlockedGroundSpeed * BlockedGroundSpeed;
        if (!blocked) bird.CruiseAir = Avoid(space, bird, bird.CruiseAir);
        bird.AirVelocity = accepted - bird.Wind;
        if (!blocked || _simulatedSeconds < bird.ObstacleRetryTime) return;
        bird.ObstacleEscape = FindObstacleEscape(space, bird.Position, attempted);
        if (bird.ObstacleEscape == Vector3.Zero) bird.ObstacleRetryTime = _simulatedSeconds + ObstacleRetrySeconds;
    }

    private Vector3 FindObstacleEscape(PhysicsDirectSpaceState3D space, Vector3 at, Vector3 attempted)
    {
        var forward = Flat(attempted).Normalized();
        if (forward == Vector3.Zero) forward = Vector3.Forward;
        var side = Vector3.Up.Cross(forward);
        Span<Vector3> courses = stackalloc Vector3[] { side, -side, Vector3.Up, -forward, Vector3.Down,
            (side - forward).Normalized(), (-side - forward).Normalized() };
        var wings = WingSweepAt(space, at);
        float longest = WingStandOffMeters;
        var escape = Vector3.Zero;
        foreach (var course in courses)
        {
            float safe = CastWingMotion(space, wings, course * ObstacleEscapeDistance);
            if (safe >= 1) return course * ObstacleEscapeDistance;
            float distance = safe * ObstacleEscapeDistance;
            if (distance <= longest) continue;
            longest = distance;
            escape = course * distance;
        }
        return escape;
    }

    private void FlyOutOfContact(PhysicsDirectSpaceState3D space, ref Bird bird, Vector3 previousGround, float dt)
    {
        float remaining = bird.ObstacleEscape.Length();
        var direction = bird.ObstacleEscape / remaining;
        float speed = Mathf.Min(bird.Pace, Mathf.Max(0, previousGround.Dot(direction)) + MaxGroundAcceleration * dt);
        float distance = Mathf.Min(remaining, speed * dt);
        var motion = direction * distance;
        float safe = WingTravelFraction(space, bird.Position, motion);
        bird.Position += motion * safe;
        bird.ObstacleEscape = safe < 1 || distance >= remaining ? Vector3.Zero : direction * (remaining - distance);
        bird.CruiseAir = direction * bird.Pace - bird.Wind;
        bird.StrongLiftTime = 0;
        Orient(ref bird, motion * (safe / dt) - bird.Wind, dt);
    }

    private static Vector3 SmoothGroundTravel(Vector3 previous, Vector3 desired, float dt)
    {
        var ground = previous.MoveToward(desired, MaxGroundAcceleration * dt);
        if (Mathf.Min(previous.LengthSquared(), ground.LengthSquared()) < 1) return ground;
        return TurnToward(previous.Normalized(), ground.Normalized(), MaxGroundTurnRate * dt) * ground.Length();
    }

    private static Vector3 Steer(ref Bird bird, float dt)
    {
        const float glideEnergyGain = 0.45f;
        float speed = bird.AirVelocity.Length();
        var direction = speed > 0.1f ? bird.AirVelocity / speed : bird.Heading;
        var goal = bird.CruiseAir.LengthSquared() > 0.01f ? bird.CruiseAir.Normalized() : bird.Heading;
        float target = Mathf.Max(StallAirspeed, bird.CruiseAir.Length());
        float acceleration = Mathf.Clamp((target - speed) * 1.4f, -3.8f, 3.8f);
        if (bird.Motion.Clip == GullClip.Glide)
            acceleration -= Gravity * direction.Y * glideEnergyGain;
        speed = Mathf.Max(0, speed + acceleration * dt);
        float yaw = Mathf.Atan2(direction.X, direction.Z);
        float error = Mathf.AngleDifference(yaw, Mathf.Atan2(goal.X, goal.Z));
        float turnLimit = Mathf.Min(1.65f, Gravity * Mathf.Tan(MaxBank) / Mathf.Max(speed, StallAirspeed));
        bird.YawRate = Mathf.MoveToward(bird.YawRate, Mathf.Clamp(error * 2.4f, -turnLimit, turnLimit), 2.2f * dt);
        yaw += bird.YawRate * dt;
        float pitch = Mathf.MoveToward(Mathf.Asin(Mathf.Clamp(direction.Y, -1, 1)),
            Mathf.Asin(Mathf.Clamp(goal.Y, -1, 1)), 0.85f * dt);
        return new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch)) * speed;
    }

    private void Orient(ref Bird bird, Vector3 velocity, float dt)
    {
        var direction = velocity.Normalized();
        var previous = bird.AirVelocity.LengthSquared() > 0.01f ? bird.AirVelocity.Normalized() : bird.Heading;
        float turn = Flat(previous).Cross(Flat(direction)).Y;
        float bankLimit = MaxBank * Mathf.SmoothStep(0, StallAirspeed + 0.5f, velocity.Length());
        float bank = Mathf.Clamp(Mathf.Atan2(-turn * bird.AirVelocity.Length(), Gravity * dt), -bankLimit, bankLimit);
        if (IsDeparting(bird) && !DeadCalm)
            bank += Mathf.Sin(_simulatedSeconds * 9 + bird.Boldness * Mathf.Tau) * bird.Gust * 0.24f;
        bird.Bank = Mathf.Lerp(bird.Bank, bank, 1 - Mathf.Exp(-4 * dt));
        if (direction.LengthSquared() > 0.5f)
            bird.Heading = TurnToward(bird.Heading, direction, 2.4f * dt);
        bird.AirVelocity = velocity;
    }

    private static Vector3 TurnToward(Vector3 from, Vector3 to, float maxAngle)
    {
        float angle = from.AngleTo(to);
        if (angle <= maxAngle) return to;
        var axis = from.Cross(to);
        if (axis.LengthSquared() < 0.00001f) axis = Vector3.Up;
        return from.Rotated(axis.Normalized(), maxAngle).Normalized();
    }
}
