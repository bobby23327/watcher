using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Weather;

public partial class StormLightningTest : AsyncSceneTest
{
    private const double StrokeStep = 1.0 / 120.0;
    private const int CaptureWidth = 1280;
    private const int CaptureHeight = 720;
    private Weather _weather;
    private MaritimeLight _air;
    private OmniLight3D _groundLight;
    private SpotLight3D _cloudSpill;
    private MultiMeshInstance3D _channel;
    private Camera3D _eye;
    private Vector3 _dischargePosition;
    private int _discharges;
    private bool _capture;
    private float CloudFlash => _air.Clouds.GetShaderParameter("lightning").AsSingle();

    protected override async Task RunTest()
    {
        _capture = Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--capture-lightning");
        foreach (int fps in new[] { 15, 30, 60 }) VerifyEnvelope(fps, 1);
        VerifyEnvelope(30, 20);
        VerifyStationRelativeStrike();
        VerifyShelfPlacement();
        VerifyDoubledBaseFrequencyAndCooldown();
        SetUpWeather();
        _weather._Process(60);
        Require(_discharges == 0, "A fair-weather minute produced a discharge.");
        _weather.TransitionSeconds = 0.1f;
        _weather.SelectPreset(WeatherPreset.Squall);
        await ToSignal(CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
        Paused = true;
        await VerifyOffshoreStrike();
        VerifySwitchOff();
        await VerifyFarCell(WeatherPreset.Thundershower);
        await VerifyFarCell(WeatherPreset.Supercell);
        VerifyStationCooldownAndEscalation();
        GD.Print("Storm lightning passed for offshore strokes, cloud discharge, doubled base rate, escalation cap, cooldown, pause and clearing.");
        Quit();
    }

    private void SetUpWeather()
    {
        if (_capture && RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The lightning capture requires Forward+.");
        _eye = new Camera3D { Far = 2400, Fov = 66, Position = new Vector3(0, 32, 90) };
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        if (_capture)
        {
            Root.HdrOutputRequested = false;
            Root.Size = new Vector2I(CaptureWidth, CaptureHeight);
            var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
            Root.AddChild(station);
            _weather = station.Ocean;
        }
        else
        {
            _weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
            Root.AddChild(_weather);
        }
        _weather.SetProcess(false);
        _weather.Clock.SetProcess(false);
        Require(_weather.Clock.SetHour(20.5) == Error.Ok, "Cannot set the evening observation hour.");
        _air = _weather.GetNode<MaritimeLight>("MaritimeAir");
        _channel = _air.GetNode<MultiMeshInstance3D>("LightningChannel");
        _groundLight = _air.GetNode<OmniLight3D>("ChannelLight");
        _cloudSpill = _air.GetNode<SpotLight3D>("CloudDischargeSpill");
        _weather.LightningDischarged += OnDischarge;
    }

    private void OnDischarge(Vector3 position, int seed)
    {
        _dischargePosition = position;
        _discharges++;
    }

    private void WaitForDischarge(double maxSeconds = 30d)
    {
        int before = _discharges;
        int steps = (int)Math.Ceiling(maxSeconds / 0.05d);
        for (int i = 0; i < steps && _discharges == before; i++)
            _weather._Process(0.05);
        Require(_discharges == before + 1, $"No single discharge in {maxSeconds:F0} simulated seconds of {_weather.Preset}.");
    }

    private async Task VerifyOffshoreStrike()
    {
        WaitForDischarge();
        var xz = new Vector2(_dischargePosition.X, _dischargePosition.Z);
        Require(xz.Length() is > 100 and < 1300, $"Near strike beyond the offshore shelf: {_dischargePosition}.");
        Require(Mathf.Abs(_weather.SampleHeight(xz) - _dischargePosition.Y) < 0.2f,
            $"Discharge missed the sea surface at {_dischargePosition}.");
        if (_capture) FrameStrike(xz.Normalized());
        await FollowReturnStrokes();
    }

    private async Task FollowReturnStrokes()
    {
        Image bright = null;
        float peak = 0, previous = 0;
        bool falling = false, restrike = false;
        Transform3D[] path = null;
        for (int tick = 0; tick < 150; tick++)
        {
            _weather._Process(StrokeStep);
            float light = _groundLight.LightEnergy;
            if (light > 0 && _channel.Visible)
            {
                if (_capture && path == null) await WaitForChannelGeometry();
                path = CheckGeometry(path);
            }
            if (light > peak && _channel.Visible)
            {
                Require(CloudFlash > 0 && _air.Flash.Visible && !_cloudSpill.Visible,
                    "A sea return stroke must use the exposed channel and sheet light.");
                if (peak == 0) VerifyPause();
                if (_capture) bright = await CaptureFrame(bright);
                peak = light;
            }
            falling |= peak > 0 && light < 0.60f * peak;
            restrike |= falling && light > 0.16f * peak && light > previous;
            previous = light;
        }
        Require(path != null && restrike && _discharges == 1, "The near strike lacked distinct return strokes on one path.");
        RequireDark();
        using (bright) if (_capture) await CheckCapture(bright, "offshore", 0.01f);
    }

    private async Task WaitForChannelGeometry()
    {
        // The first GPU readback may still contain the zero-filled allocation.
        for (int frame = 0; frame < 12; frame++)
        {
            if (_channel.Multimesh.GetInstanceTransform(0).Basis.X.LengthSquared() > 0.01f) return;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        throw new InvalidOperationException("The first rendered lightning segment never reached the MultiMesh.");
    }

    private Transform3D[] CheckGeometry(Transform3D[] first)
    {
        var mesh = _channel.Multimesh;
        Require(mesh.VisibleInstanceCount > 20, "The offshore channel lost its segmented geometry.");
        if (first == null)
        {
            first = new Transform3D[mesh.VisibleInstanceCount];
            for (int i = 0; i < first.Length; i++) first[i] = mesh.GetInstanceTransform(i);
            return first;
        }
        Require(mesh.VisibleInstanceCount == first.Length, "Return stroke changed the channel topology.");
        for (int i = 0; i < first.Length; i++)
            Require(mesh.GetInstanceTransform(i).IsEqualApprox(first[i]), $"Return stroke moved segment {i} from {first[i]} to {mesh.GetInstanceTransform(i)}.");
        return first;
    }

    private void VerifyPause()
    {
        var cloud = CloudFlash;
        var light = _groundLight.LightEnergy;
        Require(_weather.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot pause the island.");
        _weather._Process(3);
        Require(CloudFlash == cloud && _groundLight.LightEnergy == light && _discharges == 1,
            "The active discharge advanced while island time was paused.");
        Require(_weather.Clock.SetRateMultiplier(1) == Error.Ok, "Cannot resume the island.");
    }

    private void VerifySwitchOff()
    {
        _weather.SelectPreset(WeatherPreset.SeaBreeze);
        _weather._Process(60);
        Require(_discharges == 1, "Clearing skies scheduled another discharge.");
        RequireDark();
        _weather.SelectPreset(WeatherPreset.DeadCalm);
        _weather._Process(60);
        Require(_discharges == 1, "Anomalous calm scheduled a storm discharge.");
        RequireDark();
    }

    private async Task VerifyFarCell(WeatherPreset preset)
    {
        _weather.SelectPreset(preset);
        if (_capture) await SettlePreset();
        WaitForDischarge(preset == WeatherPreset.Supercell ? 105d : 60d);
        var center = _air.Clouds.GetShaderParameter("storm_cell").AsVector4();
        var origin = _air.Clouds.GetShaderParameter("lightning_cloud_km").AsVector3();
        var offset = new Vector2(origin.X - center.X, origin.Z - center.Y);
        Require(origin.Length() * 1000 > _eye.Far && offset.Length() < 7f, $"{preset} cloud flash detached from its storm.");
        var bearing = new Vector3(center.X, 0, center.Y).Normalized();
        _eye.LookAtFromPosition(bearing * 180 + Vector3.Up * 55f, origin * 1000f);
        AdvanceFrames(26);
        Require(CloudFlash > 0.4f && !_channel.Visible && _groundLight.LightEnergy == 0,
            $"The first offshore {preset} discharge must be confined to the clouds.");
        var source = _air.Clouds.GetShaderParameter("lightning_cloud_km").AsVector3() * 1000f;
        Require(!_air.Flash.Visible && _cloudSpill.Visible && _cloudSpill.GlobalPosition.DistanceTo(source) < 0.02f
            && _cloudSpill.SpotRange <= 3600f && _cloudSpill.ShadowEnabled == _air.Flash.ShadowEnabled,
            "A buried flash must follow its cloud and spill locally beneath it.");
        using var bright = _capture ? await CaptureFrame() : null;
        AdvanceFrames(18);
        var adjoiningCloud = _air.Clouds.GetShaderParameter("lightning_cloud_km").AsVector3();
        Require(origin.DistanceTo(adjoiningCloud) > 0.25f, "The cloud discharge never reached the adjacent lobe.");
        if (_capture)
        {
            AdvanceFrames(150);
            await CheckCapture(bright, preset.ToString().ToLowerInvariant(), 0.001f);
        }
        else VerifyClearing();
        RequireDark();
    }

    private async Task SettlePreset()
    {
        Paused = false;
        await ToSignal(CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
        Paused = true;
    }

    private void AdvanceFrames(int count)
    {
        for (int i = 0; i < count; i++) _weather._Process(StrokeStep);
    }

    private void VerifyClearing()
    {
        float lit = CloudFlash;
        var cell = _air.Clouds.GetShaderParameter("storm_cell").AsVector4();
        _weather.SelectPreset(WeatherPreset.SeaBreeze);
        Require(lit > 0 && CloudFlash == lit, "Changing weather cut off the active flash.");
        AdvanceFrames(12);
        Require(CloudFlash > 0 && CloudFlash < lit, "Changing weather did not fade the active flash.");
        var fading = _air.Clouds.GetShaderParameter("storm_cell").AsVector4();
        Require(fading.Z > 0 && fading.Z < cell.Z
            && new Vector2(fading.X - cell.X, fading.Y - cell.Y).Length() < 0.05f,
            "The luminous cloud vanished or jumped before its discharge faded.");
        AdvanceFrames(40);
        RequireDark();
        for (int i = 0; i < 16; i++) _weather._Process(10);
    }

    private static void VerifyEnvelope(int fps, int rate)
    {
        var storm = new StormDischarges(() => Transform3D.Identity, _ => 100, _ => 0);
        storm.Reset(new OpeningStrike(4.5f, LightningTerminal.Sea, Vector2.Zero, new Vector2(300, 300)));
        float step = 1f / fps;
        storm.Advance(4.5f, step, WeatherPreset.Squall, 1, Vector2.Zero);
        float peak = 0, previous = 0, valley = 1;
        bool fell = false, restruck = false;
        for (int i = 0; i < 160; i++)
        {
            storm.Advance(step * rate, step, WeatherPreset.Squall, 1, Vector2.Zero);
            float core = storm.Pulse.Core / storm.Strike.Strength;
            Require(float.IsFinite(core) && core >= 0 && core < 1.4f, "Invalid return-stroke energy.");
            if (peak > 0.65f && core < peak * 0.58f) fell = true;
            if (fell) valley = Mathf.Min(valley, core);
            restruck |= fell && core > valley + 0.22f && storm.ReturnAge < 0.26f;
            peak = Mathf.Max(peak, core);
            if (!storm.HasActiveStrike) break;
            previous = core;
        }
        Require(peak > 0.74f && restruck && previous < 0.001f && storm.Pulse.Core == 0,
            $"Unresolved lightning strokes at {fps} FPS / {rate}x: peak {peak}, valley {valley}, tail {previous}.");
    }

    private static void VerifyShelfPlacement()
    {
        bool left = false, right = false, near = false, far = false;
        var centre = new Vector2(4f, -3f);
        for (int seed = 0; seed < 32; seed++)
        {
            var storm = new StormDischarges(() => Transform3D.Identity, _ => 100f, _ => 0f);
            storm.Reseed(seed);
            Require(storm.Advance(60f, 0.016f, WeatherPreset.Squall, 1f, centre, Vector2.Right), "No shelf discharge.");
            var p = storm.Strike.Cloud - new Vector3(centre.X, 0f, centre.Y) * 1000f;
            Require(!storm.Strike.ReachesSea && p.X is >= -520.1f and <= 360.1f && p.Y is >= 540f and <= 2100f,
                "The discharge must remain in the low storm bank.");
            left |= p.Z < 0f;
            right |= p.Z > 0f;
            near |= Mathf.Abs(p.Z) < 650f;
            far |= Mathf.Abs(p.Z) > 2200f;
        }
        Require(left && right && near && far, "The shelf must produce both close and lateral flashes along the front.");
    }

    private static void VerifyStationRelativeStrike()
    {
        var station = new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), new Vector3(3000, 65, -1000));
        var target = station * new Vector3(0, 0, 120);
        var xz = new Vector2(target.X, target.Z);
        var cue = new OpeningStrike(1, LightningTerminal.Sea, Vector2.Zero, new Vector2(120, 120));
        var wet = new StormDischarges(() => station, p => p.IsEqualApprox(xz) ? 10 : -1, _ => 17);
        wet.Reset(cue);
        Require(wet.Advance(1, 0.01f, WeatherPreset.Squall, 1, Vector2.Zero) &&
            wet.Strike.End.IsEqualApprox(new Vector3(xz.X, 17, xz.Y)),
            "The opening cue did not resolve against the translated and rotated station.");
        var dry = new StormDischarges(() => station, _ => -1, _ => throw new InvalidOperationException("Sampled land."));
        dry.Reset(cue);
        Require(dry.Advance(1, 0.01f, WeatherPreset.Squall, 1, Vector2.Zero) && !dry.Strike.ReachesSea,
            "The discharge landed outside the water column.");
    }

    private static void VerifyDoubledBaseFrequencyAndCooldown()
    {
        MeasureSingleSourceCadence(WeatherPreset.Squall, null, 1f,
            StormDischarges.StandardMinIntervalSeconds, StormDischarges.StandardMaxIntervalSeconds);
        MeasureSingleSourceCadence(WeatherPreset.Supercell, null, 1f,
            StormDischarges.SupercellMinIntervalSeconds, StormDischarges.SupercellMaxIntervalSeconds);
        MeasureSingleSourceCadence(WeatherPreset.Squall, Vector2.Right, 1f,
            StormDischarges.ShelfMinIntervalSeconds, StormDischarges.ShelfMaxIntervalSeconds);
        var (baseCount, baseMinGap) = SimulateStandaloneStrikes(WeatherPreset.Squall, null, 1f, 240f);
        var (peakCount, peakMinGap) = SimulateStandaloneStrikes(WeatherPreset.Squall, null,
            StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier, 240f);
        Require(baseCount >= 20 && peakCount > baseCount * 1.6f,
            $"Expected escalated lightning count to exceed doubled base rate ({baseCount} -> {peakCount}).");
        Require(baseMinGap >= StormDischarges.InterStrikeCooldownSeconds - 0.06f
            && peakMinGap >= StormDischarges.InterStrikeCooldownSeconds - 0.06f,
            $"Standalone strike cooldown violated: baseMinGap={baseMinGap:F2}s, peakMinGap={peakMinGap:F2}s.");
    }

    private static void MeasureSingleSourceCadence(WeatherPreset preset, Vector2? shelfTravel, float scale,
        float minInterval, float maxInterval)
    {
        var storm = new StormDischarges(() => Transform3D.Identity, _ => 100f, _ => 0f);
        storm.Reseed(907);
        double elapsed = 0d, last = -1d, totalGap = 0d;
        int intervals = 0;
        const float dt = 0.05f;
        for (int step = 0; step < 6000; step++)
        {
            elapsed += dt;
            if (!storm.Advance(dt, dt, preset, 1f, Vector2.Zero, shelfTravel, scale)) continue;
            if (last >= 0d)
            {
                double gap = elapsed - last;
                Require(gap >= minInterval - dt && gap <= maxInterval + dt,
                    $"{preset} (shelf={shelfTravel.HasValue}) interval {gap:F2}s outside [{minInterval}, {maxInterval}].");
                totalGap += gap;
                intervals++;
            }
            last = elapsed;
        }
        double mean = totalGap / intervals;
        double expected = (minInterval + maxInterval) * 0.5d;
        Require(intervals >= 20 && Math.Abs(mean - expected) < 1.2d,
            $"Unexpected mean base interval for {preset} (shelf={shelfTravel.HasValue}): {mean:F2}s vs {expected:F2}s.");
    }

    private static (int Count, double MinGap) SimulateStandaloneStrikes(WeatherPreset preset, Vector2? shelfTravel,
        float frequencyScale, float durationSeconds)
    {
        var storm = new StormDischarges(() => Transform3D.Identity, _ => 100f, _ => 0f);
        storm.Reseed(47149);
        const float dt = 0.05f;
        double elapsed = 0d, last = -1d, minGap = double.PositiveInfinity;
        int count = 0;
        int steps = Mathf.CeilToInt(durationSeconds / dt);
        for (int i = 0; i < steps; i++)
        {
            elapsed += dt;
            if (!storm.Advance(dt, dt, preset, 1f, Vector2.Zero, shelfTravel, frequencyScale)) continue;
            if (last >= 0d) minGap = Math.Min(minGap, elapsed - last);
            last = elapsed;
            count++;
        }
        return (count, minGap);
    }

    private void VerifyStationCooldownAndEscalation()
    {
        var process = GD.Load<WeatherProcess>("res://world/weather/processes/evacuation_superstorm.tres")
            ?? throw new InvalidOperationException("Missing evacuation_superstorm.tres.");
        _weather.PlayProcess(process, seed: 47149);
        _weather.StartCloudWallFrom(225f, 15000f, 15f, mature: true, seed: 47149);
        _weather.SetBaselineEscalation(StormEscalationProfile.Evacuation);
        var (earlyCount, earlyMinGap, _) = MeasureWeatherWindow(120d);
        AdvanceClockAndWeather(StormEscalationProfile.DefaultRampDurationSeconds - 120d);
        Require(Mathf.IsEqualApprox(_weather.CurrentLightningFrequencyScale, StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier),
            $"Expected peak lightning multiplier {StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier}, got {_weather.CurrentLightningFrequencyScale}.");
        using var left = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Left * 4500f, 240d, 101, StormCellStart.Mature);
        using var right = _weather.SpawnStormCell(WeatherCellKind.Thundershower, Vector2.Right * 4500f, 240d, 202, StormCellStart.Mature);
        var (lateCount, lateMinGap, lateSeaStrikes) = MeasureWeatherWindow(120d);
        AdvanceClockAndWeather(600d);
        Require(Mathf.IsEqualApprox(_weather.CurrentLightningFrequencyScale, StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier),
            $"Lightning multiplier exceeded fixed cap after ramp: {_weather.CurrentLightningFrequencyScale}.");
        Require(lateCount > earlyCount,
            $"Late-game lightning count ({lateCount}) did not exceed early-game count ({earlyCount}).");
        Require(lateSeaStrikes > 0, "Late-game escalated evacuation storm produced no sea-reaching strikes.");
        Require(earlyMinGap >= StormDischarges.InterStrikeCooldownSeconds - 0.06d
            && lateMinGap >= StormDischarges.InterStrikeCooldownSeconds - 0.06d,
            $"Station inter-strike cooldown violated: early={earlyMinGap:F2}s, late={lateMinGap:F2}s.");
        _weather.ClearBaselineEscalation();
        _weather.ClearCloudWall();
    }

    private (int Count, double MinGap, int SeaStrikes) MeasureWeatherWindow(double durationSeconds)
    {
        const double dt = 0.05d;
        double elapsed = 0d, last = -1d, minGap = double.PositiveInfinity;
        int count = 0, seaStrikes = 0;
        void Recorded(Vector3 _, int __)
        {
            if (last >= 0d) minGap = Math.Min(minGap, elapsed - last);
            last = elapsed;
            count++;
            if (_weather.Discharges.Strike.ReachesSea) seaStrikes++;
        }
        _weather.LightningDischarged += Recorded;
        try
        {
            int steps = (int)Math.Ceiling(durationSeconds / dt);
            for (int i = 0; i < steps; i++)
            {
                elapsed += dt;
                _weather.Clock._Process(dt);
                _weather._Process(dt);
            }
        }
        finally { _weather.LightningDischarged -= Recorded; }
        return (count, minGap, seaStrikes);
    }

    private void AdvanceClockAndWeather(double seconds)
    {
        const double step = 10d;
        for (double done = 0d; done < seconds; done += step)
        {
            double dt = Math.Min(step, seconds - done);
            _weather.Clock._Process(dt);
            _weather._Process(dt);
        }
    }

    private void RequireDark()
    {
        Require(CloudFlash == 0 && _groundLight.LightEnergy == 0 && _air.Flash.LightEnergy == 0 && !_cloudSpill.Visible && !_channel.Visible,
            "Sky, sheet light or channel remained active after the discharge.");
    }

    private void FrameStrike(Vector2 heading)
    {
        var bearing = new Vector3(heading.X, 0, heading.Y);
        var cameraPosition = -220 * bearing + 57 * bearing.Cross(Vector3.Up) + 52 * Vector3.Up;
        var target = _dischargePosition + Vector3.Up * (0.44f * cameraPosition.DistanceTo(_dischargePosition));
        _eye.LookAtFromPosition(cameraPosition, target, Vector3.Up);
    }

    private async Task<Image> CaptureFrame(Image superseded = null)
    {
        superseded?.Dispose();
        for (int i = 0; i < 4; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return SdrReferenceCapture.Read(Root);
    }

    private async Task CheckCapture(Image bright, string name, float minFraction)
    {
        using var dark = await CaptureFrame();
        var folder = ProjectSettings.GlobalizePath("user://lightning-regression");
        Require(DirAccess.MakeDirRecursiveAbsolute(folder) == Error.Ok, $"Cannot create {folder}.");
        Require(bright.SavePng(folder.PathJoin($"{name}-return.png")) == Error.Ok, "Cannot write the discharge.");
        Require(dark.SavePng(folder.PathJoin($"{name}-after.png")) == Error.Ok, "Cannot write its reference.");
        int brighter = 0, samples = 0;
        for (int y = 0; y < dark.GetHeight(); y += 4)
        for (int x = 0; x < dark.GetWidth(); x += 4)
        {
            brighter += bright.GetPixel(x, y).Luminance - dark.GetPixel(x, y).Luminance > 0.035f ? 1 : 0;
            samples++;
        }
        GD.Print($"{name} reference pair in {folder}; {brighter / (float)samples:P2} of samples brightened.");
        Require(brighter > samples * minFraction, $"The {name} discharge failed to illuminate the patrol view.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
