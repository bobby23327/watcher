using Godot;
using System;

public partial class WeatherProcessIntegration
{
    private void BeginCalmBackground()
    {
        _weather.SelectPreset(WeatherPreset.SeaBreeze);
        _weather.SetWindOverride(0, 0);
    }

    private void VerifyConcurrentStorms()
    {
        BeginCalmBackground();
        Vector2 west = new(-2400, 0), east = -west;
        using var left = _weather.SpawnStormCell(WeatherCellKind.Thundershower, west, 12, 3161);
        using var right = _weather.SpawnStormCell(WeatherCellKind.Thundershower, east, 60, 7211);
        Require(_weather.EventStormCount == 2 && _sky.GetShaderParameter("storm_neighbor_count").AsInt32() == 1,
            "Both local showers must appear in the sky.");
        Require(_weather.RainRateAt(Vector3.Left * 2400) >= 23 && _weather.RainRateAt(Vector3.Right * 2400) >= 23 &&
            _weather.RainRateAt(Vector3.Zero) == 0, "Separated rain columns lost their dry passage.");
        _weather.Clock.SetRateMultiplier(0);
        _weather._Process(60);
        _weather.Clock.SetRateMultiplier(1);
        Require(_weather.EventStormCount == 2, "A leased shower expired while paused.");
        _weather._Process(13);
        Require(_weather.EventStormCount == 1 && _weather.RainRateAt(Vector3.Left * 2400) == 0 &&
            _weather.RainRateAt(Vector3.Right * 2400) >= 23, "One storm expiring changed a surviving rain column.");
        left.Dispose();
        _weather.SelectPreset(WeatherPreset.Supercell);
        Require(_weather.EventStormCount == 1 && _sky.GetShaderParameter("storm_neighbor_count").AsInt32() == 1 &&
            _sky.GetShaderParameter("storm_neighbor_forward").AsVector4Array()[0].Z > 0,
            "An authored supercell and a leased shower lost their independent shapes.");
    }

    private void VerifyOutflowCoupling()
    {
        BeginCalmBackground();
        using var left = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Left * 120, 120, 43);
        using var right = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Right * 120, 120, 112);
        float initial = _weather.RainRateAt(Vector3.Zero);
        for (int i = 0; i < 30; i++) _weather._Process(1);
        float undercut = _weather.RainRateAt(Vector3.Zero);
        Require(initial > 23f && undercut > 0 && undercut < initial - 2f,
            $"Overlapping cold pools did not reduce cell development: {initial} -> {undercut}.");
    }

    private void VerifyConcurrentDischarges()
    {
        BeginCalmBackground();
        using var west = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Left * 9000, 90, 917);
        using var east = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Right * 9000, 90, 319);
        int sequence = 0, left = 0, right = 0;
        void Heard(Vector3 source, int number)
        {
            Require(number > sequence && number == _weather.Discharges.Strike.Number, "Discharge IDs must follow station-wide emission order.");
            sequence = number;
            if (source.X < -6500) left++;
            if (source.X > 6500) right++;
        }
        _weather.LightningDischarged += Heard;
        try
        {
            for (int i = 0; i < 360; i++) _weather._Process(0.125);
            Require(left > 0 && right > 0, $"Expected lightning from each separate storm, got {left} and {right}.");
        }
        finally { _weather.LightningDischarged -= Heard; }
    }
}
