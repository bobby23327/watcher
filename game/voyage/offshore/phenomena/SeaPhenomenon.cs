using Godot;
using System;

internal enum SeaPhenomenonKind { Fog, Ice, Whale, Seal, Bioluminescence }

internal enum WhaleEncounterPhase { Surfacing, Diving, Submerged }

internal readonly record struct WhaleEncounterState(Vector3 Position, WhaleEncounterPhase Phase, float PhaseSeconds);

internal readonly record struct SeaPhenomenonPatch(Vector2 Center, float Width, float Length, float Yaw, float Strength, float Age);

internal readonly record struct SeaPhenomenonFrame(double EnvironmentSeconds, float Delta, Vector3 BoatPosition,
    Vector2 ChartOrigin, Vector2 Heading, Vector2 Velocity, AirConditions Air, float Tide, float WaveRms,
    float NightFactor, bool StormApproaching, bool AllowSpawn, float Throttle)
{
    internal Vector2 BoatChart => ChartOrigin + SeaPhenomenon.Horizontal(BoatPosition);

    internal void Validate()
    {
        if (!double.IsFinite(EnvironmentSeconds) || EnvironmentSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(EnvironmentSeconds));
        if (!float.IsFinite(Delta) || Delta < 0f) throw new ArgumentOutOfRangeException(nameof(Delta));
        if (!BoatPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(BoatPosition));
        if (!ChartOrigin.IsFinite()) throw new ArgumentOutOfRangeException(nameof(ChartOrigin));
        if (!Heading.IsFinite() || Heading.IsZeroApprox()) throw new ArgumentOutOfRangeException(nameof(Heading));
        if (!Velocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(Velocity));
        if (!float.IsFinite(Tide)) throw new ArgumentOutOfRangeException(nameof(Tide));
        if (!float.IsFinite(WaveRms) || WaveRms < 0f) throw new ArgumentOutOfRangeException(nameof(WaveRms));
        if (!float.IsFinite(NightFactor) || NightFactor is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(NightFactor));
        if (!float.IsFinite(Throttle) || Throttle is < -1f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(Throttle));
    }
}

internal abstract class SeaPhenomenon(SeaPhenomenonKind kind, Vector2 chartPosition)
{
    private const float FadeInSeconds = 3f;
    private const float FadeOutSeconds = 2f;
    private const float FadeDistance = 750f;
    private const float RecycleDistance = 800f;
    private readonly Vector2 _spawnChart = chartPosition;
    private bool _retiring;
    protected Vector2 ChartPosition { get; set; } = chartPosition;
    protected float Age { get; private set; }
    protected float Opacity { get; private set; }
    protected bool Retiring => _retiring;
    internal SeaPhenomenonKind Kind => kind;
    internal bool Finished => _retiring && Opacity <= 0f;

    internal void Appear() => Opacity = 1f;

    internal void Step(in SeaPhenomenonFrame frame, float environmentDelta)
    {
        float distance = ChartPosition.DistanceTo(frame.BoatChart);
        if (distance >= RecycleDistance) Retire();
        float rangeFade = 1f - Mathf.SmoothStep(FadeDistance, RecycleDistance, distance);
        float target = _retiring ? 0f : rangeFade;
        float fadeSeconds = target < Opacity ? FadeOutSeconds : FadeInSeconds;
        Opacity = Mathf.MoveToward(Opacity, target, frame.Delta / fadeSeconds);
        Age += frame.Delta;
        if (!Finished) Advance(frame, environmentDelta);
    }

    protected void Retire() => _retiring = true;

    protected void DriftWithin(Vector2 displacement, float maximumMeters)
    {
        if (Retiring) return;
        var offset = ChartPosition + displacement - _spawnChart;
        if (offset.LengthSquared() >= maximumMeters * maximumMeters)
        {
            offset = offset.LimitLength(maximumMeters);
            Retire();
        }
        ChartPosition = _spawnChart + offset;
    }

    protected abstract void Advance(in SeaPhenomenonFrame frame, float environmentDelta);
    internal virtual void Release() { }

    internal static Node3D AddRoot(Node3D parent, string name)
    {
        var root = new Node3D { Name = name, TopLevel = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        parent.AddChild(root);
        return root;
    }

    internal static Vector2 Horizontal(Vector3 point) => new(point.X, point.Z);
    internal static Vector3 Point(Vector2 point, float height) => new(point.X, height, point.Y);
    internal static float Range(Random random, float minimum, float maximum) => Mathf.Lerp(minimum, maximum, random.NextSingle());

    protected static void FreeRoot(Node3D root)
    {
        root.Hide();
        root.QueueFree();
    }
}
