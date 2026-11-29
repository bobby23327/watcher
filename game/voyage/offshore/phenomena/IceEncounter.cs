using Godot;
using System;

internal sealed class IceEncounter : SeaPhenomenon
{
    // The cleared chart radius covers the whole field, including ice pushed by the hull.
    internal const float ClearanceMeters = 110f;
    private const float DriftLimitMeters = 40f;
    private const int FloeCount = 20;
    private const int SolidFloeCount = 5;
    private const int NearLimit = 6;
    private const float NearDistance = 40f;
    private const float WaveBlendSeconds = 0.5f;
    private const float CurrentDrift = 0.043f;
    private const float WindDrift = 0.016f;
    private const float DisturbanceDamping = 0.32f;
    private const float ContactReach = 0.40f;
    private const float PushSpeed = 0.42f;
    private const float PushDrag = 1.7f;
    private const float MaximumPushDisplacement = 3f;
    private const float GoldenAngle = 2.39996323f;
    private const float CrestAtRest = 0.28f;
    private const float CollisionOpacity = 0.5f;
    private const uint WorldLayer = 1u;
    private static readonly StringName HardObstacle = "offshore_hard_obstacle";
    private static readonly Transform3D HiddenFloe = new(Basis.FromScale(Vector3.One * 0.0001f), Vector3.Down * 100f);

    private readonly Node3D _root;
    private readonly Ocean _sea;
    private readonly SeaPhenomenonMeshes _assets;
    private readonly MultiMeshInstance3D[] _batches;
    private readonly Floe[] _floes;
    private readonly Vector2 _shape;
    private readonly float _yaw;
    private readonly Vector2 _current;
    private Vector2 _fieldVelocity;
    private float _lastVisibility = -1f;

    internal IceEncounter(Node3D parent, Ocean sea, SeaPhenomenonMeshes assets, Vector2 chartPosition,
        Random random, Vector2 windHeading) : base(SeaPhenomenonKind.Ice, chartPosition)
    {
        _sea = sea;
        _assets = assets;
        _root = AddRoot(parent, "DriftingIce");
        _shape = new(Range(random, 99f, 122f), Range(random, 64f, 89f));
        _yaw = Mathf.Atan2(windHeading.X, windHeading.Y) + Range(random, -0.5f, 0.5f);
        float currentYaw = _yaw + Range(random, -0.8f, 0.8f);
        _current = new(Mathf.Sin(currentYaw), Mathf.Cos(currentYaw));
        var counts = new int[3];
        _floes = new Floe[FloeCount];
        for (int index = 0; index < _floes.Length; index++)
        {
            var floe = CreateFloe(index, random);
            floe.InstanceIndex = counts[(int)floe.Form]++;
            _floes[index] = floe;
        }
        _batches = new MultiMeshInstance3D[counts.Length];
        for (int variant = 0; variant < _batches.Length; variant++)
            _batches[variant] = CreateBatch((IceForm)variant, counts[variant]);
    }

    internal int NearCount { get; private set; }
    private Floe Sample => _floes[0];

    internal SeaPhenomenonPatch Damping(Vector2 origin) =>
        new(ChartPosition - origin, _shape.X, _shape.Y, _yaw, DisturbanceDamping * Opacity, Age);

    protected override void Advance(in SeaPhenomenonFrame frame, float environmentDelta)
    {
        Vector2 before = ChartPosition;
        DriftWithin((_current * CurrentDrift + frame.Air.Velocity * WindDrift) * frame.Delta, DriftLimitMeters);
        _fieldVelocity = frame.Delta > 0f ? (ChartPosition - before) / frame.Delta : Vector2.Zero;
        _root.GlobalPosition = Point(ChartPosition - frame.ChartOrigin, frame.Tide);

        Span<int> nearest = stackalloc int[NearLimit];
        Span<float> distances = stackalloc float[NearLimit];
        Span<Vector3> positions = stackalloc Vector3[NearLimit];
        Span<float> heights = stackalloc float[NearLimit];
        NearCount = SelectNearest(frame, nearest, distances);
        for (int i = 0; i < NearCount; i++)
        {
            Vector2 local = ChartPosition + _floes[nearest[i]].Offset - frame.ChartOrigin;
            positions[i] = Point(local, 0f);
        }
        if (NearCount != 0) _sea.SampleRenderedDepths(positions[..NearCount], heights[..NearCount]);
        PresentFloes(frame, nearest[..NearCount], heights[..NearCount]);
        PresentVisibility();
    }

    private int SelectNearest(in SeaPhenomenonFrame frame, Span<int> nearest, Span<float> distances)
    {
        distances.Fill(NearDistance * NearDistance);
        int count = 0;
        for (int index = 0; index < _floes.Length; index++)
        {
            Floe floe = _floes[index];
            if (floe.Collected) continue;
            floe.PushOffset = (floe.PushOffset + floe.PushVelocity * frame.Delta).LimitLength(MaximumPushDisplacement);
            floe.PushVelocity *= Mathf.Exp(-PushDrag * frame.Delta);
            float distance = frame.BoatChart.DistanceSquaredTo(ChartPosition + floe.Offset);
            if (distance >= distances[^1]) continue;
            int rank = Math.Min(count, NearLimit - 1);
            while (rank > 0 && distance < distances[rank - 1])
            {
                distances[rank] = distances[rank - 1];
                nearest[rank] = nearest[rank - 1];
                rank--;
            }
            distances[rank] = distance;
            nearest[rank] = index;
            count = Math.Min(NearLimit, count + 1);
        }
        return count;
    }

    private void PresentFloes(in SeaPhenomenonFrame frame, ReadOnlySpan<int> nearest, ReadOnlySpan<float> heights)
    {
        for (int index = 0; index < _floes.Length; index++)
        {
            Floe floe = _floes[index];
            if (floe.Collected) continue;
            int closeIndex = nearest.IndexOf(index);
            floe.Near = closeIndex >= 0;
            if (floe.Near) floe.NearHeight = heights[closeIndex] - frame.Tide;
            var pose = Pose(floe, frame);
            var batch = _batches[(int)floe.Form].Multimesh;
            batch.SetInstanceTransform(floe.InstanceIndex, new(pose.Basis.ScaledLocal(floe.Size), pose.Origin));
            PresentCollision(floe, pose);
        }
    }

    private Transform3D Pose(Floe floe, in SeaPhenomenonFrame frame)
    {
        float waveTime = _sea.VoyageWaveSeconds;
        Vector2 point = ChartPosition + floe.Offset;
        float swell = point.Dot(_current) * 0.17f - waveTime * 0.92f;
        float crossing = point.Dot(_current.Orthogonal()) * 0.26f - waveTime * 1.24f + floe.Phase;
        float amplitude = Mathf.Clamp(frame.WaveRms * 0.42f, 0.012f, 0.52f);
        float distantHeight = amplitude * (Mathf.Sin(swell) + 0.30f * Mathf.Sin(crossing));
        float detail = floe.Near ? 1f : 0f;
        floe.WaveBlend = frame.Delta > 0f ? Mathf.MoveToward(floe.WaveBlend, detail, frame.Delta / WaveBlendSeconds) : detail;
        float height = Mathf.Lerp(distantHeight, floe.NearHeight, floe.WaveBlend);
        float heightInWorld = frame.Tide + height;
        floe.VerticalVelocity = floe.Near && floe.WasNear && frame.Delta > 0f
            ? (heightInWorld - floe.PreviousWaterline) / frame.Delta : 0f;
        floe.PreviousWaterline = heightInWorld;
        floe.WasNear = floe.Near;
        floe.Pose = new(Basis.FromEuler(new(amplitude * 0.16f * Mathf.Cos(swell), floe.Yaw,
            amplitude * 0.13f * Mathf.Cos(crossing))), Point(floe.Offset, height));
        return floe.Pose;
    }

    private void PresentCollision(Floe floe, Transform3D pose)
    {
        bool enabled = floe.Near && (floe.Solid || floe == Sample) && Opacity > CollisionOpacity && !Retiring;
        if (enabled && floe.Body == null) AddCollision(floe);
        SetCollision(floe, enabled);
        if (enabled) floe.Body.Transform = pose;
    }

    private static void SetCollision(Floe floe, bool enabled)
    {
        if (floe.CollisionEnabled == enabled) return;
        floe.CollisionEnabled = enabled;
        floe.Shape.Disabled = !enabled;
        floe.Body.CollisionLayer = enabled && floe.Solid ? WorldLayer : 0u;
        if (!floe.Solid) return;
        if (enabled) floe.Body.AddToGroup(HardObstacle);
        else floe.Body.RemoveFromGroup(HardObstacle);
    }

    private void AddCollision(Floe floe)
    {
        floe.Body = new AnimatableBody3D
        {
            Name = floe.Solid ? "ThickIce" : "IceSample", CollisionLayer = 0u, CollisionMask = 0u, SyncToPhysics = false
        };
        Vector3[] source = _assets.Ice(floe.Form).Hull;
        var points = new Vector3[source.Length];
        for (int index = 0; index < points.Length; index++) points[index] = source[index] * floe.Size;
        floe.Shape = new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = points }, Disabled = true };
        floe.Body.AddChild(floe.Shape);
        _root.AddChild(floe.Body);
    }

    private void PresentVisibility()
    {
        if (_lastVisibility == Opacity) return;
        _lastVisibility = Opacity;
        foreach (var mesh in _batches)
        {
            mesh.Visible = Opacity > 0f;
            mesh.Transparency = 1f - Opacity;
        }
    }

    internal bool TryGetSample(out Vector3 position, out Vector3 velocity, out CollisionObject3D collider)
    {
        if (Sample.Collected || !Sample.CollisionEnabled || Retiring)
        {
            position = velocity = default;
            collider = null;
            return false;
        }
        position = TopOf(Sample, Vector2.Zero);
        velocity = Point(_fieldVelocity + Sample.PushVelocity, Sample.VerticalVelocity);
        collider = Sample.Body;
        return true;
    }

    internal bool TakeSample()
    {
        if (!TryGetSample(out _, out _, out _)) return false;
        Sample.Collected = true;
        Sample.CollisionEnabled = false;
        Sample.Shape.Disabled = true;
        _batches[(int)Sample.Form].Multimesh.SetInstanceTransform(Sample.InstanceIndex, HiddenFloe);
        return true;
    }

    internal bool TryPush(Vector3 hook, Vector2 direction, out Vector3 contact)
    {
        contact = default;
        if (direction.IsZeroApprox() || Retiring || Opacity <= CollisionOpacity) return false;
        Floe target = null;
        float distance = ContactReach * ContactReach;
        foreach (var floe in _floes)
        {
            if (!floe.Near || floe.Solid || floe.Collected) continue;
            var center = SeaPhenomenon.Horizontal(hook - (_root.GlobalPosition + floe.Pose.Origin)).Rotated(floe.Yaw);
            var radii = new Vector2(floe.Size.X, floe.Size.Z) * 0.44f;
            Vector3 hit = TopOf(floe, (center / radii).LimitLength() * radii);
            float reach = hit.DistanceSquaredTo(hook);
            if (reach > distance) continue;
            (distance, target, contact) = (reach, floe, hit);
        }
        if (target == null) return false;
        target.PushVelocity = (target.PushVelocity + direction.Normalized() * PushSpeed).LimitLength(PushSpeed * 1.5f);
        return true;
    }

    private Vector3 TopOf(Floe floe, Vector2 offset) =>
        _root.GlobalPosition + floe.Pose * Point(offset, CrestAtRest * floe.Size.Y);

    private Floe CreateFloe(int index, Random random)
    {
        bool solid = index is > 0 and <= SolidFloeCount;
        IceForm form = solid ? (index == SolidFloeCount ? IceForm.Slab : IceForm.Ridge)
            : index % 3 == 2 ? IceForm.Slab : IceForm.Pan;
        Vector3 size = form switch
        {
            IceForm.Pan => new(Range(random, 0.9f, 2.8f), Range(random, 0.30f, 0.51f), Range(random, 0.8f, 2.2f)),
            IceForm.Slab when solid => new(4.0f, 1.38f, 2.65f),
            IceForm.Slab => new(Range(random, 1.5f, 2.7f), Range(random, 0.45f, 0.68f), Range(random, 1.1f, 2.3f)),
            IceForm.Ridge => new(Range(random, 2.7f, 5.6f), Range(random, 1.6f, 3.5f), Range(random, 1.8f, 4.4f)),
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        float radius = 0.47f * Mathf.Sqrt((float)index / (FloeCount - 1));
        float angle = index * GoldenAngle + Range(random, -0.24f, 0.24f);
        Vector2 offset = (Vector2.FromAngle(angle) * _shape * radius).Rotated(-_yaw);
        return new Floe
        {
            Form = form, Size = index == 0 ? new Vector3(0.58f, 0.23f, 0.46f) : size, BaseOffset = offset,
            Solid = solid, Yaw = Range(random, -Mathf.Pi, Mathf.Pi), Phase = Range(random, 0f, Mathf.Tau)
        };
    }

    private MultiMeshInstance3D CreateBatch(IceForm form, int count)
    {
        var mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = _assets.Ice(form).Mesh, InstanceCount = count,
            CustomAabb = new Aabb(new(-70f, -6f, -70f), new(140f, 12f, 140f))
        };
        var instance = new MultiMeshInstance3D
        {
            Name = form.ToString(), Multimesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false
        };
        _root.AddChild(instance);
        return instance;
    }

    internal override void Release()
    {
        foreach (var floe in _floes)
            SetCollision(floe, enabled: false);
        FreeRoot(_root);
    }

    private sealed class Floe
    {
        internal IceForm Form;
        internal Vector3 Size;
        internal bool Solid;
        internal Vector2 BaseOffset;
        internal float Yaw;
        internal float Phase;
        internal int InstanceIndex;
        internal Vector2 PushOffset, PushVelocity;
        internal Vector2 Offset => BaseOffset + PushOffset;
        internal float WaveBlend, NearHeight, PreviousWaterline, VerticalVelocity;
        internal bool Near, WasNear, Collected, CollisionEnabled;
        internal Transform3D Pose;
        internal AnimatableBody3D Body;
        internal CollisionShape3D Shape;
    }
}
