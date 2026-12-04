using Godot;
using System;

public partial class WeatherProcessIntegration
{
    private void BeginCalmBackground()
    {
        SettleClearSky();
        _weather.SetWindOverride(0, 0);
    }

    private void VerifyLeasedCellExpiry()
    {
        BeginCalmBackground();
        using var lease = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Zero, 120, 516);
        Require(Cloud.Z == 0f && _weather.Conditions.RainRate == 0f, "A leased shower skipped formation.");
        Advance(20);
        float developing = _weather.Conditions.RainRate;
        Advance(40);
        float mature = _weather.Conditions.RainRate;
        Require(developing > 0 && developing < mature && mature >= 23f, "Leased shower rain did not increase during formation.");
        Advance(45);
        Require(Cloud.Z > 0f && _weather.Conditions.RainRate < developing, "Leased rain persisted at full strength until expiry.");
        Advance(15);
        Require(_weather.EventStormCount == 0 && Cloud.Z == 0f && _weather.Conditions.RainRate == 0f,
            "The expired lease still affected atmospheric state.");
    }

    private void VerifyConcurrentStorms()
    {
        BeginCalmBackground();
        Vector2 west = new(-2400, 0), east = -west;
        using var left = _weather.SpawnStormCell(WeatherCellKind.Thundershower, west, 12, 3161, StormCellStart.Mature);
        using var right = _weather.SpawnStormCell(WeatherCellKind.Thundershower, east, 60, 7211, StormCellStart.Mature);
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
        using var left = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Left * 120, 120, 43, StormCellStart.Mature);
        using var right = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Right * 120, 120, 112, StormCellStart.Mature);
        float initial = _weather.RainRateAt(Vector3.Zero);
        for (int i = 0; i < 30; i++) _weather._Process(1);
        float undercut = _weather.RainRateAt(Vector3.Zero);
        Require(initial > 23f && undercut > 0 && undercut < initial - 2f,
            $"Overlapping cold pools did not reduce cell development: {initial} -> {undercut}.");
    }

    private void VerifyStormWindIndependence()
    {
        _weather.SelectPreset(WeatherPreset.SeaBreeze);
        _weather._Process(_weather.TransitionSeconds);
        var sample = Vector3.Right * 2500;
        var baseline = _weather.WindAt(sample);
        using var local = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Zero, 60, 717, StormCellStart.Mature);
        var isolated = _weather.WindAt(sample);
        Require(isolated.Velocity.DistanceTo(baseline.Velocity) > 4f && _weather.SampleAt(sample).Wind == isolated,
            $"An isolated storm should contribute its own outflow, got {isolated.Velocity - baseline.Velocity}.");
        using var remote = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Left * 15000, 0.25, 229);
        Require(_weather.WindAt(sample) == isolated, "A distant storm changed the local outflow before advancing.");
        _weather._Process(0.25);
        var surviving = _weather.WindAt(sample);
        Require(_weather.EventStormCount == 1 && surviving.Velocity.DistanceTo(isolated.Velocity) < 0.1f &&
            _weather.SampleAt(sample).Wind == surviving, "Remote storm expiry disrupted an unrelated wind field.");
    }

    private void VerifyReentrantStormExpiry()
    {
        BeginCalmBackground();
        _weather._Process(_weather.TransitionSeconds);
        using var west = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Left * 11000, 60, 197);
        using var east = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Right * 11000, 60, 339);
        using var local = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Zero, 0.25, 831, StormCellStart.Mature);
        Require(_weather.Conditions.RainRate > 23f, "The short-lived storm must be wet at the island.");
        bool handled = false;
        void EndOtherStorms(AirConditions air)
        {
            if (handled || air.RainRate > 0f) return;
            handled = true;
            west.Dispose();
            east.Dispose();
        }
        _weather.ConditionsChanged += EndOtherStorms;
        try { _weather._Process(0.25); }
        finally { _weather.ConditionsChanged -= EndOtherStorms; }
        Require(handled && _weather.EventStormCount == 0, "Storm expiry could not notify a listener that releases other storms.");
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

    private void VerifyWindFieldSampling()
    {
        VerifyCloudWallSpray();
        _weather.SelectPreset(WeatherPreset.SeaBreeze);
        using var left = _weather.SpawnStormCell(WeatherCellKind.Thundershower, new(12000, 0), 90, 123);
        using var right = _weather.SpawnStormCell(WeatherCellKind.Thundershower, new(16000, 0), 90, 321);
        _weather.StartCloudWall();
        Require(!_weather.WindVariesWithin(Vector2.Zero, 90), "Remote fronts requested a local island wind grid.");
        Require(!_weather.WindVariesWithin(new(7460, 0), 30) && _weather.WindVariesWithin(new(7460, 0), 60),
            "A shower just inside the wind grid's outer reach was missed.");
        AssertWindMatches(new(12000, 5, 0), new(14200, 45, 700), Vector3.Zero);
        _weather.ClearCloudWall();
        _weather.StartCloudWall(0, 8, 73);
        Require(_weather.WindVariesWithin(Vector2.Zero, 60), "A passing curved front lost its local wind.");
        AssertWindMatches(Vector3.Zero, new(250, 90, -60), new(-2000, 5, 0));
        _weather.SetWindOverride(347, 13);
        Require(!_weather.WindVariesWithin(Vector2.Zero, 60), "Manually uniform wind retained the convective grid.");
        using var global = _weather.AddInfluence(new(WeatherArea.Global, 45, wind: new(7, 4), priority: 1, fadeInSeconds: 0));
        using var harbor = _weather.AddInfluence(new(WeatherArea.Circle(Vector2.Zero, 64, 40), 45,
            wind: new(337, 19), rain: RainInfluence.Override(75), priority: 2, fadeInSeconds: 0));
        Require(_weather.WindVariesWithin(new(84, 0), 21) && !_weather.WindVariesWithin(new(84, 0), 15),
            "The grid failed to respect the local gameplay wind's bounds during a manual override.");
        AssertWindMatches(Vector3.Zero, new(48, 74, 0), new(240, 0, 0));
        _weather.ClearCloudWall();
    }

    private void VerifyCloudWallSpray()
    {
        _weather.SelectPreset(WeatherPreset.SeaBreeze);
        var spray = (ShaderMaterial)_weather.Sea.GetNode<Spindrift>("Spindrift").ProcessMaterial;
        float GustSpray() => spray.GetShaderParameter("wall_spray").AsSingle();
        _weather.SetWindOverride(0, 26);
        _weather.StartCloudWall();
        Require(GustSpray() == 0f, "A distant shelf stripped foam in front of its wind field.");
        _weather.ClearCloudWall();
        _weather.StartCloudWall(-2400f);
        Require(GustSpray() == 1f, "A gale behind the shelf did not strip foam from breaking crests.");
        Require(_weather.HasSpatialAir && _weather.RainRateAt(Vector3.Zero) > 0f,
            "A manual wind override must preserve the approaching shelf's local rain.");
        _weather.SetWindOverride(0, 10);
        Require(GustSpray() == 0f, "An in-cloud wind lull kept the gust spray active.");
        _weather.SetWindOverride(0, 26);
        _weather.ClearCloudWall();
        Require(GustSpray() == 0f, "Clearing the shelf retained its crest spray forcing.");
    }

    private void VerifyGustCoordinates()
    {
        _weather.Sea.EnableVoyage();
        _weather.SelectPreset(WeatherPreset.Squall);
        _weather._Process(_weather.TransitionSeconds);
        var shift = new Vector3(1024f, 0f, 512f);
        static Vector3 Point(int index) => new(23f * index, 2f, 11f * index);
        var unshifted = new float[12];
        for (int sample = 0; sample < 60; sample++)
        {
            for (int i = 0; i < unshifted.Length; i++) unshifted[i] = _weather.GustAt(Point(i));
            if (Array.Exists(unshifted, static gust => gust > 0f)) break;
            _weather._Process(1);
        }
        Require(Array.Exists(unshifted, static gust => gust > 0f), "The rebase probe must sample an active gust.");
        _weather.Position -= shift;
        _weather.SetVoyageOrigin(new Vector2(shift.X, shift.Z));
        try
        {
            for (int i = 0; i < unshifted.Length; i++)
            {
                float shifted = _weather.GustAt(Point(i) - shift);
                Require(Mathf.IsEqualApprox(shifted, unshifted[i]),
                    $"Gust phase changed after resetting the origin at {Point(i)}: {unshifted[i]} to {shifted}.");
            }
        }
        finally
        {
            _weather.Position += shift;
            _weather.SetVoyageOrigin(Vector2.Zero);
        }
    }

    private static void VerifyOutflowSpeedLimit()
    {
        var diagonal = new StormOutflow(Vector2.One * 3.1819806f, 0f);
        var wind = diagonal.Apply(new HorizontalWind(0f, 40f));
        Require(wind.Speed == 40f && wind.FromDegrees is > 355f and < 356f,
            $"Wind at the 40 m/s limit lost the combined direction or the speed cap: {wind}.");
    }

    private void AssertWindMatches(params Vector3[] points)
    {
        foreach (var point in points)
            Require(_weather.WindAt(point) == _weather.SampleAt(point).Wind, $"Wind-only reading differs at {point}.");
    }
}
