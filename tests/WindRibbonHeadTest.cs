using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WindRibbonHeadTest : AsyncSceneTest
{
    private const int SetupFrames = 8;
    private const int LeadFrames = 66;
    private const int TurnFrames = 54;
    private const int WakeFrames = 84;
    private const int SampleRadiusPixels = 5;
    private const float MinimumInk = 0.055f;
    private const float MinimumLeadRatio = 0.35f;
    private const float WakeHoldTolerance = 0.25f;
    private const float MaximumAgedRatio = 0.70f;
    private const float StraightSeconds = 1.25f;
    private const float WakeSampleSeconds = 0.62f;
    private const float TipSampleSeconds = 0.98f;
    private const float BendSampleSeconds = 1.81f;
    private const float BendRadiusMeters = 4;
    private const float Speed = 6;
    private const float TargetArcMeters = 24;
    private static readonly Vector3 Origin = new(-5, 3.5f, 0);
    private const string OutputArgument = "--output=";
    private const string TestMotion = """
        shader_type particles;
        render_mode disable_velocity, disable_force;
        uniform vec3 track_origin;
        uniform float straight_seconds;
        uniform float speed;
        uniform float bend_radius;
        uniform float target_arc;

        void start() {
            TRANSFORM = mat4(1.0);
            TRANSFORM[3].xyz = track_origin;
            VELOCITY = vec3(speed, 0.0, 0.0);
            COLOR = vec4(0.0, target_arc, 0.0, 0.0);
            CUSTOM = vec4(0.0, 0.0, 1.0, 1.0);
        }

        void process() {
            CUSTOM.x += DELTA;
            CUSTOM.y = CUSTOM.x * speed;
            float straight = min(CUSTOM.x, straight_seconds) * speed;
            float angle = max(CUSTOM.x - straight_seconds, 0.0) * speed / bend_radius;
            float turn = min(angle, PI * 0.5);
            VELOCITY = vec3(cos(turn), sin(turn), 0.0) * speed;
            TRANSFORM[3].xyz = track_origin + vec3(straight + bend_radius * sin(turn),
                (1.0 - cos(turn) + angle - turn) * bend_radius, 0.0);
            COLOR.ra = CUSTOM.yx;
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The wind head test requires Forward+.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 360);
        Root.UseTaa = false;
        var (camera, particles) = CreateStage();
        await Frames(SetupFrames);
        using var blank = Root.GetTexture().GetImage();
        particles.Emitting = true;
        await VerifyWake(camera, blank);
        Quit();
    }

    private (Camera3D Camera, GpuParticles3D Particles) CreateStage()
    {
        var camera = new Camera3D { Position = new Vector3(0, 5, 22), Current = true };
        Root.AddChild(camera);
        Root.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-45, -25, 0) });
        var wind = GD.Load<PackedScene>("res://world/weather/wind/wind_effects.tscn").Instantiate<WindEffects>();
        Root.AddChild(wind);
        var particles = wind.GetNode<GpuParticles3D>("Ribbons");
        particles.Amount = 1;
        particles.OneShot = true;
        particles.Explosiveness = 1;
        var material = new ShaderMaterial { Shader = new Shader { Code = TestMotion } };
        material.SetShaderParameter("track_origin", Origin);
        material.SetShaderParameter("straight_seconds", StraightSeconds);
        material.SetShaderParameter("speed", Speed);
        material.SetShaderParameter("bend_radius", BendRadiusMeters);
        material.SetShaderParameter("target_arc", TargetArcMeters);
        particles.ProcessMaterial = material;
        return (camera, particles);
    }

    private async Task VerifyWake(Camera3D camera, Image blank)
    {
        Vector2 anchor = camera.UnprojectPosition(Origin + Vector3.Right * (WakeSampleSeconds * Speed));
        Vector2 tip = camera.UnprojectPosition(Origin + Vector3.Right * (TipSampleSeconds * Speed));
        float bendAngle = (BendSampleSeconds - StraightSeconds) * Speed / BendRadiusMeters;
        var bendOffset = new Vector3(StraightSeconds * Speed + BendRadiusMeters * Mathf.Sin(bendAngle),
            BendRadiusMeters * (1 - Mathf.Cos(bendAngle)), 0);
        Vector2 bend = camera.UnprojectPosition(Origin + bendOffset);
        await Frames(LeadFrames);
        using var early = Capture("lead");
        float earlyAnchor = Ink(early, blank, anchor);
        float earlyTip = Ink(early, blank, tip);
        if (earlyAnchor < MinimumInk || earlyTip < earlyAnchor * MinimumLeadRatio || Ink(early, blank, bend) >= MinimumInk)
            throw new InvalidOperationException($"The head should draw ahead of the wake: anchor {earlyAnchor:F3}, tip {earlyTip:F3}.");
        await Frames(TurnFrames);
        using var turning = Capture("turn");
        float held = Ink(turning, blank, anchor);
        float bentHead = Ink(turning, blank, bend);
        if (bentHead < MinimumInk || Mathf.Abs(held / earlyAnchor - 1) > WakeHoldTolerance)
            throw new InvalidOperationException($"The held wake shifted as the head turned: {earlyAnchor:F3} -> {held:F3}, head {bentHead:F3}.");
        await Frames(WakeFrames);
        using var aged = Capture("fade");
        float faded = Ink(aged, blank, anchor);
        if (faded >= held * MaximumAgedRatio)
            throw new InvalidOperationException($"The stationary wake failed to fade: {held:F3} -> {faded:F3}.");
        GD.Print($"Wind head led and turned ({earlyTip:F3}, {bentHead:F3}); wake ink at the old path {earlyAnchor:F3} -> {held:F3} -> {faded:F3}.");
    }

    private Image Capture(string label)
    {
        var frame = Root.GetTexture().GetImage();
        string output = OS.GetCmdlineUserArgs().FirstOrDefault(argument => argument.StartsWith(OutputArgument, StringComparison.Ordinal));
        if (output != null && frame.SavePng($"{output[OutputArgument.Length..]}-{label}.png") != Error.Ok)
            throw new InvalidOperationException($"Cannot save the {label} capture.");
        return frame;
    }

    private static float Ink(Image frame, Image blank, Vector2 position)
    {
        int centerX = Mathf.RoundToInt(position.X), centerY = Mathf.RoundToInt(position.Y);
        float ink = 0;
        for (int y = centerY - SampleRadiusPixels; y <= centerY + SampleRadiusPixels; y++)
        for (int x = centerX - SampleRadiusPixels; x <= centerX + SampleRadiusPixels; x++)
            ink += Mathf.Max(frame.GetPixel(x, y).R - blank.GetPixel(x, y).R, 0);
        return ink;
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
