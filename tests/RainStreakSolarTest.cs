using Godot;
using System;
using System.Threading.Tasks;

public partial class RainStreakSolarTest : AsyncSceneTest
{
    private const string SolarLighting = "rain_solar_lighting";
    private const int HalfWidth = 96;
    private const int Height = 128;
    private const float ClearSunEnergy = 1.3f;
    private const float LocalWallTransmission = 0.5f;
    private const float WallCarrier = 0.25f;
    private const float IslandCarrier = 0.5f;
    private const float RegionalSunEnergy = ClearSunEnergy * WallCarrier * IslandCarrier;
    private const float NearDistance = 4f;
    private const float MiddleDistance = 12f;
    private const float AtlasDomain = 16f;
    private const float PixelTolerance = 0.012f;
    private const float MinimumSolarContrast = 0.04f;
    private static readonly Vector2 AtlasCenter = new(0, -8);
    private static readonly Vector3 SunDirection = new(0f, 0.6f, -0.8f);
    private static readonly Vector3 FlashDirection = new(-0.6f, 0.8f, 0f);
    private readonly DirectionalLight3D _sun = new();
    private readonly SeaCloudShadows _clouds = new() { SolarCarrier = SeaCloudShadows.SolarCarrierMode.Unoccluded };
    private readonly MultiMesh _streaks = new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true };
    private LayeredRain _rain;
    private GpuParticles3D _near;
    private ShaderMaterial _cacheReceiver;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Solar rain streak readback requires Forward+.");

        BuildStage();
        BindCloudCache();
        VerifyBinding(_rain, _near);
        using var splitAtlas = CreateSplitAtlas();
        await VerifyLayer(_rain, splitAtlas, MiddleDistance);
        await VerifyLayer(_near, splitAtlas, NearDistance);
        await VerifyAfterSunset();

        Root.RemoveChild(_clouds);
        Require(!SolarEnabled(_rain) && !SolarEnabled(_near), "Cache exit left solar lighting enabled on rain.");
        _clouds.Free();
        GD.Print("Near and middle rain preserve local lighting and receive normalized solar transmission.");
        Quit();
    }

    private void BuildStage()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(HalfWidth * 2, Height);
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, AmbientLightEnergy = 0.04f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled };
        Root.AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 3.2f, Environment = environment });
        Root.AddChild(new MultiMeshInstance3D { Multimesh = _streaks });
        Root.AddChild(_sun);
        _sun.LookAtFromPosition(SunDirection, Vector3.Zero);
        var flash = new DirectionalLight3D { LightEnergy = 0.16f };
        Root.AddChild(flash);
        flash.LookAtFromPosition(FlashDirection, Vector3.Zero);
        Root.AddChild(new OmniLight3D { LightEnergy = 0.3f, OmniRange = 28f, Position = new Vector3(0, 0, -7) });
        _rain = GD.Load<PackedScene>("res://world/weather/rain.tscn").Instantiate<LayeredRain>();
        Root.AddChild(_rain);
        _rain.Hide();
        _near = _rain.GetNode<GpuParticles3D>("NearDrops");
    }

    private void BindCloudCache()
    {
        var skyScene = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        var sky = (ShaderMaterial)skyScene.Environment.Sky.SkyMaterial;
        skyScene.Free();
        _cacheReceiver = new ShaderMaterial { Shader = DrawMaterial(_rain).Shader };
        Root.AddChild(_clouds);
        _clouds.Setup(sky, _cacheReceiver);
        _clouds.Update(_cacheReceiver, SunDirection, Vector2.Zero, 0f, 0f);
        _clouds.SetCloudWall(new Vector4(1f, 0f, 1f, 1f - LocalWallTransmission), Vector4.Zero);
        _clouds.SetWallCarriers(new Vector3(WallCarrier, WallCarrier, 1f), FlashDirection);
    }

    private void VerifyBinding(params GpuParticles3D[] layers)
    {
        var atlas = _clouds.Capture().Near.Later;
        _rain.SetSolarRainLighting(_clouds, SunDirection, false);
        foreach (var layer in layers) Require(!SolarEnabled(layer), "Solar streak candidate is on by default.");
        _rain.SetSolarRainLighting(_clouds, SunDirection, true);
        foreach (var layer in layers)
            Require(SolarEnabled(layer) && NearAtlas(layer) == atlas, "The shared cloud cache did not publish to both streak draws.");
        _rain.SetSolarRainLighting(_clouds, SunDirection, false);
        foreach (var layer in layers)
            Require(!SolarEnabled(layer) && NearAtlas(layer) == null, "Candidate shutdown retained a cloud texture.");
        _rain.SetSolarRainLighting(_clouds, SunDirection, true);
    }

    private async Task VerifyLayer(GpuParticles3D layer, ImageTexture atlas, float distance)
    {
        PlaceStreaks(layer, distance);
        var material = DrawMaterial(layer);
        material.SetShaderParameter("sea_cloud_near_later", atlas);
        material.SetShaderParameter("sea_cloud_near_domain_m", AtlasDomain);
        material.SetShaderParameter("sea_cloud_center_xz", AtlasCenter);
        material.SetShaderParameter("island_solar_gain", IslandCarrier);

        using var open = await Capture(material, false, ClearSunEnergy * LocalWallTransmission);
        using var otherLights = await Capture(material, false, 0f);
        using var local = await Capture(material, true, RegionalSunEnergy);
        using var localOtherLights = await Capture(material, true, 0f);
        float solarContrast = PeakError(open, otherLights, 0, HalfWidth);
        float shadowError = PeakError(local, otherLights, 0, HalfWidth);
        float clearError = PeakError(local, open, HalfWidth, HalfWidth * 2);
        float otherError = PeakError(localOtherLights, otherLights, 0, HalfWidth * 2);
        GD.Print($"{layer.Name}: solar contrast {solarContrast:F4}, shadow error {shadowError:F4}, open error {clearError:F4}, other light error {otherError:F4}.");
        Require(solarContrast > MinimumSolarContrast && shadowError < PixelTolerance && clearError < PixelTolerance,
            $"{layer.Name} did not follow both sides of the local atlas with matching carrier compensation.");
        Require(otherError < PixelTolerance, $"{layer.Name} cloud transmission changed the flash, lamp or ambient fill.");
    }

    private async Task VerifyAfterSunset()
    {
        _clouds.Update(_cacheReceiver, -SunDirection, Vector2.Zero, 0f, 0f);
        _rain.SetSolarRainLighting(_clouds, -SunDirection, true);
        var material = DrawMaterial(_near);
        using var afterSunset = await Capture(material, true, 0f);
        using var reference = await Capture(material, false, 0f);
        Require(PeakError(afterSunset, reference, 0, HalfWidth * 2) < PixelTolerance,
            "Rain applied cloud-wall solar compensation to the directional flash after sunset.");
        material.SetShaderParameter(SolarLighting, true);
    }

    private void PlaceStreaks(GpuParticles3D layer, float distance)
    {
        const float side = 0.65f;
        const float insideNearFade = 0.3f;
        const float dropSpeed = 24f;
        _streaks.InstanceCount = 0;
        _streaks.Mesh = layer.DrawPass1;
        _streaks.InstanceCount = 3;
        _streaks.SetInstanceTransform(0, new Transform3D(Basis.Identity, new Vector3(-side, 0, -distance)));
        _streaks.SetInstanceTransform(1, new Transform3D(Basis.Identity, new Vector3(side, 0, -distance)));
        _streaks.SetInstanceTransform(2, new Transform3D(Basis.Identity, new Vector3(0, 0, -insideNearFade)));
        for (int i = 0; i < _streaks.InstanceCount; i++)
            _streaks.SetInstanceCustomData(i, new Color(1, 0, 0, dropSpeed));
    }

    private async Task<Image> Capture(ShaderMaterial material, bool candidate, float sunEnergy)
    {
        _sun.LightEnergy = sunEnergy;
        material.SetShaderParameter(SolarLighting, candidate);
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static float PeakError(Image actual, Image expected, int xStart, int xEnd)
    {
        float peak = 0f;
        for (int y = 0; y < Height; y++)
        for (int x = xStart; x < xEnd; x++)
        {
            var delta = actual.GetPixel(x, y) - expected.GetPixel(x, y);
            float error = Mathf.Max(Mathf.Abs(delta.R), Mathf.Max(Mathf.Abs(delta.G), Mathf.Abs(delta.B)));
            peak = Mathf.Max(peak, error);
        }
        return peak;
    }

    private static ImageTexture CreateSplitAtlas()
    {
        const int atlasWidth = 128;
        const int atlasHeight = 4;
        using var image = Image.CreateEmpty(atlasWidth, atlasHeight, false, Image.Format.Rgbah);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(atlasWidth / 2, 0, atlasWidth / 2, atlasHeight), Colors.White);
        return ImageTexture.CreateFromImage(image);
    }

    private static ShaderMaterial DrawMaterial(GpuParticles3D layer) => (ShaderMaterial)((PrimitiveMesh)layer.DrawPass1).Material;
    private static bool SolarEnabled(GpuParticles3D layer) => DrawMaterial(layer).GetShaderParameter(SolarLighting).AsBool();

    private static Texture2D NearAtlas(GpuParticles3D layer)
    {
        using var atlas = DrawMaterial(layer).GetShaderParameter("sea_cloud_near_later");
        return atlas.As<Texture2D>();
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
