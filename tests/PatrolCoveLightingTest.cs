using Godot;
using System;
using System.Threading.Tasks;

public partial class PatrolCoveLightingTest : AsyncSceneTest
{
    private const int WarmupFrames = 75;
    private const int SettleFrames = 12;
    private const int SamplesPerTransect = 24;
    private const int AudioDrainMs = 600;
    private const float AfternoonHour = 13.4f;
    private const float MaximumSeaColorShift = 3.0f / 255.0f;
    private const float MinimumStoneColorShift = 2.0f / 255.0f;
    private static readonly Vector3 BridgeEye = new(-28.0f, 17.3f, 20.5f);
    private static readonly Vector3 BayCenter = new(-9, 0, 29);
    private static readonly Vector3 DockSteps = new(-5.1f, 4.3f, 22.3f);
    // These strips cross the two seaward faces of the baked voxel grid, including its padded cells.
    private static readonly (Vector2 From, Vector2 To)[] SeaTransects =
    [
        (new(-8, 35), new(-8, 47)), (new(10, 35), new(10, 47)),
        (new(25, 31), new(41, 31)), (new(25, 37), new(41, 37))
    ];
    private Main _game;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The patrol cove regression requires a Forward+ graphics device.");
        SetUpPatrol();
        await WaitForDraws(WarmupFrames);
        VerifyCoastalSunlight();
        Paused = true;
        var cliff = _game.Station.GetNode<VoxelGI>("BeaconBounce/ColumnarCliffs");
        if (cliff.Data == null || !cliff.IsVisibleInTree() || Root.GetCamera3D() != _eye)
            throw new InvalidOperationException("The cove requires the baked cliff volume and active patrol lens.");
        using var withCliff = await Capture();
        cliff.Hide();
        using var withoutCliff = await Capture();
        float sea = PeakSeaColorShift(withCliff, withoutCliff);
        float stone = PatchDifference(DockSteps, withCliff, withoutCliff);
        await ReleasePatrol();
        GD.Print($"Bridge cove, maximum sea patch RGB change={sea:F5}, dock stone control={stone:F5}.");
        if (sea > MaximumSeaColorShift || stone < MinimumStoneColorShift)
            throw new InvalidOperationException("The visible cliff volume must light the dock without outlining its footprint on the sea.");
        Quit();
    }

    private void VerifyCoastalSunlight()
    {
        var station = _game.Station;
        var water = (ShaderMaterial)station.GetNode<Ocean>("Weather/Sea").MaterialOverride;
        var later = water.GetShaderParameter("sea_cloud_later").As<Texture2D>();
        if (later == null || water.GetShaderParameter("sea_cloud_active").AsSingle() != 1f)
            throw new InvalidOperationException("The afternoon sea must receive a live solar projection.");
        string[] paths = ["BasaltIsland/ColumnarBasalt", "BasaltIsland/Littoral/ContinentalShelf",
            "BasaltIsland/LighthouseApron", "LighthouseSite/Lighthouse/Shaft"];
        foreach (string path in paths)
        {
            var material = (ShaderMaterial)station.GetNode<MeshInstance3D>(path).GetActiveMaterial(0);
            if (material.GetShaderParameter("sea_cloud_later").As<Texture2D>() != later
                || material.GetShaderParameter("island_solar_gain").AsSingle() != water.GetShaderParameter("island_solar_gain").AsSingle())
                throw new InvalidOperationException($"The sea and {path} must receive sunlight from the same weather instance.");
        }
    }

    private void SetUpPatrol()
    {
        Root.Size = new Vector2I(864, 486);
        _game = GD.Load<PackedScene>((string)ProjectSettings.GetSetting("application/run/main_scene")).Instantiate<Main>();
        Root.AddChild(_game);
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _game.Player.Lens;
        if (_eye.Compositor == null || _eye.Compositor.CompositorEffects.Count == 0)
            throw new InvalidOperationException("The player lens must render its normal paint finish.");
        _eye.MakeCurrent();
        _eye.LookAtFromPosition(BridgeEye, BayCenter, Vector3.Up);
        if (_game.Station.Clock.SetHour(AfternoonHour) != Error.Ok)
            throw new InvalidOperationException("Cannot set the cove observation hour.");
        _game.Station.Clock.SetProcess(false);
    }

    private float PeakSeaColorShift(Image lit, Image reference)
    {
        float peak = 0.0f;
        foreach (var (from, to) in SeaTransects)
        for (int sample = 0; sample < SamplesPerTransect; sample++)
        {
            var xz = from.Lerp(to, (float)sample / (SamplesPerTransect - 1));
            peak = Mathf.Max(peak, PatchDifference(new Vector3(xz.X, 0, xz.Y), lit, reference));
        }
        return peak;
    }

    private float PatchDifference(Vector3 location, Image lit, Image reference)
    {
        const int Radius = 2;
        const int Width = 2 * Radius + 1;
        var uv = _eye.UnprojectPosition(location) / Root.GetVisibleRect().Size;
        var center = (Vector2I)(uv * lit.GetSize()).Round();
        var first = center - Vector2I.One * Radius;
        var patch = new Rect2I(first, new Vector2I(Width, Width));
        if (_eye.IsPositionBehind(location) || !new Rect2I(Vector2I.Zero, lit.GetSize()).Encloses(patch))
            throw new InvalidOperationException($"Cove lighting sample {location} fell outside the patrol image.");
        float sum = 0.0f;
        for (int y = first.Y; y < patch.End.Y; y++)
        for (int x = first.X; x < patch.End.X; x++)
        {
            var delta = lit.GetPixel(x, y) - reference.GetPixel(x, y);
            sum += Mathf.Max(Mathf.Abs(delta.R), Mathf.Max(Mathf.Abs(delta.G), Mathf.Abs(delta.B)));
        }
        return sum / (Width * Width);
    }

    private async Task<Image> Capture()
    {
        await WaitForDraws(SettleFrames);
        return Root.GetTexture().GetImage();
    }

    private async Task WaitForDraws(int frames)
    {
        for (int frame = 0; frame < frames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task ReleasePatrol()
    {
        Paused = false;
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        // Audio drains in wall time even when the test renderer uses a fixed simulation step.
        ulong deadline = Time.GetTicksMsec() + AudioDrainMs;
        while (Time.GetTicksMsec() < deadline)
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
    }
}
