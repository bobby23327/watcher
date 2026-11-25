using Godot;
using System;
using Activity = Watcher.Domain.Environment.GullActivity;
using static GullHabitat;

public partial class Gulls
{
    private const int TopologicalNeighbours = 6;
    private const float RearBlindCosine = -0.819152f;
    private const float SeparationRadius = 2.8f;
    private const float LiftAttractionRadius = 15;
    private const float FlushRadius = 5;
    private const float WatchRadius = 10;
    private const float CallPoseSeconds = 0.35f;
    private readonly float[] _distanceSquared = new float[FlockSize * FlockSize];

    private readonly record struct PlayerObservation(Vector3 Eyes, Vector3 Feet, Vector3 Velocity);
    private readonly record struct FlockForces(Vector3 Alignment, Vector3 Cohesion, Vector3 Separation, Vector3 Lift);

    private void CacheDistances()
    {
        for (int i = 0; i < FlockSize; i++)
            for (int j = i + 1; j < FlockSize; j++)
            {
                float squared = _birds[i].Position.DistanceSquaredTo(_birds[j].Position);
                _distanceSquared[i * FlockSize + j] = _distanceSquared[j * FlockSize + i] = squared;
            }
    }

    private Vector3 FlockSteering(int index, bool departing)
    {
        Span<int> neighbours = stackalloc int[TopologicalNeighbours];
        int count = FindTopologicalNeighbours(index, neighbours);
        var sum = SumFlockForces(index, neighbours[..count]);
        if (departing) return DeadCalm ? sum.Cohesion * 0.085f + sum.Separation * 4
            + sum.Alignment * 0.10f : sum.Separation * 2.2f;
        return sum.Alignment * 0.27f + sum.Cohesion * 0.13f + sum.Separation * 5 + sum.Lift * 0.11f;
    }

    private int FindTopologicalNeighbours(int index, Span<int> nearest)
    {
        ref readonly var bird = ref _birds[index];
        var distances = _distanceSquared.AsSpan(index * FlockSize, FlockSize);
        int count = 0;
        for (int i = 0; i < FlockSize; i++)
        {
            float squared = distances[i];
            if (_birds[i].Mode != Activity.Soaring || squared < 0.000001f) continue;
            var offset = _birds[i].Position - bird.Position;
            if (bird.Heading.Dot(offset) < RearBlindCosine * Mathf.Sqrt(squared)) continue;
            int at = count;
            if (at == nearest.Length)
            {
                if (squared >= distances[nearest[at - 1]]) continue;
                at--;
            }
            else count++;
            for (; at > 0 && squared < distances[nearest[at - 1]]; at--) nearest[at] = nearest[at - 1];
            nearest[at] = i;
        }
        return count;
    }

    private FlockForces SumFlockForces(int index, ReadOnlySpan<int> neighbours)
    {
        ref readonly var bird = ref _birds[index];
        Vector3 alignment = default, cohesion = default, repulsion = default, lift = default;
        float weight = 0;
        foreach (int otherIndex in neighbours)
        {
            ref readonly var other = ref _birds[otherIndex];
            var offset = other.Position - bird.Position;
            float distance = Mathf.Sqrt(_distanceSquared[index * FlockSize + otherIndex]);
            float local = 1 / (1 + distance * 0.09f);
            alignment += (other.AirVelocity - bird.AirVelocity) * local;
            cohesion += offset.LimitLength(12) * local;
            repulsion -= offset / distance * Mathf.Max(0, 1 - distance / SeparationRadius);
            weight += local;
        }
        for (int i = 0; i < FlockSize; i++)
        {
            ref readonly var other = ref _birds[i];
            float squared = _distanceSquared[index * FlockSize + i];
            if (i == index || other.Mode != Activity.Soaring || other.StrongLiftTime < 0.9f ||
                squared > LiftAttractionRadius * LiftAttractionRadius) continue;
            var offset = other.Position - bird.Position;
            lift += offset * (1 - Mathf.Sqrt(squared) / LiftAttractionRadius);
        }
        lift = lift.LimitLength(12);
        return weight > 0 ? new(alignment / weight, cohesion / weight, repulsion, lift) : new(default, default, default, lift);
    }

    private PlayerObservation? PatrolObserver(Camera3D camera)
    {
        if (camera?.GetParent() is not PatrolPlayer player || player.Lens != camera || !player.IsPhysicsProcessing() ||
            player.GetParent() is not Main visit || visit.Station?.Ocean.Birds != this) return null;
        return new(camera.GlobalPosition, player.GlobalPosition, player.Velocity);
    }

    private void UpdateSocial(PhysicsDirectSpaceState3D space, ref Bird bird, int index, PlayerObservation? observer, float dt)
    {
        bird.CallIn -= dt;
        bird.CallPose = Mathf.Max(0, bird.CallPose - dt);
        bird.PlayerLook = Vector3.Zero;
        if (bird.Mode == Activity.Soaring && bird.CallIn <= 0) Call(ref bird, GullCall.Cruise);
        if (bird.Mode != Activity.Perched) return;
        FaceWind(ref bird, dt);
        if (observer is { } player) ObservePlayer(ref bird, player, dt);
        bird.AlarmIn -= dt;
        if (bird.AlarmIn > 0) return;
        var away = observer is { } source && bird.PlayerLook != Vector3.Zero
            ? Flat(bird.Position - source.Feet).Normalized() : Vector3.Zero;
        PrepareLaunch(space, ref bird, away);
        bird.Mode = Activity.PushOff;
        bird.AlarmIn = float.PositiveInfinity;
        Call(ref bird, GullCall.Launch);
        FlushNeighbours(index);
    }

    private static void FaceWind(ref Bird bird, float dt)
    {
        var wind = Flat(bird.Wind);
        float turnRate = Mathf.SmoothStep(0.8f, 6, wind.Length()) * 0.8f;
        if (turnRate > 0) bird.Heading = TurnToward(bird.Heading, -wind.Normalized(), dt * turnRate);
    }

    private void ObservePlayer(ref Bird bird, PlayerObservation player, float dt)
    {
        var away = bird.Position - player.Feet;
        float distance = away.Length();
        if (distance > WatchRadius) return;
        bird.PlayerLook = (player.Eyes - bird.Position).Normalized();
        float closing = distance > 0.01f ? away.Dot(player.Velocity) / distance : 0;
        float range = Mathf.Lerp(5, 3.5f, bird.Boldness);
        if (distance < range && closing > Mathf.Lerp(0.9f, 1.7f, bird.Boldness))
            ScheduleAlarm(ref bird, 0);
        else if (distance <= range && float.IsPositiveInfinity(bird.AlarmIn))
            ScheduleAlarm(ref bird, Mathf.Lerp(0.7f, 4.2f, bird.Boldness) + dt);
    }

    private void FlushNeighbours(int index)
    {
        var origin = _birds[index].Position;
        for (int i = 0; i < FlockSize; i++)
        {
            ref var other = ref _birds[i];
            if (i == index || other.Mode != Activity.Perched ||
                origin.DistanceSquaredTo(other.Position) > FlushRadius * FlushRadius) continue;
            ScheduleAlarm(ref other);
        }
    }

    private void ScheduleAlarm(ref Bird bird) => ScheduleAlarm(ref bird, _detailRandom.RandfRange(0.15f, 0.7f));

    private static void ScheduleAlarm(ref Bird bird, float delay)
    {
        bird.AlarmIn = Mathf.Min(bird.AlarmIn, delay);
        bird.RestIn = Mathf.Min(bird.RestIn, Mathf.Max(bird.AlarmIn, 0) + NormalStep);
    }

    private void Call(ref Bird bird, GullCall kind)
    {
        bird.CallPose = CallPoseSeconds;
        bird.CallIn = _detailRandom.RandfRange(20, 52);
        if (!Accelerated) _calls.Play(kind, bird.Position);
    }
}
