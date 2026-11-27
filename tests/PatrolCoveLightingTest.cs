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
    private static readonly Vector3 CoveEye = new(-42, 8, 53);
    private static readonly Vector3 OpenBay = new(-29, 0, 78);
    private static readonly Vector3 SummitEye = new(3.8f, 3.5f, 12);
    private static readonly Vector3 Porch = new(0, 0, 4.89f);
    private static readonly (Vector2 From, Vector2 To)[] SeaTransects =
    [
        (new(-38, 68), new(-27, 68)), (new(-35, 74), new(-22, 74)),
        (new(-31, 80), new(-17, 80)), (new(-29, 85), new(-15, 85))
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
        _eye.LookAtFromPosition(CoveEye, OpenBay, Vector3.Up);
        var cliff = _game.Station.GetNode<VoxelGI>("LighthouseSite/SummitShoulder");
        if (cliff.Data == null || !cliff.IsVisibleInTree() || Root.GetCamera3D() != _eye)
            throw new InvalidOperationException("The cove requires the baked cliff volume and active patrol lens.");
        using var withCliff = await Capture();
        cliff.Hide();
        using var withoutCliff = await Capture();
        float sea = PeakSeaColorShift(withCliff, withoutCliff);
        float stone = await CompareSummit(cliff);
        await ReleasePatrol();
        GD.Print($"Window harbour RGB change {sea:F5}; summit footing RGB change {stone:F5}.");
        if (sea > MaximumSeaColorShift || stone < MinimumStoneColorShift)
            throw new InvalidOperationException("Summit GI must affect the tower footing while the harbour water remains stable.");
        Quit();
    }

    private void VerifyCoastalSunlight()
    {
        var station = _game.Station;
        var water = (ShaderMaterial)station.GetNode<Ocean>("Weather/Sea").MaterialOverride;
        var later = water.GetShaderParameter("sea_cloud_later").As<Texture2D>();
        if (later == null || water.GetShaderParameter("sea_cloud_active").AsSingle() != 1f)
            throw new InvalidOperationException("The afternoon sea must receive a live solar projection.");
        string[] paths = ["BasaltIsland/Geology/ErodedSummitMassif", "BasaltIsland/Littoral/ContinentalShelf",
            "BasaltIsland/StationStructures/SummitPath", "LighthouseSite/Lighthouse/Shaft"];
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
        _game = GD.Load<PackedScene>(PlayerPatrol.GameScene).Instantiate<Main>();
        Root.AddChild(_game);
        _game.Player.SetControlled(false);
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _game.Player.Lens;
        if (_eye.Compositor == null || _eye.Compositor.CompositorEffects.Count == 0)
            throw new InvalidOperationException("The player lens must render its normal paint finish.");
        _eye.MakeCurrent();
        _eye.LookAtFromPosition(CoveEye, OpenBay, Vector3.Up);
        if (_game.Station.Clock.SetHour(AfternoonHour) != Error.Ok)
            throw new InvalidOperationException("Cannot set the cove observation hour.");
        _game.Station.Clock.SetProcess(false);
    }

    private async Task<float> CompareSummit(VoxelGI volume)
    {
        var site = volume.GetParentNode3D();
        _eye.LookAtFromPosition(site.ToGlobal(SummitEye), site.ToGlobal(Porch), Vector3.Up);
        using var without = await Capture();
        volume.Show();
        using var with = await Capture();
        const string output = "res://.godot/summit-light-";
        if (without.SavePng(output + "off.png") != Error.Ok || with.SavePng(output + "on.png") != Error.Ok)
            throw new InvalidOperationException("Could not save the paired summit patrol captures.");
        float peak = 0;
        foreach (var patch in new Vector3[] { Porch, new(0, 0, 6), new(1.4f, 1, 3.6f), new(-1.6f, 0.1f, 5.2f) })
            peak = Mathf.Max(peak, PatchDifference(site.ToGlobal(patch), with, without));
        return peak;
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
            throw new InvalidOperationException($"Sample {location} projected to {center} from {_eye.GlobalTransform} in {lit.GetSize()}.");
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
