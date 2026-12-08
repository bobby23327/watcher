using Godot;
using System;
using Watcher.Domain.Equipment;
using SeaState = WatchStation.SeaState;

public partial class NeedleMotion : Node3D, IEnvironmentPlayback
{
    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        private get => _environmentRate;
        set
        {
            if (!float.IsFinite(value) || value < 0f) throw new ArgumentOutOfRangeException(nameof(value));
            if (_environmentRate == value) return;
            _environmentRate = value;
            SetProcess(true);
        }
    }
    [ExportGroup("Calibration train")]
    [Export(PropertyHint.Range, "0.0,1.5,0.01,radians_as_degrees")]
    public float OuterRate { get; set; } = 0.19f;
    [Export(PropertyHint.Range, "0.0,1.5,0.01,radians_as_degrees")]
    public float MiddleRate { get; set; } = 0.29f;
    [Export(PropertyHint.Range, "0.0,1.5,0.01,radians_as_degrees")]
    public float InnerRate { get; set; } = 0.43f;
    [Export(PropertyHint.Range, "0.0,8.0,0.1,suffix:s")]
    public float FaultPause { get; set; } = 2.8f;
    [Export(PropertyHint.Range, "0.05,1.0,0.01")]
    public float ReverseRatio { get; set; } = 0.42f;
    [ExportGroup("Wind cups and warning beacon")]
    [Export(PropertyHint.Range, "0.0,20.0,0.1")]
    public float BreezeRate { get; set; } = 3.6f;
    [Export(PropertyHint.Range, "0.0,40.0,0.1")]
    public float GaleRate { get; set; } = 13.0f;
    [Export(PropertyHint.Range, "0.1,8.0,0.1,suffix:s")]
    public float BeaconPeriod { get; set; } = 2.0f;
    public Node3D CalibrationHead { get; private set; }
    public Node3D OuterAxle { get; private set; }
    public Node3D MiddleAxle { get; private set; }
    public Node3D InnerAxle { get; private set; }
    public Node3D Cups { get; private set; }
    public MeshInstance3D Beacon { get; private set; }
    public Node3D Corona { get; private set; }
    public const float SeizedGearVibration = 31.0f;
    public const float SeizedGearPlay = 0.023f;
    public const float CoronaInterval = 3.71f;
    public const float CoronaFirstFlash = 0.075f;
    public static readonly Vector2 CoronaSecondFlash = new Vector2(0.133f, 0.195f);
    public const float BeaconDutyCycle = 0.28f;
    public SeaState CurrentWeather { get; private set; } = SeaState.BlueHour;
    private NeedleResponse _response;
    private float _stormCharge, _faultTime, _beaconPhase;
    internal float StormCharge
    {
        get => _stormCharge;
        set
        {
            if (_stormCharge == value) return;
            _stormCharge = value;
            WakeAtHold();
        }
    }

    public float FaultTime
    {
        get => _faultTime;
        set { _faultTime = value; WakeAtHold(); }
    }

    public float BeaconPhase
    {
        get => _beaconPhase;
        set { _beaconPhase = value; WakeAtHold(); }
    }

    private void WakeAtHold()
    {
        if (EnvironmentRate == 0f && !IsProcessing()) SetProcess(true);
    }

    public override void _Ready()
    {
        CalibrationHead = GetNode<Node3D>("CalibrationHead");
        OuterAxle = GetNode<Node3D>("%OuterAxle");
        MiddleAxle = GetNode<Node3D>("%MiddleAxle");
        InnerAxle = GetNode<Node3D>("%InnerAxle");
        Cups = GetNode<Node3D>("%WindCups");
        Beacon = GetNode<MeshInstance3D>("%BeaconFilament");
        Corona = GetNode<Node3D>("%CoronaDischarge");
        Apply(CurrentWeather, SeaEquipmentProfiles.For(CurrentWeather).Needle);
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        Apply(state, SeaEquipmentProfiles.For(state).Needle);
        return Error.Ok;
    }

    internal void Apply(SeaState state, NeedleResponse response)
    {
        if (CurrentWeather != state || _response.Drive != response.Drive) FaultTime = 0;
        CurrentWeather = state;
        _response = response;
        WakeAtHold();
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * EnvironmentRate;
        AdvanceCalibration(delta);
        AdvanceCups(delta);
        AdvanceLights(delta);
        if (EnvironmentRate == 0f) SetProcess(false);
    }

    public void AdvanceCalibration(float delta)
    {
        if (_response.TimesFault)
        {
            _faultTime += delta;
            if (delta != 0f) WakeAtHold();
        }
        var (gearRatio, vibrating) = _response.GearAt(FaultTime, FaultPause, ReverseRatio);
        var pose = CalibrationHead.Rotation;
        float angle = vibrating ? Mathf.Sin(FaultTime * SeizedGearVibration) * SeizedGearPlay : 0f;
        if (pose.X != angle) CalibrationHead.Rotation = pose with { X = angle };
        RotateAxle(OuterAxle, OuterRate * gearRatio * delta);
        RotateAxle(MiddleAxle, -MiddleRate * gearRatio * delta);
        RotateAxle(InnerAxle, InnerRate * gearRatio * delta);
    }

    private static void RotateAxle(Node3D axle, float angle)
    {
        if (angle != 0f) axle.RotateObjectLocal(Vector3.Right, angle);
    }

    public void AdvanceCups(float delta)
    {
        float angle = _response.Cups.At(BreezeRate, GaleRate) * delta;
        if (angle != 0f) Cups.RotateY(angle);
    }

    public void AdvanceLights(float delta)
    {
        _beaconPhase = (BeaconPhase + delta) % BeaconPeriod;
        bool beacon = BeaconPhase < BeaconPeriod * BeaconDutyCycle;
        if (Beacon.Visible != beacon) Beacon.Visible = beacon;
        var arcPhase = FaultTime % CoronaInterval;
        var restriking = arcPhase >= CoronaSecondFlash.X && arcPhase < CoronaSecondFlash.Y;
        bool corona = StormCharge > 0.15f || (_response.Corona && (arcPhase < CoronaFirstFlash || restriking));
        if (Corona.Visible != corona) Corona.Visible = corona;
    }
}
