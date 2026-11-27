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
    private const float LocateDistance = 12f, LocateEyeHeight = 2.6f, IslandFov = 55f;
    private static readonly Vector2I FrameSize = OS.GetCmdlineUserArgs().Contains("--1440p") ? new(2560, 1440) : new(1920, 1080);
    private readonly List<string> _inputs = ["sample,wave_seconds,events_sha256,positive_energy_texels"];
    private readonly List<string> _coverage =
        ["sample,wave_seconds,changed,total,fraction,left,top,right_exclusive,bottom_exclusive,touches_all_edges,full_screen"];
    private readonly Camera3D _eye = new() { PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
    private readonly SubViewport _source = new() { OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
    private WatchStation _world;
    private Surf _surf;
    private Ocean _water;
    private ShaderMaterial _waves;
    private Transform3D _close, _island;
    private float _closeSize, _maxCloseCoverage;
    private Vector2 _closeOffset;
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
            _source.Size = FrameSize;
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
        // The native display can be occluded or resized while collecting the paired depth snapshots.
        _source.Size = Root.Size;
        _source.Scaling3DScale = 1;
        _source.Msaa3D = Viewport.Msaa.Disabled;
        Root.AddChild(_source);
        _world = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _world.InitialWeather = WatchStation.SeaState.Squall;
        _source.AddChild(_world);
        _source.AddChild(_eye);
        _eye.MakeCurrent();
        _eye.Fov = IslandFov;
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

    private async Task<ShoreStormBreaker> LocateBreakingCrest()
    {
        var material = (ShaderMaterial)_surf.MaterialOverride;
        var history = (Texture2D)material.GetShaderParameter("coastal_spray_history");
        for (int step = 0; step < MaxWait; step++)
        {
            await Frame();
            if (Clock < WarmupSeconds || step % 3 != 0) continue;
            var strongest = ShoreStormBreaker.Find(history, _water.ImpactCells, Clock);
            if (strongest.HasValue) return strongest.Value;
        }
        throw new InvalidOperationException($"No breaking rock crest after {MaxWait} frames.");
    }

    private async Task FrameCloseShot(ShoreStormBreaker hit)
    {
        Vector3 launch = _water.ToGlobal(new Vector3(hit.Cell.Position.X, hit.Event.G, hit.Cell.Position.Y));
        Vector3 outward = _water.GlobalBasis * new Vector3(hit.Cell.Outward.X, 0, hit.Cell.Outward.Y);
        Vector3 target = launch + outward * 2 + Vector3.Up * LocateEyeHeight;
        var tangent = Vector3.Up.Cross(outward);
        _eye.LookAtFromPosition(target + outward * LocateDistance + tangent * 6f + Vector3.Up * 2f, target);
        await Settle();
        var native = await CaptureFullCoverage(null, bodyOnly: true);
        bool hasBody = native.Changed > 0;
        await RefineCloseFraming(hasBody ? native : await CaptureFullCoverage(null), hasBody);
        _closeSize = _eye.Size;
        _closeOffset = _eye.FrustumOffset;
        _close = _eye.GlobalTransform;
        GD.Print($"Storm replay rock {hit.Cell.Position}, energy {hit.Event.B:F3}, birth {hit.Event.R:F3}, " +
            $"at {Clock:F3}. Close eye {_close.Origin}, initial native coverage {native.Fraction:P2}.");
    }

    private async Task RefineCloseFraming(ShoreStormReplayCoverage map, bool bodyOnly)
    {
        const float MinimumFramingCoverage = 0.86f, CropScale = 0.57f;
        float height = 2 * _eye.Near * Mathf.Tan(Mathf.DegToRad(_eye.Fov) * 0.5f);
        Vector2 offset = Vector2.Zero;
        for (int iteration = 0; iteration < 10; iteration++)
        {
            var pixel = map.DensestPatch() - (Vector2)FrameSize * 0.5f;
            // An off-axis crop keeps exactly the original view rays and billboard orientation.
            offset += new Vector2(pixel.X, -pixel.Y) * (height / FrameSize.Y);
            height *= CropScale;
            _eye.SetFrustum(height, offset, _eye.Near, _eye.Far);
            await Settle();
            map = await CaptureFullCoverage(null, bodyOnly);
            if (map.Fraction >= MinimumFramingCoverage) break;
        }
    }

    private async Task CheckFraming()
    {
        SetShot(true);
        await Settle();
        var close = await CaptureFullCoverage(Output + "close-locator");
        SetShot(false);
        await Settle();
        var island = await CaptureFullCoverage(Output + "island-locator");
        RecordCloseCoverage(0, close);
        _maxIslandPixels = island.Changed;
        GD.Print($"Storm framing: close {close.Fraction:P2} ({close.Bounds}), island {island.Changed} pixels ({island.Bounds}).");
    }

    private async Task Replay()
    {
        // Register the compositor outside the draw notification that completed the locator.
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("Preparing the paired storm timing viewport.");
        using var timer = new ShoreStormTiming(_surf, _eye, _source);
        GD.Print($"Recording {Samples} paired storm frames at {FrameSize}.");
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
        if (close) _eye.SetFrustum(_closeSize, _closeOffset, _eye.Near, _eye.Far);
        else _eye.SetPerspective(IslandFov, _eye.Near, _eye.Far);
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
        using var half = SdrReferenceCapture.Read(_source);
        Save(half, prefix + "-half.png");
        _surf.Resolution = Surf.SprayResolution.Full;
    }

    private void PrintCoverage(string scene, int sample, ShoreStormReplayCoverage map)
    {
        GD.Print($"STORM_COVERAGE scene={scene} sample={sample} clock={Clock:F4} " +
            $"changed={map.Changed}/{FrameSize.X * FrameSize.Y} fraction={map.Fraction:F6} bounds={map.Bounds}");
    }

    private async Task<ShoreStormReplayCoverage> CaptureFullCoverage(string prefix, bool bodyOnly = false)
    {
        _surf.Resolution = Surf.SprayResolution.Full;
        _surf.Show();
        await Settle();
        using var full = SdrReferenceCapture.Read(_source);
        var crests = _surf.GetNode<MultiMeshInstance3D>("SurgeCrests").Multimesh;
        if (bodyOnly) crests.VisibleInstanceCount = 0;
        else _surf.Hide();
        await Settle();
        using var bare = SdrReferenceCapture.Read(_source);
        if (bodyOnly) crests.VisibleInstanceCount = -1;
        else _surf.Show();
        await Settle();
        using var restored = SdrReferenceCapture.Read(_source);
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
        SetShot(true);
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

internal readonly record struct ShoreStormBreaker(CoastalImpactCell Cell, Color Event)
{
    private const float SurveyRadiusM = 65f;
    internal const float MinimumDriveM = 1.25f, MinimumEnergy = 0.48f;
    internal const float FirstPhotoAgeS = 1.4f, LastPhotoAgeS = 2.6f;

    internal static ShoreStormBreaker? Find(Texture2D history, CoastalImpactCell[] cells, float clock,
        float firstAge = FirstPhotoAgeS, float lastAge = LastPhotoAgeS, float minDrive = MinimumDriveM,
        float maxDrive = float.PositiveInfinity, float minEnergy = MinimumEnergy)
    {
        using var image = history.GetImage();
        ShoreStormBreaker? best = null;
        foreach (var cell in cells)
        {
            if (cell.Kind != CoastalImpactKind.Rock || cell.Position.LengthSquared() > SurveyRadiusM * SurveyRadiusM) continue;
            var at = (Vector2I)(cell.Position + Vector2.One * CoastalImpactGpu.Side / 2f).Floor();
            for (int slot = 0; slot < CoastalImpactGpu.SpraySlots; slot++)
            {
                var pixel = at + Vector2I.Down * (slot * CoastalImpactGpu.SprayBands * CoastalImpactGpu.Side);
                var hit = image.GetPixelv(pixel);
                float age = clock - hit.R;
                if (hit.B < minEnergy || hit.A <= (best?.Event.A ?? minDrive) || hit.A > maxDrive || age < firstAge || age > lastAge) continue;
                best = new(cell, hit);
            }
        }
        return best;
    }
}
