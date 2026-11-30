using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class RainUpgradeReplay
{
    private sealed record Observation(
        int Frame, Phase Phase, double WallMs, double EnvironmentSeconds, double WaveSeconds, double SolarHour,
        float[] Eye, float[] Aim, float? FrontMeters, float LocalRainMmH, float AimedRainMmH,
        float WindMps, bool MidDrops, bool NearDrops, bool Sheltered, float? DoorOpening, Workload Work);

    private readonly record struct Workload(ulong PhysicsSteps, int FullCloudTraces, int CheckerboardCloudTraces,
        int StaticCoverRepaints, int MovingCoverRepaints)
    {
        public static Workload operator -(Workload current, Workload last) => new(current.PhysicsSteps - last.PhysicsSteps,
            current.FullCloudTraces - last.FullCloudTraces, current.CheckerboardCloudTraces - last.CheckerboardCloudTraces,
            Math.Max(0, current.StaticCoverRepaints - last.StaticCoverRepaints),
            Math.Max(0, current.MovingCoverRepaints - last.MovingCoverRepaints));
    }

    private sealed record Region(string Name, float[] Rect, double MeanLuma, double LumaDeviation);
    private sealed record Photo(int Frame, string FileName, string LinearHdr, Region[] Regions, double RelativeHorizonContrast);
    private readonly List<Photo> _photos = [];
    private string _activeFeatures;
    private Workload _lastWorkload;
    private static readonly JsonSerializerOptions EvidenceFormat = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) }
    };
    private static readonly (string Name, Rect2 Rect)[] Regions =
    [
        ("horizon", new(0.39f, 0.37f, 0.22f, 0.15f)),
        ("left_horizon", new(0.10f, 0.37f, 0.22f, 0.15f)),
        ("right_horizon", new(0.68f, 0.37f, 0.22f, 0.15f)),
        ("lower_center", new(0.39f, 0.55f, 0.22f, 0.18f))
    ];

    private void CheckFeatures()
    {
        const string Property = "ActiveRainUpgrade";
        var config = typeof(Weather).GetProperty(Property, BindingFlags.Instance | BindingFlags.NonPublic);
        string expected = _options.Features switch
        {
            "off" => "Off", "sun" => "SolarStreaks", "field" => "SharedField", "porch" => "PorchWetness", "all" => "All",
            _ => throw new ArgumentOutOfRangeException(nameof(_options.Features))
        };
        _activeFeatures = config == null ? "Off" : config.GetValue(Weather)?.ToString()
            ?? throw new InvalidOperationException($"{Property} did not report active features.");
        Require(_activeFeatures == expected,
            $"Requested rain-upgrade={_options.Features}, expected {expected}, observed {_activeFeatures} via {config?.Name ?? "the unchanged baseline"}.");
    }

    private Observation Observe(int index, Pose pose, TimeSpan elapsed, double start)
    {
        var eye = _eye.GlobalPosition;
        var air = Weather.SampleAt(eye);
        var workload = ReadWorkload();
        var work = workload - _lastWorkload;
        _lastWorkload = workload;
        return new(index, pose.Phase, elapsed.TotalMilliseconds, Clock.PlaybackSeconds - start, Weather.Sea.VoyageWaveTime,
            Clock.Daylight.Hour, Point(eye + OriginOffset()), Point(pose.Look + OriginOffset()), pose.FrontMeters,
            air.RainRate, Weather.RainRateAt(pose.RainProbe), air.WindSpeed, Weather.Rain.Emitting,
            _nearDrops.Emitting, Station.Exposure.Sample(eye).Sheltered, _door?.Opening, work);
    }

    private Workload ReadWorkload()
    {
        var cover = Weather.Rain.CoverCaptureRequests;
        var clouds = _cloudTrace.TraceModes;
        return new(Engine.GetPhysicsFrames(), clouds.Full, clouds.Checkerboard, cover.Static, cover.Moving);
    }

    private Vector3 OriginOffset() => new(Voyage.Origin.X, 0f, Voyage.Origin.Y);
    private static float[] Point(Vector3 vector) => [vector.X, vector.Y, vector.Z];

    private void ValidateFrames(Observation[] frames)
    {
        CheckDisplay();
        Require(frames.All(row => row.WallMs > 0 && row.SolarHour == LightingHour), "A frame lost timing or frozen daylight.");
        if (IsSeaRoute) CheckSeaExposure(frames);
        if (_options.Route == RainUpgradeReplayRoute.Zero)
        {
            Require(frames.Any(row => row.Phase == Phase.Uniform && row.LocalRainMmH == WatchRainMmH && row.NearDrops && row.MidDrops),
                "The zero-rate control never exercised uniform near and mid rain.");
            Require(frames.Where(row => row.Phase == Phase.RainStopped).All(IsDry),
                "The scene still showed active drop emission or local rain after rain was set to zero.");
        }
        if (_options.Route == RainUpgradeReplayRoute.WatchDoor)
            Require(frames.Any(row => row.DoorOpening < 0.01f) && frames.Any(row => row.DoorOpening > 0.99f),
                "The WATCH door did not exercise both panel endpoints.");
    }

    private static bool IsDry(Observation row) => row.LocalRainMmH == 0 && !row.MidDrops && !row.NearDrops;

    private static void CheckSeaExposure(Observation[] frames)
    {
        var look = frames.Where(row => row.Phase == Phase.Look).ToArray();
        float aimed = look.Max(row => row.AimedRainMmH), local = look.Max(row => row.LocalRainMmH);
        Require(look.All(row => row.FrontMeters == FarRainMeters && IsDry(row)) && aimed > 0f,
            $"The 800 m look needs dry eye air and visible-direction rain. Local {local:F3}, aimed {aimed:F3} mm/h, " +
            $"mid {look.Count(row => row.MidDrops)}, near {look.Count(row => row.NearDrops)} active frames of {look.Length}.");
        Require(frames.Where(row => row.Phase == Phase.Yaw).All(IsDry), "The quick yaw left the dry side.");
        Require(frames.Any(row => row.Phase == Phase.Inside && row.LocalRainMmH > 0 && row.MidDrops && row.NearDrops),
            "The approach never reached visibly emitting near and mid rain.");
    }

    private static bool ShouldSaveFrame(int frame, int count, Phase phase)
    {
        const int OverviewSegments = 16, YawSegments = 120;
        int divisor = phase == Phase.Yaw ? YawSegments : OverviewSegments;
        return frame == count - 1 || frame % Math.Max(1, count / divisor) == 0;
    }

    private void SaveFrame(Observation row, bool linear)
    {
        string filename = FormattableString.Invariant($"frame-{row.Frame:D4}.png");
        using var image = SdrReferenceCapture.Read(Root);
        Require(image.GetSize() == _options.Size, "The rain image lost its native extent.");
        if (image.SavePng(OutputPath(filename)) != Error.Ok) throw new IOException($"Cannot save {filename}.");
        string hdrName = linear ? Path.ChangeExtension(filename, ".exr") : null;
        if (linear) _cameraProbe.Save(OutputPath(hdrName));
        Region[] regions = Regions.Select(region => ReadRegion(image, region.Name, region.Rect)).ToArray();
        double reference = (regions[1].MeanLuma + regions[2].MeanLuma) / 2d;
        double contrast = reference > 0 ? (regions[0].MeanLuma - reference) / reference : 0;
        _photos.Add(new(row.Frame, filename, hdrName, regions, contrast));
    }

    private static Region ReadRegion(Image image, string name, Rect2 area)
    {
        const int AxisSamples = 48;
        double sum = 0, sumSquared = 0;
        Vector2 size = image.GetSize();
        for (int y = 0; y < AxisSamples; y++)
        {
            for (int x = 0; x < AxisSamples; x++)
            {
                var uv = area.Position + area.Size * (new Vector2(x + 0.5f, y + 0.5f) / AxisSamples);
                double luma = image.GetPixelv((Vector2I)(size * uv)).Luminance;
                sum += luma;
                sumSquared += luma * luma;
            }
        }
        int count = AxisSamples * AxisSamples;
        double mean = sum / count;
        return new(name, [area.Position.X, area.Position.Y, area.Size.X, area.Size.Y], mean,
            Math.Sqrt(Math.Max(0, sumSquared / count - mean * mean)));
    }

    private void WriteEvidence(Observation[] frames, RainUpgradeGpuTrace.Result gpu, long start, long end)
    {
        var surf = Weather.Sea.GetNode<Surf>("Surf");
        var quality = RenderQuality.Current(Root, surf, Station.BeaconSignal);
        var phases = frames.GroupBy(row => row.Phase).Select(group => new
        {
            phase = group.Key, frames = group.Count(), dry = group.Count(IsDry),
            duration_ms = group.Sum(row => row.WallMs), first = group.First().Frame, last = group.Last().Frame,
            simulation_duration_ms = _options.Mode == RainUpgradeReplayMode.Wall ? (double?)null :
                1000d * group.Count() / SimulationFps
        });
        var metadata = new
        {
            schema_version = 1, scene = _game.SceneFilePath, _options.Route, _options.Mode, _options.Features, active_features = _activeFeatures,
            _options.Revision, width = _options.Size.X, height = _options.Size.Y, msaa = Root.Msaa3D, scale = Root.Scaling3DScale,
            engine = Engine.GetVersionInfo()["string"].AsString(), driver = RenderingServer.GetCurrentRenderingDriverName().ToString(),
            adapter = RenderingServer.GetVideoAdapterName(), device_api = RenderingServer.GetVideoAdapterApiVersion(),
            debug = OS.IsDebugBuild(), fixed_fps = _options.Mode == RainUpgradeReplayMode.Wall ? (int?)null : SimulationFps,
            _options.WarmupFrames, rate = Clock.RateMultiplier, seed = Weather.WeatherSeed, hour = Clock.Daylight.Hour,
            preset = Weather.Preset, process = Weather.CurrentProcess?.DisplayName, paint = _game.Paint.PaintEnabled,
            hdr_2d = Root.UseHdr2D, fog = Weather.Atmosphere.Environment.VolumetricFogEnabled, quality.ShoreSpray,
            capture_unix_ms = new[] { start, end }, phases, frames, photos = _photos, gpu
        };
        WriteFramesCsv(frames, gpu);
        File.WriteAllText(OutputPath("replay.json"), JsonSerializer.Serialize(metadata, EvidenceFormat));
        GD.Print($"Rain replay {_options.Route}/{_options.Mode}/{_options.Features} captured {frames.Length} frames in {_options.Output}.");
    }

    private void WriteFramesCsv(Observation[] frames, RainUpgradeGpuTrace.Result gpu)
    {
        using var csv = File.CreateText(OutputPath("frames.csv"));
        csv.WriteLine("frame,phase,wall_ms,gpu_ms,root_gpu_ms,physics_steps,cloud_full,cloud_checkerboard," +
            "cover_static,cover_moving,eye_x,eye_y,eye_z,front_m,local_mm_h,aimed_mm_h,near_drops,mid_drops,environment_s,wave_s");
        var hardwareFrames = gpu?.Frames.ToDictionary(row => row.Frame);
        foreach (var row in frames)
        {
            var work = row.Work;
            var timing = hardwareFrames?.GetValueOrDefault(row.Frame);
            csv.WriteLine(FormattableString.Invariant(
                $"{row.Frame},{row.Phase},{row.WallMs},{timing?.TotalMs},{timing?.RootMs},{work.PhysicsSteps},{work.FullCloudTraces},{work.CheckerboardCloudTraces},{work.StaticCoverRepaints},{work.MovingCoverRepaints},{row.Eye[0]},{row.Eye[1]},{row.Eye[2]},{row.FrontMeters},{row.LocalRainMmH},{row.AimedRainMmH},{row.NearDrops},{row.MidDrops},{row.EnvironmentSeconds},{row.WaveSeconds}"));
        }
    }
}
