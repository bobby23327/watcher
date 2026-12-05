using Godot;
using System;

internal sealed partial class OpeningDebrisCorridor : Node3D
{
    private const uint DebrisCollisionLayer = 1u << 20;
    private const string Kit = "res://world/voyage/shoal_kit/";
    private const float SampleInterval = 0.25f;
    private const float RollRadiansPerMeter = 0.28f;
    private const float MaxRollRadians = 0.10f;
    private const float SubmergenceMeters = 0.18f;
    private const float MinContactHeight = 1.4f;
    private const float ContactLengthFraction = 0.78f;
    private const float ContactWidthFraction = 0.72f;
    private static readonly Vector2 Start = new(-420f, 680f);
    private static readonly Vector2 Approach = (new Vector2(-80f, 180f) - Start).Normalized();
    private static readonly Vector2 Across = new(-Approach.Y, Approach.X);
    private static readonly Placement[] Placements =
    [
        new(52f, -11f, "driftwood/drift_trunk_bent_a", 2.1f, -12f),
        new(129f, 13f, "buoys/wreck_warning_can", 1.6f, 67f, Buoy: true),
        new(207f, -8f, "driftwood/drift_rootball_a", 1.9f, 18f),
        new(284f, 9f, "driftwood/drift_trunk_bent_b", 2.15f, -33f),
        new(361f, -13f, "buoys/wreck_spar_beached", 1.8f, -71f, Buoy: true),
        new(438f, 15f, "driftwood/drift_fork_branch_a", 2.3f, 42f),
        new(518f, -19f, "driftwood/drift_rootball_b", 1.7f, 8f),
    ];

    private readonly record struct Placement(float Along, float Offset, string Mesh, float Scale, float Yaw, bool Buoy = false);
    private readonly record struct PreparedDebris(ArrayMesh Mesh, Vector2 EnginePoint, float Height);

    private struct Debris(AnimatableBody3D body, Basis heading, Vector2 enginePoint, float height)
    {
        internal readonly AnimatableBody3D Body = body;
        internal readonly Basis Heading = heading;
        internal Vector2 EnginePoint = enginePoint;
        internal Vector2 Previous = new(height, 0f);
        internal Vector2 Target = new(height, 0f);
    }

    private Debris[] _debris;
    private Ocean _ocean;
    private SurveyBoat _hullWithDebrisContact;
    private double _sampleElapsed;

    internal bool IsActive => _debris != null;
    internal int ActiveCount => _debris?.Length ?? 0;

    internal void Activate(Ocean ocean, VoyageFrame frame)
    {
        ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(frame);
        if (IsActive) throw new InvalidOperationException("The opening debris corridor is already active.");
        if (!IsInsideTree() || !ocean.IsInsideTree() || !ocean.VoyageOpenWaterEnabled)
            throw new InvalidOperationException("The debris corridor requires a live voyage sea and an attached node.");

        var wood = Load<ShaderMaterial>(Kit + "materials/shoal_driftwood.tres");
        var buoy = Load<ShaderMaterial>(Kit + "materials/shoal_buoy_wreck.tres");
        var prepared = PrepareDebris(ocean, frame.Origin);
        EnableHullContact();
        _debris = new Debris[Placements.Length];
        for (int i = 0; i < _debris.Length; i++)
        {
            var placement = Placements[i];
            _debris[i] = PlaceDebris(i, placement, prepared[i], placement.Buoy ? buoy : wood);
        }
        _ocean = ocean;
        _sampleElapsed = 0d;
    }

    internal void Step(float delta)
    {
        if (_debris == null || delta == 0f) return;
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));

        _sampleElapsed += delta;
        bool sample = _sampleElapsed >= SampleInterval;
        // A long step can only observe the current ocean snapshot.
        if (sample) _sampleElapsed %= SampleInterval;
        float blend = Mathf.SmoothStep(0f, 1f, (float)(_sampleElapsed / SampleInterval));
        foreach (ref var item in _debris.AsSpan())
        {
            if (sample) SampleSurface(ref item);
            if (sample || item.Previous != item.Target) SetPose(in item, item.Previous.Lerp(item.Target, blend));
        }
    }

    internal void Rebase(Vector3 shift)
    {
        if (_debris == null || shift == Vector3.Zero) return;
        if (!shift.IsFinite()) throw new ArgumentOutOfRangeException(nameof(shift));
        foreach (ref var item in _debris.AsSpan())
        {
            item.EnginePoint += new Vector2(shift.X, shift.Z);
            item.Previous.X += shift.Y;
            item.Target.X += shift.Y;
            item.Body.GlobalPosition += shift;
            item.Body.ForceUpdateTransform();
            item.Body.ResetPhysicsInterpolation();
        }
    }

    internal void DisposeCorridor()
    {
        if (_debris == null) return;
        foreach (var item in _debris)
        {
            item.Body.CollisionLayer = 0;
            item.Body.Hide();
            item.Body.QueueFree();
        }
        _debris = null;
        _ocean = null;
        if (IsInstanceValid(_hullWithDebrisContact)) _hullWithDebrisContact.CollisionMask &= ~DebrisCollisionLayer;
        _hullWithDebrisContact = null;
    }

    public override void _ExitTree() => DisposeCorridor();

    private void EnableHullContact()
    {
        // The voyage owns the hull and the corridor as siblings. The hull keeps its ordinary world contacts.
        if (GetParent() is not VoyageRuntime voyage) return;
        var hull = voyage.Boat ?? throw new InvalidOperationException("Initialize the voyage hull before adding opening debris.");
        if ((hull.CollisionMask & DebrisCollisionLayer) != 0) return;
        hull.CollisionMask |= DebrisCollisionLayer;
        _hullWithDebrisContact = hull;
    }

    private static PreparedDebris[] PrepareDebris(Ocean ocean, Vector2 origin)
    {
        var prepared = new PreparedDebris[Placements.Length];
        for (int i = 0; i < prepared.Length; i++)
        {
            var placement = Placements[i];
            // Placements use chart coordinates. Ocean.SampleVoyageHeight takes rebased engine coordinates.
            Vector2 enginePoint = Start + Approach * placement.Along + Across * placement.Offset - origin;
            var mesh = Load<ArrayMesh>(Kit + "meshes/" + placement.Mesh + ".res");
            prepared[i] = new(mesh, enginePoint, ocean.SampleVoyageHeight(enginePoint));
        }
        return prepared;
    }

    private Debris PlaceDebris(int index, Placement placement, PreparedDebris prepared, ShaderMaterial material)
    {
        var body = new AnimatableBody3D
        {
            Name = $"Debris{index + 1}", TopLevel = true, SyncToPhysics = false,
            CollisionLayer = DebrisCollisionLayer, CollisionMask = 0,
        };
        body.AddChild(new MeshInstance3D
        {
            Name = "Mesh", Mesh = prepared.Mesh, MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = Vector3.Down * SubmergenceMeters, Scale = Vector3.One * placement.Scale,
        });
        body.AddChild(CreateContact(prepared.Mesh.GetAabb(), placement.Scale));
        var item = new Debris(body, new Basis(Vector3.Up, Mathf.DegToRad(placement.Yaw)), prepared.EnginePoint, prepared.Height);
        AddChild(body);
        SetPose(in item, item.Previous);
        body.ForceUpdateTransform();
        body.ResetPhysicsInterpolation();
        return item;
    }

    private static CollisionShape3D CreateContact(Aabb bounds, float scale)
    {
        Vector3 center = bounds.GetCenter() * scale;
        Vector3 size = bounds.Size * scale;
        return new CollisionShape3D
        {
            Name = "Contact", Position = new(center.X, 0f, center.Z),
            Shape = new BoxShape3D
            {
                Size = new(size.X * ContactLengthFraction, Mathf.Max(MinContactHeight, size.Y), size.Z * ContactWidthFraction),
            },
        };
    }

    private void SampleSurface(ref Debris item)
    {
        float height = _ocean.SampleVoyageHeight(item.EnginePoint);
        float roll = Mathf.Clamp((height - item.Target.X) * RollRadiansPerMeter, -MaxRollRadians, MaxRollRadians);
        item.Previous = item.Target;
        item.Target = new(height, roll);
    }

    private static void SetPose(in Debris item, Vector2 surface)
    {
        Basis basis = item.Heading * new Basis(Vector3.Right, surface.Y);
        item.Body.GlobalTransform = new(basis, new(item.EnginePoint.X, surface.X, item.EnginePoint.Y));
    }

    private static T Load<T>(string path) where T : Resource => GD.Load<T>(path)
        ?? throw new InvalidOperationException($"Missing opening debris resource '{path}'.");
}
