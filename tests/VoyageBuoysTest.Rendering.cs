using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageBuoysTest
{
    private const float NearSignalDistance = 18f;
    private const float MidSignalDistance = 350f;
    private const float FarSignalDistance = 1200f;
    private const float HorizonSignalDistance = 2000f;
    private const uint LodTestLayer = 1u << 16;

    private readonly record struct SignalMeasurement(int BrightPixels, float PeakDelta, float TotalDelta);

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
            foreach (var mark in layout.Placements.DistinctBy(placement => placement.Kind))
                await CheckMarkSignalProfile(camera, marks, mark, directory);

            var primary = layout.Placements.First(placement => placement.Kind == VoyageBuoyKind.BellLight);
            await CheckSquallExtinction(camera, marks, primary, directory);

            Game.Voyage.SetPhysicsProcess(false);
            IsolateLodGeometry(camera);
            foreach (var mark in layout.Placements.DistinctBy(placement => placement.Kind))
                await CheckRenderedLodPair(camera, marks, mark, directory);
        }
        finally
        {
            Game.Voyage.SetPhysicsProcess(true);
            Player.Lens.MakeCurrent();
            camera.QueueFree();
        }
    }

    private async Task CheckMarkSignalProfile(Camera3D camera, VoyageBuoys marks, VoyageBuoyPlacement mark, string directory)
    {
        // Close-up night frame for visual inspection of the Fresnel optic, mist halo and local spill.
        await CaptureSignalView(camera, marks, mark, NearSignalDistance, 23d, 0f, $"{mark.Id}-near-23.png", directory, measure: false);

        var midNight = await CaptureSignalView(camera, marks, mark, MidSignalDistance, 23d, 18f, $"{mark.Id}-mid-23.png", directory);
        var midNoon = await CaptureSignalView(camera, marks, mark, MidSignalDistance, 12d, 18f, $"{mark.Id}-mid-12.png", directory);
        var farNight = await CaptureSignalView(camera, marks, mark, FarSignalDistance, 23d, 48f, $"{mark.Id}-far-23.png", directory);
        var horizonNight = await CaptureSignalView(camera, marks, mark, HorizonSignalDistance, 23d, 80f, $"{mark.Id}-23.png", directory);
        var horizonNoon = await CaptureSignalView(camera, marks, mark, HorizonSignalDistance, 12d, 80f, $"{mark.Id}-12.png", directory);

        Require(midNight.BrightPixels >= 4 && midNight.PeakDelta >= 0.25f,
            $"Night channel signal at {mark.Id} ({MidSignalDistance} m) is too weak: {midNight}.");
        Require(farNight.TotalDelta < midNight.TotalDelta * 0.85f,
            $"Far night signal at {mark.Id} did not attenuate with distance: mid={midNight}, far={farNight}.");
        Require(horizonNight.TotalDelta < farNight.TotalDelta * 0.85f && horizonNight.BrightPixels <= 36,
            $"Horizon night signal at {mark.Id} remained oversized or unattenuated: far={farNight}, horizon={horizonNight}.");
        Require(midNoon.TotalDelta < midNight.TotalDelta * 0.70f,
            $"Noon daylight masking at {mark.Id} ({MidSignalDistance} m) was too weak: noon={midNoon}, night={midNight}.");
        Require(horizonNoon.BrightPixels <= 12 && horizonNoon.PeakDelta < 0.35f,
            $"Horizon noon signal at {mark.Id} ({HorizonSignalDistance} m) stayed overly bright in daylight: {horizonNoon}.");
    }

    private async Task CheckSquallExtinction(Camera3D camera, VoyageBuoys marks, VoyageBuoyPlacement mark, string directory)
    {
        const float CheckDistance = 800f;
        var clear = await CaptureSignalView(camera, marks, mark, CheckDistance, 23d, 32f, $"{mark.Id}-clear-800-23.png", directory);
        Require(Station.SetWeatherPreset(WeatherPreset.Squall) == Error.Ok, "Cannot switch to squall for extinction check.");
        Station.Ocean.SetRainOverride(28f);
        SignalMeasurement squall;
        try
        {
            await WaitForRender();
            squall = await CaptureSignalView(camera, marks, mark, CheckDistance, 23d, 32f, $"{mark.Id}-squall-800-23.png", directory);
        }
        finally
        {
            Station.Ocean.SetRainOverride(0f);
            Require(Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Cannot restore fair weather after squall check.");
        }
        Require(squall.TotalDelta < clear.TotalDelta * 0.75f,
            $"Squall rain/mist did not attenuate buoy signal at {CheckDistance} m: clear={clear}, squall={squall}.");
    }

    private async Task<SignalMeasurement> CaptureSignalView(Camera3D camera, VoyageBuoys marks, VoyageBuoyPlacement mark,
        float distance, double hour, float lateralLookOffset, string filename, string directory, bool measure = true)
    {
        var light = LightOf(marks, mark);
        var (_, period) = ExpectedCycle(mark);
        double offset = new Random(mark.VariantSeed).NextSingle() * period;
        Station.Clock.RestoreVoyageClock(hour, period - offset + 0.14d);
        Station.Ocean.Atmosphere.InvalidateCloudHistory();
        var focus = light.WorldPosition;
        float eyeHeight = distance <= 30f ? focus.Y - 0.8f : Station.Ocean.Sea.TideLevel + 1.8f;
        camera.GlobalPosition = (focus + Vector3.Right * distance) with { Y = eyeHeight };
        camera.LookAt(focus + Vector3.Back * lateralLookOffset);
        await WaitForRender(10);
        Require(light.IsLit, $"Expected a lit pulse at {mark.Id}.");
        Require(Root.GetCamera3D() == camera, "The signal review camera is not active.");
        using var lit = Root.GetTexture().GetImage();
        var path = Path.Combine(directory, filename);
        Require(lit.SavePng(path) == Error.Ok, $"Cannot capture {path}.");
        if (!measure) return default;

        var pixel = camera.UnprojectPosition(light.WorldPosition) / Root.GetVisibleRect().Size * (Vector2)lit.GetSize();
        light.SignalHiddenForTest = true;
        await WaitForRender();
        using var dark = Root.GetTexture().GetImage();
        light.SignalHiddenForTest = false;
        var result = MeasureSignalDelta(lit, dark, pixel);
        var atmosphere = Station.Ocean.SampleNavigationLightAtmosphere(camera.GlobalPosition);
        GD.Print($"{mark.Id} @ {distance:F0} m, h={hour:00} (ext={atmosphere.ExtinctionPerMetre:F5}, day={atmosphere.Daylight:F2}, haze={atmosphere.HazeScatter:F2}): " +
            $"pixels={result.BrightPixels}, peak={result.PeakDelta:F3}, sum={result.TotalDelta:F2}.");
        return result;
    }

    private static void IsolateLodGeometry(Camera3D camera)
    {
        camera.CullMask = LodTestLayer;
        camera.Compositor = null;
        camera.Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("#4b535d"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, AmbientLightEnergy = 0.8f
        };
    }

    private async Task CheckRenderedLodPair(Camera3D camera, VoyageBuoys marks, VoyageBuoyPlacement mark, string directory)
    {
        var (_, period) = ExpectedCycle(mark);
        double offset = new Random(mark.VariantSeed).NextSingle() * period;
        Station.Clock.RestoreVoyageClock(12d, 1.8d * period - offset);
        var body = marks.GetNode<AnimatableBody3D>("Buoy_" + mark.Label);
        var parts = body.FindChildren("*", "MeshInstance3D", recursive: true, owned: false).OfType<MeshInstance3D>()
            .Where(mesh => mesh.VisibilityRangeEnd == 0f)
            .Select(mesh => (Mesh: mesh, Layers: mesh.Layers, Material: mesh.MaterialOverride)).ToArray();
        using var matte = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, DisableFog = true };
        try
        {
            foreach (var item in parts)
            {
                item.Mesh.Layers = LodTestLayer;
                item.Mesh.MaterialOverride = matte;
            }
            await CompareLodFrames(camera, marks, body, mark.Id, directory);
        }
        finally
        {
            foreach (var item in parts)
            {
                item.Mesh.Layers = item.Layers;
                item.Mesh.MaterialOverride = item.Material;
            }
        }
    }

    private async Task CompareLodFrames(Camera3D camera, VoyageBuoys marks, AnimatableBody3D body, string id, string directory)
    {
        var center = body.GlobalPosition;
        var near = center + Vector3.Right * BeforeOldSwitch;
        var far = center + Vector3.Right * BeyondOldSwitch;
        var focus = center + Vector3.Up * 3.5f;
        camera.GlobalPosition = near with { Y = Station.Ocean.Sea.TideLevel + 1.8f };
        camera.LookAt(focus);

        // The headless test checks flotation. Keep its transform fixed here to measure geometry alone.
        var launch = Game.Voyage.Boat;
        marks.Step(SamplingStep, near, launch);
        var pose = body.GlobalTransform;
        body.ResetPhysicsInterpolation();
        await WaitForRender();
        using var before = Root.GetTexture().GetImage();
        marks.Step(SamplingStep, far, launch);
        body.GlobalTransform = pose;
        body.ResetPhysicsInterpolation();
        await WaitForRender();
        using var after = Root.GetTexture().GetImage();

        var pixel = camera.UnprojectPosition(focus) / Root.GetVisibleRect().Size * (Vector2)before.GetSize();
        CheckLodSilhouette(before, after, pixel, id, directory);
    }

    private static void CheckLodSilhouette(Image before, Image after, Vector2 center, string id, string directory)
    {
        const float SilhouetteLuminance = 0.3f;
        const int SampleRadius = 18;
        int x = Mathf.RoundToInt(center.X);
        int y = Mathf.RoundToInt(center.Y);
        int visible = 0, changes = 0;
        for (int i = x - SampleRadius; i <= x + SampleRadius; i++)
        for (int j = y - SampleRadius; j <= y + SampleRadius; j++)
        {
            bool a = before.GetPixel(i, j).Luminance >= SilhouetteLuminance;
            bool b = after.GetPixel(i, j).Luminance >= SilhouetteLuminance;
            if (a) visible++;
            if (a != b) changes++;
        }
        Require(before.SavePng(Path.Combine(directory, $"{id}-lod-before.png")) == Error.Ok, "Cannot capture buoy approach frame.");
        Require(after.SavePng(Path.Combine(directory, $"{id}-lod-after.png")) == Error.Ok, "Cannot capture buoy departure frame.");
        Require(visible >= 12 && changes <= 8, $"{id} covered {visible} pixels and changed {changes} across the old LOD boundary.");
        GD.Print($"{id}: silhouette covers {visible} pixels, {changes} changed across {BeforeOldSwitch}–{BeyondOldSwitch} m in the fixed view.");
    }

    private async Task WaitForRender(int frames = 4)
    {
        for (int frame = 0; frame < frames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static SignalMeasurement MeasureSignalDelta(Image lit, Image dark, Vector2 center)
    {
        const int sampleRadius = 10;
        int x = Mathf.RoundToInt(center.X);
        int y = Mathf.RoundToInt(center.Y);
        int width = lit.GetWidth(), height = lit.GetHeight();
        int count = 0;
        float peak = 0f, sum = 0f;
        for (int i = Math.Max(0, x - sampleRadius); i <= Math.Min(width - 1, x + sampleRadius); i++)
        for (int j = Math.Max(0, y - sampleRadius); j <= Math.Min(height - 1, y + sampleRadius); j++)
        {
            Color difference = lit.GetPixel(i, j) - dark.GetPixel(i, j);
            float channel = Mathf.Max(difference.R, Mathf.Max(difference.G, difference.B));
            if (channel <= 0.015f) continue;
            sum += channel;
            if (channel > peak) peak = channel;
            if (channel >= 0.07f) count++;
        }
        return new(count, peak, sum);
    }
}
