using Godot;
using System;

public partial class BoatCabinReadouts : Node3D
{
    private const float KnotsPerMeterPerSecond = 3600f / 1852f;
    private const float ReferenceVoltage = 12f;
    private const float GaugeHalfSweep = Mathf.Pi * 0.75f;
    private const float PendulumTravel = Mathf.Pi / 6f;
    private const float NeedleResponse = 10f;
    private const float StopCooldownSeconds = 0.40f;
    private const float GimbalCooldownSeconds = 0.45f;
    private const float AudibleImpactRadiansPerSecond = 0.75f;
    private const float AudibleGimbalImpactRadiansPerSecond = 0.90f;
    private static readonly StringName DialsParam = "cabin_dials";
    private static readonly StringName DipParam = "compass_dip";
    private static readonly StringName GimbalParam = "compass_gimbal";
    private static readonly StringName AccessoriesParam = "cabin_accessories";
    private static readonly StringName VoltageParam = "cabin_voltage";
    private static readonly (string Name, float Minimum, float Maximum)[] Gauges =
        [("Speed", 0f, 30f), ("Tachometer", 0f, 6000f), ("Volts", 8f, 16f), ("Fuel", 0f, 1f), ("Oil", 40f, 120f)];

    private readonly Transform3D[] _needleMounts = new Transform3D[Gauges.Length];
    private readonly float[] _needleAngles = new float[Gauges.Length];
    private CabinCompass _compass;
    private CabinPendulum _inclination = new(0.125f, 5.4f, PendulumTravel);
    private CabinPendulum _keyRoll = new(0.061f, 6.3f, 0.33f);
    private CabinPendulum _keyPitch = new(0.061f, 6.3f, 0.24f);
    private CabinChart _chart;
    private MeshInstance3D _fittings;
    private MeshInstance3D _compassGlass;
    private MultiMeshInstance3D _needleBatch;
    private MultiMesh _needles;
    private AudioStreamPlayer3D _stop;
    private AudioStreamPlayer3D _gimbalStop;
    private float _stopCooldown;
    private float _gimbalCooldown;
    private float _voltage = 1f;
    private Vector4? _dials, _accessories;
    private Vector2? _gimbal;
    private float? _dip;
    private bool _needlesPublished;

    internal float CompassNeedleYaw => _compass.NeedleYaw;
    internal float CompassNeedleDip => _compass.NeedleDip;
    internal Vector2 CompassGimbalTilt => _compass.GimbalTilt;

    public override void _Ready()
    {
        _fittings = GetNode<MeshInstance3D>("Geometry/Fittings");
        _compassGlass = GetNode<MeshInstance3D>("Geometry/CompassGlass");
        _stop = GetNode<AudioStreamPlayer3D>("PendulumStop");
        _gimbalStop = GetNodeOrNull<AudioStreamPlayer3D>("GimbalStop");
        var compass = GetNode<Node3D>("Geometry/CompassPivot").Transform;
        _fittings.SetInstanceShaderParameter("compass_pivot", compass.Origin);
        _fittings.SetInstanceShaderParameter("compass_axis", compass.Basis.Z);
        _compassGlass.SetInstanceShaderParameter("compass_pivot", compass.Origin);
        _compassGlass.SetInstanceShaderParameter("compass_axis", compass.Basis.Z);
        _fittings.SetInstanceShaderParameter("pendulum_pivot", GetNode<Node3D>("Geometry/PendulumPivot").Position);
        _fittings.SetInstanceShaderParameter("key_pivot", GetNode<Node3D>("Geometry/KeyPivot").Position);
        BindNeedles();
        Present(new(0f, 0f, 0f, 0f, 0f, 0f, 40f, Vector3.Down * 9.8f, Vector3.Zero), 0f);
    }

    // Placement uses delta = 0 to align the display and clear every moving part's history.
    public void Present(in BoatInstrumentReading reading, float delta)
    {
        if (_needles == null) throw new InvalidOperationException("Mount the boat readouts on the deck before presenting them.");
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        reading.Validate();
        _compass.Follow(reading, delta);
        PresentPendulum(reading.ApparentGravity, delta);
        PresentGimbalAudio(delta);
        PublishCompass();
        PresentAccessories(reading.ApparentGravity, reading.RelativeWind, delta);
        PresentNeedles(reading, delta);
        PresentBacklight(reading.VoltageScale);
    }

    private void PublishCompass()
    {
        var gimbal = _compass.GimbalTilt;
        var dials = new Vector4(_compass.NeedleYaw, _inclination.Angle, gimbal.X, gimbal.Y);
        if (_dials != dials)
        {
            _dials = dials;
            _fittings.SetInstanceShaderParameter(DialsParam, dials);
        }
        if (_dip != _compass.NeedleDip)
        {
            _dip = _compass.NeedleDip;
            _fittings.SetInstanceShaderParameter(DipParam, _compass.NeedleDip);
        }
        if (_gimbal != gimbal)
        {
            _gimbal = gimbal;
            _compassGlass.SetInstanceShaderParameter(GimbalParam, gimbal);
        }
    }

    private void BindNeedles()
    {
        var template = GetNode<MeshInstance3D>("Geometry/NeedleTemplate");
        if (template.Mesh.GetSurfaceCount() != 1)
            throw new InvalidOperationException("The five cabin needles must share a single-surface mesh.");
        _needleBatch = GetNode<MultiMeshInstance3D>("Needles");
        _needles = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = template.Mesh,
            InstanceCount = Gauges.Length,
        };
        _needleBatch.Multimesh = _needles;
        for (int i = 0; i < Gauges.Length; i++)
            _needleMounts[i] = GetNode<Node3D>($"Geometry/{Gauges[i].Name}").Transform;
    }

    private void PresentBacklight(float voltage)
    {
        if (Mathf.IsEqualApprox(_voltage, voltage)) return;
        _voltage = voltage;
        _fittings.SetInstanceShaderParameter(VoltageParam, voltage);
        _needleBatch.SetInstanceShaderParameter(VoltageParam, voltage);
    }

    private void PresentNeedles(in BoatInstrumentReading reading, float delta)
    {
        ReadOnlySpan<float> values = [Mathf.Abs(reading.WaterSpeedMps) * KnotsPerMeterPerSecond, reading.EngineRpm,
            reading.VoltageScale * ReferenceVoltage, reading.FuelFraction, reading.OilTemperatureC];
        float follow = delta == 0f ? 1f : 1f - Mathf.Exp(-NeedleResponse * delta);
        for (int i = 0; i < values.Length; i++)
        {
            var gauge = Gauges[i];
            float fraction = Mathf.Clamp(Mathf.InverseLerp(gauge.Minimum, gauge.Maximum, values[i]), 0f, 1f);
            float target = Mathf.Lerp(-GaugeHalfSweep, GaugeHalfSweep, fraction);
            float angle = Mathf.Lerp(_needleAngles[i], target, follow);
            if (_needlesPublished && angle == _needleAngles[i]) continue;
            _needleAngles[i] = angle;
            _needles.SetInstanceTransform(i, NeedlePose(i));
        }
        _needlesPublished = true;
    }

    internal Transform3D NeedlePose(int index)
    {
        var pivot = _needleMounts[index];
        // The calibrated sweep is clockwise as seen from the seat.
        pivot.Basis *= new Basis(Vector3.Back, -_needleAngles[index]);
        return pivot;
    }

    private void PresentPendulum(Vector3 gravity, float delta)
    {
        float impact = _inclination.Follow(new(gravity.X, gravity.Y), delta);
        if (delta == 0f)
        {
            _stopCooldown = 0f;
            _stop.Stop();
            return;
        }

        _stopCooldown = Mathf.Max(0f, _stopCooldown - delta);
        if (_stopCooldown > 0f || impact < AudibleImpactRadiansPerSecond) return;
        _stopCooldown = StopCooldownSeconds;
        _stop.VolumeDb = Mathf.Lerp(-29f, -19f, Mathf.Clamp(impact / 5f, 0f, 1f));
        _stop.Play();
    }

    private void PresentGimbalAudio(float delta)
    {
        if (_gimbalStop == null) return;
        if (delta == 0f)
        {
            _gimbalCooldown = 0f;
            _gimbalStop.Stop();
            return;
        }

        _gimbalCooldown = Mathf.Max(0f, _gimbalCooldown - delta);
        float impact = _compass.GimbalStopImpact;
        if (_gimbalCooldown > 0f || impact < AudibleGimbalImpactRadiansPerSecond) return;
        _gimbalCooldown = GimbalCooldownSeconds;
        _gimbalStop.VolumeDb = Mathf.Lerp(-30f, -20f, Mathf.Clamp(impact / 5f, 0f, 1f));
        _gimbalStop.Play();
    }

    private void PresentAccessories(Vector3 gravity, Vector3 wind, float delta)
    {
        _keyRoll.Follow(new(gravity.X, gravity.Y), delta);
        _keyPitch.Follow(new(gravity.Z, gravity.Y), delta);
        var chart = _chart.Follow(wind, delta);
        var accessories = new Vector4(_keyRoll.Angle, _keyPitch.Angle, chart.X, chart.Y);
        if (_accessories == accessories) return;
        _accessories = accessories;
        _fittings.SetInstanceShaderParameter(AccessoriesParam, accessories);
    }
}
