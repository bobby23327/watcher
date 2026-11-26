using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageSeaContinuity : AsyncSceneTest
{
    private const float ToleranceMeters = 0.002f;
    private const float ReferenceWaveSeconds = 31.375f;
    private const float ScriptedRainRate = 65f;
    private static readonly Vector2 FarSurvey = new(6144f, -5632f);
    private static readonly Vector2 Shift = new(6144f, -5632f);
    private static readonly Vector2 HullPoint = FarSurvey + new Vector2(15.25f, 6.75f);

    protected override async Task RunTest()
    {
        var station = new Node3D();
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var observer = new Camera3D { Position = EnginePoint(FarSurvey, 3f) };
        station.AddChild(sea);
        Root.AddChild(station);
        Root.AddChild(observer);
        observer.MakeCurrent();
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea.SetTideLevel(0.3f);
        sea.RestoreVoyageWaveTime(ReferenceWaveSeconds);
        sea._Process(0);
        CheckOpenWater(sea);
        if (RenderingServer.GetRenderingDevice() != null)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        CheckRebase(station, observer, sea);
        observer.Free();
        station.Free();
        CheckWeatherRebase();
        GD.Print("Open-water phase, coast suspension, and local weather survive voyage origin shifting.");
        Quit();
    }

    private static void CheckOpenWater(Ocean sea)
    {
        var surf = sea.GetNode<Surf>("Surf");
        Require(!surf.Visible, "The distant main-island spray was still active offshore.");
        Near(sea.MeanVoyageDepthAt(HullPoint), CoastalBathymetry.OffshoreDepthM + sea.TideLevel);
        float height = sea.SampleVoyageHeight(HullPoint);
        Require(Mathf.Abs(height - sea.TideLevel) < 5f, "The offshore horizon rise became a physical wall of water.");
        sea.RestoreVoyageWaveTime(ReferenceWaveSeconds + 9f);
        Require(Mathf.Abs(sea.SampleVoyageHeight(HullPoint) - height) > 0.01f, "Seeking did not advance the FFT phase.");
        sea.RestoreVoyageWaveTime(ReferenceWaveSeconds);
        Near(sea.SampleVoyageHeight(HullPoint), height);
    }

    private static void CheckRebase(Node3D station, Camera3D observer, Ocean sea)
    {
        var before = sea.SampleVoyageDrift(HullPoint);
        float rendered = sea.SampleRenderedHeight(HullPoint);
        station.Position -= EnginePoint(Shift, 0f);
        observer.Position -= EnginePoint(Shift, 0f);
        sea.SetVoyageOrigin(Shift);
        sea._Process(0);
        var after = sea.SampleVoyageDrift(HullPoint - Shift);
        Near(after.Height, before.Height);
        Near(after.Velocity.DistanceTo(before.Velocity), 0f);
        Near(sea.SampleRenderedHeight(HullPoint - Shift), rendered);
        observer.Position = EnginePoint(-Shift, 3f);
        sea._Process(0);
        Require(sea.GetNode<Surf>("Surf").Visible, "Returning to the main coast did not restore its spray.");
    }

    private static Vector3 EnginePoint(Vector2 horizontal, float height) => new(horizontal.X, height, horizontal.Y);

    private void CheckWeatherRebase()
    {
        var weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        Root.AddChild(weather);
        weather.Sea.EnableVoyage();
        using var cell = weather.SpawnStormCell(WeatherCellKind.Thundershower, FarSurvey, 80f, 3175);
        var area = WeatherArea.Circle(HullPoint, 12f, 4f);
        using var influence = weather.AddInfluence(new(area, 60f, rain: RainInfluence.Override(ScriptedRainRate), fadeInSeconds: 0));
        var station = EnginePoint(FarSurvey, 3f);
        float rain = weather.RainRateAt(station);
        Require(rain > 0f, "The test storm has no rain at its centre.");
        Near(weather.RainRateAt(EnginePoint(HullPoint, 3f)), ScriptedRainRate);
        weather.Position -= EnginePoint(Shift, 0f);
        weather.SetVoyageOrigin(Shift);
        Near(weather.RainRateAt(EnginePoint(FarSurvey - Shift, 3f)), rain);
        Near(weather.RainRateAt(EnginePoint(HullPoint - Shift, 3f)), ScriptedRainRate);
        weather.Free();
    }

    private static void Near(float actual, float expected) =>
        Require(float.IsFinite(actual) && Mathf.Abs(actual - expected) <= ToleranceMeters, $"Expected {expected} m, got {actual} m.");

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
