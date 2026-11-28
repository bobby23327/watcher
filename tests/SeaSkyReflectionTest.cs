using Godot;
using System;
using System.Threading.Tasks;

public partial class SeaSkyReflectionTest : AsyncSceneTest
{
    private const string ProbeCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/horizon_light.gdshaderinc"
        #include "res://world/weather/sea_sky_reflection.gdshaderinc"
        uniform vec3 sample_ray;
        void fragment() {
            vec3 ray = UV.x < 0.5 ? sample_ray : vec3(-sample_ray.z, sample_ray.y, sample_ray.x);
            COLOR = vec4(sea_sky_radiance(ray, 0.16, 0.0, 0.0), 1.0);
        }
        """;
    private const string TerrainProbeCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/coast_frame.gdshaderinc"
        #include "res://world/weather/sea_sky_occlusion.gdshaderinc"
        uniform vec3 sample_origin;
        uniform vec3 sample_ray;
        void fragment() {
            COLOR = vec4(vec3(sea_sky_geometry_visibility(sample_origin, sample_ray, 0.23)), 1.0);
        }
        """;
    private const float VisibilityTolerance = 0.01f;
    private static readonly TimeSpan AtlasTimeout = TimeSpan.FromSeconds(10);
    private static readonly (string Name, Vector3 Origin, Vector3 Ray, bool Visible)[] TerrainProbes =
    [
        ("cliffs", new(10, 0.5f, 36), new(-1, 0.04f, 0), false),
        ("over the cliffs", new(10, 0.5f, 36), new(-1, 3, 0), true),
        ("away from land", new(10, 0.5f, 36), new(0, -0.02f, 1), true),
        ("across reflection regions", new(210, 0.5f, 36), new(-1, 0.015f, 0), false),
        ("beside the island", new(210, 0.5f, 85), new(-1, 0.015f, 0), true)
    ];
    private SeaSkyReflection _cache;
    private readonly ShaderMaterial _probe = new();
    private Camera3D _eye;
    private SubViewport _skyView, _waterView;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Reflection tests require Forward+.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "occluders-only") >= 0) SetUpWaterView();
        else await CompareCloudDirections();
        await CompareTerrain();
        Quit();
    }

    private async Task CompareCloudDirections()
    {
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(air);
        SetUpSkyView(air);
        SetUpWaterView();
        _cache = new SeaSkyReflection();
        Root.AddChild(_cache);
        _cache.Bind(air.Clouds, _probe);
        var vapor = air.Clouds.GetShaderParameter("vapor").As<Texture2D>();
        using var noise = vapor.GetImage();
        if (noise == null) await ToSignal(vapor, Resource.SignalName.Changed);
        await CompareSky(air.Clouds, new Vector3(0.10f, 0.38f, 0.92f).Normalized());
        await CompareSky(air.Clouds, new Vector3(-0.68f, 0.09f, 0.72f).Normalized());
        VerifyDiffuseFlashExclusion(air.Clouds);
    }

    private static void VerifyDiffuseFlashExclusion(ShaderMaterial sky)
    {
        var pass = new SeaSkyCapturePass(sky, 16);
        sky.SetShaderParameter("lightning", 0.75f);
        sky.SetShaderParameter("storm_flash_count", 1);
        pass.CopyFromSky(Vector3.Zero);
        bool HasFlash(ShaderMaterial m) => m.GetShaderParameter("lightning").AsSingle() > 0f
            && m.GetShaderParameter("storm_flash_count").AsInt32() == 1;
        if (!HasFlash(pass.Material)) throw new InvalidOperationException("The reflection capture must see both discharges.");
        pass.IgnoreLightning();
        if (pass.Material.GetShaderParameter("lightning").AsSingle() != 0f ||
            pass.Material.GetShaderParameter("storm_flash_count").AsInt32() != 0 || !HasFlash(sky))
            throw new InvalidOperationException("A transient flash escaped into the cached diffuse sky.");
        sky.SetShaderParameter("lightning", 0f);
        sky.SetShaderParameter("storm_flash_count", 0);
    }

    private void SetUpSkyView(MaritimeLight air)
    {
        _eye = new Camera3D { Fov = 16f, CullMask = 0 };
        _skyView = new SubViewport { Size = new Vector2I(33, 33), UseHdr2D = true, World3D = new World3D(),
            DebugDraw = Viewport.DebugDrawEnum.InternalBuffer, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Sky, Sky = air.Environment.Sky };
        _eye.Compositor = air.Compositor;
        MaritimeLight.RendererFor(air.Environment).SetReflection(default, _eye.Environment.GetRid());
        _eye.Position = new Vector3(-10, 3, 32);
        _skyView.AddChild(_eye);
        Root.AddChild(_skyView);
    }

    private void SetUpWaterView()
    {
        _waterView = new SubViewport { Size = new Vector2I(4, 2), UseHdr2D = true, Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _probe.Shader = new Shader { Code = ProbeCode };
        _waterView.AddChild(new ColorRect { Size = _waterView.Size, Material = _probe });
        Root.AddChild(_waterView);
    }

    private async Task CompareSky(ShaderMaterial sky, Vector3 sun)
    {
        sky.SetShaderParameter("solar_direction", sun);
        _cache.Update(_eye.Position, sun, WeatherPreset.SeaBreeze, 0, 0);
        float aligned = 0, rotated = 0;
        foreach (float pitch in new[] { 0.23f, 0.57f, 1.03f })
        for (int i = 0; i < 8; i++)
        {
            float yaw = i * Mathf.Tau / 8 + 0.13f;
            var ray = new Vector3(Mathf.Cos(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Sin(yaw) * Mathf.Cos(pitch));
            _eye.LookAt(_eye.GlobalPosition + ray, Vector3.Up);
            _probe.SetShaderParameter("sample_ray", ray);
            for (int frame = 0; frame < 3; frame++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var reflected = _waterView.GetTexture().GetImage();
            using var visible = _skyView.GetTexture().GetImage();
            Color target = visible.GetPixel(16, 16);
            aligned += ColorError(target, reflected.GetPixel(0, 0));
            rotated += ColorError(target, reflected.GetPixel(3, 0));
        }
        GD.Print($"Sky altitude {sun.Y:F2}, mean reflected RGB error aligned {aligned / 24:F4}, rotated {rotated / 24:F4}.");
        if (!(aligned < rotated * 0.6f && rotated / 24 > 0.025f))
            throw new InvalidOperationException("The water must reflect the visible cloud in the same direction.");
    }

    private static float ColorError(Color a, Color b) =>
        (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B)) / 3;

    private async Task CompareTerrain()
    {
        var probe = new ShaderMaterial { Shader = new Shader { Code = TerrainProbeCode } };
        ((ColorRect)_waterView.GetChild(0)).Material = probe;
        var coast = new Node3D { Rotation = new Vector3(0, Mathf.Pi / 2, 0) };
        Root.AddChild(coast);
        probe.SetShaderParameter("coast_from_world", coast.GlobalTransform.AffineInverse());
        coast.AddChild(Occluder(new(-48, 12, 36), new(28, 26, 18)));
        using var occluders = new SeaReflectionOccluders(coast, probe);
        await PublishAtlas(occluders);
        foreach (var (name, origin, ray, visible) in TerrainProbes)
            await CheckVisibility(probe, coast, name, origin, ray, visible);
        float penumbra = await ReadVisibility(probe, coast, new(10, 0.5f, 36), new(-1, 0.542f, 0));
        GD.Print($"Sky visibility in the cliff penumbra: {penumbra:F3}.");
        if (penumbra is < 0.15f or > 0.85f)
            throw new InvalidOperationException("A grazing ray must retain partial sky visibility at the cliff edge.");
        await CompareModelChanges(occluders, probe, coast);
        await CompareSupersededAtlas(occluders, probe, coast);
        await CompareAnimatedDetail(occluders, probe, coast);
        coast.QueueFree();
    }

    private async Task CompareAnimatedDetail(SeaReflectionOccluders occluders, ShaderMaterial probe, Node3D coast)
    {
        var harbour = new Node3D();
        var oilskin = new Node3D();
        oilskin.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new(4, 14, 4) } });
        harbour.AddChild(Occluder(new(2480, 1, 36), new(4, 2, 4)));
        harbour.AddChild(oilskin);
        coast.AddChild(harbour);
        await PublishAtlas(occluders);
        int atlasBuilds = occluders.AtlasBuilds;
        for (int frame = 0; frame < 8; frame++)
        {
            oilskin.Position = new(2480, 10, 36);
            oilskin.Rotation = new(0, 0, frame * 0.02f);
            occluders.Update();
        }
        if (occluders.AtlasBuilds != atlasBuilds)
            throw new InvalidOperationException("An animated harbour detail rebuilt the static reflection atlas.");
        await CheckVisibility(probe, coast, "past an animated dock detail", new(2520, 12, 36), new(-1, 0.015f, 0), true);
        harbour.QueueFree();
    }

    private async Task CompareModelChanges(SeaReflectionOccluders occluders, ShaderMaterial probe, Node3D coast)
    {
        var origin = new Vector3(2520, 12, 36);
        var ray = new Vector3(-1, 0.015f, 0);
        var building = Occluder(new(2480, 10, 36), new(5, 20, 6));
        await CheckVisibility(probe, coast, "before streaming the building", origin, ray, true);
        coast.AddChild(building);
        await PublishAtlas(occluders);
        await CheckVisibility(probe, coast, "after streaming the building", origin, ray, false);
        ((BoxMesh)building.Mesh).Size = new(5, 2, 6);
        await PublishAtlas(occluders);
        await CheckVisibility(probe, coast, "above the edited roof", origin, ray, true);
        building.Position += Vector3.Up * 8;
        await PublishAtlas(occluders);
        await CheckVisibility(probe, coast, "behind the moved building", origin, ray, false);
        coast.RemoveChild(building);
        building.QueueFree();
        await PublishAtlas(occluders);
        await CheckVisibility(probe, coast, "after unloading the building", origin, ray, true);
    }

    private async Task CompareSupersededAtlas(SeaReflectionOccluders occluders, ShaderMaterial probe, Node3D coast)
    {
        var transient = Occluder(new(2480, 20, 36), new(5, 20, 6));
        coast.AddChild(transient);
        occluders.Update();
        coast.RemoveChild(transient);
        transient.QueueFree();
        await PublishAtlas(occluders);
        await CheckVisibility(probe, coast, "after unloading while the atlas was preparing",
            new(2520, 12, 36), new(-1, 0.015f, 0), true);
    }

    private async Task PublishAtlas(SeaReflectionOccluders occluders)
    {
        int previous = occluders.AtlasBuilds;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (occluders.AtlasBuilds == previous)
        {
            occluders.Update();
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start) > AtlasTimeout)
                throw new TimeoutException("The static reflection atlas did not publish.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private static MeshInstance3D Occluder(Vector3 position, Vector3 size)
    {
        var mesh = new MeshInstance3D { Position = position, Mesh = new BoxMesh { Size = size } };
        mesh.AddToGroup(SeaReflectionOccluders.Group);
        return mesh;
    }

    private async Task CheckVisibility(ShaderMaterial probe, Node3D coast, string name, Vector3 origin, Vector3 ray, bool visible)
    {
        float visibility = await ReadVisibility(probe, coast, origin, ray);
        GD.Print($"Sky visibility {name}: {visibility:F3}.");
        if (Mathf.Abs(visibility - (visible ? 1 : 0)) > VisibilityTolerance)
            throw new InvalidOperationException($"Sea reflection has incorrect sky visibility {name}.");
    }

    private async Task<float> ReadVisibility(ShaderMaterial probe, Node3D coast, Vector3 origin, Vector3 ray)
    {
        probe.SetShaderParameter("sample_origin", origin);
        probe.SetShaderParameter("sample_ray", coast.GlobalBasis * ray.Normalized());
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _waterView.GetTexture().GetImage();
        return image.GetPixel(0, 0).R;
    }
}
