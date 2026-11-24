using Godot;
using SeaState = WatchStation.SeaState;

public partial class Satellite : Node3D, IWindReceiver
{
    [Export(PropertyHint.Range, "0.0,0.65,0.01,suffix:m")]
    public float StormGrassBend { get; set; } = 0.23f;

    public override void _Ready()
    {
        SetWeather(SeaState.BlueHour);
        SetWind(HorizontalWind.SeaBreeze);
    }

    public void SetWeather(SeaState state)
    {
        GetNode<MeshInstance3D>("ShatteredBasalt").SetInstanceShaderParameter("anomaly", state == SeaState.DeadCalm ? 1 : 0);
    }

    public void SetWind(HorizontalWind wind) => wind.Bend(GetNode<MeshInstance3D>("Halophytes"), StormGrassBend);
}
