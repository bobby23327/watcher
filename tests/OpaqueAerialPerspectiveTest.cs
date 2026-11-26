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

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Opaque aerial perspective requires Forward+.");
        GD.Print("Checking far opaque atmosphere before native lamp fog.");
        CreateViewport();
        foreach (var msaa in new[] { Viewport.Msaa.Disabled, Viewport.Msaa.Msaa2X })
            await VerifyPerspective(msaa);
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
        AddCard(_farPoint);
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

    private void AddCard(Vector3 position)
    {
        var material = new StandardMaterial3D { AlbedoColor = new Color(0.65f, 0f, 0f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var quad = new QuadMesh { Size = new Vector2(3f, 3f), Material = material };
        _viewport.AddChild(new MeshInstance3D { Position = position, Mesh = quad });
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

    private async Task<View> Capture(bool active)
    {
        _effect.Publish(_environment, _sky, active);
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _viewport.GetTexture().GetImage();
        var near = (Vector2I)_camera.UnprojectPosition(_nearPoint);
        var far = (Vector2I)_camera.UnprojectPosition(_farPoint);
        return new View(image.GetPixelv(near), image.GetPixelv(far), image.GetPixel(160, 32));
    }

    private static void Require(bool passes, string failure)
    {
        if (!passes) throw new InvalidOperationException(failure);
    }
}
