using Godot;
using System;

internal sealed class StormRigging : IDisposable
{
    private const float RangeMeters = 60;
    private const float ThresholdMps = 7;

    internal struct FixedStepClock
    {
        private const int StepsPerSecond = 180;
        internal const float StepSeconds = 1f / StepsPerSecond;
        private const double MaxCatchUpSeconds = 0.1;
        private const int PhasePeriodSteps = 4096 * StepsPerSecond;
        private double _pendingSteps;
        private int _phaseStep;

        internal (float Phase, int Steps) Advance(double seconds)
        {
            _pendingSteps += Math.Min(seconds, MaxCatchUpSeconds) * StepsPerSecond;
            int steps = (int)Math.Floor(_pendingSteps + 1e-9);
            _pendingSteps = Math.Max(0d, _pendingSteps - steps);
            float phase = (float)_phaseStep / StepsPerSecond;
            _phaseStep = (_phaseStep + steps) % PhasePeriodSteps;
            return (phase, steps);
        }

        internal void ClearRemainder() => _pendingSteps = 0d;
    }

    private readonly Node3D _root;
    private readonly StormRigSurvey _survey;
    private readonly ShaderMaterial _material;
    private readonly MeshInstance3D _mesh;
    private readonly Vector4[] _winds = new Vector4[4];
    private FlutterCompute _solver;
    private FixedStepClock _clock;
    private float _pressure;
    private bool _active;

    internal StormRigging(Node3D root, WatchStation station)
    {
        _root = root;
        _survey = new(root,station);
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/storm_fixtures/rig_surface.gdshader") };
        _mesh = new MeshInstance3D { Name="WindRigging", Mesh=_survey.Mesh(), MaterialOverride=_material, ExtraCullMargin=3 };
        root.AddChild(_mesh);
    }

    internal void Pressure(float load) => _pressure = Mathf.Max(load,_pressure);
    internal void PrepareSolver() => _solver ??= new FlutterCompute(_survey.Spans);

    internal void Advance(double delta, Weather weather, Vector3 eye)
    {
        var local = _root.ToLocal(eye);
        bool active = SampleWinds(weather, local);
        if (!active)
        {
            if (_active) _material.SetShaderParameter("solving",false);
            _active = false;
            _pressure = 0;
            _clock.ClearRemainder();
            return;
        }
        var (phase, steps) = _clock.Advance(delta);
        if (steps == 0) return;
        PrepareSolver();
        _solver.Advance(new(_winds[0], _winds[1], _winds[2], _winds[3], new(local.X, local.Y, local.Z, phase),
            new(FixedStepClock.StepSeconds, _pressure, _active ? 0 : 1, steps)));
        if (!_active)
        {
            _material.SetShaderParameter("node_positions",_solver.Positions);
            _material.SetShaderParameter("solving",true);
        }
        _active = true;
        _pressure = 0;
    }

    private bool SampleWinds(Weather weather, Vector3 eye)
    {
        bool active = false;
        for (int i = 0; i < _winds.Length; i++)
        {
            var anchor = _survey.Samples[i];
            if (anchor.DistanceSquaredTo(eye) >= RangeMeters * RangeMeters) { _winds[i] = default; continue; }
            var air = weather.SampleAt(_root.ToGlobal(anchor));
            var velocity = _root.GlobalBasis.Inverse() * new Vector3(air.Velocity.X,0,air.Velocity.Y);
            _winds[i] = new(velocity.X,velocity.Y,velocity.Z,0);
            active |= air.WindSpeed >= ThresholdMps || _pressure > 0;
        }
        return active;
    }

    public void Dispose()
    {
        _mesh.Free();
        _material.Dispose();
        _solver?.Dispose();
    }
}
