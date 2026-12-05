using Godot;
using Watcher.Domain.Equipment;

public partial class Station : Node3D, IEnvironmentPlayback
{
    [Export(PropertyHint.Range, "0.0,30.0,0.5")]
    public float OilskinStormTwistDegrees { get; set; } = 12.0f;
    [Export(PropertyHint.Range, "0.1,5.0,0.1")]
    public float GustPeriodSeconds { get; set; } = 1.9f;
    private Node3D _coat;
    private GpuParticles3D _exhaust;
    private const float BreezeOilskinTwistDegrees = 4f;
    private float _twistDegrees = BreezeOilskinTwistDegrees;
    private float _phase = 0.0f;
    private AirConditions? _air;
    private Weather _weather;
    private Vector3 _restAngles;
    private float _exhaustRate = 1;
    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (_exhaust != null) UpdateSteamSpeed();
        }
    }

    public override void _Ready()
    {
        _coat = GetNode<Node3D>("Clothesline/Oilskin");
        _restAngles = _coat.Rotation;
        _exhaust = GetNode<GpuParticles3D>("ExhaustOutlet/Steam");
        UpdateSteamSpeed();
    }

    internal void ApplyMachinery(WindMotion motion, float exhaustRate)
    {
        _twistDegrees = motion.At(BreezeOilskinTwistDegrees, OilskinStormTwistDegrees);
        _exhaustRate = exhaustRate;
        UpdateSteamSpeed();
    }

    public void SetWind(AirConditions air) => _air = air;

    internal void BindWind(Weather weather) => _weather = weather;

    private void UpdateSteamSpeed()
    {
        float speed = _exhaustRate * _environmentRate;
        if (_exhaust.SpeedScale != speed) _exhaust.SpeedScale = speed;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * _environmentRate;
        if (delta == 0f && (_weather != null || _air.HasValue)) return;
        _phase = (_phase + delta * Mathf.Tau / GustPeriodSeconds) % Mathf.Tau;
        if (_weather != null) _air = _weather.SampleAt(GlobalPosition);
        if (_air is not AirConditions air)
        {
            var pose = _restAngles + Vector3.Right * Mathf.DegToRad(_twistDegrees) * Mathf.Sin(_phase);
            if (_coat.Rotation != pose) _coat.Rotation = pose;
            return;
        }
        var wind = GlobalBasis.Inverse() * new Vector3(air.Velocity.X, 0, air.Velocity.Y);
        float flutter = 0.72f + 0.28f * Mathf.Sin(_phase);
        var lean = new Vector3(-wind.Z, 0, wind.X) * Mathf.DegToRad(OilskinStormTwistDegrees) / AirConditions.GaleSpeed;
        var rotation = _coat.Rotation;
        var next = rotation.Lerp(_restAngles + lean * flutter, 1f - Mathf.Exp(-3f * delta));
        if (rotation != next) _coat.Rotation = next;
    }
}
