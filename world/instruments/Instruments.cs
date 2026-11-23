using Godot;
using System;
using SeaState = WatchStation.SeaState;

public partial class Instruments : Node3D
{
    public AcousticMirror Mirror { get; private set; }
    public NeedleMotion Needle { get; private set; }
    public SeaState CurrentWeather { get; private set; } = SeaState.BlueHour;

    public override void _Ready()
    {
        Mirror = GetNode<AcousticMirror>("AcousticMirror");
        Needle = GetNode<NeedleMotion>("CalibrationNeedle");
        ApplyWeather();
    }

    public Error SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            return Error.InvalidParameter;
        CurrentWeather = state;
        if (IsNodeReady())
        {
            ApplyWeather();
        }
        return Error.Ok;
    }

    public void ApplyWeather()
    {
        Needle.SetWeather(CurrentWeather);
        Mirror.SetSaltBloom(CurrentWeather == SeaState.DeadCalm);
    }
}
