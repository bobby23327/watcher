using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageBuoysTest
{
    private const float SignalDistance = 2000f;
    private const uint LodTestLayer = 1u << 16;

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
            .Where(mesh => mesh.VisibilityRangeEnd == 0f && mesh.Name != "NavigationGlow")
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
        marks.Step(SamplingStep, near, launch, null, 0f);
        var pose = body.GlobalTransform;
        body.ResetPhysicsInterpolation();
        await WaitForRender();
        using var before = Root.GetTexture().GetImage();
        marks.Step(SamplingStep, far, launch, null, 0f);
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
