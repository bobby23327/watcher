using Godot;
using System;

public partial class Island : Node3D
{
    public enum Weather
    {
        Dusk,
        Storm,
        Anomaly,
    }

    public const float DuskBreeze = 0.16f;
    public static readonly Godot.Collections.Dictionary<Island.Weather, float> WindFraction = new() { [Weather.Dusk] = DuskBreeze, [Weather.Storm] = 1.0f, [Weather.Anomaly] = 0.0f };
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormCableSway { get; set; } = 0.24f;
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormGrassBend { get; set; } = 0.19f;

    public override void _Ready()
    {
        SetWeather((int)Weather.Dusk);
    }

    public void SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(Weather), mode))
            throw new InvalidOperationException("Unknown island weather state.");
        float wind = WindFraction[(Island.Weather)mode];
        GetNode<MeshInstance3D>("ColumnarBasalt").SetInstanceShaderParameter("anomaly", mode == (int)Weather.Anomaly ? 1.0f : 0.0f);
        GetNode<MeshInstance3D>("FescueLichenAndSalt").SetInstanceShaderParameter("wind_travel", wind * StormGrassBend);
        GetNode<Woodland>("Woodland").SetWeather(mode);
        GetNode<Satellite>("Satellite").SetWeather(mode);
        GetNode<CoastalRopeBridge>("RopeBridge").SetWeather(mode);
        GetNode<RopeStrain>("RopeBridge/RopeStrain").SetWeather(mode);
        foreach (var route in GetNode<Node3D>("ServiceRoutes").GetChildren())
        {
            MeshInstance3D cables = route.GetNode<MeshInstance3D>("PowerCables");
            cables.SetInstanceShaderParameter("wind_travel", wind * StormCableSway);
        }
    }
}
