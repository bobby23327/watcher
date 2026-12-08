using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageMammatusContinuity : AsyncSceneTest
{
    private const float WindAdvanceSeconds = 16f;
    private const float InfluenceSeconds = 120f;
    private const float FogTolerance = 0.00001f;
    private const float GpuTolerance = 0.002f;
    private const int ReadbackFrames = 3;
    private const string PointParameter = "station_world_km";
    private static readonly Vector2[] Origins =
        [new(1024f, 0f), new(-2048f, 1024f), new(-2048f, 1024f), Vector2.Zero];
    private const string Probe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/maritime_cloud_density.gdshaderinc"
        uniform vec2 station_world_km;
        void fragment() {
            float cover = mammatus_front(station_world_km - cloud_drift);
            bool joined;
            deck_segment(vec3(station_world_km.x, 0.0, station_world_km.y), vec3(0.0, 1.0, 0.0), joined);
            COLOR = vec4(cover, joined ? 1.0 : 0.0, 0.0, 1.0);
        }
        """;

    private readonly record struct Observation(float Fog, Color? Mask)
    {
        public override string ToString() => $"fog {Fog:F6}, GPU {Mask?.R:F4}";
    }

    private Weather _weather;
    private Camera3D _observer;
    private SubViewport _probeView;
    private ShaderMaterial _probe;
    private ShaderMaterial Sky => _weather.Atmosphere.Clouds;
    private float FogSkyAffect => _weather.Atmosphere.Environment.FogSkyAffect;

    protected override async Task RunTest()
    {
        SetUp();
        float clearFog = FogSkyAffect;
        using (var broad = _weather.AddInfluence(new(WeatherArea.Global, InfluenceSeconds,
                   mammatus: 0.5f, fadeInSeconds: 0, fadeOutSeconds: 0)))
            await VerifyRebase("broad front", clearFog);

        var area = WeatherArea.Circle(new Vector2(400f, 0f), 700f, 600f);
        using (var local = _weather.AddInfluence(new(area, InfluenceSeconds,
                   mammatus: 1f, fadeInSeconds: 0, fadeOutSeconds: 0)))
            await VerifyRebase("round patch feather", clearFog);
        VerifyNightMammatusAttenuation();
        _probeView?.QueueFree();
        _weather.QueueFree();
        await ToSignal(_weather, Node.SignalName.TreeExited);
        GD.Print("Mammatus preserves the front and local coverage at the same chart point through repeated origin changes.");
        Quit();
    }

    private void VerifyNightMammatusAttenuation()
    {
        _weather.Position = Vector3.Zero;
        _observer.Position = new(0f, 6f, 0f);
        _weather.SetVoyageOrigin(Vector2.Zero);
        _weather.Clock.SetRateMultiplier(0d);
        _weather.Clock.SetHour(12d);
        var air = _weather.Atmosphere;
        var noon = _weather.Clock.Daylight;
        air.Illuminate(noon.SunDirection, noon.Moon, Vector2.Zero, 0f, 1f, 1f);
        float clearDayAmb = air.Environment.AmbientLightEnergy;
        float clearDayFog = air.Environment.FogLightEnergy;
        air.Illuminate(noon.SunDirection, noon.Moon, Vector2.Zero, 1f, 1f, 1f);
        Require(Mathf.Abs(air.Environment.AmbientLightEnergy / clearDayAmb - 0.70f) < 0.005f, "Daytime mammatus ambient changed.");
        Require(Mathf.Abs(air.Environment.FogLightEnergy / clearDayFog - 0.68f) < 0.005f, "Daytime mammatus fog changed.");
        VerifyNightCoverLevels(air);
        VerifyOffshoreAndLunarRayCover(air);
    }

    private void VerifyNightCoverLevels(MaritimeLight air)
    {
        _weather._Process(0);
        _weather.Clock.SetHour(0.5d);
        _weather.PrepareVoyageView(_observer);
        float clearMoon = air.Moon.LightEnergy;
        float clearSpecular = air.Moon.LightSpecular;
        float clearAmb = air.Environment.AmbientLightEnergy;
        float clearFog = air.Environment.FogLightEnergy;
        Require(clearMoon > 0.20f, $"Expected measurable clear moonlight, got {clearMoon:F4}.");
        using var full = _weather.AddInfluence(new(WeatherArea.Global, InfluenceSeconds, mammatus: 1f, fadeInSeconds: 0, fadeOutSeconds: 0));
        _weather.PrepareVoyageView(_observer);
        Require(Mathf.Abs(air.Moon.LightEnergy / clearMoon - 0.10f) < 0.005f,
            $"Expected 10% moonlight under full mammatus, got {air.Moon.LightEnergy / clearMoon:P1}.");
        Require(air.Moon.LightSpecular < clearSpecular * 0.10f, "Full mammatus must suppress clear-sky moon specular.");
        Require(air.Environment.AmbientLightEnergy < clearAmb * 0.45f && air.Environment.FogLightEnergy < clearFog * 0.35f,
            "Nighttime mammatus did not darken ambient and distance fog.");
    }

    private void VerifyOffshoreAndLunarRayCover(MaritimeLight air)
    {
        _weather._Process(0);
        _weather.PrepareVoyageView(_observer);
        float clearMoon = air.Moon.LightEnergy;
        var offshore = new Vector2(3000f, -2000f);
        var localArea = WeatherArea.Circle(offshore, 900f, 200f);
        using (var patch = _weather.AddInfluence(new(localArea, InfluenceSeconds, mammatus: 1f, fadeInSeconds: 0, fadeOutSeconds: 0)))
        {
            _observer.Position = new(offshore.X, 6f, offshore.Y);
            _weather.PrepareVoyageView(_observer);
            Require(Mathf.Abs(air.Moon.LightEnergy / clearMoon - 0.10f) < 0.005f,
                "Offshore observer under local mammatus did not attenuate moonlight.");
        }
        _weather._Process(0);
        var moonDir = _weather.Clock.SampleMoon().Direction;
        var moonHit = new Vector2(moonDir.X, moonDir.Z) * (1500f / moonDir.Y);
        var rayArea = WeatherArea.Circle(moonHit, 1200f, 200f);
        using (var rayPatch = _weather.AddInfluence(new(rayArea, InfluenceSeconds, mammatus: 1f, fadeInSeconds: 0, fadeOutSeconds: 0)))
        {
            _observer.Position = new(0f, 6f, 0f);
            _weather.PrepareVoyageView(_observer);
            Require(Mathf.Abs(air.Moon.LightEnergy / clearMoon - 0.10f) < 0.005f,
                "Mammatus crossing the lunar ray did not attenuate moonlight.");
        }
    }

    private void SetUp()
    {
        Root.Size = new(240, 180);
        _weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        _weather.ProcessMode = Node.ProcessModeEnum.Disabled;
        _weather.DirectionalSkyBlend = 0f;
        Root.AddChild(_weather);
        _weather.Sea.EnableVoyage();
        _observer = new Camera3D { Position = new(0f, 6f, 0f) };
        Root.AddChild(_observer);
        _observer.MakeCurrent();
        _weather.ReplayPreview(WeatherPreset.SeaBreeze);
        _weather._Process(WindAdvanceSeconds);
        using var drift = Sky.GetShaderParameter("cloud_drift");
        Require(drift.AsVector2().LengthSquared() > 0f, "The chart probe requires a moving cloud field.");
        if (RenderingServer.GetRenderingDevice() != null) SetUpProbe();
    }

    private void SetUpProbe()
    {
        _probe = new ShaderMaterial { Shader = new Shader { Code = Probe } };
        _probeView = new SubViewport { Size = new(4, 4), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _probeView.AddChild(new ColorRect { Size = _probeView.Size, Material = _probe });
        Root.AddChild(_probeView);
    }

    private async Task VerifyRebase(string layer, float clearFog)
    {
        var reference = await Observe(Vector2.Zero);
        Require(reference.Fog > clearFog * 0.2f && reference.Fog < clearFog * 0.9f,
            $"The {layer} must start under partial cover, got {reference} with clear fog {clearFog:F6}.");
        if (reference.Mask is Color mask)
            Require(mask.R is > 0.25f and < 0.9f && mask.G > 0.5f, $"The {layer} GPU probe did not reach the feather or join scud.");
        foreach (var origin in Origins)
        {
            var shifted = await Observe(origin);
            GD.Print($"Mammatus {layer} at chart zero with origin {origin}: {reference} to {shifted}.");
            Require(Mathf.Abs(shifted.Fog - reference.Fog) < FogTolerance, $"The {layer} changed station lighting after rebasing.");
            if (reference.Mask is Color previous && shifted.Mask is Color current)
                Require(Mathf.Abs(current.R - previous.R) < GpuTolerance && Mathf.Abs(current.G - previous.G) < GpuTolerance,
                    $"The {layer} changed GPU coverage or ray bounds after rebasing.");
        }
    }

    private async Task<Observation> Observe(Vector2 origin)
    {
        _weather.Position = new Vector3(-origin.X, 0f, -origin.Y);
        _observer.Position = _weather.Position + new Vector3(0f, 6f, 0f);
        _weather.SetVoyageOrigin(origin);
        _weather.PrepareVoyageView(_observer);
        if (_probe == null) return new(FogSkyAffect, null);
        CopyCloudParameters();
        for (int i = 0; i < ReadbackFrames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var pixels = _probeView.GetTexture().GetImage();
        return new(FogSkyAffect, pixels.GetPixel(1, 1));
    }

    private void CopyCloudParameters()
    {
        foreach (var uniform in _probe.Shader.GetShaderUniformList())
        {
            using var name = uniform.AsGodotDictionary()["name"].AsStringName();
            if (name == PointParameter) continue;
            using var value = Sky.GetShaderParameter(name);
            _probe.SetShaderParameter(name, value);
        }
        _probe.SetShaderParameter(PointParameter, new Vector2(_weather.Position.X, _weather.Position.Z) * 0.001f);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
