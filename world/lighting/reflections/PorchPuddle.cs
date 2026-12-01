using Godot;

[Tool]
public partial class PorchPuddle : MeshInstance3D, IEnvironmentPlayback, IRainBasin
{
    private const float CaptureWidthMeters = 2.4f;
    private const float FadeStartMeters = 15.0f;
    private const float MaximumViewDistanceMeters = 18.0f;
    private const int CapturePixels = 256;
    private ShaderMaterial _surface;
    private PlanarReflection _capture;
    private bool _openingDraw;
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
        _surface.SetShaderParameter("rain_mm_h", 100 * _rainRate);
        if (fill == _fill) return;
        _fill = fill;
        if (fill == 0) ClearRings();
        _surface.SetShaderParameter("fill", fill);
    }

    private LayeredRain _cover;

    internal void BindRainCover(LayeredRain rain)
    {
        _cover = rain;
        rain.BindPrecipitationCover((ShaderMaterial)MaterialOverride);
    }

    public override void _ExitTree()
    {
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
        _surface.SetShaderParameter("pressure_strength", strength);
        _surface.SetShaderParameter("pressure_age", _pressureAge);
    }

    public override void _Ready()
    {
        _surface = (ShaderMaterial)MaterialOverride;
        _size = ((PlaneMesh)Mesh).Size;
        _surface.SetShaderParameter("basin_size", _size);
        _surface.SetShaderParameter("fill", _fill);
        _capture = GetNode<PlanarReflection>("PlanarReflection");
    }

    public override void _Process(double delta)
    {
        if (_openingDraw) return;
        if (_pressureAge < PressureSeconds && _rate > 0)
        {
            _pressureAge = Mathf.Min(PressureSeconds, _pressureAge + (float)delta);
            _surface.SetShaderParameter("pressure_age", _pressureAge);
        }
        var observer = GetViewport().GetCamera3D();
        if (_fill <= 0 || !IsVisibleInTree() || !GodotObject.IsInstanceValid(observer))
        {
            ClearRings();
            _capture.Disable(_surface);
            return;
        }
        var distance = observer.GlobalPosition.DistanceTo(GlobalPosition);
        var weight = 1.0f - Mathf.SmoothStep(FadeStartMeters, MaximumViewDistanceMeters, distance);
        if (weight <= 0.0f || !InView(observer))
        {
            ClearRings();
            _capture.Disable(_surface);
            return;
        }
        AdvanceRings((float)delta * _rate);
        _capture.UpdatePool(observer, _surface, GlobalPosition, CaptureWidthMeters, CapturePixels, weight);
    }

    internal void BeginOpeningDraw(Camera3D observer)
    {
        _capture.RetainInactiveAttachments = true;
        _capture.UpdatePool(observer, _surface, GlobalPosition, CaptureWidthMeters, CapturePixels);
        _openingDraw = true;
    }

    internal void EndOpeningDraw()
    {
        _openingDraw = false;
        _capture.Disable(_surface);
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
        _surface.SetShaderParameter("strike_count", ActiveRings);
        if (ActiveRings > 0) _surface.SetShaderParameter("strikes", _rings);
    }

    private void ClearRings()
    {
        _credit = 0;
        if (ActiveRings == 0) return;
        ActiveRings = 0;
        _surface.SetShaderParameter("strike_count", 0);
    }

    private bool InView(Camera3D observer)
    {
        foreach (var plane in observer.GetFrustum())
            if (plane.DistanceTo(GlobalPosition) > CaptureWidthMeters * 0.5f) return false;
        return true;
    }
}
