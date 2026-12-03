using Godot;
using System;
using System.Threading.Tasks;

public partial class OpaqueAerialPerspectiveTest : AsyncSceneTest
{
    private const float NearZ = -4f;
    private const float FarZ = -640f;
    private const float AtmosphericExtinctionPerKm = 1.6f;
    private readonly Vector3 _nearPoint = new(-4f, 0f, NearZ);
    private readonly Vector3 _farPoint = new(4f, 0f, FarZ);
    private readonly Color _localEmission = new(0f, 0.65f, 0f);

    private readonly record struct View(Color Near, Color Far, Color Sky);
    private SubViewport _viewport;
    private Camera3D _camera;
    private FogVolume _localFog;
    private Godot.Environment _environment;
    private ShaderMaterial _sky;
    private MaritimeAerialPerspective _effect;
    private StandardMaterial3D _farCard;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Opaque aerial perspective requires Forward+.");
        GD.Print("Checking far opaque atmosphere before native lamp fog.");
        CreateViewport();
        foreach (var msaa in new[] { Viewport.Msaa.Disabled, Viewport.Msaa.Msaa2X })
            await VerifyPerspective(msaa);
        await VerifyPaintedAirlight();
        await VerifyFarSeaCloudShadow();
        _effect.ReleaseOnRenderThread();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Quit();
    }

    private void CreateViewport()
    {
        _viewport = new SubViewport { Size = new(320, 180), UseHdr2D = true, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(_viewport);
        Root.AddChild(new TextureRect { Texture = _viewport.GetTexture(), Size = _viewport.Size });
        BindSky();
        _camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 10f, Far = 1000f };
        _viewport.AddChild(_camera);
        _camera.MakeCurrent();
        AddCard(_nearPoint);
        _farCard = AddCard(_farPoint);
        _localFog = new FogVolume { Size = new Vector3(18f, 18f, 12f),
            Material = new FogMaterial { Density = 0.085f, Emission = _localEmission } };
        _viewport.AddChild(_localFog);
        _localFog.Position = new Vector3(0f, 0f, -8f);
    }

    private void BindSky()
    {
        _sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/atmosphere/sky_probes.gdshader") };
        _sky.SetShaderParameter("compositor_clouds", true);
        _sky.SetShaderParameter("atmosphere_aerial_compositor", true);
        _sky.SetShaderParameter("atmosphere_aerial", MakeAerialTable());
        _sky.SetShaderParameter("solar_direction", Vector3.Back);
        _environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _sky }, BackgroundEnergyMultiplier = 1.7f,
            VolumetricFogEnabled = true, VolumetricFogLength = 24f, VolumetricFogDensity = 0f,
            VolumetricFogSkyAffect = 1f, VolumetricFogTemporalReprojectionEnabled = false };
        _effect = new MaritimeAerialPerspective();
        var compositor = new Compositor { CompositorEffects = [_effect] };
        _viewport.AddChild(new WorldEnvironment { Environment = _environment, Compositor = compositor });
    }

    private static Texture2D MakeAerialTable()
    {
        const int AnglesX = 32;
        const int AnglesY = 24;
        const int Slices = 24;
        const float DistanceKm = 112f;
        const float AirBlue = 0.38f;
        using var image = Image.CreateEmpty(AnglesX, AnglesY * Slices, false, Image.Format.Rgbah);
        for (int i = 0; i < Slices; i++)
        {
            float u = (float)i / (Slices - 1);
            float t = Mathf.Exp(-AtmosphericExtinctionPerKm * DistanceKm * u * u);
            image.FillRect(new Rect2I(0, i * AnglesY, AnglesX, AnglesY), new Color(0f, 0f, AirBlue * (1f - t), t));
        }
        return ImageTexture.CreateFromImage(image);
    }

    private StandardMaterial3D AddCard(Vector3 position)
    {
        var material = new StandardMaterial3D { AlbedoColor = new Color(0.65f, 0f, 0f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var quad = new QuadMesh { Size = new Vector2(3f, 3f), Material = material };
        _viewport.AddChild(new MeshInstance3D { Position = position, Mesh = quad });
        return material;
    }

    private async Task VerifyPerspective(Viewport.Msaa msaa)
    {
        _viewport.Msaa3D = msaa;
        _localFog.Visible = false;
        var clear = await Capture(false);
        var aerial = await Capture(true);
        _localFog.Visible = true;
        var nativeFog = await Capture(false);
        var layered = await Capture(true);
        GD.Print($"{msaa} far clear {clear.Far}, air {aerial.Far}, local {nativeFog.Far}, layered {layered.Far}.");

        Require(Mathf.Abs(clear.Near.R - aerial.Near.R) < 0.012f &&
            Mathf.Abs(nativeFog.Near.G - layered.Near.G) < 0.012f &&
            Mathf.Abs(nativeFog.Sky.G - layered.Sky.G) < 0.012f, "Aerial pass changed near geometry or the sky.");
        Require(aerial.Far.B > clear.Far.B + 0.1f && aerial.Far.R < 0.68f * clear.Far.R,
            "Distance-dependent aerial perspective did not reach the far opaque sample.");
        Require(nativeFog.Far.G > 0.02f && Mathf.Abs(layered.Far.G - nativeFog.Far.G) < 0.02f,
            "Far atmosphere incorrectly attenuated the radiance of the closer green fog.");
        Require(layered.Far.B > nativeFog.Far.B + 0.02f &&
            layered.Far.B < aerial.Far.B * 0.85f, "The closer fog did not attenuate light from the far atmosphere.");
    }

    private async Task VerifyPaintedAirlight()
    {
        const float ClearExtinctionPerKm = 0.23025851f;
        const float MinimumChannelShift = 0.015f;
        _localFog.Visible = false;
        _sky.SetShaderParameter("maritime_visibility_profile", new Vector4(0.46f, 0.46f, 0.46f, ClearExtinctionPerKm));
        var toward = new Vector3(0f, 0.08f, -1f).Normalized();
        var away = new Vector3(0f, 0.08f, 1f).Normalized();
        var sunward = await CapturePaintedContrast(toward);
        var antisolar = await CapturePaintedContrast(away);
        GD.Print($"Painted airlight sunward {sunward.Air}, antisolar {antisolar.Air}; red contrast {sunward.Contrast:F4}/{antisolar.Contrast:F4}.");
        Require(sunward.Air.R > antisolar.Air.R + MinimumChannelShift &&
            antisolar.Air.B > sunward.Air.B + MinimumChannelShift, "Painted distant air did not shift from warm to cool.");
        Require(Mathf.Abs(sunward.Contrast - antisolar.Contrast) < 0.005f,
            "Directional airlight changed the transmitted red contrast of the same optical path.");
    }

    private async Task<(Color Air, float Contrast)> CapturePaintedContrast(Vector3 sun)
    {
        _sky.SetShaderParameter("solar_direction", sun);
        _farCard.AlbedoColor = new Color(0f, 0f, 0f);
        var black = await Capture(true, physical: false);
        _farCard.AlbedoColor = new Color(0.65f, 0f, 0f);
        var red = await Capture(true, physical: false);
        return (black.Far, red.Far.R - black.Far.R);
    }

    private async Task<View> Capture(bool active, bool physical = true)
    {
        _effect.Publish(_environment, _sky, active, physical);
        using var image = await ReadAtmosphere();
        var near = (Vector2I)_camera.UnprojectPosition(_nearPoint);
        var far = (Vector2I)_camera.UnprojectPosition(_farPoint);
        return new View(image.GetPixelv(near), image.GetPixelv(far), image.GetPixel(160, 32));
    }

    private async Task VerifyFarSeaCloudShadow()
    {
        const float MinimumRedGlint = 0.04f;
        const float MaximumSkyLeak = 0.005f;
        _camera.Projection = Camera3D.ProjectionType.Perspective;
        _camera.LookAtFromPosition(new(0f, 55f, 0f), new(0f, 0f, -1900f));
        _effect.Publish(_environment, _sky, active: false);
        _sky.SetShaderParameter("maritime_visibility_profile", Vector4.Zero);
        _sky.SetShaderParameter("maritime_far_sea_enabled", true);
        _sky.SetShaderParameter("solar_direction", new Vector3(0f, 0.09f, -1f).Normalized());
        _sky.SetShaderParameter("sea_cloud_active", 1f);
        using var shade = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        shade.Fill(Colors.White);
        _sky.SetShaderParameter("sea_cloud_later", ImageTexture.CreateFromImage(shade));
        using var lit = await ReadAtmosphere();
        shade.Fill(Colors.Black);
        _sky.SetShaderParameter("sea_cloud_later", ImageTexture.CreateFromImage(shade));
        using var shadow = await ReadAtmosphere();
        float water = lit.GetPixel(160, 90).R - shadow.GetPixel(160, 90).R;
        float sky = lit.GetPixel(160, 32).R - shadow.GetPixel(160, 32).R;
        GD.Print($"Cloud shadow removed {water:F4} red from the far sea and {sky:F4} red from the sky.");
        Require(water > MinimumRedGlint && Mathf.Abs(sky) < MaximumSkyLeak, "Cloud shadow leaked outside the far sea's direct glint.");
    }

    private async Task<Image> ReadAtmosphere()
    {
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _viewport.GetTexture().GetImage();
    }

    private static void Require(bool passes, string failure)
    {
        if (!passes) throw new InvalidOperationException(failure);
    }
}
