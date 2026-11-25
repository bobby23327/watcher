using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;

public partial class ShoreStormReplay : AsyncSceneTest
{
    internal const string Output = "res://.godot/shore-storm-replay/";
    private const int Samples = 60, FixedRate = 60, WarmupSeconds = 8, MaxWait = 1200;
    private const int CaptureInterval = 20;
    private const float FullScreenFraction = 0.80f;
    private const float HitMinEnergy = 0.55f, HitMinAge = 0.67f, HitMaxAge = 0.79f;
    private const float NearDistance = 0.31f, LocateDistance = 3.8f, LocateEyeHeight = 1.35f;
    private static readonly Vector2I FrameSize = new(1920, 1080);
    private readonly List<string> _inputs = ["sample,wave_seconds,events_sha256,positive_energy_texels"];
    private readonly List<string> _coverage =
        ["sample,wave_seconds,changed,total,fraction,left,top,right_exclusive,bottom_exclusive,touches_all_edges,full_screen"];
    private readonly Camera3D _eye = new();
    private readonly record struct Impact(CoastalImpactCell Cell, Color Event);
    private WatchStation _world;
    private Surf _surf;
    private Ocean _water;
    private ShaderMaterial _waves;
    private Transform3D _close, _island;
    private float _closeFov, _maxCloseCoverage;
    private int _maxIslandPixels;
    private int _fullScreenSamples;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The storm replay requires a graphics device.");
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(Output));
        SetUpIsland();
        try
        {
            var hit = await LocateBreakingCrest();
            Freeze(true);
            Root.Size = FrameSize;
            await Settle();
            await FrameCloseShot(hit);
            if (OS.GetCmdlineUserArgs().Contains("--framing-only")) await CheckFraming();
            else await Replay();
            RequireCoverage();
        }
        finally
        {
            Freeze(false);
            await ReleaseIsland();
        }
        Quit();
    }

    private void SetUpIsland()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(512, 288);
        Root.Scaling3DScale = 1;
        Root.Msaa3D = Viewport.Msaa.Disabled;
        _world = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _world.InitialWeather = WatchStation.SeaState.Squall;
        Root.AddChild(_world);
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        _eye.Fov = 55;
        _eye.Near = 0.04f;
        _eye.LookAtFromPosition(_world.ToGlobal(new Vector3(-100, 86, 130)), _world.ToGlobal(new Vector3(-12, 13, 8)));
        _island = _eye.GlobalTransform;
        _water = _world.GetNode<Ocean>("Weather/Sea");
        _surf = _water.GetNode<Surf>("Surf");
        _waves = (ShaderMaterial)_water.MaterialOverride;
        if (_world.Clock.SetHour(15) != Error.Ok) throw new InvalidOperationException("Cannot lock afternoon light.");
        _world.Clock.SetProcess(false);
    }

    private float Clock => (float)_waves.GetShaderParameter("wave_clock");

    private async Task<Impact> LocateBreakingCrest()
    {
        for (int step = 0; step < MaxWait; step++)
        {
            await Frame();
            if (Clock < WarmupSeconds || step % 3 != 0) continue;
            using var history = _water.ImpactEvents.GetImage();
            Impact? strongest = null;
            foreach (var cell in _water.ImpactCells)
            {
                if (cell.Kind != CoastalImpactKind.Rock || cell.Position.LengthSquared() > 45f * 45f) continue;
                var texel = (Vector2I)(cell.Position + (Vector2)history.GetSize() * 0.5f).Floor();
                var hit = history.GetPixelv(texel);
                float age = Clock - hit.R;
                if (hit.B < HitMinEnergy || hit.B <= (strongest?.Event.B ?? 0) || age < HitMinAge || age > HitMaxAge) continue;
                strongest = new(cell, hit);
            }
            if (strongest.HasValue) return strongest.Value;
        }
        throw new InvalidOperationException($"No breaking rock crest after {MaxWait} frames.");
    }

    private async Task FrameCloseShot(Impact hit)
    {
        Vector3 launch = _water.ToGlobal(new Vector3(hit.Cell.Position.X, hit.Event.G, hit.Cell.Position.Y));
        Vector3 outward = _water.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        Vector3 target = launch + Vector3.Up * LocateEyeHeight;
        _eye.LookAtFromPosition(target + outward * LocateDistance, target);
        await Settle();
        var map = await CaptureFullCoverage(null);
        var visiblePatch = map.DensestPatch();
        Vector3 ray = _eye.ProjectRayNormal(visiblePatch);
        float distance = LocateDistance / -ray.Dot(_eye.GlobalBasis.Z);
        var focus = _eye.GlobalPosition + ray * distance;
        _eye.LookAtFromPosition(focus + outward * NearDistance, focus);
        await RefineCloseFraming();
        _closeFov = _eye.Fov;
        _close = _eye.GlobalTransform;
        GD.Print($"Storm replay rock {hit.Cell.Position}, energy {hit.Event.B:F3}, birth {hit.Event.R:F3}, " +
            $"at {Clock:F3}. Close eye {_close.Origin}, focus {focus}, locator coverage {map.Fraction:P2}.");
    }

    private async Task RefineCloseFraming()
    {
        const float MinimumFramingCoverage = 0.86f, NarrowFieldDegrees = 12;
        for (int iteration = 0; iteration < 5; iteration++)
        {
            var map = await CaptureFullCoverage(null);
            GD.Print($"Storm close framing iteration {iteration}, fov {_eye.Fov:F2}, occupancy {map.Fraction:P2}.");
            if (map.Fraction >= MinimumFramingCoverage) break;
            var visible = map.DensestPatch();
            var sample = _eye.ProjectPosition(visible, NearDistance);
            var center = _eye.ProjectPosition((Vector2)FrameSize * 0.5f, NearDistance);
            _eye.GlobalPosition += sample - center;
            _eye.Fov = Math.Max(NarrowFieldDegrees, _eye.Fov * 0.70f);
            await Settle();
        }
    }
    private async Task CheckFraming()
    {
        _eye.GlobalTransform = _close;
        await Settle();
        var close = await CaptureFullCoverage(Output + "close-locator");
        _eye.GlobalTransform = _island;
        _eye.Fov = 55;
        await Settle();
        var island = await CaptureFullCoverage(Output + "island-locator");
        RecordCloseCoverage(0, close);
        _maxIslandPixels = island.Changed;
        GD.Print($"Storm framing: close {close.Fraction:P2} ({close.Bounds}), island {island.Changed} pixels ({island.Bounds}).");
    }
    private async Task Replay()
    {
        using var timer = new ShoreStormTiming(_surf, _eye, Root);
        for (int sample = 0; sample < Samples; sample++)
        {
            float clock = Clock;
            RecordInput(sample, clock);
            await InspectCloseSample(sample);
            bool reverse = sample % 2 != 0;
            await MeasureShot(timer, sample, close: reverse);
            await MeasureShot(timer, sample, close: !reverse);
            if (Clock != clock) throw new InvalidOperationException("The storm advanced during the A/B pair.");
            if (sample + 1 < Samples) await NextSourceFrame(clock);
        }
        File.WriteAllLines(ProjectSettings.GlobalizePath(Output + "inputs.csv"), _inputs);
        File.WriteAllLines(ProjectSettings.GlobalizePath(Output + "coverage.csv"), _coverage);
        await timer.Finish(Output + "timing.csv");
    }

    private async Task InspectCloseSample(int sample)
    {
        SetShot(close: true);
        string prefix = Representative(sample) ? $"{Output}close-{sample:D2}" : null;
        var map = await CaptureFullCoverage(prefix);
        RecordCloseCoverage(sample, map);
        if (prefix == null) return;
        await SaveHalf(prefix);
        PrintCoverage("close", sample, map);
    }

    private void RecordCloseCoverage(int sample, ShoreStormReplayCoverage map)
    {
        var rect = map.Bounds;
        bool edges = rect.Position == Vector2I.Zero && rect.End == FrameSize;
        bool full = edges && map.Fraction >= FullScreenFraction;
        if (full) _fullScreenSamples++;
        _maxCloseCoverage = Math.Max(_maxCloseCoverage, map.Fraction);
        _coverage.Add(FormattableString.Invariant($"{sample},{Clock:F6},{map.Changed},{FrameSize.X * FrameSize.Y},{map.Fraction:F8},{rect.Position.X},{rect.Position.Y},{rect.End.X},{rect.End.Y},{(edges ? 1 : 0)},{(full ? 1 : 0)}"));
    }

    private static bool Representative(int sample) => sample % CaptureInterval == 0 || sample == Samples - 1;

    private async Task MeasureShot(ShoreStormTiming timer, int sample, bool close)
    {
        string scene = close ? "close" : "island";
        SetShot(close);
        await Frame();
        if (!close && Representative(sample)) await PhotographIsland(sample);
        await timer.Measure(scene, sample);
    }

    private void SetShot(bool close)
    {
        _eye.GlobalTransform = close ? _close : _island;
        _eye.Fov = close ? _closeFov : 55;
        _surf.Resolution = Surf.SprayResolution.Full;
        _surf.Show();
    }

    private async Task PhotographIsland(int sample)
    {
        string prefix = $"{Output}island-{sample:D2}";
        var map = await CaptureFullCoverage(prefix);
        await SaveHalf(prefix);
        _maxIslandPixels = Math.Max(_maxIslandPixels, map.Changed);
        PrintCoverage("island", sample, map);
    }

    private async Task SaveHalf(string prefix)
    {
        _surf.Resolution = Surf.SprayResolution.Half;
        await Settle();
        using var half = SdrReferenceCapture.Read(Root);
        Save(half, prefix + "-half.png");
        _surf.Resolution = Surf.SprayResolution.Full;
    }

    private void PrintCoverage(string scene, int sample, ShoreStormReplayCoverage map)
    {
        GD.Print($"STORM_COVERAGE scene={scene} sample={sample} clock={Clock:F4} " +
            $"changed={map.Changed}/{FrameSize.X * FrameSize.Y} fraction={map.Fraction:F6} bounds={map.Bounds}");
    }

    private async Task<ShoreStormReplayCoverage> CaptureFullCoverage(string prefix)
    {
        _surf.Resolution = Surf.SprayResolution.Full;
        _surf.Show();
        await Settle();
        using var full = SdrReferenceCapture.Read(Root);
        _surf.Hide();
        await Settle();
        using var bare = SdrReferenceCapture.Read(Root);
        _surf.Show();
        await Settle();
        using var restored = SdrReferenceCapture.Read(Root);
        if (full.GetSize() != FrameSize) throw new InvalidOperationException($"Expected {FrameSize}, captured {full.GetSize()}.");
        if (prefix != null) { Save(full, prefix + "-full.png"); Save(bare, prefix + "-off.png"); }
        return ShoreStormReplayCoverage.Measure(full, bare, restored);
    }

    private void RecordInput(int sample, float clock)
    {
        using var history = _water.ImpactEvents.GetImage();
        var digest = Convert.ToHexString(SHA256.HashData(history.GetData()));
        int active = 0;
        foreach (var cell in _water.ImpactCells)
        {
            var texel = (Vector2I)(cell.Position + (Vector2)history.GetSize() * 0.5f).Floor();
            if (history.GetPixelv(texel).B > 0) active++;
        }
        _inputs.Add(FormattableString.Invariant($"{sample},{clock:F6},{digest},{active}"));
    }

    private async Task NextSourceFrame(float previous)
    {
        // Both shots advance from the same observer, even when the measurement order alternates.
        _eye.GlobalTransform = _close;
        _eye.Fov = _closeFov;
        Freeze(false);
        await Frame();
        Freeze(true);
        if (Math.Abs(Clock - previous - 1f / FixedRate) > 0.002f)
            throw new InvalidOperationException($"Expected one {FixedRate} Hz source frame, found {Clock - previous:F6}s.");
    }

    private void Freeze(bool frozen)
    {
        Paused = frozen;
        Engine.TimeScale = frozen ? 0 : 1;
    }

    private static void Save(Image image, string path)
    {
        if (image.SavePng(path) != Error.Ok) throw new IOException($"Could not save {path}.");
    }

    private void RequireCoverage()
    {
        if (_fullScreenSamples == 0 || _maxIslandPixels < 30)
            throw new InvalidOperationException($"Full-frame crest/whole-island visibility not established: " +
                $"close peak {_maxCloseCoverage:P2}, island {_maxIslandPixels} changed pixels.");
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task Settle()
    {
        const int PublishedFrames = 4;
        for (int step = 0; step < PublishedFrames; step++) await Frame();
    }

    private async Task ReleaseIsland()
    {
        foreach (AudioStreamPlayer3D voice in _world.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _world.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _world.QueueFree();
        await ToSignal(_world, Node.SignalName.TreeExited);
        ulong drain = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        while (Time.GetTicksMsec() < drain) await ToSignal(this, SignalName.ProcessFrame);
    }
}
