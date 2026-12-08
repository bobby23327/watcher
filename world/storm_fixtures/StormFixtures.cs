using Godot;
using System;
using Watcher.Domain.Stations;

public partial class StormFixtures : Node3D, IEnvironmentPlayback
{
    private Weather _weather;
    private StormThunder _thunder;
    private FixtureCircuit _circuit;
    private FixtureResonance _sound;
    private StormRigging _rigging;
    private WatchStation _station;
    private float _rate = 1;

    public float EnvironmentRate
    {
        set { _rate = value; _sound?.Pause(value == 0); }
    }

    public void SetTowerGridPower(float basePower, float overloadJitter = 0f)
    {
        var station = GetParent() as WatchStation ?? throw new InvalidOperationException("Tower power requires a watch station.");
        station.SetTowerGridPower(basePower, overloadJitter);
    }

    internal void ApplyTowerGridPower(float basePower, float overloadJitter) =>
        _circuit?.SetGridPower(basePower, overloadJitter);

    internal void ApplyTowerWake(TowerWakeSample sample) =>
        _circuit?.SetWakeSample(sample);

    public override void _Ready()
    {
        var station = _station = GetParent<WatchStation>();
        _weather = station.GetNode<Weather>("Weather");
        _thunder = station.GetNode<StormThunder>("Soundscape/Thunder");
        _circuit = new FixtureCircuit(station);
        _circuit.VoltageSagChanged += station.PublishFixtureVoltageSag;
        if (DisplayServer.GetName() != "headless") _sound = new(this,station);
        if (RenderingServer.GetRenderingDevice() != null)
        {
            _rigging = new(this,station);
            if (station.KeepsLighthouseResident) _rigging.PrepareSolver();
        }
        _weather.LightningDischarged += Discharged;
        _thunder.PressureArrived += Pressure;
        var (basePower, overloadJitter) = station.TowerGridPower;
        ApplyTowerGridPower(basePower, overloadJitter);
        ApplyTowerWake(station.CurrentTowerWake);
    }

    private void Discharged(Vector3 source, int sequence)
    {
        if (_weather.Discharges.Strike.ReachesSea)
            _circuit.Discharge(source.DistanceTo(GlobalPosition));
    }

    private void Pressure(Vector3 source, float gain)
    {
        _sound?.Pressure(gain);
        _rigging?.Pressure(gain);
    }

    public override void _Process(double delta)
    {
        if (_rate == 0) return;
        // A fast-forwarded clock shortens storm intervals. Filaments and cables still have visible response times.
        double seconds = delta * Mathf.Min(_rate, 1);
        float forecast = _weather.Discharges.Corona;
        _circuit.Advance((float)seconds, forecast, _weather.StormFlashGain);
        var eye = GetViewport().GetCamera3D();
        if (eye == null) return;
        _sound?.Advance((float)seconds, _weather, eye, forecast);
        _rigging?.Advance(seconds, _weather, eye.GlobalPosition);
    }

    public override void _ExitTree()
    {
        _weather.LightningDischarged -= Discharged;
        _thunder.PressureArrived -= Pressure;
        var circuit = _circuit;
        _circuit = null;
        circuit.Dispose();
        circuit.VoltageSagChanged -= _station.PublishFixtureVoltageSag;
        _sound?.Dispose();
        _rigging?.Dispose();
        RequestReady();
    }
}
