using Godot;
using System;

internal sealed class HornCord
{
    private const int LinkCount = 3;
    private const int SimulationHz = 120;
    private const int MaxSubsteps = 24;
    private const float RestLength = 0.46f;
    private const float PullTravel = 0.17f;
    private const float JointMassRelativeToPendant = 0.25f;
    private const float MinDownwardLoad = 5f;
    private const float MaxDownwardLoad = 20f;
    private const float HeldDownwardLoad = 27.6f;
    private const float SwingDamping = 4.6f;
    private const float MaxLinkLateralFraction = 0.5f;

    private readonly MultiMesh _links;
    private readonly float _linkMeshSpan;
    private readonly Vector2[] _offsets = new Vector2[LinkCount];
    private readonly Vector2[] _velocities = new Vector2[LinkCount];

    internal Marker3D Grip { get; }
    internal float GripRadius { get; }

    internal HornCord(Node3D support)
    {
        _links = support.GetNode<MultiMeshInstance3D>("Cord").Multimesh;
        Grip = support.GetNode<Marker3D>("Grip");
        if (_links?.Mesh is not CapsuleMesh strand || !_links.ResourceLocalToScene ||
            _links.TransformFormat != MultiMesh.TransformFormatEnum.Transform3D || _links.InstanceCount != LinkCount ||
            strand.Radius <= 0f || strand.Height <= 2f * strand.Radius)
            throw new InvalidOperationException("The horn cord needs three local, rounded strand spans.");
        if (Grip.GetNode<MeshInstance3D>("Weight").Mesh is not CapsuleMesh pendant || pendant.Radius <= 0f)
            throw new InvalidOperationException("The horn grip needs a rounded pendant with a positive radius.");
        GripRadius = pendant.Radius;
        _linkMeshSpan = strand.Height - 2f * strand.Radius;
        SetBounds(strand.Radius);
        Present(RestLength / LinkCount);
        _links.ResetInstancesPhysicsInterpolation();
    }

    internal void Advance(float delta, Vector3 gravity, float pull)
    {
        float length = (RestLength + pull * PullTravel) / LinkCount;
        float load = Mathf.Clamp(-gravity.Y, MinDownwardLoad, MaxDownwardLoad) + pull * HeldDownwardLoad;
        var lateralAcceleration = new Vector2(gravity.X, gravity.Z);
        float simulatedSeconds = Mathf.Min(delta, (float)MaxSubsteps / SimulationHz);
        int steps = Mathf.CeilToInt(simulatedSeconds * SimulationHz);
        float step = simulatedSeconds / steps;
        for (int i = 0; i < steps; i++)
        {
            AdvanceVelocities(step, lateralAcceleration, load / length);
            AdvanceJoints(step, length * MaxLinkLateralFraction);
        }
        Present(length);
    }

    private void AdvanceVelocities(float step, Vector2 lateralAcceleration, float tensionPerMeter)
    {
        // Each span carries the pendant and the joints below it, so a reversal reaches the free end later.
        for (int i = 0; i < LinkCount; i++)
        {
            bool atPendant = i == LinkCount - 1;
            float mass = atPendant ? 1f : JointMassRelativeToPendant;
            float supportedMass = 1f + (LinkCount - i - 1) * JointMassRelativeToPendant;
            var here = _offsets[i];
            var above = i == 0 ? Vector2.Zero : _offsets[i - 1];
            var force = (above - here) * supportedMass;
            if (!atPendant) force += (_offsets[i + 1] - here) * (supportedMass - mass);
            _velocities[i] += (lateralAcceleration + force * (tensionPerMeter / mass) - _velocities[i] * SwingDamping) * step;
        }
    }

    private void AdvanceJoints(float step, float lateralLimit)
    {
        var above = Vector2.Zero;
        var aboveVelocity = Vector2.Zero;
        for (int i = 0; i < LinkCount; i++)
        {
            var span = _offsets[i] + _velocities[i] * step - above;
            if (span.LengthSquared() > lateralLimit * lateralLimit)
            {
                var outward = span.Normalized();
                span = outward * lateralLimit;
                _velocities[i] -= outward * Mathf.Max(0, (_velocities[i] - aboveVelocity).Dot(outward));
            }
            above += span;
            _offsets[i] = above;
            aboveVelocity = _velocities[i];
        }
    }

    private void Present(float length)
    {
        var end = Vector3.Zero;
        var frame = Basis.Identity;
        // Meet at the centers of the rounded caps so the visible joints stay closed as the cord bends.
        for (int i = 0; i < LinkCount; i++)
        {
            var offset = _offsets[i] - new Vector2(end.X, end.Z);
            var span = new Vector3(offset.X, -Mathf.Sqrt(length * length - offset.LengthSquared()), offset.Y);
            frame = new Basis(new Quaternion(Vector3.Down, span / length));
            var strand = new Basis(frame.X, frame.Y * (length / _linkMeshSpan), frame.Z);
            _links.SetInstanceTransform(i, new(strand, end + span * 0.5f));
            end += span;
        }
        Grip.Transform = new(frame, end);
    }

    private void SetBounds(float radius)
    {
        float maximumLength = RestLength + PullTravel;
        float capOverhang = radius * maximumLength / (LinkCount * _linkMeshSpan);
        float margin = Mathf.Max(radius, capOverhang);
        float reach = maximumLength * MaxLinkLateralFraction + margin;
        _links.CustomAabb = new(new(-reach, -maximumLength - margin, -reach),
            new(2f * reach, maximumLength + 2f * margin, 2f * reach));
    }
}
