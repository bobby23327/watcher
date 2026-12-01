using Godot;
using System;

internal sealed class StormRigging : IDisposable
{
    private const float RangeMeters = 60;
    private const float ThresholdMps = 7;
    private readonly Node3D _root;
    private readonly StormRigSurvey _survey;
    private readonly ShaderMaterial _material;
    private readonly MeshInstance3D _mesh;
    private readonly Vector4[] _winds = new Vector4[4];
    private FlutterCompute _solver;
    private float _phase, _pressure;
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

    internal void Advance(float delta, Weather weather, Vector3 eye)
    {
        var local = _root.ToLocal(eye);
        bool active = SampleWinds(weather, local);
        if (!active)
        {
            if (_active) _material.SetShaderParameter("solving",false);
            _active = false;
            _pressure = 0;
            return;
        }
        _phase = (_phase + delta) % 4096;
        PrepareSolver();
        float substep = Mathf.Min(delta,1f/30)/3;
        _solver.Advance(new(_winds[0],_winds[1],_winds[2],_winds[3],new(local.X,local.Y,local.Z,_phase),
            new(substep,_pressure,_active ? 0 : 1,0)));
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
