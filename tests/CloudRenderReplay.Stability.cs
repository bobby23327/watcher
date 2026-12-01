using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

public partial class CloudRenderReplay
{
    private enum StabilityCase { Frozen, CameraCut, Zoom, RainOcclusion, ViewportEdges }
    private const int FrozenSamples = 9;
    private const int FrozenDarkWarmup = 32;
    private const int FrozenFlashWarmup = 24;
    private const int TransitionFrames = 5;
    private const int ZoomFrames = 24;
    private const float ZoomEndFov = 46f;
    private const float FrozenFlashEnergy = 0.72f;
    private const float VisibleLumaChange = 0.01f;
    private const float NearRainPanelMeters = 20f;
    private const float FarRainPanelMeters = 300f;
    private const float HeavyRainMmPerHour = 56f;
    private const int ProbeStride = 6;
    private const int QuarterSkyPassMinimum = 4;
    private static readonly Rect2I PhaseProbeRegion = new(300, 150, 1320, 780);
    private static readonly Rect2I RainPanelRegion = new(860, 470, 200, 140);
    private static readonly Vector3 Rec709 = new(0.2126f, 0.7152f, 0.0722f);

    private sealed record LumaFrame(float[] Pixels, double Mean);
    private readonly record struct LumaDelta(double Mad, float Max, double PercentOverOneHundredth);
    private readonly record struct StabilitySample(string Case, int Frame, int Width, int Height,
        double Mean, LumaDelta Step, LumaDelta FromFirst, LumaDelta Reference);
    private readonly record struct TraceCounts(int Full, int Checkerboard);
    private readonly List<StabilitySample> _stabilitySamples = new();
    private TraceCounts? _zoomTraces;

    private async Task CaptureStability(string[] args)
    {
        _rails.Visible = false;
        foreach (var test in SelectCases<StabilityCase>(args))
        {
            switch (test)
            {
                case StabilityCase.Frozen: await CaptureFrozenSky(); break;
                case StabilityCase.CameraCut: await CaptureCutTransition(); break;
                case StabilityCase.Zoom: await CaptureContinuousZoom(); break;
                case StabilityCase.RainOcclusion: await CaptureRainOcclusion(); break;
                case StabilityCase.ViewportEdges: await CaptureViewportEdges(); break;
                default: throw new ArgumentOutOfRangeException(nameof(test));
            }
            SaveStability();
        }
    }

    private void SaveStability()
    {
        var report = new { samples = _stabilitySamples, zoomTraces = _zoomTraces };
        File.WriteAllText(Path.Combine(_output, "stability.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void ConfigureFrozenWall()
    {
        ConfigureWeather(Shot.WallOverlapPulse);
        Pose(Shot.WallOverlapPulse, 0);
        var sky = _air.Clouds;
        sky.SetShaderParameter("storm_flash_count", 0);
        sky.SetShaderParameter("lightning", 0f);
        _clouds.Invalidate();
    }

    private async Task CaptureFrozenSky()
    {
        ConfigureFrozenWall();
        var sky = _air.Clouds;
        await WaitFrames(FrozenDarkWarmup);
        var dark = await CaptureFrozenPeriod("FrozenNoFlash");
        await CaptureFlashCycle("FrozenPrimaryFlash", dark, active => sky.SetShaderParameter("lightning", active ? FrozenFlashEnergy : 0f));
        await CaptureFlashCycle("FrozenSecondaryFlash", dark, active => sky.SetShaderParameter("storm_flash_count", active ? 1 : 0));
    }

    private async Task CaptureFlashCycle(string label, LumaFrame dark, Action<bool> setFlash)
    {
        setFlash(true);
        var onset = await CaptureLuminance(PhaseProbeRegion);
        await WaitFrames(FrozenFlashWarmup);
        var lit = await CaptureFrozenPeriod(label, dark);
        RecordStability(label + "Onset", 0, onset, dark, dark, lit);
        setFlash(false);
        var release = await CaptureLuminance(PhaseProbeRegion);
        RecordStability(label + "Release", 0, release, lit, lit, dark);
        await WaitFrames(FrozenFlashWarmup);
    }

    private async Task<LumaFrame> CaptureFrozenPeriod(string label, LumaFrame reference = null)
    {
        var first = await CaptureLuminance(PhaseProbeRegion, ProbeStride, label);
        var previous = first;
        for (int frame = 1; frame <= FrozenSamples; frame++)
        {
            var current = await CaptureLuminance(PhaseProbeRegion);
            RecordStability(label, frame, current, previous, first, reference ?? first);
            previous = current;
        }
        return first;
    }

    private async Task CaptureCutTransition()
    {
        await Prepare(Shot.CameraCut);
        var source = await CaptureLuminance(PhaseProbeRegion, ProbeStride, "CameraCut-source");
        Pose(Shot.CameraCut, 1);
        var transition = new LumaFrame[TransitionFrames];
        for (int frame = 0; frame < transition.Length; frame++)
            transition[frame] = await CaptureLuminance(PhaseProbeRegion, ProbeStride, $"CameraCut-{frame}");
        _clouds.Invalidate();
        await WaitFrames(WarmupFrames);
        var target = await CaptureLuminance(PhaseProbeRegion, ProbeStride, "CameraCut-target");
        for (int frame = 0; frame < transition.Length; frame++)
            RecordStability(nameof(StabilityCase.CameraCut), frame, transition[frame], frame == 0 ? source : transition[frame - 1], transition[0], target);
        RecordStability("CameraCutControl", 0, target, source, source, source);
    }

    private async Task CaptureContinuousZoom()
    {
        await Prepare(Shot.FairDeck);
        var start = await CaptureLuminance(PhaseProbeRegion, ProbeStride, "Zoom-source");
        var motion = await CaptureZoomMotion();
        for (int frame = 0; frame < motion.Length; frame++)
        {
            _camera.Fov = ZoomFov(frame);
            _clouds.Invalidate();
            await WaitFrames(ImageSettleFrames);
            var target = await CaptureLuminance(PhaseProbeRegion, ProbeStride, frame == motion.Length - 1 ? "Zoom-target" : null);
            RecordStability(nameof(StabilityCase.Zoom), frame, motion[frame], frame == 0 ? start : motion[frame - 1], start, target);
        }
    }

    private async Task<LumaFrame[]> CaptureZoomMotion()
    {
        var motion = new LumaFrame[ZoomFrames];
        var initial = _clouds.TraceModes;
        _clouds.CountTraceModes = true;
        try
        {
            for (int frame = 0; frame < motion.Length; frame++)
            {
                _camera.Fov = ZoomFov(frame);
                motion[frame] = await CaptureLuminance(PhaseProbeRegion, ProbeStride, frame == motion.Length - 1 ? "Zoom-moving" : null);
            }
        }
        finally { _clouds.CountTraceModes = false; }
        var final = _clouds.TraceModes;
        _zoomTraces = new(final.Full - initial.Full, final.Checkerboard - initial.Checkerboard);
        return motion;
    }

    private static float ZoomFov(int frame)
    {
        float ratio = (frame + 1f) / ZoomFrames;
        float eased = 0.5f - 0.5f * Mathf.Cos(Mathf.Pi * ratio);
        // Interpolate focal scale to bound per-frame reprojection even at the narrow end of the zoom.
        float start = 1f / Mathf.Tan(Mathf.DegToRad(CameraFov * 0.5f));
        float end = 1f / Mathf.Tan(Mathf.DegToRad(ZoomEndFov * 0.5f));
        return Mathf.RadToDeg(2f * Mathf.Atan(1f / Mathf.Lerp(start, end, eased)));
    }

    private async Task CaptureRainOcclusion()
    {
        ConfigureWeather(Shot.FairDeck);
        Pose(Shot.FairDeck, 0);
        _camera.LookAtFromPosition(ShoreEye, ShoreEye + new Vector3(0f, 0.03f, -1f), Vector3.Up);
        _camera.ForceUpdateTransform();
        var panel = new MeshInstance3D { Mesh = new QuadMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Black } };
        _camera.AddChild(panel);
        var publisher = new RainFieldMaterials();
        publisher.Bind(_air.Clouds);
        try { await CompareRainDepths(panel, publisher); }
        finally
        {
            publisher.Clear();
            panel.QueueFree();
        }
    }

    private async Task CompareRainDepths(MeshInstance3D panel, RainFieldMaterials publisher)
    {
        SetRainRate(publisher, 0f);
        var dryNear = await CaptureRainPanel(panel, NearRainPanelMeters, "RainNear-dry");
        var dryFar = await CaptureRainPanel(panel, FarRainPanelMeters, "RainFar-dry");
        SetRainRate(publisher, HeavyRainMmPerHour);
        var wetFar = await CaptureRainPanel(panel, FarRainPanelMeters, "RainFar-wet");
        RecordStability("RainFarControl", 0, wetFar, dryFar, dryFar, dryFar);
        PlaceRainPanel(panel, NearRainPanelMeters);
        LumaFrame previous = wetFar, first = null;
        for (int frame = 0; frame < TransitionFrames; frame++)
        {
            var wetNear = await CaptureLuminance(RainPanelRegion, ProbeStride, frame == 0 ? "RainNear-wet" : null);
            first ??= wetNear;
            RecordStability(nameof(StabilityCase.RainOcclusion), frame, wetNear, previous, first, dryNear);
            previous = wetNear;
        }
    }

    private static void SetRainRate(RainFieldMaterials publisher, float rainRate)
    {
        var field = new WeatherRainField();
        field.Begin(rainRate, default);
        publisher.Publish(field);
    }

    private async Task<LumaFrame> CaptureRainPanel(MeshInstance3D panel, float depth, string preview)
    {
        PlaceRainPanel(panel, depth);
        _clouds.Invalidate();
        await WaitFrames(ImageSettleFrames);
        return await CaptureLuminance(RainPanelRegion, ProbeStride, preview);
    }

    private static void PlaceRainPanel(MeshInstance3D panel, float depth)
    {
        // Keep the silhouette fixed so only the amount of rain in front of it changes.
        ((QuadMesh)panel.Mesh).Size = depth * new Vector2(0.55f, 0.45f);
        panel.Position = Vector3.Forward * depth;
        panel.ForceUpdateTransform();
    }

    private async Task CaptureViewportEdges()
    {
        var environment = _air.Environment;
        // Isolate the cloud grids from the screen-space mip chains and aspect-scaled froxel volume.
        environment.SsrEnabled = environment.SsaoEnabled = environment.VolumetricFogEnabled = false;
        ConfigureFrozenWall();
        var original = await CaptureViewport("ViewportOriginal", FrameSize, Camera3D.KeepAspectEnum.Height);
        await CaptureViewport("ViewportOdd", new(641, 361), Camera3D.KeepAspectEnum.Height);
        // Godot allocates the sky's native quarter-resolution attachments before invoking PostSky.
        await CaptureViewport("ViewportNarrowWidth", new(QuarterSkyPassMinimum, 361), Camera3D.KeepAspectEnum.Height);
        await CaptureViewport("ViewportNarrowHeight", new(641, QuarterSkyPassMinimum), Camera3D.KeepAspectEnum.Width);
        await CaptureViewport("ViewportRestored", FrameSize, Camera3D.KeepAspectEnum.Height, original);
    }

    private async Task<LumaFrame> CaptureViewport(string label, Vector2I size, Camera3D.KeepAspectEnum aspect, LumaFrame restored = null)
    {
        _view.Size = size;
        _camera.KeepAspect = aspect;
        _camera.ForceUpdateTransform();
        var sky = _air.Clouds;
        var region = size == FrameSize ? PhaseProbeRegion : new Rect2I(Vector2I.Zero, size);
        int stride = size == FrameSize ? ProbeStride : 1;
        sky.SetShaderParameter("lightning", 0f);
        await WaitFrames(ImageSettleFrames);
        var dark = await CaptureLuminance(region, stride);
        sky.SetShaderParameter("lightning", FrozenFlashEnergy);
        await WaitFrames(FrozenFlashWarmup);
        bool savePreview = size.X > QuarterSkyPassMinimum && size.Y > QuarterSkyPassMinimum;
        var lit = await CaptureLuminance(region, stride, savePreview ? label : null);
        RecordStability(label + "Flash", 0, lit, dark, dark, dark);
        var previous = lit;
        for (int frame = 0; frame < TransitionFrames; frame++)
        {
            var current = await CaptureLuminance(region, stride);
            RecordStability(label, frame, current, previous, lit, restored ?? lit);
            previous = current;
        }
        return lit;
    }

    private async Task<LumaFrame> CaptureLuminance(Rect2I region, int stride = ProbeStride, string preview = null)
    {
        await DrawFrame();
        using var image = ReadLinearImage();
        var result = ReadLuminance(image, region, stride);
        if (preview != null) WritePreview(image, Path.Combine(_output, preview + ".png"));
        return result;
    }

    private static LumaFrame ReadLuminance(Image image, Rect2I region, int stride)
    {
        if (!new Rect2I(Vector2I.Zero, image.GetSize()).Encloses(region) || !region.HasArea() || stride < 1)
            throw new ArgumentException($"Invalid luminance samples {region}, stride {stride}, for {image.GetSize()}.");
        var pixels = new float[((region.Size.X + stride - 1) / stride) * ((region.Size.Y + stride - 1) / stride)];
        double total = 0.0;
        int index = 0;
        for (int y = region.Position.Y; y < region.End.Y; y += stride)
        for (int x = region.Position.X; x < region.End.X; x += stride)
        {
            var color = image.GetPixel(x, y);
            float luma = new Vector3(color.R, color.G, color.B).Dot(Rec709);
            if (!float.IsFinite(luma)) throw new InvalidOperationException($"Nonfinite cloud luminance at {x},{y}.");
            pixels[index++] = luma;
            total += luma;
        }
        return new(pixels, total / pixels.Length);
    }

    private void RecordStability(string label, int frame, LumaFrame current, LumaFrame previous, LumaFrame first, LumaFrame reference)
    {
        var step = Difference(previous, current);
        var vsFirst = Difference(first, current);
        var target = Difference(reference, current);
        _stabilitySamples.Add(new(label, frame, _view.Size.X, _view.Size.Y, current.Mean, step, vsFirst, target));
        GD.Print(FormattableString.Invariant($"{label} frame={frame} MAD={step.Mad:F7} max={step.Max:F6} pct>0.01={step.PercentOverOneHundredth:F3} vs_first={vsFirst.Mad:F7} ref={target.Mad:F7}"));
    }

    private static LumaDelta Difference(LumaFrame before, LumaFrame after)
    {
        if (before.Pixels.Length != after.Pixels.Length) throw new ArgumentException("Luminance samples require matching regions.");
        double total = 0.0;
        float maximum = 0f;
        int above = 0;
        for (int index = 0; index < before.Pixels.Length; index++)
        {
            float delta = Mathf.Abs(after.Pixels[index] - before.Pixels[index]);
            total += delta;
            maximum = Mathf.Max(maximum, delta);
            if (delta > VisibleLumaChange) above++;
        }
        return new(total / before.Pixels.Length, maximum, 100.0 * above / before.Pixels.Length);
    }
}
