using Godot;
using SeaState = WatchStation.SeaState;

public partial class Satellite : Node3D
{
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormGrassBend { get; set; } = 0.23f;

    public override void _Ready()
    {
        SetWeather(SeaState.BlueHour);
    }

    public void SetWeather(SeaState state)
    {
        float wind = Island.WindFraction(state);
        GetNode<MeshInstance3D>("ShatteredBasalt").SetInstanceShaderParameter("anomaly", state == SeaState.DeadCalm ? 1 : 0);
        SetWind(wind, AirConditions.DefaultHeading);
    }

    public void SetWind(float wind, Vector2 heading) =>
        Island.Bend(GetNode<MeshInstance3D>("Halophytes"), wind * StormGrassBend, heading);
}
