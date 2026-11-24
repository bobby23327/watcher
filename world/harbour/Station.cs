using Godot;

public partial class Station : Node3D, IEnvironmentPlayback
{
    [Export(PropertyHint.Range, "0.0,30.0,0.5")]
    public float OilskinStormTwistDegrees { get; set; } = 12.0f;
    [Export(PropertyHint.Range, "0.1,5.0,0.1")]
    public float GustPeriodSeconds { get; set; } = 1.9f;
    private Node3D _coat;
    private GpuParticles3D _exhaust;
    private float _twistDegrees = 4.0f;
    private float _phase = 0.0f;
    private AirConditions? _air;
    private Weather _weather;
    private Vector3 _restAngles;
    private bool _calm;
    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            UpdateSteamSpeed();
        }
    }

    public override void _Ready()
    {
        _coat = GetNode<Node3D>("Clothesline/Oilskin");
        _restAngles = _coat.Rotation;
        _exhaust = GetNode<GpuParticles3D>("ExhaustOutlet/Steam");
    }

    public void SetStorm(bool storm)
    {
        _twistDegrees = storm ? OilskinStormTwistDegrees : 4.0f;
    }

    public void SetWind(AirConditions air) => _air = air;

    internal void BindWind(Weather weather) => _weather = weather;

    public void SetDeadCalm(bool calm)
    {
        _calm = calm;
        UpdateSteamSpeed();
        if (calm)
        {
            _twistDegrees = 0.0f;
        }
    }

    private void UpdateSteamSpeed() => _exhaust.SpeedScale = (_calm ? 0.25f : 1.0f) * _environmentRate;

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * _environmentRate;
        _phase = (_phase + delta * Mathf.Tau / GustPeriodSeconds) % Mathf.Tau;
        if (_weather != null) _air = _weather.SampleAt(GlobalPosition);
        if (_air is not AirConditions air)
        {
            _coat.Rotation = _restAngles + Vector3.Right * Mathf.DegToRad(_twistDegrees) * Mathf.Sin(_phase);
            return;
        }
        var wind = GlobalBasis.Inverse() * new Vector3(air.Velocity.X, 0, air.Velocity.Y);
        float flutter = 0.72f + 0.28f * Mathf.Sin(_phase);
        var lean = new Vector3(-wind.Z, 0, wind.X) * Mathf.DegToRad(OilskinStormTwistDegrees) / AirConditions.GaleSpeed;
        _coat.Rotation = _coat.Rotation.Lerp(_restAngles + lean * flutter, 1f - Mathf.Exp(-3f * delta));
    }
}
