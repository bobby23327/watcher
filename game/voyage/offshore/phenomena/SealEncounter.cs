using Godot;
using System;

internal enum SealEncounterPhase { Watching, Departing }

internal readonly record struct SealEncounterState(Vector3 Position, SealEncounterPhase Phase, float PhaseSeconds);

internal sealed class SealEncounter : SeaPhenomenon
{
    private const float PerchClearance = 0.13f;
    private const float PerchSpacing = 0.85f;
    private const float AlertDistance = 45f;
    private const float QuietThrottle = 0.20f;
    private const float QuietSpeed = 1.6f;
    private const float LoudThrottle = 0.38f;
    private const float LoudSpeed = 3.6f;
    private const float WatchSeconds = 6f;
    private const float ExitSeconds = 4.4f;
    private const float ExitWaveExcess = 0.10f;
    private const float ExitRunMeters = 10f;
    private const float PerchGroundOffset = 0.025f;
    private static readonly float[] PerchRadii = [0.95f, 1.8f, 3.1f];

    private readonly Node3D _root;
    private readonly Ocean _sea;
    private readonly Func<Vector2, float?> _height;
    private readonly Seal[] _seals;
    private readonly int _sentinel;
    private SealEncounterPhase? _action;
    private float _actionTime;
    private bool _alreadyWatched;
    private Vector2 _waterward;

    internal SealEncounter(Node3D parent, Ocean sea, SeaPhenomenonMeshes assets, Vector2 chartPosition,
        Random random, Func<Vector2, float?> height, in SeaPhenomenonFrame frame)
        : base(SeaPhenomenonKind.Seal, chartPosition)
    {
        _sea = sea;
        _height = height;
        float? centralHeight = height(chartPosition);
        if (!IsDryRock(centralHeight, frame.Tide))
            throw new InvalidOperationException($"The seal perch at {chartPosition} requires dry rock.");
        Span<Vector2> perches = stackalloc Vector2[4];
        Span<float> elevations = stackalloc float[4];
        perches[0] = chartPosition;
        elevations[0] = centralHeight.Value;
        int target = random.Next(2, 5), count = 1;
        while (count < target && TryFindPerch(chartPosition, height, frame.Tide, perches[..count], out var perch, out float elevation))
        {
            perches[count] = perch;
            elevations[count] = elevation;
            count++;
        }
        if (count < 2) throw new InvalidOperationException($"The seal perch at {chartPosition} cannot fit a pair.");
        _root = AddRoot(parent, "SealHaulOut");
        _seals = new Seal[count];
        for (int index = 0; index < count; index++)
            _seals[index] = CreateSeal(assets, perches[index], elevations[index], random);
        _sentinel = random.Next(count);
    }

    internal static bool IsDryRock(float? height, float tide)
    {
        if (height is not float ground) return false;
        if (!float.IsFinite(ground)) throw new InvalidOperationException("Seal perch height must be finite.");
        return ground > tide + PerchClearance;
    }

    internal static bool HasPair(Vector2 center, Func<Vector2, float?> height, float tide)
    {
        if (!IsDryRock(height(center), tide)) return false;
        ReadOnlySpan<Vector2> occupied = [center];
        return TryFindPerch(center, height, tide, occupied, out _, out _);
    }

    private static bool TryFindPerch(Vector2 center, Func<Vector2, float?> height, float tide,
        ReadOnlySpan<Vector2> occupied, out Vector2 point, out float elevation)
    {
        foreach (float radius in PerchRadii)
        {
            const int PerchSpokes = 12;
            for (int spoke = 0; spoke < PerchSpokes; spoke++)
            {
                Vector2 candidate = center + Vector2.FromAngle(spoke * Mathf.Tau / PerchSpokes) * radius;
                if (!Spaced(candidate, occupied)) continue;
                float? ground = height(candidate);
                if (!IsDryRock(ground, tide)) continue;
                point = candidate;
                elevation = ground.Value;
                return true;
            }
        }
        point = default;
        elevation = default;
        return false;
    }

    private static bool Spaced(Vector2 candidate, ReadOnlySpan<Vector2> occupied)
    {
        foreach (Vector2 point in occupied)
            if (point.DistanceSquaredTo(candidate) < PerchSpacing * PerchSpacing) return false;
        return true;
    }

    private Seal CreateSeal(SeaPhenomenonMeshes assets, Vector2 point, float height, Random random)
    {
        float yaw = Range(random, -Mathf.Pi, Mathf.Pi);
        var pose = new Node3D { Rotation = new(0, yaw, 0), Scale = Vector3.One * Range(random, 0.86f, 1.18f) };
        var (bodyMesh, headMesh) = assets.Seal(random.Next(3));
        var body = SeaPhenomenonMeshes.Model("Seal", bodyMesh);
        var head = SeaPhenomenonMeshes.Model("Head", headMesh);
        head.Position = new(0f, 0.29f, -0.64f);
        _root.AddChild(pose);
        pose.AddChild(body);
        pose.AddChild(head);
        return new(pose, body, head, point, height, yaw, Range(random, 0f, 0.62f), Range(random, -0.15f, 0.15f));
    }

    internal SealEncounterState? State()
    {
        if (_action is not SealEncounterPhase action) return null;
        var member = _seals[action == SealEncounterPhase.Watching ? _sentinel : 0];
        return new SealEncounterState(member.Pose.GlobalPosition, action, _actionTime);
    }

    protected override void Advance(in SeaPhenomenonFrame frame, float environmentDelta)
    {
        _root.GlobalPosition = Point(ChartPosition - frame.ChartOrigin, 0f);
        float speed = frame.Velocity.Length();
        float throttle = Mathf.Abs(frame.Throttle);
        bool near = ChartPosition.DistanceSquaredTo(frame.BoatChart) <= AlertDistance * AlertDistance;
        bool rough = frame.StormApproaching || frame.WaveRms > SeaPhenomenonConditions.SealWaveLimit + ExitWaveExcess;
        bool startled = near && (throttle >= LoudThrottle || speed >= LoudSpeed);
        if (_action != SealEncounterPhase.Departing && (rough || startled || _seals[0].Ground < frame.Tide))
        {
            _waterward = FindWater(frame);
            (_action, _actionTime) = (SealEncounterPhase.Departing, 0f);
        }
        else if (_action == null && !_alreadyWatched && near && throttle < QuietThrottle && speed < QuietSpeed)
        {
            _alreadyWatched = true;
            (_action, _actionTime) = (SealEncounterPhase.Watching, 0f);
        }
        else if (_action == SealEncounterPhase.Watching && _actionTime >= WatchSeconds)
            _action = null;

        PresentSeals(frame);
        if (_action == SealEncounterPhase.Departing && _actionTime >= ExitSeconds) Retire();
        _actionTime += frame.Delta;
    }

    private Vector2 FindWater(in SeaPhenomenonFrame frame)
    {
        Vector2 towardBoat = (frame.BoatChart - ChartPosition).Normalized();
        if (towardBoat.IsZeroApprox()) towardBoat = -frame.Heading.Normalized();
        Vector2 best = towardBoat;
        float bestDepth = float.NegativeInfinity;
        const int WaterSpokes = 8;
        for (int step = 0; step < WaterSpokes; step++)
        {
            Vector2 direction = towardBoat.Rotated(step * Mathf.Tau / WaterSpokes);
            Vector2 local = ChartPosition + direction * ExitRunMeters - frame.ChartOrigin;
            float depth = _sea.MeanVoyageDepthAt(local) + direction.Dot(towardBoat) * 0.4f;
            if (depth <= bestDepth) continue;
            (best, bestDepth) = (direction, depth);
        }
        return best;
    }

    private void PresentSeals(in SeaPhenomenonFrame frame)
    {
        for (int index = 0; index < _seals.Length; index++)
        {
            var seal = _seals[index];
            float transparency = 1f - Opacity;
            if (_action == SealEncounterPhase.Departing) transparency = PresentDeparture(seal, frame);
            else PresentPerch(seal, frame, index == _sentinel && _action == SealEncounterPhase.Watching);
            seal.Pose.Visible = transparency < 1f;
            seal.Body.Transparency = transparency;
            seal.Head.Transparency = transparency;
        }
    }

    private void PresentPerch(Seal seal, in SeaPhenomenonFrame frame, bool watching)
    {
        seal.Pose.Position = Point(seal.Perch - ChartPosition, seal.Ground + PerchGroundOffset);
        float raise = watching ? Mathf.SmoothStep(0f, 0.65f, _actionTime) *
            (1f - Mathf.SmoothStep(5.1f, WatchSeconds, _actionTime)) : 0f;
        Vector2 toward = (frame.BoatChart - seal.Perch).Normalized();
        float lookYaw = Mathf.Atan2(-toward.X, -toward.Y);
        float turn = Mathf.Clamp(Mathf.AngleDifference(seal.Yaw, lookYaw), -1.1f, 1.1f);
        seal.Head.Rotation = new(raise * 0.62f, raise * turn, 0f);
    }

    private float PresentDeparture(Seal seal, in SeaPhenomenonFrame frame)
    {
        float seconds = Mathf.Max(0f, _actionTime - seal.Delay);
        float move = Mathf.SmoothStep(0.26f, 3.8f, seconds);
        Vector2 heading = _waterward.Rotated(seal.Swerve);
        Vector2 position = seal.Perch + heading * (ExitRunMeters * move);
        float? ground = _height(position);
        float seaDrop = Mathf.SmoothStep(1.8f, 3.78f, seconds);
        float height = ground is float rock && rock > frame.Tide ? rock - seaDrop * 0.85f : frame.Tide - seaDrop * 0.8f;
        height = Mathf.Lerp(seal.Ground, height, Mathf.SmoothStep(0.28f, 1.2f, seconds));
        seal.Pose.Position = Point(position - ChartPosition, height + PerchGroundOffset);
        float yaw = Mathf.Atan2(-heading.X, -heading.Y);
        float turn = Mathf.SmoothStep(0f, 0.72f, seconds);
        float scuttle = 0.13f * Mathf.Sin(seconds * 15f) * (1f - seaDrop) * turn;
        seal.Pose.Rotation = new(scuttle, Mathf.LerpAngle(seal.Yaw, yaw, turn), 0f);
        seal.Head.Rotation = new(0.45f * turn * (1f - seaDrop), 0f, 0f);
        return 1f - Opacity * (1f - Mathf.SmoothStep(2.9f, 3.78f, seconds));
    }

    internal override void Release() => FreeRoot(_root);

    private sealed record Seal(Node3D Pose, MeshInstance3D Body, MeshInstance3D Head, Vector2 Perch,
        float Ground, float Yaw, float Delay, float Swerve);
}
