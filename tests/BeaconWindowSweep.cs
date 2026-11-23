using Godot;
using System;
using System.Threading.Tasks;

public partial class BeaconWindowSweep : AsyncSceneTest
{
    private const float BayDegrees = 30, HalfBayDegrees = 15;
    private const float MinimumPostTransmission = 0.72f, MaximumPostTransmission = 0.96f;
    private const float CardDistance = 24, FirstFogSample = 12;
    private const int FogSamples = 8, SettleFrames = 5;
    private readonly Camera3D _eye = new() { Fov = 50 };
    private readonly MeshInstance3D _card = new();
    private LighthouseBeacon _beacon;
    private MeshInstance3D _posts;
    private Godot.Environment _air;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus" || RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The window sweep requires a Forward+ graphics device.");
        Root.HdrOutputRequested = false;
        Root.Size = new Vector2I(640, 360);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        SetUpTower();
        Stage(0);
        await Frames(45);
        await Sweep(true);
        _beacon.GetNode<MeshInstance3D>("Beam").Hide();
        _air.VolumetricFogEnabled = false;
        await Sweep(false);
        Quit();
    }

    private void SetUpTower()
    {
        _air = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black,
            AmbientLightSource = Godot.Environment.AmbientSource.Disabled, VolumetricFogEnabled = true,
            VolumetricFogDensity = 0.001f, VolumetricFogLength = 112, VolumetricFogTemporalReprojectionEnabled = false
        };
        Root.AddChild(new WorldEnvironment { Environment = _air });
        var tower = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        Root.AddChild(tower);
        _beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        _beacon.RotationsPerMinute = 0;
        _posts = tower.GetNode<MeshInstance3D>("LanternRoom/WindowUprights");
        var fog = tower.GetNode<MarineFog>("MarineFog");
        fog.SetProcess(false);
        fog.SetWeatherBlend(Vector2.Right);
        _card.Mesh = new QuadMesh { Size = Vector2.One * 4 };
        _card.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.45f, 0.45f, 0.45f), Roughness = 1 };
        Root.AddChild(_card);
        Root.AddChild(_eye);
        _eye.MakeCurrent();
    }

    private async Task Sweep(bool measureFog)
    {
        float worst = 1, best = 0;
        for (float angle = 0; angle < 360; angle += HalfBayDegrees)
        {
            Stage(angle);
            float measured = await Sample(true, measureFog);
            float clear = await Sample(false, measureFog);
            if (clear < 0.01f) throw new InvalidOperationException($"Missing clear-pane reference at {angle} degrees.");
            float ratio = measured / clear;
            if (angle % BayDegrees == 0)
            {
                if (Mathf.Abs(1 - ratio) > 0.07f) throw new InvalidOperationException($"Open pane loses light at {angle} degrees: {ratio}.");
                continue;
            }
            worst = Mathf.Min(worst, ratio);
            best = Mathf.Max(best, ratio);
            if (ratio < MinimumPostTransmission || ratio > MaximumPostTransmission)
                throw new InvalidOperationException($"Unexpected post transmission at {angle} degrees: {ratio} (fog={measureFog}).");
        }
        GD.Print($"Twelve posts, {(measureFog ? "fog axis" : "diffuse card")}: {worst:F3} to {best:F3} of the clear reference.");
    }

    private void Stage(float degrees)
    {
        var rotation = new Basis(Vector3.Up, Mathf.DegToRad(degrees));
        _beacon.Basis = rotation;
        _card.GlobalTransform = new Transform3D(rotation, _beacon.ToGlobal(Vector3.Forward * CardDistance));
        _eye.LookAtFromPosition(_beacon.ToGlobal(new Vector3(12, 1.2f, -9)), _beacon.ToGlobal(Vector3.Forward * 16), Vector3.Up);
    }

    private async Task<float> Sample(bool shadow, bool fog)
    {
        _posts.CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        await Frames(SettleFrames);
        using var frame = Root.GetTexture().GetImage();
        if (!fog) return AxisLuminance(frame, CardDistance);
        float total = 0;
        for (int i = 0; i < FogSamples; i++) total += AxisLuminance(frame, FirstFogSample + i);
        return total / FogSamples;
    }

    private float AxisLuminance(Image frame, float distance)
    {
        var pixel = (Vector2I)_eye.UnprojectPosition(_beacon.ToGlobal(Vector3.Forward * distance));
        const int radius = 2, diameter = 2 * radius + 1;
        float sum = 0;
        for (int y = -radius; y <= radius; y++)
        for (int x = -radius; x <= radius; x++)
            sum += frame.GetPixel(pixel.X + x, pixel.Y + y).Luminance;
        return sum / (diameter * diameter);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
