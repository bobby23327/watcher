using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class TidePoolRendering : AsyncSceneTest
{
    private const string Output = "res://.godot/tide-pool-rendering";
    private const int CycleRate = 20;
    private const double CycleSeconds = IslandClock.DaySeconds / 2.0;
    private float _westSill, _eastSill, _westBed;
    private Rect2 _hydrologyBounds;
    private readonly List<Vector2> _pitSamples = new();
    private readonly HashSet<Vector2> _rimBanks = new();
    private const float LowTide = -1.2f, HighTide = 0.95f, StepSeconds = 1f / 60;
    private const float HeightTolerance = 0.002f, GaleMetersPerSecond = 16;
    private static readonly Vector2 West = new(-15.5f, 30.5f), East = new(-5.5f, 31.5f);
    private static readonly Vector2 Bank = new(-10.5f, 30.5f);
    private readonly SubViewport _view = new() { Size = new(400, 180), OwnWorld3D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
    private readonly Camera3D _eye = new() { Projection = Camera3D.ProjectionType.Orthogonal, Size = 7 };
    private WatchStation _station;
    private Ocean _sea;
    private ShaderMaterial _water;

    protected override async Task RunTest()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "Run the tide-pool pixel regression with a rendering device.");
        Require(DirAccess.MakeDirRecursiveAbsolute(Output) == Error.Ok, "Could not create the tide-pool capture directory.");
        SetupStation();
        ReadHydrology();
        await CaptureHighTideControl();
        await VerifyHandoff();
        RefillThenDisconnect();
        await VerifyDebugViews();
        await VerifyIsolatedWater();
        await VerifyFlatDepth();
        await CaptureGrazingShore();
        CheckPlayback();
        await VerifyDrying();
        await VerifyClockCycle();
        _view.QueueFree();
        await ToSignal(_view, Node.SignalName.TreeExited);
        GD.Print("Real island tide-pool rendering, depth, storm exclusion, handoff and playback passed.");
        Quit();
    }

    private void SetupStation()
    {
        Root.AddChild(_view);
        _station = FormerWatchStation.Create();
        _station.AddChild(_eye);
        _view.AddChild(_station);
        var middle = (West + East) * 0.5f;
        _eye.LookAtFromPosition(WorldPoint(middle, 10), WorldPoint(middle), -_station.GlobalBasis.Z);
        _eye.MakeCurrent();
        _station.ProcessMode = Node.ProcessModeEnum.Disabled;
        _sea = _station.Ocean.Sea;
        _sea.SetAirVelocity(Vector2.Right * GaleMetersPerSecond);
        _sea.SetSeaState(Vector2.Right);
        _water = (ShaderMaterial)_sea.MaterialOverride;
        var air = _view.FindWorld3D().Environment;
        air.TonemapMode = Godot.Environment.ToneMapper.Linear;
        air.TonemapExposure = 1;
        air.AdjustmentEnabled = air.GlowEnabled = air.FogEnabled = air.VolumetricFogEnabled = false;
    }

    private void ReadHydrology()
    {
        var bounds = _water.GetShaderParameter("u_CoastBounds").AsVector4();
        _hydrologyBounds = new Rect2(bounds.X, bounds.Y, bounds.Z, bounds.W);
        using var terrain = ReadMap("u_TidalTerrain");
        using var barriers = ReadMap("u_BarrierMap");
        Require(terrain.GetSize() == barriers.GetSize(), "Tide bed and sills use different grids.");
        var west = SampleMap(barriers, West);
        var east = SampleMap(barriers, East);
        _westSill = west.R;
        _eastSill = east.R;
        _westBed = SampleMap(terrain, West).R;
        AssertHeight(west.G, _westSill - _westBed, "west charted capacity");
        AssertHeight(east.G, _eastSill - SampleMap(terrain, East).R, "east charted capacity");
        const float MinimumTestDepth = 0.04f, DistinctSills = 0.05f;
        Require(MathF.Min(west.G, east.G) > MinimumTestDepth && _eastSill - _westSill > DistinctSills,
            $"The surveyed beach must have two separate pools: west={west}, east={east}.");
        Require(SampleMap(barriers, Bank).G == 0, "The designated bank control must be undammed.");
        AddPitSamples(barriers, West, _westSill);
        AddPitSamples(barriers, East, _eastSill);
        GD.Print($"Real charted sills west/east {_westSill:F4}/{_eastSill:F4} m; capacities {west.G:F4}/{east.G:F4} m.");
    }

    private void AddPitSamples(Image barriers, Vector2 anchor, float sill)
    {
        const float RadiusMeters = 3f;
        var cellSize = _hydrologyBounds.Size / barriers.GetSize();
        Vector2I center = MapCell(barriers, anchor);
        Vector2I count = (Vector2I)(Vector2.One * RadiusMeters / cellSize).Ceil();
        int initial = _pitSamples.Count;
        for (int z = center.Y - count.Y; z <= center.Y + count.Y; z++)
        for (int x = center.X - count.X; x <= center.X + count.X; x++)
        {
            Color barrier = barriers.GetPixel(x, z);
            if (barrier.G <= 0 || barrier.R != sill) continue;
            var point = _hydrologyBounds.Position + (new Vector2(x, z) + Vector2.One * 0.5f) * cellSize;
            _pitSamples.Add(point);
            AddRimControls(barriers, point, cellSize);
        }
        Require(_pitSamples.Count - initial >= 4, $"Expected a resolved pit over multiple tessellated cells near {anchor}.");
    }

    private void AddRimControls(Image barriers, Vector2 point, Vector2 cellSize)
    {
        foreach (var delta in new[] { Vector2.Up, Vector2.Down, Vector2.Left, Vector2.Right })
        {
            var neighbor = point + delta * cellSize;
            if (SampleMap(barriers, neighbor).G == 0) _rimBanks.Add(neighbor);
        }
    }

    private async Task CaptureHighTideControl()
    {
        _sea.SetTideLevel(LowTide);
        Advance(1, 12);
        Require(_sea.WaveEnvelope < _westSill, "Low storm tide failed to isolate the real sand pits.");
        _sea.SetTideLevel(HighTide);
        Advance(1, 12);
        Require(_sea.WaveEnvelope > _eastSill, "High tide failed to overtop both sills.");
        AssertHeight(State(West).R, _westSill, "west pool fill");
        AssertHeight(State(East).R, _eastSill, "east pool fill");
        using var high = await Capture("high");
        using var hidden = await WithoutSea();
        Require(Difference(Sample(high, West), Sample(hidden, West)) > 0.025f,
            "Positive control failed: hiding the connected high ocean must change pixels above the west pit.");
    }

    private async Task VerifyHandoff()
    {
        const float NearSill = 0.005f, MaximumBrightnessStep = 0.05f;
        SetReach(_westSill + NearSill);
        using var above = await Capture("sill-above");
        float upper = SurfaceHeight(West);
        SetReach(_westSill - NearSill);
        using var below = await Capture("sill-below");
        float lower = SurfaceHeight(West);
        float brightnessStep = Mathf.Abs(Sample(above, West).Luminance - Sample(below, West).Luminance);
        GD.Print($"At west sill: surface {upper:F4} to {lower:F4} m, pixel luminance step {brightnessStep:F4}.");
        Require(Mathf.Abs(upper - lower) < 0.02f, "Waterline jumped at disconnection.");
        Require(brightnessStep < MaximumBrightnessStep, "Water brightness flashed across the narrow handoff.");
    }

    private void SetReach(float target)
    {
        float tide = _water.GetShaderParameter("u_TideLevel").AsSingle();
        _sea.SetTideLevel(tide + target - _sea.WaveEnvelope);
    }

    private async Task VerifyDebugViews()
    {
        _sea.TidePoolDebugMode = TidePoolDebugMode.BarrierHeight;
        using var barrier = await Capture("barrier");
        Require(Sample(barrier, West).Luminance > 0.02f, "Barrier heatmap is blank at the west pit.");
        _sea.TidePoolDebugMode = TidePoolDebugMode.PitDepth;
        using var pits = await Capture("pits");
        _sea.TidePoolDebugMode = TidePoolDebugMode.OceanCutout;
        using var cut = await Capture("cutout");
        Require(_rimBanks.Count > 0, "The surveyed pits require adjacent undammed bank controls.");
        foreach (var point in _rimBanks)
            Require(!IsMagenta(Sample(cut, point)), $"Ocean cutout extended onto undammed rim at {point}.");
        _sea.TidePoolDebugMode = TidePoolDebugMode.PoolWaterAndWetness;
        using var state = await Capture("wetness");
        foreach (var center in new[] { West, East })
        {
            var mask = Sample(pits, center);
            Require(Difference(mask, Sample(pits, Bank)) > 0.25f, $"Missing pit at {center}: {mask}.");
            Require(IsMagenta(Sample(cut, center)) && !IsMagenta(Sample(cut, Bank)), $"Ocean cutout mismatch at {center}.");
            var water = Sample(state, center);
            Require(water.R > 0.045f && water.G > 0.55f && water.B < 0.16f, $"Wrong depth/wetness channels at {center}: {water}.");
        }
        _sea.TidePoolDebugMode = TidePoolDebugMode.Off;
    }

    private async Task VerifyIsolatedWater()
    {
        for (int phase = 0; phase < 3; phase++)
        {
            Advance(1, 16);
            using var actual = await Capture($"low-storm-{phase}");
            using var hidden = await WithoutSea();
            using var state = ReadMap("u_PoolStateMap");
            foreach (var center in _pitSamples)
            {
                float diff = Difference(Sample(actual, center), Sample(hidden, center));
                Require(diff < 0.022f, $"Disconnected ocean changed {center} at phase {phase} by {diff}.");
                AssertHeight(SurfaceHeight(center), SampleMap(state, center).R, "isolated GPU/CPU waterline");
            }
        }
    }

    private async Task VerifyFlatDepth()
    {
        var ink = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = Colors.Magenta, RenderPriority = 100 };
        var marker = new MeshInstance3D { Mesh = new PlaneMesh { Size = Vector2.One * 0.44f }, MaterialOverride = ink };
        _station.AddChild(marker);
        foreach (var center in new[] { West, East })
        {
            float level = State(center).R;
            marker.Position = new(center.X, level + 0.012f, center.Y);
            using var above = await Capture();
            marker.Position = new(center.X, level - 0.012f, center.Y);
            using var below = await Capture();
            Require(IsMagenta(Sample(above, center)) && !IsMagenta(Sample(below, center)),
                $"A 12 mm depth bracket missed retained water at {center}, level={level}, pixels={Sample(above, center)}/{Sample(below, center)}.");
        }
        marker.Free();
    }

    private void CheckPlayback()
    {
        float stationary = Drawdown(0);
        float normal = Drawdown(1);
        float fast = Drawdown(20);
        Require(stationary == 0 && normal > 0 && Mathf.Abs(fast - 20 * normal) < 0.006f,
            $"Reservoir drawdowns at 0x/1x/20x were {stationary:F5}, {normal:F5}, {fast:F5} m.");
        GD.Print($"Drawdown over 0.3 real seconds at 0x/1x/20x: {stationary:F5}, {normal:F5}, {fast:F5} m.");
    }

    private async Task CaptureGrazingShore()
    {
        var initial = _eye.Transform;
        var testSize = _view.Size;
        _view.Size = new(960, 540);
        _eye.Projection = Camera3D.ProjectionType.Perspective;
        _eye.Fov = 54;
        var target = WorldPoint(West, _westSill);
        _eye.LookAtFromPosition(target + _station.GlobalBasis * new Vector3(1.9f, 0.70f, 2.25f), target, _station.GlobalBasis.Y);
        using var shoreline = await Capture("shoreline");
        _eye.Projection = Camera3D.ProjectionType.Orthogonal;
        _eye.Transform = initial;
        _view.Size = testSize;
    }

    private async Task VerifyClockCycle()
    {
        StartClockTide(CycleRate);
        float lastReach = _sea.WaveEnvelope;
        int floodCrossings = 0, ebbCrossings = 0, frame = 0;
        using var previous = await Capture("clock-low");
        using var strip = Image.CreateEmpty(previous.GetWidth() * 3, previous.GetHeight() * 3, false, previous.GetFormat());
        for (double elapsed = 0; elapsed < CycleSeconds; frame++)
        {
            float realStep = ProximityToSill(lastReach) < 0.085f ? StepSeconds : 0.20f;
            double dt = Math.Min(realStep, (CycleSeconds - elapsed) / CycleRate);
            _station.Clock._Process(dt);
            _sea._Process(dt);
            float reach = _sea.WaveEnvelope;
            int tile = StripTile(elapsed, elapsed + dt * CycleRate, CycleSeconds);
            if (tile >= 0 || ProximityToSill(reach) < 0.045f)
            {
                using var actual = await Capture();
                if (tile >= 0) CopyTile(strip, actual, tile);
                AccumulateCrossings(actual, previous, lastReach, reach, ref floodCrossings, ref ebbCrossings);
                previous.CopyFrom(actual);
            }
            lastReach = reach;
            elapsed += dt * CycleRate;
        }
        ReportCycle(strip, frame, floodCrossings, ebbCrossings);
    }

    private static void ReportCycle(Image strip, int steps, int flood, int ebb)
    {
        Require(strip.SavePng($"{Output}/clock-cycle.png") == Error.Ok, "Could not save the tide-cycle contact sheet.");
        Require(flood == 2 && ebb == 2, $"Expected two flood and two ebb crossings, got {flood}/{ebb}.");
        GD.Print($"Clock-driven flood and ebb sampled in {steps} steps; both real pool sills crossed in both directions.");
    }

    private void StartClockTide(int rate)
    {
        const float LowTideHour = 9;
        Require(_station.Clock.SetHour(LowTideHour) == Error.Ok, "Cannot set the low-tide start hour.");
        Require(_station.Clock.SetRateMultiplier(rate) == Error.Ok, "Cannot accelerate the tide-cycle clock.");
        _sea.ResumeClockTide();
    }

    private static int StripTile(double start, double end, double period)
    {
        const int Captures = 9;
        int previous = (int)(start * (Captures - 1) / period);
        int next = (int)(end * (Captures - 1) / period);
        return start == 0 || previous != next ? next : -1;
    }

    private static void CopyTile(Image strip, Image picture, int tile)
    {
        var offset = new Vector2I(tile % 3, tile / 3) * picture.GetSize();
        strip.BlitRect(picture, new Rect2I(Vector2I.Zero, picture.GetSize()), offset);
    }
    private float ProximityToSill(float reach) =>
        MathF.Min(MathF.Abs(reach - _westSill), MathF.Abs(reach - _eastSill));

    private void AccumulateCrossings(Image frame, Image previous, float before, float after, ref int rising, ref int falling)
    {
        foreach (var point in new[] { West, East })
        {
            float sill = point == West ? _westSill : _eastSill;
            if ((before >= sill) == (after >= sill)) continue;
            string name = $"clock-{(point == West ? "west" : "east")}-{(after >= sill ? "flood" : "ebb")}";
            SaveCapture(previous, $"{name}-before");
            SaveCapture(frame, $"{name}-after");
            float delta = MathF.Abs(Sample(frame, point).Luminance - Sample(previous, point).Luminance);
            GD.Print($"Clock tide at {point}, reach {before:F4} to {after:F4} m; luminance change {delta:F4}.");
            Require(delta < 0.20f, $"Clock tide flashed at {point}: {delta:F3} in one crossing frame.");
            if (after >= sill) rising++; else falling++;
            Require(Mathf.Abs(State(point).R - sill) < 0.006f, $"Clock-driven handoff at {point} missed its sill.");
        }
    }

    private async Task VerifyDrying()
    {
        const int MaxDrainIntervals = 15, FourSecondsAt20x = 12;
        RefillThenDisconnect();
        for (int step = 0; State(West).R > _westBed + HeightTolerance && step < MaxDrainIntervals; step++)
            Advance(20, FourSecondsAt20x);
        var justDrained = State(West);
        AssertHeight(justDrained.R, _westBed, "exposed west sand floor");
        Require(justDrained.G > 0.25f, "Exposed sand lost wetness as soon as its retained water drained.");
        _sea.TidePoolDebugMode = TidePoolDebugMode.PoolWaterAndWetness;
        using var damp = await Capture("drained-wet-sand");
        Advance(20, FourSecondsAt20x * 6);
        var dry = State(West);
        AssertHeight(dry.R, _westBed, "dry floor");
        Require(dry.G < 0.01f, "Sand stayed wet after 24 extra simulated seconds.");
        using var dried = await Capture("dry-sand");
        Require(Sample(damp, West).G - Sample(dried, West).G > 0.25f,
            "Drying the CPU wetness failed to reduce the visible green wet-sand diagnostic.");
        _sea.TidePoolDebugMode = TidePoolDebugMode.Off;
    }

    private float Drawdown(int multiplier)
    {
        RefillThenDisconnect();
        float start = State(West).R;
        Advance(multiplier, 18);
        return start - State(West).R;
    }

    private void RefillThenDisconnect()
    {
        _sea.SetTideLevel(HighTide);
        Advance(1, 6);
        _sea.SetTideLevel(LowTide);
        Advance(1, 6);
    }

    private Color State(Vector2 point)
    {
        using var image = ReadMap("u_PoolStateMap");
        return SampleMap(image, point);
    }

    private Image ReadMap(string uniform)
    {
        var texture = _water.GetShaderParameter(uniform).As<Texture2D>();
        if (texture == null) throw new InvalidOperationException($"Unbound hydrology texture {uniform}.");
        return texture.GetImage();
    }

    private Color SampleMap(Image image, Vector2 point) => image.GetPixelv(MapCell(image, point));

    private Vector2I MapCell(Image image, Vector2 point)
    {
        Require(_hydrologyBounds.HasPoint(point), $"Sampling point {point} lies outside the tide survey.");
        var uv = (point - _hydrologyBounds.Position) / _hydrologyBounds.Size;
        return (Vector2I)(uv * image.GetSize()).Floor();
    }
    private void Advance(int rate, int frames)
    {
        Require(_station.Clock.SetRateMultiplier(rate) == Error.Ok, "Station rejected test playback rate.");
        for (int i = 0; i < frames; i++) _sea._Process(StepSeconds);
    }

    private async Task<Image> WithoutSea()
    {
        uint previous = _sea.Layers;
        _sea.Layers = 0;
        try { return await Capture(); }
        finally { _sea.Layers = previous; }
    }

    private async Task<Image> Capture(string name = null)
    {
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = _view.GetTexture().GetImage();
        Require(!image.IsEmpty(), "Missing rendered tide-pool frame.");
        if (name != null) SaveCapture(image, name);
        return image;
    }

    private static void SaveCapture(Image image, string name) =>
        Require(image.SavePng($"{Output}/{name}.png") == Error.Ok, $"Could not save {name}.");

    private Color Sample(Image image, Vector2 point)
    {
        Vector2I pixel = (Vector2I)_eye.UnprojectPosition(WorldPoint(point)).Round();
        var sum = new Color(0, 0, 0, 0);
        const int Radius = 2, SampleCount = 25;
        for (int y = -Radius; y <= Radius; y++)
        for (int x = -Radius; x <= Radius; x++) sum += image.GetPixelv(pixel + new Vector2I(x, y));
        return sum / SampleCount;
    }

    private Vector3 WorldPoint(Vector2 coast, float height = 0) => _station.ToGlobal(new(coast.X, height, coast.Y));

    private float SurfaceHeight(Vector2 coast)
    {
        var world = WorldPoint(coast);
        return _sea.SampleHeight(new(world.X, world.Z)) - world.Y;
    }

    private static bool IsMagenta(Color c) => c.R > 0.65f && c.B > 0.65f && c.G < 0.30f;
    private static float Difference(Color a, Color b) => MathF.Max(MathF.Abs(a.R - b.R), MathF.Max(MathF.Abs(a.G - b.G), MathF.Abs(a.B - b.B)));
    private static void AssertHeight(float actual, float expected, string label) =>
        Require(Mathf.Abs(actual - expected) < HeightTolerance, $"{label}: {actual:F4} vs {expected:F4} m.");
    private static void Require(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
}
