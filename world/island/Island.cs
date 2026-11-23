using Godot;
using System;
using SeaState = WatchStation.SeaState;

public partial class Island : Node3D
{
    public const float DuskBreeze = 0.16f;
    internal static float WindFraction(SeaState state) => state switch
    {
        SeaState.BlueHour => DuskBreeze,
        SeaState.Squall => 1.0f,
        SeaState.DeadCalm => 0.0f,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown island sea state.")
    };
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormCableSway { get; set; } = 0.24f;
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormGrassBend { get; set; } = 0.19f;
    private AirConditions? _air;

    public override void _Ready()
    {
        SetWeather(SeaState.BlueHour);
    }

    public void SetWeather(SeaState state)
    {
        GetNode<MeshInstance3D>("ColumnarBasalt").SetInstanceShaderParameter("anomaly", state == SeaState.DeadCalm ? 1.0f : 0.0f);
        GetNode<Woodland>("Woodland").SetWeather(state);
        GetNode<Satellite>("Satellite").SetWeather(state);
        GetNode<CoastalRopeBridge>("RopeBridge").SetWeather(state);
        GetNode<RopeStrain>("RopeBridge/RopeStrain").SetWeather(state);
        if (_air is AirConditions air)
            ApplyWind(air);
        else
            SetRouteWind(WindFraction(state), AirConditions.DefaultHeading);
    }

    public void ApplyWind(AirConditions air)
    {
        _air = air;
        float strength = Mathf.Min(air.WindSpeed / AirConditions.GaleSpeed, 1.6f);
        SetRouteWind(strength, air.Heading);
        GetNode<Woodland>("Woodland").SetWind(strength, air.Heading);
        GetNode<Satellite>("Satellite").SetWind(strength, air.Heading);
    }

    private void SetRouteWind(float wind, Vector2 heading)
    {
        Bend(GetNode<MeshInstance3D>("FescueLichenAndSalt"), wind * StormGrassBend, heading);
        foreach (var route in GetNode<Node3D>("ServiceRoutes").GetChildren())
        {
            MeshInstance3D cables = route.GetNode<MeshInstance3D>("PowerCables");
            Bend(cables, wind * StormCableSway, heading);
        }
    }

    internal static void Bend(GeometryInstance3D mesh, float travel, Vector2 heading)
    {
        mesh.SetInstanceShaderParameter("wind_heading", heading);
        mesh.SetInstanceShaderParameter("wind_travel", travel);
    }
}
