using Godot;
using System;
using System.Threading.Tasks;

public partial class LanternMistScattering : AsyncSceneTest
{
    private const string SourceScene = "res://world/lighting/mist_bounce/lantern_mist_scatter.tscn";
    private const float NoiseFloor = 0.00001f;
    private static readonly Vector3 CeilingCentre = new(0, 1.5f, -1.35f);
    private readonly Node3D _room = new();
    private readonly SpotLight3D _lamp = new();
    private readonly SlabMistDensity _flow = new();
    private LanternMistScatter _scatter;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Fog-to-surface regression needs a Forward+ GPU.");
        Root.Size = new Vector2I(384, 256);
        Root.UseHdr2D = true;
        Root.Msaa3D = Viewport.Msaa.Disabled;
        BuildRoom();
        await CheckFlux();
        await CheckOcclusion();
        Quit();
    }

    private void BuildRoom()
    {
        var fog = MakeFog();
        _room.AddChild(fog);
        _flow.Name = "LanternFlow";
        fog.AddChild(_flow);
        var beacon = new Node3D { Name = "Beacon" };
        _room.AddChild(beacon);
        _lamp.Name = "LensExit";
        _lamp.SpotRange = 5.8f;
        _lamp.SpotAngle = 28;
        _lamp.LightEnergy = 4.4f;
        _lamp.LightVolumetricFogEnergy = 4.5f;
        _lamp.LightColor = new Color("#ffcc77");
        beacon.AddChild(_lamp);
        _scatter = GD.Load<PackedScene>(SourceScene).Instantiate<LanternMistScatter>();
        fog.AddChild(_scatter);
        _room.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.2f, 0.12f, 1.2f) },
            Position = CeilingCentre, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.52f, 0.52f, 0.52f) } });
        Root.AddChild(_room);
        var camera = new Camera3D { Environment = DarkRoom() };
        Root.AddChild(camera);
        camera.MakeCurrent();
        camera.LookAtFromPosition(new Vector3(0.7f, -0.4f, 2.5f), CeilingCentre);
    }

    private static FogVolume MakeFog()
    {
        const string shader = """
            shader_type fog;
            #include "res://world/weather/fog/density_scale.gdshaderinc"
            uniform vec2 marine_air = vec2(0);
            uniform vec2 grid_extinction = vec2(0.058,0.135);
            uniform float calm_extinction_ratio = 0.46;
            void fog() { DENSITY = 0.0; }
            """;
        var material = new ShaderMaterial { Shader = new Shader { Code = shader } };
        material.SetShaderParameter("marine_air", Vector2.Right);
        material.SetShaderParameter("grid_extinction", new Vector2(0.058f, 0.135f));
        material.SetShaderParameter("calm_extinction_ratio", 0.46f);
        return new FogVolume { Name = "MarineFog", Material = material };
    }

    private static Godot.Environment DarkRoom() => new()
    {
        BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black,
        AmbientLightSource = Godot.Environment.AmbientSource.Disabled,
        ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
        TonemapMode = Godot.Environment.ToneMapper.Linear, GlowEnabled = false,
        VolumetricFogEnabled = true, VolumetricFogDensity = 0,
        VolumetricFogAmbientInject = 0, VolumetricFogGIInject = 0, VolumetricFogAnisotropy = 0.32f
    };

    private async Task CheckFlux()
    {
        var empty = await ReadCeiling();
        _flow.Depth = 0.15f;
        _flow.Density = 0.5f;
        var thin = await ReadCeiling();
        _flow.Density = 1;
        var dense = await ReadCeiling();
        float fullEnergy = _scatter.LightEnergy;
        _lamp.LightColor = Colors.Blue;
        var filtered = await ReadCeiling();
        Require(empty.Luminance < NoiseFloor, $"Direct light reaches shadowed ceiling: {empty}.");
        Require(thin.R > empty.R + NoiseFloor && dense.R > thin.R, $"No density-dependent return: {thin}, {dense}.");
        Require(dense.R > dense.B && filtered.B > filtered.R, "Returned light ignored the optical filter.");
        _flow.Depth = 1.15f;
        await ReadCeiling();
        Require(_scatter.LightEnergy < fullEnergy && _scatter.GlobalPosition.Z < -1.2f,
            "Moving a mist bank did not move or attenuate its returned light.");
        GD.Print($"fog-to-ceiling linearRGB empty={empty}, thin={thin}, dense={dense}, blue={filtered}, dense_energy={fullEnergy:F5}");
    }

    private async Task CheckOcclusion()
    {
        _flow.Depth = 0.15f;
        _lamp.Hide();
        var off = await ReadCeiling();
        Require(off.Luminance < NoiseFloor, $"Fog still lit the ceiling with the lamp off: {off}");
        _lamp.Show();
        await CheckReceiverShadow();
        var blocker = new StaticBody3D { Position = new Vector3(0, 0, -0.06f) };
        blocker.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.8f, 0.8f, 0.04f) } });
        _room.AddChild(blocker);
        var blocked = await ReadCeiling();
        Require(blocked.Luminance < NoiseFloor && !_scatter.Visible, $"Fog received light through a blocker: {blocked}");
        GD.Print($"fog cutoff linearRGB off={off}, blocked={blocked}; GPU={RenderingServer.GetVideoAdapterName()}");
    }

    private async Task CheckReceiverShadow()
    {
        var shutter = new MeshInstance3D
        {
            CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly,
            Mesh = new BoxMesh { Size = new Vector3(2.5f, 0.12f, 2.5f) },
            Position = CeilingCentre with { Y = 0.8f }
        };
        _room.AddChild(shutter);
        var shadow = await ReadCeiling();
        Require(_scatter.Visible && shadow.Luminance < NoiseFloor, $"Return light passed through a screen: {shadow}");
        GD.Print($"fog receiver shadow linearRGB={shadow}, scattered_energy={_scatter.LightEnergy:F5}");
        shutter.QueueFree();
    }

    private async Task<Color> ReadCeiling()
    {
        for (int tick = 0; tick < 3; tick++) await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        const int radius = 4;
        var sum = new Color(0, 0, 0, 0);
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                sum += image.GetPixel(image.GetWidth() / 2 + x, image.GetHeight() / 2 + y);
        const int side = 2 * radius + 1;
        return sum / (side * side);
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
