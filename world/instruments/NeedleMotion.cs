using Godot;
using System;
using SeaState = WatchStation.SeaState;

public partial class NeedleMotion : Node3D, IEnvironmentPlayback
{
    public float EnvironmentRate { private get; set; } = 1;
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
    public float FaultTime = 0.0f;
    public float BeaconPhase = 0.0f;

    public override void _Ready()
    {
        CalibrationHead = GetNode<Node3D>("CalibrationHead");
        OuterAxle = GetNode<Node3D>("%OuterAxle");
        MiddleAxle = GetNode<Node3D>("%MiddleAxle");
        InnerAxle = GetNode<Node3D>("%InnerAxle");
        Cups = GetNode<Node3D>("%WindCups");
        Beacon = GetNode<MeshInstance3D>("%BeaconFilament");
        Corona = GetNode<Node3D>("%CoronaDischarge");
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        if (CurrentWeather != state)
        {
            CurrentWeather = state;
            FaultTime = 0.0f;
        }
        return Error.Ok;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * EnvironmentRate;
        AdvanceCalibration(delta);
        AdvanceCups(delta);
        AdvanceLights(delta);
    }

    public void AdvanceCalibration(float delta)
    {
        var gearRatio = 1.0f;
        if (CurrentWeather == SeaState.DeadCalm)
        {
            FaultTime += delta;
            gearRatio = FaultTime > FaultPause ? -ReverseRatio : 0.0f;
        }
        var locked = CurrentWeather == SeaState.DeadCalm && FaultTime < FaultPause;
        CalibrationHead.Rotation = CalibrationHead.Rotation with { X = locked ? Mathf.Sin(FaultTime * SeizedGearVibration) * SeizedGearPlay : 0.0f };
        OuterAxle.RotateObjectLocal(Vector3.Right, OuterRate * gearRatio * delta);
        MiddleAxle.RotateObjectLocal(Vector3.Right, -MiddleRate * gearRatio * delta);
        InnerAxle.RotateObjectLocal(Vector3.Right, InnerRate * gearRatio * delta);
    }

    public void AdvanceCups(float delta)
    {
        switch (CurrentWeather)
        {
            case SeaState.BlueHour:
                Cups.RotateY(BreezeRate * delta);
                break;
            case SeaState.Squall:
                Cups.RotateY(GaleRate * delta);
                break;
            case SeaState.DeadCalm:
                break;
        }
    }

    public void AdvanceLights(float delta)
    {
        BeaconPhase = (BeaconPhase + delta) % BeaconPeriod;
        Beacon.Visible = BeaconPhase < BeaconPeriod * BeaconDutyCycle;
        var arcPhase = FaultTime % CoronaInterval;
        var restriking = arcPhase >= CoronaSecondFlash.X && arcPhase < CoronaSecondFlash.Y;
        Corona.Visible = CurrentWeather == SeaState.DeadCalm && (arcPhase < CoronaFirstFlash || restriking);
    }
}
