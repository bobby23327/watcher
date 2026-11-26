using Godot;
using System;

internal sealed class JettyOvertopping
{
    private const float SeawardProbe = 2.8f, CullDistance = 72f, SamplePeriod = 0.05f;
    private readonly Node3D _quay;
    private readonly Func<Vector2, float> _heightAt;
    private readonly MeshInstance3D _sheet;
    private readonly ShaderMaterial _surface;
    private readonly OvertoppingBore _bore = new();
    private float _lastSample = float.NegativeInfinity, _lastUpdate = float.NegativeInfinity;
    internal Vector3 ProbePosition => _quay.ToGlobal(new(0, OvertoppingBore.LipY, OvertoppingBore.LipZ + SeawardProbe));
    internal bool IsAttached => GodotObject.IsInstanceValid(_quay) && _quay.IsInsideTree();

    internal JettyOvertopping(Node3D quay, Func<Vector2, float> heightAt)
    {
        _quay = quay ?? throw new ArgumentNullException(nameof(quay));
        _heightAt = heightAt ?? throw new ArgumentNullException(nameof(heightAt));
        _surface = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/overtopping/green_water.gdshader") };
        var mesh = new PlaneMesh { Size = new(OvertoppingBore.DeckWidth, OvertoppingBore.DeckLength),
            SubdivideWidth = 9, SubdivideDepth = 45, Material = _surface };
        _sheet = new MeshInstance3D { Name = "OvertoppingWater", Mesh = mesh, Visible = false,
            Layers = 1u << 19, ExtraCullMargin = 1.5f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new(0, OvertoppingBore.LipY, OvertoppingBore.LipZ - OvertoppingBore.DeckLength / 2) };
        _quay.AddChild(_sheet);
    }

    internal void Update(float clock, float squall, Camera3D observer)
    {
        if (!IsAttached) return;
        if (squall < 0.35f || observer == null ||
            observer.GlobalPosition.DistanceSquaredTo(_quay.GlobalPosition) > CullDistance * CullDistance)
        {
            Clear();
            return;
        }
        if (clock == _lastUpdate) return;
        _lastUpdate = clock;
        if (clock < _lastSample || clock - _lastSample >= SamplePeriod) SampleCrest(clock);
        _bore.Advance(clock);
        _sheet.Visible = _bore.Active;
        if (_bore.Active)
            _surface.SetShaderParameter("bore", new Vector4(_bore.Travel, _bore.Depth, _bore.Length, clock));
    }

    private void SampleCrest(float clock)
    {
        _lastSample = clock;
        var lip = _quay.ToGlobal(new(0, OvertoppingBore.LipY, OvertoppingBore.LipZ));
        var probe = ProbePosition;
        _bore.Observe(clock, _heightAt(new(probe.X, probe.Z)) - lip.Y);
    }

    internal float LoadAt(Vector3 position) => _bore.Active && GodotObject.IsInstanceValid(_quay) &&
        _quay.IsInsideTree() ? _bore.LoadAt(_quay.ToLocal(position)) : 0;

    internal Vector3 Apply(Vector3 position, Vector3 intended)
    {
        float load = LoadAt(position);
        return load > 0 ? intended * (1 - load * 0.82f) - _quay.GlobalBasis.Z * (load * 3.8f) : intended;
    }

    internal void Clear()
    {
        _bore.Clear();
        _lastSample = _lastUpdate = float.NegativeInfinity;
        if (GodotObject.IsInstanceValid(_sheet)) _sheet.Visible = false;
    }

    internal void Release()
    {
        _bore.Clear();
        if (GodotObject.IsInstanceValid(_sheet)) _sheet.QueueFree();
    }
}
