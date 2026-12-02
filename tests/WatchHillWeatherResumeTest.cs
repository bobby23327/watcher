using Godot;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

public partial class WatchHillWeatherResumeTest : WatchStartupTest
{
    private const int SampleSide = 25;
    private const float HeightTolerance = 0.01f;
    private static readonly Vector2 ChartCenter = new(4320, -2800);
    private static readonly float[] Offsets = [0, 2, 8, 19, 27];
    private sealed record Frame(float WaveSeconds, float Strength, Vector4[] Surface);

    protected override async Task RunTest()
    {
        WriteInitialVoyage();
        SceneChanged += HoldFirstFrame;
        try
        {
            await OpenFromStartup(waitForHome: false);
            Advance(26);
            Select(WeatherPreset.Squall);
            Advance(7);
            float rising = await CompareReload("rising", betweenPresets: true);
            float storm = await CompareReload("steady storm", betweenPresets: false);
            Select(WeatherPreset.SeaBreeze);
            Advance(9);
            float receding = await CompareReload("receding", betweenPresets: true);
            float breeze = await CompareReload("steady breeze", betweenPresets: false);
            Select(WeatherPreset.Squall);
            Advance(6);
            float changes = await CompareReload("interrupted reversals", betweenPresets: true, reverseDuringTrace: true);
            var maximum = Mathf.Max(Mathf.Max(rising, storm), Mathf.Max(receding, breeze));
            maximum = Mathf.Max(maximum, changes);
            Require(maximum <= HeightTolerance, $"Macro water at matched helm wave time drifted {maximum:F5} m after F5.");
        }
        finally { SceneChanged -= HoldFirstFrame; await ClosePatrol(); }
        Quit();
    }

    private void WriteInitialVoyage()
    {
        var chart = VoyageChart.Load();
        var site = new VoyageSavePosition(ChartCenter.X, 0, ChartCenter.Y);
        var player = new VoyagePlayerState(site, 1, 0, default, true);
        var boat = new VoyageBoatState(site, 1, default, VoyageSaveMooring.Free, 0, 0, 0, null);
        new VoyageStorage(SavePath, chart).Save(new(player, boat, chart.HomeBerth.Id,
            new(590, (int)WeatherPreset.SeaBreeze, 60, 60)));
    }

    private void HoldFirstFrame()
    {
        if (CurrentScene is Main game && game.Voyage != null && !game.Voyage.IsPlacing && game.Player.Piloting)
            Require(game.Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot hold the first restored helm wave time.");
    }

    private void Select(WeatherPreset preset) => Require(Station.SetWeatherPreset(preset) == Error.Ok,
        $"Could not install the {preset} weather program.");

    private void Advance(float seconds)
    {
        if (seconds == 0) return;
        Require(Station.Clock.SetRateMultiplier(1) == Error.Ok, "Cannot advance the voyage environment.");
        for (int i = 0; i < (int)seconds; i++)
        {
            Station.Clock._Process(1);
            Station.Ocean._Process(1);
            Station.Ocean.Sea._Process(1);
        }
        Require(Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot hold the voyage environment.");
    }

    private async Task<float> CompareReload(string label, bool betweenPresets, bool reverseDuringTrace = false)
    {
        Require(Game.Voyage.SaveNow(), $"The {label} voyage could not be saved.");
        string path = ProjectSettings.GlobalizePath(SavePath);
        byte[] payload = File.ReadAllBytes(path);
        var saved = Trace(reverseDuringTrace);
        if (betweenPresets)
            Require(saved[0].Strength > RegionalSeaWeather.Target(4f, 0f) + 0.01f &&
                saved[0].Strength < RegionalSeaWeather.Target(18f, 40f) - 0.01f, $"{label} must be mid-transition.");
        await ClosePatrol();
        File.WriteAllBytes(path, payload);
        await OpenFromStartup(waitForHome: false);
        return Compare(label, saved, Trace(reverseDuringTrace));
    }

    private Frame[] Trace(bool reverse)
    {
        var frames = new Frame[Offsets.Length];
        for (int i = 0; i < Offsets.Length; i++)
        {
            if (reverse && i >= 2) Select(i % 2 == 0 ? WeatherPreset.SeaBreeze : WeatherPreset.Squall);
            Advance(i == 0 ? 0 : Offsets[i] - Offsets[i - 1]);
            frames[i] = MeasureField();
        }
        return frames;
    }

    private Frame MeasureField()
    {
        var sea = Station.Ocean.Sea;
        var samples = new Vector4[SampleSide * SampleSide];
        for (int y = 0; y < SampleSide; y++)
        for (int x = 0; x < SampleSide; x++)
        {
            var point = ChartCenter + new Vector2(x - SampleSide / 2, y - SampleSide / 2) * 64f;
            samples[y * SampleSide + x] = sea.SampleMacroHeightAndGradient(point - Game.Voyage.Origin);
        }
        return new(sea.VoyageWaveSeconds, sea.HillWeatherStrength, samples);
    }

    private static float Compare(string label, Frame[] expected, Frame[] resumed)
    {
        float maximum = 0, maxSlope = 0, first = 0, highest = 0;
        for (int t = 0; t < Offsets.Length; t++)
        {
            Require(Mathf.Abs(expected[t].WaveSeconds - resumed[t].WaveSeconds) <= 0.00001f,
                $"{label} replay advanced the frozen wave clock at t+{Offsets[t]}.");
            for (int i = 0; i < expected[t].Surface.Length; i++)
            {
                var field = expected[t].Surface[i];
                var error = field - resumed[t].Surface[i];
                maximum = Mathf.Max(maximum, Mathf.Abs(error.X));
                maxSlope = Mathf.Max(maxSlope, new Vector2(error.Y, error.Z).Length());
                if (t == 0) first = Mathf.Max(first, Mathf.Abs(error.X));
                highest = Mathf.Max(highest, Mathf.Abs(field.X));
            }
        }
        Require(highest >= 0.75f, $"{label} sampled a flat patch of sea.");
        Require(expected[0].Strength == resumed[0].Strength, "The saved weather response had already moved at the first helm frame.");
        GD.Print($"Hill resume {label}: wave={expected[0].WaveSeconds:F3}s, strength={expected[0].Strength:F5}/{resumed[0].Strength:F5}, " +
            $"max_abs_height={highest:F4}m, " +
            $"first_error={first:F6}m, 27s_max_error={maximum:F6}m, max_slope_error={maxSlope:F6}.");
        GD.Print($"Weather strength at +0/2/8/19/27 s: {Magnitudes(expected)} -> {Magnitudes(resumed)}");
        if (maximum <= HeightTolerance) Require(maxSlope <= 0.001f, $"{label} lost its restored macro gradient.");
        return maximum;
    }

    private static string Magnitudes(Frame[] frames) =>
        string.Join("/", Array.ConvertAll(frames, f => f.Strength.ToString("F5", CultureInfo.InvariantCulture)));
}
