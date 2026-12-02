using Godot;
using System;
using System.Threading.Tasks;

public partial class SeaViewMediumRenderTest : AsyncSceneTest
{
    private static readonly Vector2 OffshoreAnchor = new(-868, -864);
    private static readonly int[] CameraOffsets = [0, -12, 12, -24, 24, -48, 48];
    private static readonly Vector2 LookOffset = new(6, -20);
    private const float OffshoreDepthMeters = 250f;
    private const float FoldedWaveSeconds = 31.371f;
    private const float WaveWarmupSeconds = 2f;
    private const int WarmupSteps = 40;
    private const int MinimumFoldedPixels = 100;
    private enum ScreenRegion { Entire, Left, Right }
    private Ocean _sea;
    private Camera3D _eye;
    private ShaderMaterial _water, _probe;
    private Vector2 _site = OffshoreAnchor;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The water surface visibility test needs a Forward+ rendering device.");
        SetUp();
        await CheckSteepAirView(FoldedWaveSeconds);
        await CheckSteepAirView(FoldedWaveSeconds + 5f);
        await CheckWetAndSplitViews();
        _sea.Free();
        Quit();
    }

    private void SetUp()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new(480, 240);
        _eye = new Camera3D
        {
            Current = true, Near = 0.06f, Far = 2500f, Fov = 57f,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off
        };
        Root.AddChild(_eye);
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.ConfigureVoyageSoundings(static _ => OffshoreDepthMeters);
        _sea.SetSeaState(Vector2.Right);
        _sea.SetAirVelocity(new(0f, 18f));
        _sea.SetHillStrengthPreview(1f);
        var config = (OceanHillConfig)_sea.HillConfig.Duplicate();
        config.WaveSteepness = 2f;
        _sea.ApplyHillConfig(config);
        _water = (ShaderMaterial)_sea.MaterialOverride;
        _probe = new ShaderMaterial { Shader = new Shader { Code = WindingProbe(_water.Shader.Code) } };
        _sea.GetNode<CrestFronts>("CrestFronts").Hide();
        _sea.GetNode<Node3D>("Spindrift").Hide();
        _sea.MaterialOverride = _probe;
    }

    private static string WindingProbe(string source)
    {
        int fragment = source.IndexOf("\nvoid fragment() {", StringComparison.Ordinal);
        if (fragment < 0) throw new InvalidOperationException("Missing production sea fragment.");
        const string MeshPosition = "VERTEX = water_position - vec3(0.0, surface.position_and_drop.w, 0.0);";
        string vertices = source[..fragment];
        if (!vertices.Contains(MeshPosition, StringComparison.Ordinal))
            throw new InvalidOperationException("Missing production sea vertex placement.");
        // Force folded geometry in the fixture to isolate the separate view-medium filter.
        vertices = vertices.Replace(MeshPosition, "water_position.xz += 3.0 * mesh_orbit.zw - mesh_orbit.xy; " + MeshPosition);
        return vertices + """
            void fragment() {
                if (hidden_by_view_medium(CAMERA_POSITION_WORLD, SCREEN_UV, FRONT_FACING)) discard;
                ALBEDO = vec3(0.0);
                EMISSION = FRONT_FACING ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
                ALPHA = 1.0;
            }
            """;
    }

    private void FreezeWave(float clock)
    {
        _sea.RestoreVoyageWaveTime(clock - WaveWarmupSeconds);
        Aim(8f, 5f);
        for (int step = 0; step < WarmupSteps; step++) _sea._Process(WaveWarmupSeconds / WarmupSteps);
        AimAtWater(_site);
    }

    private void AimAtWater(Vector2 site)
    {
        _site = site;
        _sea.CenterVoyageGridAt(site);
        float height = _sea.SamplePlayerSurfaceHeight(site);
        Aim(height + 1.9f, height + 0.1f);
        _sea._Process(0);
        foreach (var item in _probe.Shader.GetShaderUniformList())
        {
            var name = item.AsGodotDictionary()["name"].AsStringName();
            _probe.SetShaderParameter(name, _water.GetShaderParameter(name));
        }
        _probe.SetShaderParameter("fft_displacement_bound", -Vector3.One);
    }

    private void Aim(float eyeHeight, float targetHeight) => _eye.LookAtFromPosition(
        new Vector3(_site.X, eyeHeight, _site.Y), new Vector3(_site.X + LookOffset.X, targetHeight, _site.Y + LookOffset.Y), Vector3.Up);

    private async Task CheckSteepAirView(float clock)
    {
        FreezeWave(clock);
        var unbound = await FindFoldedView(clock);
        Vector3 eye = _eye.GetCameraTransform().Origin;
        _sea.PublishSurfaceView(eye + Vector3.Up, -Vector4.One);
        var foreign = await ReadFaces();
        if (foreign.Back < MinimumFoldedPixels)
            throw new InvalidOperationException($"A different observer's near-plane depths clipped this view: {unbound} -> {foreign}.");
        _sea.PublishSurfaceView(eye, -Vector4.One);
        var air = await ReadFaces();
        if (air.Back != 0 || air.Front < unbound.Front)
            throw new InvalidOperationException($"The air view exposed an underside or lost visible water: {unbound} -> {air}.");
        GD.Print($"Steep air view {clock:F3}s: visible backface pixels {unbound.Back} -> {air.Back}; upper surface {unbound.Front} -> {air.Front}.");
    }

    private async Task<(int Front, int Back)> FindFoldedView(float clock, bool requireRightBackface = false)
    {
        foreach (int z in CameraOffsets)
        foreach (int x in CameraOffsets)
        {
            AimAtWater(OffshoreAnchor + new Vector2(x, z));
            _sea.ClearSurfaceView();
            var faces = await ReadFaces();
            if (faces.Back < MinimumFoldedPixels) continue;
            if (!requireRightBackface || (await ReadFaces(ScreenRegion.Right)).Back > 0) return faces;
        }
        throw new InvalidOperationException($"No offshore view has enough folded pixels at {clock:F3}s.");
    }

    private async Task CheckWetAndSplitViews()
    {
        FreezeWave(FoldedWaveSeconds);
        await FindFoldedView(FoldedWaveSeconds, requireRightBackface: true);
        Vector3 eye = _eye.GetCameraTransform().Origin;
        _sea.PublishSurfaceView(eye, new Vector4(-1, 1, -1, 1));
        var left = await ReadFaces(ScreenRegion.Left);
        var right = await ReadFaces(ScreenRegion.Right);
        if (left.Back != 0 || left.Front == 0 || right.Front != 0 || right.Back == 0)
            throw new InvalidOperationException($"Mixed near-plane rays selected the wrong water face: {left}, {right}.");
        float height = _sea.SamplePlayerSurfaceHeight(_site);
        Aim(height - 2f, height + 0.5f);
        _sea.PublishSurfaceView(_eye.GetCameraTransform().Origin, Vector4.One);
        var wet = await ReadFaces();
        if (wet.Front != 0 || wet.Back < MinimumFoldedPixels)
            throw new InvalidOperationException($"The submerged camera lost the underside: {wet}.");
    }

    private async Task<(int Front, int Back)> ReadFaces(ScreenRegion region = ScreenRegion.Entire)
    {
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        int middle = image.GetWidth() / 2;
        int first = region == ScreenRegion.Right ? middle + 2 : 0;
        int last = region == ScreenRegion.Left ? middle - 2 : image.GetWidth();
        int front = 0, back = 0;
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = first; x < last; x++)
        {
            Color value = image.GetPixel(x, y);
            if (value.B > 0.06f) continue;
            if (value.R > 0.7f && value.G < 0.06f) back++;
            if (value.G > 0.7f && value.R < 0.06f) front++;
        }
        return (front, back);
    }
}
