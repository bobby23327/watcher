using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class SpecialSeaIntegrationTest : AsyncSceneTest
{
    private readonly record struct CoastShot(float Offset, float Tangent, float Clearance, float Fov, float LookOffset);
    private static readonly CoastShot BeachShot = new(12f, 33f, 10f, 58f, 5f);
    private static readonly CoastShot WallShot = new(8f, 9f, 4f, 48f, 0f);
    private const float RogueClearance = 3f, RogueBackoff = 12f;
    private Node3D _scene;
    private Camera3D _camera;
    private Ocean _sea;
    private SubViewport _field;
    private ShaderMaterial _probe;
    private bool _graphics;
    private float _maxError;

    protected override async Task RunTest()
    {
        _graphics = RenderingServer.GetRenderingDevice() != null;
        if (_graphics) SetUpStation();
        else SetUpHeadlessCoast();
        _sea.SetProcess(false);
        _sea.EnvironmentRate = 1;
        if (_graphics) BuildProbe();
        await CheckSet();
        await CheckRogue();
        await CheckStanding();
        CheckProgram();
        CheckBarrier();
        GD.Print(_graphics ? $"Special sea integration passed. Maximum GPU waterline error: {_maxError:F6} m."
            : "Special sea headless integration passed.");
        _scene.QueueFree();
        await ToSignal(_scene, Node.SignalName.TreeExited);
        Quit();
    }

    private void SetUpStation()
    {
        var visit = StationCameraFixture.Create();
        _scene = visit;
        Root.AddChild(visit);
        visit.Station.Ocean.ReplayPreview(WeatherPreset.SeaBreeze);
        visit.Station.Clock.SetHour(12);
        visit.Station.Clock.SetRateMultiplier(0);
        _sea = visit.Station.Ocean.Sea;
        _camera = visit.Camera;
    }

    private void SetUpHeadlessCoast()
    {
        _scene = new Node3D();
        Root.AddChild(_scene);
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        _scene.AddChild(_sea);
        _sea.BindWaveBarriers(_scene);
        _camera = new Camera3D();
        _scene.AddChild(_camera);
        _camera.LookAtFromPosition(new(20, 12, 75), new(0, 0, 25), Vector3.Up);
    }

    private void StartWave(SpecialWave wave)
    {
        if (!_sea.TryStartWave(wave, _sea.WaveAim(_camera), out var site))
            throw new InvalidOperationException($"No suitable wave site for {wave}.");
        if (_graphics) FrameWave(wave, site);
    }

    private void FrameWave(SpecialWave wave, Ocean.WaveSite site)
    {
        bool atWall = wave == SpecialWave.Clapotis;
        var center = atWall ? Clapotis.JetSource(_sea.SpecialWaves.Parameters(wave)) : site.Position;
        var target = _sea.ToGlobal(new Vector3(center.X, 0, center.Y));
        target.Y = HeightAt(target);
        var heading = _sea.GlobalBasis * new Vector3(site.Direction.X, 0f, site.Direction.Y);
        if (wave == SpecialWave.RogueWave)
        {
            FrameRogue(target, heading);
            return;
        }
        var outward = atWall ? heading : -heading;
        var shot = atWall ? WallShot : BeachShot;
        var eye = target + outward * shot.Offset + outward.Cross(Vector3.Up) * shot.Tangent;
        eye.Y = Mathf.Max(target.Y, HeightAt(eye)) + shot.Clearance;
        _camera.Fov = shot.Fov;
        _camera.LookAtFromPosition(eye, target + outward * shot.LookOffset, Vector3.Up);
    }

    private void FrameRogue(Vector3 target, Vector3 heading)
    {
        var eye = _camera.GlobalPosition;
        eye.Y = Mathf.Max(eye.Y, HeightAt(eye) + RogueClearance);
        if (new Vector2(eye.X - target.X, eye.Z - target.Z).LengthSquared() < RogueClearance * RogueClearance)
            eye -= heading * RogueBackoff;
        _camera.LookAtFromPosition(eye, target, Vector3.Up);
    }

    private float HeightAt(Vector3 point) => _sea.SampleHeight(new Vector2(point.X, point.Z));

    private void AdvanceTo(float time)
    {
        while (_sea.SpecialWaves.Clock < time)
            _sea._Process(Mathf.Min(0.5f, time - _sea.SpecialWaves.Clock));
    }

    private Vector4 Param(SpecialWave kind, int column) => _sea.SpecialWaves.Parameters(kind)[column];
    private static Vector2 Xy(Vector4 value) => new(value.X, value.Y);

    private async Task CheckSet()
    {
        var wave = SpecialWave.CleanupSet;
        StartWave(wave);
        if (!_sea.SpecialWaves.Active(wave)) throw new InvalidOperationException("No beach selected.");
        var target = Xy(Param(wave, 0));
        float start = _sea.SpecialWaves.Clock;
        AdvanceTo(start + 10);
        if (Mathf.Abs(_sea.SpecialWaves.Sample(target).Gain - 0.72f) > 0.001f)
            throw new InvalidOperationException("No pre-set lull at the selected beach.");
        for (int i = 0; i < 4; i++)
        {
            AdvanceTo(start + 29f + 8f * i);
            await CheckWaterline(target);
        }
        GD.Print($"Cleanup set: four measured crests at the selected beach {target}.");
        await Capture("cleanup");
        AdvanceTo(start + 96f);
        if (_sea.SpecialWaves.Active(wave)) throw new InvalidOperationException("The set did not leave the coast.");
    }

    private async Task CheckRogue()
    {
        _camera.LookAtFromPosition(new(-80, 9, -55), new(-160, 3, -75));
        var baselineSite = _sea.WaveAim(_camera);
        float hs = await MeasureBackground(baselineSite);
        var wave = SpecialWave.RogueWave;
        StartWave(wave);
        if (!_sea.SpecialWaves.Active(wave)) throw new InvalidOperationException("Missing rogue event.");
        var target = Xy(Param(wave, 0));
        if (baselineSite.DistanceTo(target) > 0.01f) throw new InvalidOperationException("The offshore Hs reference moved.");
        float focus = Param(wave, 0).Z;
        float trough = float.PositiveInfinity, peak = float.NegativeInfinity;
        for (int i = -32; i <= 8; i++)
        {
            AdvanceTo(focus + i * 0.2f);
            float h = _sea.SampleHeight(target);
            if (i < 0) trough = Mathf.Min(trough, h);
            if (i >= -4) peak = Mathf.Max(peak, h);
            if (i == 0) { await CheckWaterline(target); await Capture("rogue"); }
        }
        GD.Print($"Rogue at {target}: Hs {hs:F3} m over 120 s, wave height {(peak - trough):F3} m, H/Hs={(peak - trough) / hs:F3}.");
        if ((peak - trough) / hs < 2.1f) throw new InvalidOperationException("Rogue focus did not reach 2.1 Hs.");
        AdvanceTo(focus + 13);
    }

    private async Task<float> MeasureBackground(Vector2 site)
    {
        const float Step = 0.25f;
        float[] heights = new float[481];
        double sum = 0;
        for (int i = 0; i < heights.Length; i++)
        {
            if (i > 0) _sea._Process(Step);
            sum += heights[i] = _sea.SampleHeight(site);
            if (_graphics && i % 12 == 0) await ToSignal(this, SignalName.ProcessFrame);
        }
        double mean = sum / heights.Length;
        var waves = new List<float>();
        int begin = -1;
        for (int i = 1; i < heights.Length; i++)
        {
            if (heights[i-1] >= mean || heights[i] < mean) continue;
            if (begin >= 0) waves.Add(CrestToTrough(heights, begin, i));
            begin = i;
        }
        if (waves.Count < 6) throw new InvalidOperationException("Insufficient waves for a significant-height reference.");
        waves.Sort();
        int third = Mathf.RoundToInt(waves.Count / 3f);
        float high = 0;
        for (int i = 1; i <= third; i++) high += waves[^i];
        return high / third;
    }

    private static float CrestToTrough(float[] heights, int start, int end)
    {
        float low = heights[start], high = low;
        for (int i = start + 1; i < end; i++)
        {
            low = Mathf.Min(low, heights[i]);
            high = Mathf.Max(high, heights[i]);
        }
        return high - low;
    }

    private async Task CheckStanding()
    {
        var spray = _sea.GetNode<ClapotisSpray>("ClapotisSpray");
        if (spray.Visible || spray.Multimesh == null)
            throw new InvalidOperationException("Standing spray must be prepared and hidden before the first event.");
        StartWave(SpecialWave.Clapotis);
        if (!_sea.SpecialWaves.Active(SpecialWave.Clapotis)) throw new InvalidOperationException("No reflecting wall selected.");
        var jet = Clapotis.JetSource(_sea.SpecialWaves.Parameters(SpecialWave.Clapotis));
        float start = _sea.SpecialWaves.Clock;
        float period = Mathf.Tau / Param(SpecialWave.Clapotis, 1).Y;
        AdvanceTo(start + period * 1.4f);
        if (!spray.Visible)
            throw new InvalidOperationException("The first standing wave did not activate the prepared spray.");
        await CheckWaterline(jet);
        await Capture("clapotis");
        var still = _sea.SampleDrift(jet);
        _sea.EnvironmentRate = 0;
        _sea._Process(1);
        if (_sea.SampleDrift(jet) != still) throw new InvalidOperationException("Standing sea moved while frozen.");
        _sea.EnvironmentRate = 20;
        _sea._Process(0.2);
        if (_sea.SampleDrift(jet) == still) throw new InvalidOperationException("Standing sea did not resume.");
        _sea.StopWave(SpecialWave.Clapotis);
        if (_sea.SpecialWaves.Mask != 0 || spray.Visible)
            throw new InvalidOperationException("The wall effect remained after disabling it.");
        _sea.EnvironmentRate = 1;
        GD.Print($"Clapotis: wall and stationary spray at {jet}; 0x and 20x passed.");
    }

    private void CheckProgram()
    {
        var program = new PatrolWaveProgram(47149) { Enabled = true };
        program.Advance(179f, 0, 0, _sea);
        if (_sea.SpecialWaves.Mask != 0) throw new InvalidOperationException("Patrol set arrived early.");
        program.Advance(1f, 0, 0, _sea);
        program.Advance(135f, 1, 0, _sea);
        if (_sea.SpecialWaves.Mask != 7) throw new InvalidOperationException("Patrol waves did not compose.");
        _sea.SetSeaState(Vector2.Down);
        _sea._Process(0.1);
        if (_sea.SpecialWaves.Mask != 0) throw new InvalidOperationException("Dead calm retained a special wave.");
    }

    private static void CheckBarrier()
    {
        var bed = CoastTestSurvey.Load();
        using var wall = new BoxMesh { Size = new(2, 4, 14) };
        var slice = new WaveBarrierSlice(wall.GetFaces(), Transform3D.Identity, bed);
        if (!slice.TryRogueBarrier(0, 0, Vector2.Right * 6, Vector2.Right, out var barrier, out _))
            throw new InvalidOperationException("Missing emerged breakwater.");
        var row = new Vector4[16];
        barrier.WriteTo(row);
        var p = Vector2.Right * 6;
        float low = RogueBarrier.Transmit(row, p, new(1, 0, Vector3.Up, Vector3.Zero)).Offset.Y;
        float high = RogueBarrier.Transmit(row, p, new(1, 0, 4 * Vector3.Up, Vector3.Zero)).Offset.Y;
        if (low > 0.2f || high != 4 || slice.TryRogueBarrier(0, 3, p, Vector2.Right, out _, out _))
            throw new InvalidOperationException($"Unexpected lee crest heights {low}/{high}.");
        GD.Print($"2 m breakwater: 1 m incident crest -> {low:F3} m, 4 m crest -> {high:F3} m.");
    }

    private void BuildProbe()
    {
        _field = new SubViewport { Size = new(2, 2), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(_field);
        _probe = new ShaderMaterial { Shader = OceanWaterline.Probe };
        _field.AddChild(new ColorRect { Material = _probe, Size = new(2, 2) });
        _probe.SetShaderParameter("domain_meters", 0f);
    }

    private async Task CheckWaterline(Vector2 source)
    {
        if (!_graphics) return;
        var water = (ShaderMaterial)_sea.MaterialOverride;
        foreach (StringName key in OceanWaterline.MaterialInputs) _probe.SetShaderParameter(key, water.GetShaderParameter(key));
        _probe.SetShaderParameter("probe_origin", source);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _field.GetTexture().GetImage();
        var offset = image.GetPixel(0, 0);
        float cpu = _sea.SampleHeight(source + new Vector2(offset.R, offset.B));
        float error = Mathf.Abs(cpu - offset.G);
        if (!float.IsFinite(error) || error >= 0.02f) throw new InvalidOperationException($"Waterline at {source}: CPU {cpu}, GPU {offset.G}.");
        _maxError = Mathf.Max(_maxError, error);
    }

    private async Task Capture(string name)
    {
        if (!_graphics) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        if (image.SavePng($"res://.godot/sea-{name}.png") != Error.Ok) throw new InvalidOperationException("Cannot save sea capture.");
    }
}
