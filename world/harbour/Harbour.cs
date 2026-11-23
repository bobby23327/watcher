using Godot;
using System;
using SeaState = WatchStation.SeaState;

public partial class Harbour : Node3D
{
    private Buoy _buoy;
    private Bridge _bridge;
    private Station _station;

    public override void _Ready()
    {
        _buoy = GetNode<Buoy>("WarningBuoy");
        _bridge = GetNode<Bridge>("HydrophoneCantilever");
        _station = GetNode<Station>("DieselStation");
    }

    public void ConfigureOcean(Weather surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _buoy.BindHeightSampler(surface.SampleHeight);
        surface.ConditionsChanged += _station.SetWind;
        _station.SetWind(surface.Conditions);
    }

    public void SetWeather(SeaState state)
    {
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown harbour sea state.");
        _bridge.SetStorm(state == SeaState.Squall);
        _bridge.ShowSalt(state == SeaState.DeadCalm);
        _station.SetStorm(state == SeaState.Squall);
        _station.SetDeadCalm(state == SeaState.DeadCalm);
    }
}
