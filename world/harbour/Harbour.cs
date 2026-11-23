using Godot;
using System;

public partial class Harbour : Node3D
{
    public enum Weather
    {
        Dusk,
        Storm,
        Anomaly,
    }

    private Buoy _buoy;
    private Bridge _bridge;
    private Station _station;

    public override void _Ready()
    {
        _buoy = GetNode<Buoy>("WarningBuoy");
        _bridge = GetNode<Bridge>("HydrophoneCantilever");
        _station = GetNode<Station>("DieselStation");
    }

    public void ConfigureOcean(global::Weather surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        _buoy.BindHeightSampler(surface.SampleHeight);
    }

    public void SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(Weather), mode))
        {
            GD.PushError(string.Format("Unsupported harbour weather mode {0}", mode));
            return;
        }
        _bridge.SetStorm(mode == (int)Weather.Storm);
        _bridge.ShowSalt(mode == (int)Weather.Anomaly);
        _station.SetStorm(mode == (int)Weather.Storm);
        _station.SetDeadCalm(mode == (int)Weather.Anomaly);
    }
}
