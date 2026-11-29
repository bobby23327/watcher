using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageBuoysTest
{
    private const float SignalDistance = 2000f;

    private async Task CheckRenderedSignals(VoyageBuoys marks, VoyageBuoyLayout layout)
    {
        Require(DisplayServer.GetName() != "headless", "Buoy flash pixels require a rendering device.");
        var clock = Station.Clock;
        Require(clock.SetRateMultiplier(0) == Error.Ok, "Cannot hold the buoy flash test clock.");
        Require(Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Cannot set fair weather for the signal review.");
        var camera = new Camera3D
        {
            Fov = Player.Lens.Fov, Near = Player.Lens.Near, Far = Player.Lens.Far, Compositor = Player.Lens.Compositor
        };
        Root.AddChild(camera);
        camera.MakeCurrent();
        string directory = ProjectSettings.GlobalizePath("res://.godot/buoy-signal-review");
        Directory.CreateDirectory(directory);
        try
        {
            foreach (double hour in new[] { 12d, 23d })
            foreach (var mark in layout.Placements.DistinctBy(placement => placement.Kind))
                await CheckRenderedSignal(camera, marks, mark, hour, directory);
        }
        finally
        {
            Player.Lens.MakeCurrent();
            camera.QueueFree();
        }
    }

    private async Task CheckRenderedSignal(Camera3D camera, VoyageBuoys marks, VoyageBuoyPlacement mark,
        double hour, string directory)
    {
        var glow = GlowOf(marks, mark);
        var (_, period) = ExpectedCycle(mark);
        double offset = new Random(mark.VariantSeed).NextSingle() * period;
        Station.Clock.RestoreVoyageClock(hour, period - offset + 0.10d);
        var focus = glow.GlobalPosition;
        camera.GlobalPosition = (focus + Vector3.Right * SignalDistance) with { Y = Station.Ocean.Sea.TideLevel + 1.8f };
        camera.LookAt(focus + Vector3.Back * 80f);
        await WaitForRender();
        Require(glow.IsVisibleInTree(), $"Expected a lit pulse at {mark.Id}.");
        Require(Root.GetCamera3D() == camera, "The signal review camera is not active.");
        using var lit = Root.GetTexture().GetImage();
        var pixel = camera.UnprojectPosition(glow.GlobalPosition) / Root.GetVisibleRect().Size * (Vector2)lit.GetSize();
        marks.SetProcess(false);
        glow.Hide();
        await WaitForRender();
        using var dark = Root.GetTexture().GetImage();
        marks.SetProcess(true);
        int points = BrighterPixels(lit, dark, pixel);
        var path = Path.Combine(directory, $"{mark.Id}-{hour:00}.png");
        Require(lit.SavePng(path) == Error.Ok, $"Cannot capture {path}.");
        GD.Print($"Signal sample at {pixel} in {lit.GetSize()}, fog {Station.Ocean.Atmosphere.Environment.FogDensity:F5} m^-1.");
        Require(points >= 4, $"Flash at {mark.Id} yielded only {points} bright pixels at {SignalDistance} m, hour {hour}.");
        GD.Print($"{mark.Id}, hour {hour}: {points} brighter pixels at {SignalDistance} m.");
    }

    private async Task WaitForRender()
    {
        for (int frame = 0; frame < 4; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static int BrighterPixels(Image lit, Image dark, Vector2 center)
    {
        const int sampleRadius = 6;
        int x = Mathf.RoundToInt(center.X);
        int y = Mathf.RoundToInt(center.Y);
        int count = 0;
        for (int i = x - sampleRadius; i <= x + sampleRadius; i++)
        for (int j = y - sampleRadius; j <= y + sampleRadius; j++)
        {
            Color difference = lit.GetPixel(i, j) - dark.GetPixel(i, j);
            if (Mathf.Max(difference.R, Mathf.Max(difference.G, difference.B)) >= 0.07f) count++;
        }
        return count;
    }
}
