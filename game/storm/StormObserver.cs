using Godot;

internal partial class StormObserver : Node
{
    private Weather _weather;
    private StormThunder _thunder;
    private OilPaintEffect _finish;
    private float _shock, _elapsed, _distanceGain;
    private float _ringAge = 1;
    private bool _bleached;
    private Camera3D _camera;

    internal void Bind(WatchStation station, OilPaintEffect finish)
    {
        if (_weather != null) throw new System.InvalidOperationException("Storm observer already has a station.");
        _weather = station.Ocean;
        _finish = finish;
        _thunder = station.GetNode<StormThunder>("Soundscape/Thunder");
        ProcessPriority = 10;
        SetProcess(false);
        if (IsInsideTree()) Subscribe();
    }

    public override void _EnterTree()
    {
        SetProcess(false);
        if (_weather != null) Subscribe();
    }

    private void Subscribe()
    {
        _weather.LightningDischarged += OnStrike;
        _thunder.PressureArrived += OnPressure;
    }

    private void ObserveCamera()
    {
        var listener = GetViewport().GetCamera3D();
        if (_camera == listener) return;
        _camera = listener;
        _distanceGain = 0;
        _bleached = false;
        _ringAge = 1;
    }

    private void OnStrike(Vector3 source, int sequence)
    {
        ObserveCamera();
        if (_camera == null || !_weather.Discharges.Strike.ReachesSea) return;
        _distanceGain = 1 - Mathf.SmoothStep(100, 650, source.DistanceTo(_camera.GlobalPosition));
        if (_distanceGain <= 0) return;
        _elapsed = 0;
        _bleached = false;
        SetProcess(true);
    }

    private void OnPressure(Vector3 source, float strength)
    {
        ObserveCamera();
        _ringAge = 0;
        _shock = strength;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        var storm = _weather.Discharges;
        float step = _weather.Clock.RateMultiplier > 0 ? (float)delta : 0;
        float age = storm.ReturnAge;
        if (age >= 0) _bleached = true;
        if (_bleached) _elapsed += step;
        float shadow = age is >= 0 and < 0.15f ? Mathf.Min(1, storm.Pulse.Core) * _distanceGain : 0;
        float blindness = _bleached ? _distanceGain * Mathf.SmoothStep(0.19f, 0.27f, _elapsed)
            * (1 - Mathf.SmoothStep(0.67f, 2.17f, _elapsed)) : 0;
        float ring = _ringAge < 0.18f ? _ringAge / 0.18f : -1;
        _ringAge += step;
        bool cut = _camera == null || _camera != GetViewport().GetCamera3D();
        _finish.StormFrame(cut ? Vector3.Zero : storm.Strike.End, cut ? 0 : shadow,
            cut ? 0 : blindness, cut ? -1 : ring, _shock);
        if (cut || (ring < 0 && (_distanceGain <= 0 || _elapsed >= 2.17f || (!_bleached && !storm.HasActiveStrike))))
        {
            _distanceGain = 0;
            _ringAge = 1;
            SetProcess(false);
        }
    }

    public override void _ExitTree()
    {
        if (_weather == null) return;
        _finish.StormFrame(Vector3.Zero, 0, 0, -1, 0);
        _camera = null;
        _distanceGain = 0;
        _bleached = false;
        _ringAge = 1;
        _weather.LightningDischarged -= OnStrike;
        _thunder.PressureArrived -= OnPressure;
    }
}
