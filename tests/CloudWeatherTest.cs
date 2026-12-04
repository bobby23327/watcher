using Godot;
using System;
using System.Threading.Tasks;

public partial class CloudWeatherTest : AsyncSceneTest
{
    private StationCameraFixture _visit;
    private Weather _weather;
    private ShaderMaterial _sky;
    private GpuParticles3D _rain;
    private float Cover => _sky.GetShaderParameter("mammatus_cover").AsSingle();
    private Vector4 Cell => _sky.GetShaderParameter("storm_cell").AsVector4();
    private Vector2 Drift => _sky.GetShaderParameter("cloud_drift").AsVector2();

    protected override async Task RunTest()
    {
        _visit = StationCameraFixture.Create();
        Root.AddChild(_visit);
        _weather = _visit.Station.Ocean;
        _sky = _weather.GetNode<MaritimeLight>("MaritimeAir").Clouds;
        _rain = _weather.GetNode<GpuParticles3D>("Rain");
        _weather.TransitionSeconds = 0.1f;
        Require(Cell.Z == 0 && Cover == 0, "Sea breeze has a special cloud.");
        Select(WeatherPreset.Supercell);
        Require(Cell.Z == 0, "The incoming tower skipped formation.");
        _weather._Process(90);
        Require(Cell.Z > 0.99 && Cover == 0 && !Compact(), "Supercell preset lost its offshore tower.");
        VerifyHpRain();
        await VerifyMammatus();
        VerifyWindLullAndGusts();
        VerifyShower();
        if (DisplayServer.GetName() != "headless")
        {
            await VerifyPouchMotion();
            await VerifySkyCover();
        }
        GD.Print("Cloud presets, downpour timing, cancellation and local shower passed.");
        Quit();
    }

    private void VerifyHpRain()
    {
        var axis = _sky.GetShaderParameter("cell_axis").AsVector2();
        var cross = new Vector2(-axis.Y, axis.X);
        var center = new Vector2(Cell.X, Cell.Y);
        foreach (string lobe in new[] { "hp_forward", "hp_rear", "hp_hook" })
        {
            var band = _sky.GetShaderParameter(lobe).AsVector4();
            var xz = center + axis * band.X + cross * band.Y;
            Require(_weather.RainRateAt(new Vector3(xz.X, 1.4f, xz.Y) * 1000f) > 60,
                $"HP precipitation missing in {lobe}.");
        }
        Require(_weather.RainRateAt(Vector3.Zero) == 0, "Offshore HP storm rained on the island at spawn.");
    }

    private void VerifyWindLullAndGusts()
    {
        _weather.SetConditions(new(270, 12, 20));
        Select(WeatherPreset.Mammatus);
        Require(_weather.Conditions == new AirConditions(270, 12, 20), "Cloud formation jumped the wind or rain.");
        float quarter = _weather.MammatusBuildSeconds / 4;
        _weather._Process(quarter);
        float early = _weather.Conditions.WindSpeed;
        _weather._Process(quarter);
        Require(early < 12 && early > _weather.Conditions.WindSpeed && _weather.Conditions.WindSpeed > 0,
            "Wind did not ease progressively with the cloud front.");
        _weather._Process(1.6f * quarter);
        Require(_weather.Conditions.WindSpeed == 0 && !_rain.Emitting, "Expected a dry, windless interval.");
        _weather._Process(0.4f * quarter + _weather.TransitionSeconds);
        float low = float.PositiveInfinity, high = 0;
        for (int i = 0; i < 24; i++)
        {
            _weather._Process(1);
            low = Mathf.Min(low, _weather.Conditions.WindSpeed);
            high = Mathf.Max(high, _weather.Conditions.WindSpeed);
        }
        Require(_rain.Emitting && low > 16 && high > 28 && high - low > 8, $"Downpour gusts missing: {low}–{high} m/s.");
        GD.Print($"Mammatus wind fell to zero before rain; heavy-rain gusts {low:F1}–{high:F1} m/s.");
    }

    private async Task VerifyPouchMotion()
    {
        var air = _weather.GetNode<MaritimeLight>("MaritimeAir");
        using var initial = await ReadPouches(air, 70);
        using var later = await ReadPouches(air, 78);
        int sinking = 0, receding = 0, samples = 0;
        for (int y = 0; y < initial.GetHeight(); y += 3)
        for (int x = 0; x < initial.GetWidth(); x += 3)
        {
            float movementKm = 4f * (later.GetPixel(x, y).R - initial.GetPixel(x, y).R);
            if (movementKm < -0.06f) sinking++;
            if (movementKm > 0.06f) receding++;
            samples++;
        }
        Require(sinking > 0.10 * samples && receding > 0.10 * samples, "Pouches must sink and recede independently of wind advection.");
        GD.Print($"Fixed wind coordinates over 8s: {sinking/(float)samples:P1} sank and {receding/(float)samples:P1} receded by >60 m.");
    }

    private async Task<Image> ReadPouches(MaritimeLight air, float seconds)
    {
        air.UpdatePouches(seconds);
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _sky.GetShaderParameter("pouch_field").As<Texture2D>().GetImage();
    }

    private async Task VerifyMammatus()
    {
        _weather.SetConditions(new(270, 10, 0));
        var tower = Cell;
        var drift = Drift;
        Select(WeatherPreset.Mammatus);
        Require(!_rain.Emitting && Cell == tower && Cover == 0 && Drift == drift,
            "Switching to mammatus moved the tower or the background cloud field.");
        _weather.Clock.SetRateMultiplier(0);
        _weather._Process(_weather.MammatusBuildSeconds);
        Require(Cover == 0 && Cell == tower && Drift == drift && !_rain.Emitting,
            "A paused cloud transition moved the sky.");
        _weather.Clock.SetRateMultiplier(20);
        _weather._Process(_weather.MammatusBuildSeconds * 0.5 / 20);
        Require(Mathf.IsEqualApprox(Cover, 0.5f) && Cell.Z > 0 && Cell.Z < tower.Z &&
            (Cell.X != tower.X || Cell.Y != tower.Y) && !_rain.Emitting,
            "The tower must continue travelling and fading while the mammatus builds.");
        _weather.Clock.SetRateMultiplier(1);
        float coverBefore = Cover;
        Select(WeatherPreset.SeaBreeze);
        Require(Cover == coverBefore, "Cancelling the deck snapped the cloud coverage.");
        _weather._Process(_weather.MammatusBuildSeconds);
        Require(Cover == 0 && !_rain.Emitting, "A cancelled deck still triggered a storm.");
        Select(WeatherPreset.Mammatus);
        _weather.SetConditions(new(45, 11, 0));
        _weather._Process(_weather.MammatusBuildSeconds);
        for (int i = 0; i < 15; i++) await ToSignal(this, SignalName.ProcessFrame);
        Require(Cover == 1 && _rain.Emitting && _weather.Conditions.RainRate == _weather.StormWeather.RainRate
            && _weather.Conditions.WindSpeed == 11, "Closed deck did not produce heavy rain with the selected wind.");
        Require(_visit.Station.Weather == WatchStation.SeaState.Squall && _weather.Preset == WeatherPreset.Mammatus
            && _weather.ControlMode == WeatherControlMode.PresetPreview,
            "The downpour changed the selected weather or failed to reach the station.");
    }

    private void VerifyShower()
    {
        Select(WeatherPreset.Thundershower);
        var camera = new Camera3D();
        Root.AddChild(camera);
        camera.MakeCurrent();
        _weather._Process(45);
        Require(Cover == 0 && Compact() && Cell.Z > 0.99 && !_rain.Emitting, "Distant shower flooded the island.");
        var footprint = new Vector2(Cell.X, Cell.Y) + _weather.Conditions.Velocity * (1.2f / Weather.RainFallSpeed);
        camera.Position = new Vector3(footprint.X * 1000, 20, footprint.Y * 1000);
        _weather._Process(0);
        Require(_rain.Emitting && _weather.RainRateAt(camera.Position) > 20 && _weather.Conditions.RainRate == 0,
            "Rain beneath the offshore cell must leave the island dry.");
        camera.Position += Vector3.Up * 6500;
        _weather._Process(0);
        Require(!_rain.Emitting, "Rain particles were emitted above the small cell.");
        camera.Position = Vector3.Zero;
        _weather._Process(0);
        Require(!_rain.Emitting, "Rain persisted outside the small cell.");
        Select(WeatherPreset.DeadCalm);
        Require(Cell.Z > 0.99 && Compact(), "Switching to dead calm removed the shower immediately.");
        _weather._Process(75);
        Require(Cell.Z == 0 && Cover == 0 && !Compact(), "Previous weather leaked into dead calm.");
        camera.QueueFree();
    }

    private async Task VerifySkyCover()
    {
        var view = new SubViewport { Size = new Vector2I(96, 40), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        using var shader = new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded;
            #include "res://world/weather/maritime_cloud_density.gdshaderinc"
            void fragment() {
                float az = UV.x * TAU, elevation = mix(0.045, 1.55, UV.y);
                float altitude = 3.0 - MAMMATUS_DESCENT_KM;
                vec2 xz = vec2(cos(az), sin(az)) * (altitude / tan(elevation));
                float density = cloud_density(vec3(xz.x, altitude, xz.y), vec2(0.0));
                COLOR = vec4(mammatus_front(xz), density, mammatus_floor(xz) / 3.0, 1.0);
            }
            """ };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("vapor", _sky.GetShaderParameter("vapor"));
        probe.SetShaderParameter("billows", _sky.GetShaderParameter("billows"));
        probe.SetShaderParameter("pouch_field", _sky.GetShaderParameter("pouch_field"));
        view.AddChild(new ColorRect { Size = view.Size, Material = probe });
        foreach (float progress in new[] { 0f, 0.5f, 1f })
            await CheckHemisphere(view, probe, progress);
        view.QueueFree();
    }

    private async Task CheckHemisphere(SubViewport view, ShaderMaterial probe, float progress)
    {
        probe.SetShaderParameter("mammatus_cover", progress);
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        int covered = 0;
        float low = 1, high = 0;
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            var value = image.GetPixel(x, y);
            if (value.R > 0.5f && value.G > 0.3f) covered++;
            low = Mathf.Min(low, value.B);
            high = Mathf.Max(high, value.B);
        }
        float fraction = covered / (float)(image.GetWidth() * image.GetHeight());
        Require(Mathf.Abs(fraction - progress) < 0.09f && high - low > 0.12f, $"Mammatus hemisphere {progress}: {fraction}, relief {high-low}.");
        GD.Print($"Mammatus deck at {progress:P0}: {fraction:P1} of sky directions covered.");
    }

    private void Select(WeatherPreset preset) => _weather.ReplayPreview(preset);
    private bool Compact() => _sky.GetShaderParameter("compact_cell").AsBool();
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
