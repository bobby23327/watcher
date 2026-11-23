using Godot;
using System;

public partial class Instruments : Node3D
{
    public AcousticMirror Mirror { get; private set; }
    public NeedleMotion Needle { get; private set; }
    public NeedleMotion.Weather CurrentWeather = NeedleMotion.Weather.Twilight;

    public override void _Ready()
    {
        Mirror = GetNode<AcousticMirror>("AcousticMirror");
        Needle = GetNode<NeedleMotion>("CalibrationNeedle");
        ApplyWeather();
    }

    public Error SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(NeedleMotion.Weather), mode))
            return Error.InvalidParameter;
        CurrentWeather = (NeedleMotion.Weather)mode;
        if (IsNodeReady())
        {
            ApplyWeather();
        }
        return Error.Ok;
    }

    public void ApplyWeather()
    {
        Needle.SetWeather((int)CurrentWeather);
        Mirror.SetSaltBloom(CurrentWeather == NeedleMotion.Weather.Anomaly);
    }
}
