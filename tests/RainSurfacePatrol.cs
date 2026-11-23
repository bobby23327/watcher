using Godot;
using System;
using System.Threading.Tasks;

public partial class RainSurfacePatrol : AsyncSceneTest
{
    private static readonly AirConditions WestRain = new(270, 18, 40);
    private static readonly AirConditions Dry = new(270, 0, 0);
    private WatchStation _station;
    private SurfaceRain _surfaces;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        Root.HdrOutputRequested = false;
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(_station);
        _surfaces = _station.GetNode<SurfaceRain>("SurfaceRain");
        _surfaces.SetProcess(false);
        _station.Clock.SetProcess(false);
        _eye = new Camera3D();
        Root.AddChild(_eye);
        bool gpu = RenderingServer.GetRenderingDevice() != null;
        if (gpu) await VerifyRenderedRain();
        else VerifyRainCycle();
        await VerifySound();
        _surfaces.Advance(Dry, 28);
        Require(_surfaces.Water.Pool == 0 && _surfaces.Water.Ground > 0.4f, "Pools must drain before the ground dries.");
        _surfaces.Advance(Dry, 90);
        Require(_surfaces.Water.Ground == 0 && _surfaces.Water.Walls == Vector4.Zero, "Rain remained after drying.");
        GD.Print("Ground, facade, basin, wind change, spatial rain voices and drying passed.");
        await ReleaseStation();
        Quit();
    }

    private async Task VerifyRenderedRain()
    {
        var pool = _station.GetNode<PorchPuddle>("LighthouseSite/PorchPuddle");
        Vector3 stairEye = pool.GlobalPosition + new Vector3(0.08f, 1.62f, 0.76f);
        Vector3 wallEye = new(-8, 24.5f, 5), wallTarget = new(0, 25, 0);
        _eye.LookAtFromPosition(stairEye, pool.GlobalPosition);
        using var dryStair = await Frame();
        var mirror = pool.GetNode<SubViewport>("PlanarReflection");
        Require(mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "A dry basin still renders a reflection.");
        _eye.LookAtFromPosition(wallEye, wallTarget);
        using var dry = await Frame();
        VerifyRainCycle();
        using var wet = await Frame();
        CompareWall(dry, wet);
        _eye.LookAtFromPosition(stairEye, pool.GlobalPosition);
        using var wetStair = await Frame();
        Require(mirror.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled, "Flooding did not activate the reflection.");
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0)
            SaveComparison(dry, wet, dryStair, wetStair);
    }

    private void VerifyRainCycle()
    {
        var drizzle = new RainWater();
        drizzle.Advance(new AirConditions(0, 0, 2), 100);
        Require(drizzle.Ground > 0 && drizzle.Ground < 0.1f && drizzle.Pool == 0, "Drizzle should damp stone without pooling.");
        var water = _surfaces.Water;
        Require(water.Ground == 0 && water.Pool == 0, "A dry start contains rainwater.");
        _surfaces.Advance(WestRain, 3);
        Require(water.Ground > 0.25f && water.Pool == 0, "Stone should darken before the basin fills.");
        _surfaces.Advance(WestRain, 55);
        Require(water.Pool == 1 && water.Walls.Y > 0.95f && water.Walls.X < 0.1f, "Windward wetting failed.");
        _surfaces.Advance(new AirConditions(90, 18, 40), 1);
        Require(water.Walls.Y > 0.9f && water.Walls.X > 0.1f, "Reversing wind erased the wet wall.");
        var apron = _station.GetNode<MeshInstance3D>("BasaltIsland/LighthouseApron");
        Require(apron.GetInstanceShaderParameter("rain_ground").AsVector2().Y == 1, "Paving missed the water level.");
        VerifyHarbourFinish("roof");
        VerifyHarbourFinish("canvas");
        foreach (var path in new[] { "OuterLandingPuddle", "LighthouseSite/PorchPuddle" })
            Require(((ShaderMaterial)_station.GetNode<PorchPuddle>(path).MaterialOverride).GetShaderParameter("fill").AsSingle() == 1,
                $"Unfilled basin at {path}.");
    }

    private void VerifyHarbourFinish(string name)
    {
        var shed = _station.GetNode("Harbour/DieselStation");
        foreach (MeshInstance3D mesh in shed.FindChildren("*", "MeshInstance3D", true, false))
        for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
            if (mesh.GetActiveMaterial(i)?.ResourceName == name)
            {
                Require(mesh.GetActiveMaterial(i) is ShaderMaterial && mesh.GetInstanceShaderParameter("rain_ground").AsVector2().X == 1,
                    $"The imported {name} finish did not receive rain.");
                return;
            }
        throw new InvalidOperationException($"Missing {name} surface at the diesel shed.");
    }

    private async Task VerifySound()
    {
        var audio = _station.GetNode<RainSoundscape>("RainSoundscape");
        var gutter = audio.GetNode<AudioStreamPlayer3D>("Gutter");
        var cloth = audio.GetNode<AudioStreamPlayer3D>("Canvas");
        Require(gutter.Stream is AudioStreamMP3 { Loop: true } && cloth.Stream is AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward },
            "Imported rain recordings must loop.");
        _station.Ocean.SetConditions(WestRain);
        _eye.GlobalPosition = gutter.GlobalPosition.Lerp(cloth.GlobalPosition, 0.5f) + Vector3.Up;
        await PhysicsTicks(32);
        Require(gutter.VolumeLinear > 0.04f && cloth.VolumeLinear > 0 && gutter.Stream != cloth.Stream, "Shed and canvas rain failed.");
        var bridge = _station.GetNode<CoastalRopeBridge>("BasaltIsland/RopeBridge");
        _eye.GlobalPosition = bridge.SampleDeckPosition(0.5f) + Vector3.Up * 1.4f;
        await PhysicsTicks(32);
        Require(audio.GetNode<AudioStreamPlayer3D>("Timber").VolumeLinear > 0.05f, "Bridge rain did not strike timber.");
        var window = audio.GetNode<AudioStreamPlayer3D>("Glass");
        _eye.GlobalPosition = window.GlobalPosition + Vector3.Back * 0.4f;
        await PhysicsTicks(32);
        Require(window.VolumeLinear > 0.05f && window.Stream != gutter.Stream, "Lantern glazing lost its recording.");
        _station.Ocean.SetConditions(Dry);
        await PhysicsTicks(90);
        Require(gutter.VolumeLinear < 0.001f, "Roof impacts continued after rain stopped.");
    }

    private async Task ReleaseStation()
    {
        foreach (AudioStreamPlayer3D voice in _station.FindChildren("*", "AudioStreamPlayer3D", true, false))
            voice.Stop();
        foreach (AudioStreamPlayer voice in _station.FindChildren("*", "AudioStreamPlayer", true, false))
            voice.Stop();
        _station.QueueFree();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 250) await ToSignal(this, SceneTree.SignalName.ProcessFrame);
    }

    private async Task PhysicsTicks(int ticks)
    {
        for (int i = 0; i < ticks; i++) await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
    }

    private async Task<Image> Frame()
    {
        for (int i = 0; i < 10; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return SdrReferenceCapture.Read(Root);
    }

    private static void CompareWall(Image dry, Image wet)
    {
        float change = 0;
        int count = 0;
        for (int y = dry.GetHeight() * 2 / 5; y < dry.GetHeight() * 3 / 5; y += 2)
        for (int x = dry.GetWidth() * 2 / 5; x < dry.GetWidth() * 3 / 5; x += 2)
        {
            change += dry.GetPixel(x, y).Luminance - wet.GetPixel(x, y).Luminance;
            count++;
        }
        GD.Print($"Facade centre dry → wet luminance reduction: {change / count:F4}.");
        Require(change / count > 0.008f, "The rendered windward wall did not darken.");
    }

    private static void SaveComparison(Image dry, Image wet, Image dryStair, Image wetStair)
    {
        var bounds = new Rect2I(Vector2I.Zero, dry.GetSize());
        using var sheet = Image.CreateEmpty(2 * dry.GetWidth(), 2 * dry.GetHeight(), false, dry.GetFormat());
        sheet.BlitRect(dry, bounds, Vector2I.Zero);
        sheet.BlitRect(wet, bounds, Vector2I.Right * dry.GetWidth());
        sheet.BlitRect(dryStair, bounds, Vector2I.Down * dry.GetHeight());
        sheet.BlitRect(wetStair, bounds, dry.GetSize());
        Require(sheet.SavePng("res://.godot/rain-surface-comparison.png") == Error.Ok, "Could not save the rain reference.");
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
