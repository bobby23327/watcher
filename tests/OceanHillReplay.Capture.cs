using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class OceanHillReplay
{
    private static readonly OceanHillView[] GeometryViews = [OceanHillView.Full, OceanHillView.MacroOnly, OceanHillView.WavesOnly];
    private readonly record struct PupilDifference(float mean_code, float peak_code);

    private async Task CaptureReference(HillRoute route)
    {
        Vector4 before = Sea.SampleMacroHeightAndGradient(Local(route.Crest));
        Vector2 original = Voyage.Origin;
        var shots = new List<object>();
        var valley = await CaptureHelm("valley", route.Start, route.Forward, shots);
        float rebaseError = (before - Sea.SampleMacroHeightAndGradient(Local(route.Crest))).Length();
        var crest = await CaptureHelm("crest", route.Crest, route.Forward, shots);
        var coast = Voyage.Chart.Berths.Select(berth => new { name = berth.Id,
            h = Sea.SampleMacroHeightAndGradient(Local(Xz(berth.Boat))).X }).ToArray();
        await CaptureOverview(route, shots);
        Write("capture", new { shots, valley, crest, coast, rebase_error = rebaseError,
            origin_before = new[] { original.X, original.Y }, origin_after = new[] { Voyage.Origin.X, Voyage.Origin.Y } });
        Require(coast.All(p => Mathf.Abs(p.h) < 0.001f) && rebaseError < 0.002f, "Berth safety or chart continuity failed.");
        Require(valley.final_range_m < 0.5f * valley.target_range_m, $"The valley view did not obscure the lamp: {valley}.");
        Require(crest.final_range_m > 0.9f * crest.target_range_m, $"The ridge did not reopen the lamp sightline: {crest}.");
    }

    private async Task<DepthAtTarget> CaptureHelm(string label, Vector2 chart, Vector2 forward, List<object> shots)
    {
        SetView(OceanHillView.Full);
        await SettleAt(chart, forward);
        var sample = ReadHull(0);
        var published = Sea.SampleMacroHeightAndGradient(Local(chart));
        DepthAtTarget full = default;
        foreach (var view in GeometryViews)
        {
            SetView(view);
            await Frames(12);
            string name = $"helm-{label}-{view}";
            Picture(name);
            var depth = await CaptureDepth(Eye, Lamp);
            if (view == OceanHillView.Full) full = depth;
            shots.Add(new { file = name, mode = view.ToString(), full_sea_hull_state = sample, depth,
                cpu_sightline = TraceWater(Eye.GetCameraTransform().Origin, Lamp),
                water_skyline_deg = WaterSkyline(Eye.GetCameraTransform()), wave_seconds = Sea.VoyageWaveSeconds });
        }
        SetView(OceanHillView.Full);
        await Frames(4);
        Require((published - Sea.SampleMacroHeightAndGradient(Local(chart))).Length() < 0.001f && Sea.VoyageWaveSeconds == WavePhase,
            "Frozen water or the wave clock moved between reference modes.");
        shots.Add(new { lamp_test = label, light = await CompareLampPower(label) });
        return full;
    }

    private async Task CaptureOverview(HillRoute route, List<object> shots)
    {
        var target = (route.Start + route.Crest) * 0.5f;
        Vector2 starboard = route.Forward.Orthogonal();
        var camera = new Camera3D { Near = Eye.Near, Far = Eye.Far, Fov = 52f, CullMask = Eye.CullMask,
            Compositor = Eye.Compositor, Attributes = Eye.Attributes, Environment = Eye.Environment };
        Root.AddChild(camera);
        camera.MakeCurrent();
        Look(camera, target - route.Forward * 205f + starboard * 180f, 103f, target, 0);
        foreach (var view in Enum.GetValues<OceanHillView>())
        {
            SetView(view);
            await Frames(15);
            string name = $"overview-{view}";
            Picture(name);
            shots.Add(new { file = name, chart_eye = Point(ChartPoint(camera.GlobalPosition)), view = view.ToString() });
        }
        Look(camera, route.Crest - route.Forward * 620f + starboard * 165f, 36f, route.Crest, route.crest_m * 0.65f);
        await CaptureDistantRidge(camera, route, shots);
        SetView(OceanHillView.Full);
        Look(camera, target - route.Forward * 205f + starboard * 180f, 103f, target, 0);
        await CaptureWeather(route, shots);
        Eye.MakeCurrent();
        camera.QueueFree();
        await Draw();
    }

    private async Task CaptureWeather(HillRoute route, List<object> shots)
    {
        Sea.SetHillStrengthPreview(null);
        await CaptureWeatherCase("dry-calm", WeatherPreset.SeaBreeze, 0f, 0f, route, shots);
        await CaptureWeatherCase("rain-only", WeatherPreset.SeaBreeze, 0f, 60f, route, shots);
        await CaptureWeatherCase("dry-gale", WeatherPreset.SeaBreeze, 26f, 0f, route, shots);
        await CaptureWeatherCase("squall", WeatherPreset.Squall, 18f, 40f, route, shots);
        await CaptureWeatherCase("full", WeatherPreset.SeaBreeze, 26f, 60f, route, shots);
        await CaptureWeatherCase("dead-calm", WeatherPreset.DeadCalm, 0f, 0f, route, shots);
    }

    private async Task CaptureWeatherCase(string label, WeatherPreset preset, float wind, float rain, HillRoute route, List<object> shots)
    {
        Require(_game.Station.SetWeatherPreset(preset) == Error.Ok, $"Cannot install {preset}.");
        if (preset == WeatherPreset.SeaBreeze)
        {
            _game.Station.Ocean.SetWindOverride(AirConditions.DefaultBearing, wind);
            _game.Station.Ocean.SetRainOverride(rain);
        }
        Require(Clock.SetRateMultiplier(IslandClock.MaxRate) == Error.Ok, "Cannot accelerate weather settling.");
        double until = Clock.PlaybackSeconds + 72.0;
        while (Clock.PlaybackSeconds < until) await Draw();
        Require(Clock.SetRateMultiplier(0) == Error.Ok, "Cannot refreeze weather.");
        Clock.RestoreVoyageClock(LightHour, WavePhase);
        Sea.RestoreVoyageWaveTime(WavePhase);
        await Frames(12);
        string name = $"weather-{label}";
        Picture(name);
        float height = Sea.SampleMacroHeightAndGradient(Local(route.Crest)).X;
        float strength = Sea.HillWeatherStrength;
        shots.Add(new { file = name, preset = preset.ToString(), macro_crest_m = height, wind_m_s = wind,
            rain_mm_h = rain, hill_strength = strength, wave_seconds = Sea.VoyageWaveSeconds, island_hour = Clock.Hour });
        Require(Mathf.Abs(strength - RegionalSeaWeather.Target(wind, rain)) < 0.01f, $"Regional weather missed its hill target at {label}.");
        if (preset == WeatherPreset.DeadCalm) Require(Mathf.Abs(height) < 0.01f, "The uncanny calm retained offshore relief.");
        else Require(height > 0.1f, $"The {label} lost its background relief.");
    }

    private async Task CaptureDistantRidge(Camera3D camera, HillRoute route, List<object> shots)
    {
        Vector3 target = Voyage.LocalPosition(new(route.crest_x, route.crest_m * 0.65f, route.crest_z));
        var depths = new Dictionary<OceanHillView, DepthAtTarget>();
        foreach (var view in GeometryViews)
        {
            SetView(view);
            await Frames(16);
            string name = $"distant-{view}";
            Picture(name);
            var depth = await CaptureDepth(camera, target);
            depths.Add(view, depth);
            shots.Add(new { file = name, view = view.ToString(), depth,
                eye = Point(ChartPoint(camera.GlobalPosition)), aim = Point(ChartPoint(target)) });
        }
        var macro = depths[OceanHillView.MacroOnly];
        Require(macro.final_range_m < 1.12f * macro.target_range_m &&
            depths[OceanHillView.WavesOnly].final_range_m > macro.final_range_m + 15f,
            $"The mid-distance ridge was missing from the depth buffer: {macro} / {depths[OceanHillView.WavesOnly]}.");
    }

    private void Look(Camera3D camera, Vector2 chart, float height, Vector2 target, float targetHeight)
    {
        camera.LookAtFromPosition(Voyage.LocalPosition(new(chart.X, height, chart.Y)),
            Voyage.LocalPosition(new(target.X, targetHeight, target.Y)), Vector3.Up);
        camera.ResetPhysicsInterpolation();
        Sea.UpdateSurfaceObserver(camera);
    }

    private float[] WaterSkyline(Transform3D pose)
    {
        int[] bearings = [-60, -30, 0, 30, 60];
        var angles = new float[bearings.Length];
        for (int i = 0; i < bearings.Length; i++)
        {
            var heading = Xz(-pose.Basis.Z).Normalized().Rotated(Mathf.DegToRad(bearings[i]));
            float slope = float.NegativeInfinity;
            for (float range = 6f; range <= 800f; range += range < 160f ? 3f : 8f)
            {
                float height = Sea.SampleRenderedHeight(Xz(pose.Origin) + heading * range);
                slope = Mathf.Max(slope, (height - pose.Origin.Y) / range);
            }
            angles[i] = Mathf.RadToDeg(Mathf.Atan(slope));
        }
        return angles;
    }

    private async Task<object> CompareLampPower(string label)
    {
        Vector2I pupil = (Vector2I)Eye.UnprojectPosition(Lamp).Floor();
        _game.Station.BeaconPowered = false;
        await Frames(8);
        using var first = SdrReferenceCapture.Read(Root);
        await Frames(6);
        using var off = SdrReferenceCapture.Read(Root);
        _game.Station.BeaconPowered = true;
        await Frames(8);
        using var on = SdrReferenceCapture.Read(Root);
        var noise = PatchDifference(first, off, pupil);
        var change = PatchDifference(on, off, pupil);
        bool visible = change.peak_code > noise.peak_code + 3f;
        Require(visible == (label == "crest"), $"Unexpected lamp signal at {label}: {change}, noise {noise}.");
        return new { pupil_x = pupil.X, pupil_y = pupil.Y, noise,
            power_delta = change, chart_eye = Point(ChartPoint(Eye.GlobalPosition)), label };
    }

    private static PupilDifference PatchDifference(Image a, Image b, Vector2I pupil)
    {
        const int radius = 5;
        float sum = 0f, peak = 0f;
        for (int z = -radius; z <= radius; z++)
        for (int x = -radius; x <= radius; x++)
        {
            var delta = a.GetPixel(pupil.X + x, pupil.Y + z) - b.GetPixel(pupil.X + x, pupil.Y + z);
            float strength = Mathf.Max(Mathf.Abs(delta.R), Mathf.Max(Mathf.Abs(delta.G), Mathf.Abs(delta.B))) * 255f;
            sum += strength;
            peak = Mathf.Max(peak, strength);
        }
        return new(sum / ((radius * 2 + 1) * (radius * 2 + 1)), peak);
    }
}
