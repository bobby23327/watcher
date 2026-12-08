using Godot;

[Tool]
public partial class PorchPuddle : MeshInstance3D, IEnvironmentPlayback, IRainBasin
{
    private const float CaptureWidthMeters = 2.4f;
    private const float ViewCullMarginMeters = 0.02f;
    private const float FadeStartMeters = 15.0f;
    private const float MaximumViewDistanceMeters = 18.0f;
    private const int CapturePixels = 256;
    private static readonly StringName RainRateParameter = "rain_mm_h", FillParameter = "fill", BasinSizeParameter = "basin_size";
    private static readonly StringName PressureStrengthParameter = "pressure_strength", PressureAgeParameter = "pressure_age";
    private static readonly StringName StrikeCountParameter = "strike_count", StrikesParameter = "strikes";
    private ShaderMaterial _surface;
    private PlanarReflection _capture;
    private float _fill = 1f;
    private const int RingCapacity = 64;
    private const float RingLifetime = 0.64f;
    private const float MaxStrikesPerSquareMetre = 27f;
    private readonly Vector4[] _rings = new Vector4[RingCapacity];
    private readonly RandomNumberGenerator _rain = new();
    private Vector2 _size;
    private const float PressureSeconds = 0.38f;
    private float _pressureAge = PressureSeconds;
    private float _rainRate, _credit, _rate = 1;
    internal int ActiveRings { get; private set; }
    public float EnvironmentRate { set => _rate = value; }

    public void SetRainwater(float fill, float impacts)
    {
        if (!float.IsFinite(fill) || !float.IsFinite(impacts) || fill < 0 || fill > 1 || impacts < 0 || impacts > 1)
            throw new System.ArgumentOutOfRangeException(nameof(fill), "Pool fill and rain impacts must be fractions.");
        _rainRate = impacts * impacts;
        _surface.SetShaderParameter(RainRateParameter, 100 * _rainRate);
        if (fill == _fill) return;
        _fill = fill;
        if (fill == 0) ClearRings();
        _surface.SetShaderParameter(FillParameter, fill);
    }

    private LayeredRain _cover;

    internal void BindRainCover(LayeredRain rain)
    {
        _cover = rain;
        rain.BindPrecipitationCover((ShaderMaterial)MaterialOverride);
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= DrawReflection;
        _cover?.UnbindPrecipitationCover((ShaderMaterial)MaterialOverride);
        _cover = null;
        RequestReady();
    }

    public void ApplyPressure(float strength)
    {
        if (!float.IsFinite(strength) || strength < 0 || strength > 1)
            throw new System.ArgumentOutOfRangeException(nameof(strength));
        if (_fill <= 0 || _rate == 0) return;
        _pressureAge = 0;
        _surface.SetShaderParameter(PressureStrengthParameter, strength);
        _surface.SetShaderParameter(PressureAgeParameter, _pressureAge);
    }

    public override void _Ready()
    {
        _surface = (ShaderMaterial)MaterialOverride;
        _size = ((PlaneMesh)Mesh).Size;
        _surface.SetShaderParameter(BasinSizeParameter, _size);
        _surface.SetShaderParameter(FillParameter, _fill);
        _capture = GetNode<PlanarReflection>("PlanarReflection");
        RenderingServer.FramePreDraw += DrawReflection;
    }

    public override void _Process(double delta)
    {
        if (_pressureAge < PressureSeconds && _rate > 0)
        {
            _pressureAge = Mathf.Min(PressureSeconds, _pressureAge + (float)delta);
            _surface.SetShaderParameter(PressureAgeParameter, _pressureAge);
        }
        var observer = GetViewport().GetCamera3D();
        if (ReflectionWeight(observer) > 0 && RingsInView(observer))
            AdvanceRings((float)delta * _rate);
        else
            ClearRings();
    }

    private void DrawReflection()
    {
        // The gameplay camera can turn after this node processes. Cull against the rendered pose.
        var viewport = GetViewport();
        if (!IsProcessing() || !CanProcess() || GetTree().Paused || viewport.Disable3D)
        {
            _capture.Suspend();
            return;
        }
        var observer = viewport.GetCamera3D();
        float weight = ReflectionWeight(observer);
        if (weight > 0)
        {
            var pose = GetGlobalTransformInterpolated();
            if (SurfaceInView(observer, pose))
            {
                _capture.UpdatePool(observer, _surface, pose.Origin, CaptureWidthMeters, CapturePixels, weight);
                return;
            }
            _capture.Disable(_surface, retainOffscreenTarget: true);
            return;
        }
        _capture.Disable(_surface);
    }

    private float ReflectionWeight(Camera3D observer)
    {
        if (_fill <= 0 || !IsVisibleInTree() || !GodotObject.IsInstanceValid(observer)) return 0f;
        float distance = observer.GlobalPosition.DistanceTo(GlobalPosition);
        return 1.0f - Mathf.SmoothStep(FadeStartMeters, MaximumViewDistanceMeters, distance);
    }

    public bool Covers(Vector3 world)
    {
        var local = ToLocal(world);
        return IsVisibleInTree() && Mathf.Abs(local.Y) < 0.075f && IsWater(new Vector2(local.X, local.Z));
    }

    private bool IsWater(Vector2 point)
    {
        if (_fill <= 0) return false;
        var q = point * 2 / _size;
        float bank = q.Length() + 0.06f * Mathf.Sin(q.Y * 8 + q.X * 5) + 0.035f * Mathf.Cos(q.X * 15 - q.Y * 4);
        return bank < Mathf.Lerp(0.08f, 0.96f, Mathf.Sqrt(_fill));
    }

    internal void AdvanceRings(float seconds)
    {
        if (seconds == 0 || (ActiveRings == 0 && _rainRate == 0)) return;
        for (int i = ActiveRings - 1; i >= 0; i--)
        {
            _rings[i].Z += seconds;
            if (_rings[i].Z >= RingLifetime) _rings[i] = _rings[--ActiveRings];
        }
        float interval = Mathf.Min(seconds, RingLifetime);
        _credit += _rainRate * MaxStrikesPerSquareMetre * _size.X * _size.Y * interval;
        int count = (int)_credit;
        _credit -= count;
        for (int i = 0; i < count && ActiveRings < RingCapacity; i++)
        {
            var point = new Vector2(_rain.Randf() - 0.5f, _rain.Randf() - 0.5f) * _size;
            if (IsWater(point))
                _rings[ActiveRings++] = new Vector4(point.X, point.Y, _rain.Randf() * interval, _rain.RandfRange(0.78f, 1.22f));
        }
        _surface.SetShaderParameter(StrikeCountParameter, ActiveRings);
        if (ActiveRings > 0) _surface.SetShaderParameter(StrikesParameter, _rings);
    }

    private void ClearRings()
    {
        _credit = 0;
        if (ActiveRings == 0) return;
        ActiveRings = 0;
        _surface.SetShaderParameter(StrikeCountParameter, 0);
    }

    private bool RingsInView(Camera3D observer)
    {
        using var planes = (Godot.Collections.Array)observer.GetFrustum();
        var center = GlobalPosition;
        foreach (var value in planes)
            if (value.AsPlane().DistanceTo(center) > CaptureWidthMeters * 0.5f) return false;
        return true;
    }

    private bool SurfaceInView(Camera3D observer, Transform3D pose)
    {
        var halfX = pose.Basis.X * (_size.X * 0.5f);
        var halfZ = pose.Basis.Z * (_size.Y * 0.5f);
        using var planes = (Godot.Collections.Array)observer.GetFrustum();
        foreach (var value in planes)
        {
            var plane = value.AsPlane();
            float extent = Mathf.Abs(plane.Normal.Dot(halfX)) + Mathf.Abs(plane.Normal.Dot(halfZ));
            if (plane.DistanceTo(pose.Origin) > extent + ViewCullMarginMeters) return false;
        }
        return true;
    }
}
