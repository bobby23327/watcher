using Godot;
using System;

public partial class NeedleMotion : Node3D
{
    public enum Weather
    {
        Twilight,
        Storm,
        Anomaly,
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
    public Weather CurrentWeather = Weather.Twilight;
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

    public Error SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(Weather), mode))
            return Error.InvalidParameter;
        if ((int)CurrentWeather != mode)
        {
            CurrentWeather = (Weather)mode;
            FaultTime = 0.0f;
        }
        return Error.Ok;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        AdvanceCalibration(delta);
        AdvanceCups(delta);
        AdvanceLights(delta);
    }

    public void AdvanceCalibration(float delta)
    {
        var gearRatio = 1.0f;
        if (CurrentWeather == Weather.Anomaly)
        {
            FaultTime += delta;
            gearRatio = FaultTime > FaultPause ? -ReverseRatio : 0.0f;
        }
        var locked = CurrentWeather == Weather.Anomaly && FaultTime < FaultPause;
        CalibrationHead.Rotation = CalibrationHead.Rotation with { X = locked ? Mathf.Sin(FaultTime * SeizedGearVibration) * SeizedGearPlay : 0.0f };
        OuterAxle.RotateObjectLocal(Vector3.Right, OuterRate * gearRatio * delta);
        MiddleAxle.RotateObjectLocal(Vector3.Right, -MiddleRate * gearRatio * delta);
        InnerAxle.RotateObjectLocal(Vector3.Right, InnerRate * gearRatio * delta);
    }

    public void AdvanceCups(float delta)
    {
        switch (CurrentWeather)
        {
            case Weather.Twilight:
                Cups.RotateY(BreezeRate * delta);
                break;
            case Weather.Storm:
                Cups.RotateY(GaleRate * delta);
                break;
            case Weather.Anomaly:
                break;
        }
    }

    public void AdvanceLights(float delta)
    {
        BeaconPhase = (BeaconPhase + delta) % BeaconPeriod;
        Beacon.Visible = BeaconPhase < BeaconPeriod * BeaconDutyCycle;
        var arcPhase = FaultTime % CoronaInterval;
        var restriking = arcPhase >= CoronaSecondFlash.X && arcPhase < CoronaSecondFlash.Y;
        Corona.Visible = CurrentWeather == Weather.Anomaly && (arcPhase < CoronaFirstFlash || restriking);
    }
}
