using Godot;
using System;
using System.Threading.Tasks;

public partial class Wave1BOpticsTest : AsyncSceneTest
{
    private const string OpticsPath = "res://game/storm_optics/storm_optics.tscn";
    private const float Drizzle = 0.03f;
    private const float FrameSeconds = 1f / 60f;
    private static readonly Vector2 Wind = new(17f, 0f);

    protected override async Task RunTest()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "The wet glass copy test requires Forward+.");
        var lens = GD.Load<PackedScene>(OpticsPath).Instantiate<PatrolStormOptics>();
        Root.AddChild(lens);
        await DrawFrame();
        var copy = lens.GetNode<BackBufferCopy>("WetGlassCopy");
        lens.Advance(0f, Drizzle, Wind);
        Require(lens.Visible && !copy.Visible, "Drizzle scheduled a copy before a drop had landed.");
        await CheckDrizzle(lens, copy);
        lens.Advance(0.6f, 0f, Wind);
        Require(lens.Visible && !copy.Visible, "The impact copy outlived the last contact footprint.");
        lens.Reset();
        for (int frame = 0; frame < 8; frame++) await DrawFrame();
        lens.Advance(0f, Drizzle, Wind);
        Require(lens.Visible && !copy.Visible, "Reset allowed an old hit report to re-enable the impact copy.");
        lens.Free();
        Quit();
    }

    private async Task CheckDrizzle(PatrolStormOptics lens, BackBufferCopy copy)
    {
        int copied = 0;
        const int frames = 8 * 60;
        for (int frame = 0; frame < frames; frame++)
        {
            lens.Advance(FrameSeconds, Drizzle, Wind);
            if (copy.Visible) copied++;
            await DrawFrame();
        }
        Require(copied > 0 && copied < frames, $"Expected real impacts and gaps in drizzle, got {copied}/{frames} copies.");
        GD.Print($"Drizzle kept the second wet glass copy off for {frames - copied}/{frames} frames and enabled it for live impacts.");
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
