using Godot;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperHookHardwareTest : WatchStartupTest
{
    private const int SampleHz = 30, OpenSamples = 15, CloseSamples = 30;
    private const float GateLimit = .65f, PathTolerance = 1e-5f, MinimumBounce = .001f, MaximumBounce = .1f;
    private const string HookScene = "res://game/keeper/chest_hook.tscn";

    protected override Task RunTest()
    {
        var baseline = Record(SampleHz);
        foreach (int fps in new[] { 60, 120 })
        {
            var trace = Record(fps);
            float error = baseline.Zip(trace, (a, b) => Mathf.Abs(a - b)).Max();
            Require(error < PathTolerance, $"Gate trajectory differed by {error:E2} rad at {fps} FPS.");
        }
        var opening = baseline.Take(OpenSamples).ToArray();
        Require(opening[^1] > GateLimit - .001f && opening.Zip(opening.Skip(1), (a, b) => a <= b).All(x => x),
            "The gate did not open monotonically to its hinge stop.");
        var closing = baseline.Skip(OpenSamples).ToArray();
        float rebound = closing.Zip(closing.Skip(1), (a, b) => b - a).Max();
        Require(rebound is > MinimumBounce and < MaximumBounce && closing[^1] == 0,
            $"The gate did not rebound off the nose and close at rest ({rebound:F4} rad).");
        GD.Print("Chest hook gate opened, rebounded and settled consistently at 30/60/120 FPS.");
        Quit();
        return Task.CompletedTask;
    }

    private float[] Record(int fps)
    {
        var hook = GD.Load<PackedScene>(HookScene).Instantiate<ChestHookHardware>();
        Root.AddChild(hook);
        hook.SetProcess(false);
        var trace = new float[OpenSamples + CloseSamples];
        try
        {
            int framesPerSample = fps / SampleHz;
            for (int sample = 0; sample < trace.Length; sample++)
            {
                hook.HoldOpen(sample < OpenSamples);
                for (int frame = 0; frame < framesPerSample; frame++)
                {
                    hook._Process(1d / fps);
                    Require(hook.GateAngle is >= 0 and <= GateLimit, $"Gate crossed a mechanical stop at {fps} FPS.");
                }
                trace[sample] = hook.GateAngle;
            }
            return trace;
        }
        finally { hook.Free(); }
    }
}
