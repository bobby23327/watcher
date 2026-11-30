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

    protected override async Task RunTest()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "The pause capture failure test requires Forward+.");
        await OpenFromStartup();
        bool hdr = Root.UseHdr2D;
        try
        {
            Require(hdr && !Paused && !Menu.Visible, "The patrol must start active with HDR capture available.");
            if (!OS.GetCmdlineUserArgs().Contains("--bad-bindings-only")) await CheckNonHdrSource();
            await CheckRendererFailure();
            await CheckPauseAndResume("restored capture program", expectFrame: true);
        }
        finally
        {
            Root.UseHdr2D = hdr;
            await ClosePatrol();
        }
        GD.Print("Pause capture source and GPU binding failures opened a usable menu, and a later capture retained its HDR frame.");
        Quit();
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
        PressEscape();
        await AwaitMenu(condition);
        var resume = Game.GetNode<Button>("%Resume");
        Require(Paused && Root.Disable3D && resume.HasFocus(), $"The pause menu did not take control for {condition}.");
        var backdrop = Game.GetNode<CanvasLayer>("PatrolPresentation/FrozenWorld");
        Require(backdrop.Visible && backdrop.GetChild<ColorRect>(0).Visible == expectFrame,
            $"Unexpected retained frame for {condition}.");
        Require(Player.GetNode<CanvasLayer>("HookPrompts").Visible && Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").Visible,
            $"Capture overlay suppression was retained for {condition}.");
        double frozen = Station.Clock.PlaybackSeconds;
        await ToSignal(this, SignalName.PhysicsFrame);
        Require(Station.Clock.PlaybackSeconds == frozen, $"The world advanced while the menu was open for {condition}.");
        resume.EmitSignal(BaseButton.SignalName.Pressed);
        Require(!Paused && !Root.Disable3D && !Menu.Visible && Root.GetCamera3D() == Player.Lens,
            $"Continue did not restore the world and player view for {condition}.");
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        Require(Station.Clock.PlaybackSeconds > frozen, $"The world stayed frozen after continuing for {condition}.");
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
