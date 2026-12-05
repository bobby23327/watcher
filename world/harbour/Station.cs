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
    private OmniLight3D _doorLight;
    private float _doorLightBaseEnergy = 1.1f;
    private const float BreezeOilskinTwistDegrees = 4f;
    private float _twistDegrees = BreezeOilskinTwistDegrees;
    private float _phase = 0.0f;
    private AirConditions? _air;
    private Weather _weather;
    private Vector3 _restAngles;
    private float _exhaustRate = 1;
    private float _gridExhaustScale = 1f;
    private bool _gridPowered = true;
    private float _doorLightGain = 1f;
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
        _doorLight = GetNodeOrNull<OmniLight3D>("DoorLight");
        if (_doorLight != null) _doorLightBaseEnergy = _doorLight.LightEnergy;
        ApplyGridVisuals();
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

    internal void ApplyGridPower(bool powered, float exhaustScale = 1f, float doorLightGain = 1f)
    {
        _gridPowered = powered;
        _gridExhaustScale = Mathf.Max(0f, exhaustScale);
        _doorLightGain = Mathf.Clamp(doorLightGain, 0f, 1.5f);
        if (_exhaust == null) return;
        ApplyGridVisuals();
        UpdateSteamSpeed();
    }

    private void ApplyGridVisuals()
    {
        bool emitting = _gridPowered && _gridExhaustScale > 0.001f;
        if (_exhaust.Emitting != emitting) _exhaust.Emitting = emitting;
        if (_doorLight == null) return;
        bool lit = _gridPowered && _doorLightGain > 0.001f;
        if (_doorLight.Visible != lit) _doorLight.Visible = lit;
        if (lit && _doorLightGain < 0.999f) _doorLight.LightEnergy = _doorLightBaseEnergy * _doorLightGain;
        else if (lit && _doorLight.LightEnergy < _doorLightBaseEnergy * 0.99f) _doorLight.LightEnergy = _doorLightBaseEnergy;
    }

    private void UpdateSteamSpeed()
    {
        float speed = _exhaustRate * _gridExhaustScale * _environmentRate;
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
