using Godot;
using System;

internal sealed class VoyageBuoyLight
{
    internal const float LensHeight = 0.19f;
    internal const float CapHeight = 0.055f;
    private const double ShortFlash = 0.31;
    private const float OpticUpdateEpsilon = 0.004f;
    private static readonly StringName OpticSignal = "optic_signal";
    private static readonly StringName OpticGeometry = "optic_geometry";

    private readonly BuoyPulse _pulse;
    private readonly double _phase;
    private readonly MeshInstance3D _lens;
    private float _publishedIntensity = -1f;

    internal VoyageBuoyLight(AnimatableBody3D body, VoyageBuoyPlacement placement, float phaseFraction,
        VoyageBuoyLightSystem lights)
    {
        _pulse = placement.Kind switch
        {
            VoyageBuoyKind.BellLight => new(placement.SignalColor, placement.FlashCount, placement.FlashPeriod, ShortFlash),
            VoyageBuoyKind.WhistleSpar => new(new Color("#e3ac34"), 3, 4.5, ShortFlash),
            VoyageBuoyKind.MooringDrum => new(new Color("#fff1cb"), 1, 5, 0.60),
            _ => throw new ArgumentOutOfRangeException(nameof(placement))
        };
        _phase = phaseFraction * _pulse.Period;
        (float opticRadius, float candela, float halfHeight, float rings) = placement.Kind switch
        {
            VoyageBuoyKind.BellLight => (0.56f, 1.00f, 0.120f, 7.0f),
            VoyageBuoyKind.WhistleSpar => (0.34f, 0.78f, 0.095f, 5.5f),
            VoyageBuoyKind.MooringDrum => (0.38f, 0.58f, 0.095f, 5.5f),
            _ => throw new ArgumentOutOfRangeException(nameof(placement))
        };
        CandelaScale = candela;
        SpillColor = _pulse.Color;
        LinearSignalColor = BuoyPulse.NormalizeSignalLinear(_pulse.Color);
        OpticCustomData = new(opticRadius, candela, phaseFraction, 0f);

        _lens = placement.Kind == VoyageBuoyKind.BellLight
            ? body.GetNode<MeshInstance3D>("Lamp")
            : FitLantern(body, placement.Kind == VoyageBuoyKind.WhistleSpar, lights);
        _lens.MaterialOverride = lights.OpticMaterial;
        _lens.SetInstanceShaderParameter(OpticGeometry, new Vector4(halfHeight, rings, phaseFraction, 0f));
        SyncOptic(0f, inOpticRange: true);
        lights.Register(this);
    }

    internal Color SpillColor { get; }
    internal Color LinearSignalColor { get; }
    internal Color OpticCustomData { get; }
    internal float CandelaScale { get; }
    internal float Intensity { get; private set; }
    internal bool IsLit => Intensity > 0f;
    internal bool NeedsOpticReset => _publishedIntensity > 0f;
    internal bool SignalHiddenForTest { get; set; }
    internal Vector3 WorldPosition => _lens.GlobalPosition;

    internal float Evaluate(double time)
    {
        Intensity = _pulse.Evaluate(time, _phase);
        return Intensity;
    }

    internal void SyncOptic(float intensity, bool inOpticRange)
    {
        float target = inOpticRange ? intensity : 0f;
        if (Mathf.Abs(target - _publishedIntensity) < OpticUpdateEpsilon && (target > 0f || _publishedIntensity == 0f))
            return;
        _publishedIntensity = target;
        _lens.SetInstanceShaderParameter(OpticSignal,
            new Vector4(LinearSignalColor.R, LinearSignalColor.G, LinearSignalColor.B, target));
    }

    private static MeshInstance3D FitLantern(AnimatableBody3D body, bool onSpar, VoyageBuoyLightSystem lights)
    {
        var mount = body.GetNode<Marker3D>(onSpar ? "SparUpper/BeaconMount" : "BeaconMount");
        float poleHeight = onSpar ? 0.085f : 0.53f;
        float radius = onSpar ? 0.092f : 0.12f;
        float poleRadius = radius * 0.55f;
        var (postMesh, footMesh, lensMesh, capMesh) = lights.HardwareFor(onSpar);
        AddPart(mount, "LampPost", poleHeight * 0.5f, postMesh, lights.IronMaterial);
        AddPart(mount, "LampFoot", CapHeight * 0.5f, footMesh, lights.IronMaterial);
        var lens = AddPart(mount, "Lamp", poleHeight + LensHeight * 0.5f, lensMesh, lights.OpticMaterial);
        lens.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        AddPart(mount, "LampCap", poleHeight + LensHeight + CapHeight * 0.5f, capMesh, lights.IronMaterial);

        var pose = onSpar ? mount.GetParent<Node3D>().Transform * mount.Transform : mount.Transform;
        AddLanternContact(body, "LampPostContact", pose, poleHeight * 0.5f, poleRadius, poleHeight);
        AddLanternContact(body, "LampHousingContact", pose, poleHeight + (LensHeight + CapHeight) * 0.5f,
            radius, LensHeight + CapHeight);
        return lens;
    }

    private static MeshInstance3D AddPart(Node3D mount, string name, float center, Mesh geometry, Material material)
    {
        var mesh = new MeshInstance3D
        {
            Name = name, Position = Vector3.Up * center, MaterialOverride = material, Mesh = geometry
        };
        mount.AddChild(mesh);
        return mesh;
    }

    private static void AddLanternContact(AnimatableBody3D body, string name, Transform3D mount,
        float center, float radius, float height)
    {
        body.AddChild(new CollisionShape3D
        {
            Name = name,
            Transform = new Transform3D(mount.Basis.Orthonormalized(), mount * (Vector3.Up * center)),
            Shape = new CylinderShape3D { Radius = radius, Height = height * mount.Basis.Y.Length() }
        });
    }
}
