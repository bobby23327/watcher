using Godot;
using System;
using Watcher.Domain.Equipment;
using SeaState = WatchStation.SeaState;

public partial class Harbour : Node3D
{
    private SeaState _weather = SeaState.BlueHour;
    private Buoy _buoy;
    private Bridge _bridge;
    private Station _station;

    public override void _Ready()
    {
        _buoy = GetNode<Buoy>("WarningBuoy");
        _bridge = GetNode<Bridge>("HydrophoneCantilever");
        _station = GetNode<Station>("DieselStation");
        Apply(SeaEquipmentProfiles.For(_weather).Harbour);
    }

    public void ConfigureOcean(Weather surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _buoy.BindHeightSampler(surface.SampleHeight);
        _buoy.BindAtmosphere(surface);
        _station.BindWind(surface);
    }

    public void SetWeather(SeaState state)
    {
        var response = SeaEquipmentProfiles.For(state).Harbour;
        _weather = state;
        if (IsNodeReady()) Apply(response);
    }

    private void Apply(HarbourResponse response)
    {
        _bridge.ApplyRigging(response.Rigging, response.SaltDeposits);
        _station.ApplyMachinery(response.Rigging, response.ExhaustRate);
    }
}
