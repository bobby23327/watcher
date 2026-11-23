using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanCliffLightingTest : AsyncSceneTest
{
    private const int SettleFrames = 8;
    private const float MinimumSurfaceLuminance = 0.02f;
    private const float MaxMeanVoxelDifference = 0.001f;
    private static readonly Vector2I FrameSize = new(384, 216);
    private readonly SubViewport _view = new();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Ocean cliff lighting requires a graphics device.");
        SetUpOceanView();
        var volumes = GD.Load<PackedScene>("res://world/lighting/bounce/beacon_bounce.tscn").Instantiate<Node3D>();
        _view.AddChild(volumes);
        using var lit = await Capture();
        volumes.Hide();
        using var reference = await Capture();
        var response = MeasureSea(lit, reference);
        GD.Print($"Coastal sea luminance={response.X:F5}, mean change with local GI={response.Y:F6}");
        if (!(response.X > MinimumSurfaceLuminance && response.Y < MaxMeanVoxelDifference))
            throw new InvalidOperationException("The cliff lighting volume introduced a boundary across the sea.");
        Quit();
    }

    private void SetUpOceanView()
    {
        _view.Size = FrameSize;
        _view.OwnWorld3D = true;
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(_view);
        var camera = new Camera3D { Fov = 56, Environment = new Godot.Environment {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Gray,
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White } };
        _view.AddChild(camera);
        camera.LookAtFromPosition(new Vector3(-28, 16, 48), new Vector3(-5, 0, 28));
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        _view.AddChild(sea);
        sea.SetProcess(false);
        sea.GetNode<Spindrift>("Spindrift").Hide();
    }

    private async Task<Image> Capture()
    {
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _view.GetTexture().GetImage();
    }

    private static Vector2 MeasureSea(Image lit, Image reference)
    {
        var sum = Vector2.Zero;
        int samples = 0;
        for (int y = FrameSize.Y / 2; y < FrameSize.Y; y++)
        for (int x = 0; x < FrameSize.X; x++)
        {
            float intensity = lit.GetPixel(x, y).Luminance;
            sum += new Vector2(intensity, Mathf.Abs(intensity - reference.GetPixel(x, y).Luminance));
            samples++;
        }
        return sum / samples;
    }
}
