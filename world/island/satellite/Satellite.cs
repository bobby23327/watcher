using Godot;
using System;

public partial class Satellite : Node3D
{
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormGrassBend { get; set; } = 0.23f;

    public override void _Ready()
    {
        SetWeather((int)Island.Weather.Dusk);
    }

    public void SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(Island.Weather), mode))
            throw new InvalidOperationException("Unknown satellite weather state.");
        float wind = Island.WindFraction[(Island.Weather)mode];
        GetNode<MeshInstance3D>("ShatteredBasalt").SetInstanceShaderParameter("anomaly", mode == (int)Island.Weather.Anomaly ? 1 : 0);
        GetNode<MeshInstance3D>("Halophytes").SetInstanceShaderParameter("wind_travel", wind * StormGrassBend);
    }
}
