using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class PatrolPauseCaptureFailureTest : WatchStartupTest
{
    private const ulong MenuTimeoutMilliseconds = 5_000;
    private const string WrongBindings = """
        #version 450
        layout(local_size_x = 8, local_size_y = 8) in;
        layout(rgba16f, set = 0, binding = 2) uniform writeonly image2D output_image;
        void main() { imageStore(output_image, ivec2(gl_GlobalInvocationID.xy), vec4(1.0)); }
        """;
    private CanvasLayer Menu => Game.GetNode<CanvasLayer>("PatrolBreak");
    private TelescopeItem _scope;
    private HurricaneLanternItem _lamp;
    private CanvasLayer _marker;
    private float _baseFov;

    protected override async Task RunTest()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "The pause capture failure test requires Forward+.");
        await OpenFromStartup();
        bool hdr = Root.UseHdr2D;
        try
        {
            Require(hdr && !Paused && !Menu.Visible, "The patrol must start active with HDR capture available.");
            await InstallOpticalFixture();
            if (!OS.GetCmdlineUserArgs().Contains("--bad-bindings-only")) await CheckNonHdrSource();
            await CheckRendererFailure();
            await CheckPauseAndResume("restored capture program", expectFrame: true);
        }
        finally
        {
            Root.UseHdr2D = hdr;
            _marker?.QueueFree();
            await ClosePatrol();
        }
        GD.Print("Pause capture source and GPU binding failures opened a usable menu, and a later capture retained its HDR frame.");
        Quit();
    }

    private async Task InstallOpticalFixture()
    {
        var hands = Player.Hands;
        _scope = (TelescopeItem)hands.Unhook(ChestHook.MiddleLeft);
        hands.Equip(KeeperHand.Left, _scope)?.Free();
        _lamp = (HurricaneLanternItem)hands.GetHeld(KeeperHand.Right);
        _marker = new CanvasLayer { Layer = 1 };
        Root.AddChild(_marker);
        _marker.AddChild(new ColorRect { Size = new(48f, 48f), Color = Colors.Magenta, MouseFilter = Control.MouseFilterEnum.Ignore });
        await ToSignal(this, SignalName.ProcessFrame);
        _baseFov = Player.Lens.Fov;
    }

    private async Task CheckNonHdrSource()
    {
        Root.UseHdr2D = false;
        try { await CheckPauseAndResume("unavailable HDR source", expectFrame: false); }
        finally { Root.UseHdr2D = true; }
    }

    private async Task CheckRendererFailure()
    {
        var capture = ReadField(typeof(Main), "_pauseCapture").GetValue(Game) as PauseFrameCapture
            ?? throw new InvalidOperationException("The official session has no pause capture backend.");
        using var wrong = await CompileWrongBindings();
        var original = ReplaceProgram(capture, wrong);
        try { await CheckPauseAndResume("failed GPU capture bindings", expectFrame: false); }
        finally { ReplaceProgram(capture, original); }
    }

    internal static RDShaderSpirV ReplaceProgram(PauseFrameCapture capture, RDShaderSpirV next)
    {
        var programField = ReadField(typeof(PauseFrameCapture), "_program");
        var original = (RDShaderSpirV)programField.GetValue(capture);
        programField.SetValue(capture, next);
        return original;
    }

    private static FieldInfo ReadField(Type type, string name) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(type.FullName, name);

    internal static async Task<RDShaderSpirV> CompileWrongBindings()
    {
        using var source = new RDShaderSource { SourceCompute = WrongBindings };
        var completion = new TaskCompletionSource<RDShaderSpirV>();
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var program = RenderingServer.GetRenderingDevice().ShaderCompileSpirVFromSource(source);
            Callable.From(() => completion.SetResult(program)).CallDeferred();
        }));
        var compiled = await completion.Task.WaitAsync(TimeSpan.FromMilliseconds(MenuTimeoutMilliseconds));
        Require(string.IsNullOrEmpty(compiled.CompileErrorCompute), compiled.CompileErrorCompute);
        return compiled;
    }

    private async Task CheckPauseAndResume(string condition, bool expectFrame)
    {
        await RaiseScope();
        var pose = Player.Lens.GetCameraTransform();
        float fov = Player.Lens.Fov;
        bool lit = _lamp.Lit;
        PressEscape();
        UseScope(false);
        Require(Paused && !_scope.IsUsing && !_scope.ViewVisible && Player.Lens.Fov == fov &&
            Player.Lens.GetCameraTransform().IsEqualApprox(pose), $"Pause did not retain the exact lens view and revoke use for {condition}.");
        await AwaitMenu(condition);
        CheckPauseMenu(condition, expectFrame);
        double frozen = Station.Clock.PlaybackSeconds;
        await ToSignal(this, SignalName.PhysicsFrame);
        Require(Station.Clock.PlaybackSeconds == frozen, $"The world advanced while the menu was open for {condition}.");
        Game.GetNode<Button>("%Resume").EmitSignal(BaseButton.SignalName.Pressed);
        Require(!Paused && !Root.Disable3D && !Menu.Visible && Root.GetCamera3D() == Player.Lens &&
            Mathf.IsEqualApprox(Player.Lens.Fov, _baseFov) && _lamp.Lit == lit, $"Continue did not restore the plain patrol view and lantern for {condition}.");
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        Require(Station.Clock.PlaybackSeconds > frozen, $"The world stayed frozen after continuing for {condition}.");
    }

    private void CheckPauseMenu(string condition, bool expectFrame)
    {
        var resume = Game.GetNode<Button>("%Resume");
        Require(Paused && Root.Disable3D && resume.HasFocus(), $"The pause menu did not take control for {condition}.");
        var backdrop = Game.GetNode<CanvasLayer>("PatrolPresentation/FrozenWorld");
        Require(backdrop.Visible && backdrop.GetChild<ColorRect>(0).Visible == expectFrame,
            $"Unexpected retained frame for {condition}.");
        Require(Player.GetNode<CanvasLayer>("HookPrompts").Visible && Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").Visible,
            $"Capture overlay suppression was retained for {condition}.");
        if (!expectFrame) return;
        var frame = (PauseFrame)ReadField(typeof(Main), "_pauseFrame").GetValue(Game);
        using var pixels = frame.Sharp.GetImage();
        var corner = pixels.GetPixel(8, 8);
        Require(corner.R >= .8f && corner.B >= .8f && corner.G < .05f, $"The telescope mask was baked into the pause corner: {corner}.");
    }

    private async Task RaiseScope()
    {
        UseScope(true);
        for (int frame = 0; frame < 60 && !_scope.ViewVisible; frame++)
            await ToSignal(this, SignalName.ProcessFrame);
        for (int frame = 0; frame < 30; frame++) await ToSignal(this, SignalName.ProcessFrame);
        Require(_scope.ViewVisible && Player.HeldMagnification == 6f, "The pause fixture did not raise the telescope.");
    }

    private void UseScope(bool pressed)
    {
        using var input = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = Root.GetVisibleRect().GetCenter() };
        Root.PushInput(input, true);
    }

    private void PressEscape()
    {
        using var press = new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true };
        using var release = new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = false };
        Root.PushInput(press);
        Root.PushInput(release);
    }

    private async Task AwaitMenu(string condition)
    {
        ulong start = Time.GetTicksMsec();
        while (!Menu.Visible)
        {
            if (Time.GetTicksMsec() - start >= MenuTimeoutMilliseconds)
                throw new TimeoutException($"No pause menu for {condition}. Tree paused: {Paused}, root 3D disabled: {Root.Disable3D}.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }
}
