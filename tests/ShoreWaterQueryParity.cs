using Godot;
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using static CoastTestSurvey;

public partial class ShoreWaterQueryParity : AsyncSceneTest
{
    private enum Mode { Record, Verify }
    private const double RenderStep = 1.0 / 60;
    private static readonly Vector2[] CoastSites =
        [new(-15.375f, 30.625f), new(-5.5f, 31.5f), new(-10, 37), new(-24, 45), new(-72, 12), new(220, -165), WatchGrottoPool];
    private static readonly Vector2 FixedWorldSite = new(-27.75f, 37.25f);
    private Ocean _ocean;
    private CacheProbe _cache;
    private BinaryWriter _output;
    private BinaryReader _reference;
    private int _samples;

    protected override async Task RunTest()
    {
        Mode mode = RequiredVariable("SHORE_QUERY_MODE") switch {
            "record" => Mode.Record, "verify" => Mode.Verify, var value => throw new ArgumentException($"Unknown parity mode {value}.") };
        string path = RequiredVariable("SHORE_QUERY_PATH");
        using var stream = mode == Mode.Record ? File.Open(path, FileMode.CreateNew, System.IO.FileAccess.Write) : File.OpenRead(path);
        using var writer = mode == Mode.Record ? new BinaryWriter(stream) : null;
        using var reader = mode == Mode.Verify ? new BinaryReader(stream) : null;
        _output = writer;
        _reference = reader;
        _ocean = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(_ocean);
        _ocean.SetProcess(false);
        _ocean.SetPhysicsProcess(false);
        try { await Exercise(mode); }
        finally { _ocean.Free(); }
        if (reader != null && stream.Position != stream.Length) throw new InvalidDataException("Trailing shore parity records.");
        GD.Print($"SHORE_QUERY_PARITY_OK mode={mode} samples={_samples} path={path}");
        Quit();
    }

    private static string RequiredVariable(string name)
    {
        string value = System.Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException($"Set {name}.");
    }

    private async Task Exercise(Mode mode)
    {
        WatchGrottoSounding.Check(_ocean.Survey, WatchGrottoPool, "WATCH grotto pool");
        if (mode == Mode.Verify) _cache = new CacheProbe(_ocean, CoastSites.Length + 1);
        Capture("arrival");
        _ocean.SetSeaState(Vector2.Right);
        Capture("storm");
        for (int frame = 0; frame < 3; frame++)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            _ocean._Process(RenderStep);
            Capture($"storm-frame-{frame}");
        }
        _ocean.SetAirVelocity(new(-11, 19));
        Capture("gust");
        CheckGrottoTides();
        ChangeCoast();
        _cache?.CheckExactPosition(FixedWorldSite);
    }

    private void CheckGrottoTides()
    {
        float sill = WatchGrottoSounding.Sill;
        _ocean.SetTideLevel(1);
        Capture("high-tide");
        var flood = _ocean.SampleDrift(WatchGrottoPool);
        if (_ocean.WaveEnvelope <= sill || flood.Height <= sill || flood.Velocity == Vector2.Zero)
            throw new InvalidDataException($"WATCH grotto did not reconnect at flood tide: reach {_ocean.WaveEnvelope:R}, water {flood}.");
        _ocean.SetTideLevel(-2);
        Capture("isolated-pool");
        var ebb = _ocean.SampleDrift(WatchGrottoPool);
        if (_ocean.WaveEnvelope >= sill || ebb.Velocity != Vector2.Zero)
            throw new InvalidDataException($"WATCH grotto did not isolate at ebb tide: reach {_ocean.WaveEnvelope:R}, water {ebb}.");
        StationTidalSounding.RequireHeight(ebb.Height, sill, "WATCH grotto retained surface");
        GD.Print($"WATCH_GROTTO_TIDES flood_height={flood.Height:R} flood_velocity={flood.Velocity} ebb_height={ebb.Height:R} ebb_velocity={ebb.Velocity}");
    }

    private void ChangeCoast()
    {
        _ocean.SetOffshoreRise(24);
        Capture("offshore-rise");
        _ocean.GlobalTransform = new Transform3D(new Basis(Vector3.Up, 0.82f), new Vector3(-420, 9, 270));
        Capture("turned-station");
        _ocean.SetSeaState(Vector2.Down);
        Capture("calm-blend");
        _ocean._Process(RenderStep);
        Capture("calm-field");
        _ocean.GetNode<FftSea>("FFTSea").UpdateField(2.375f, Vector2.Right, FftSea.NominalStormScale);
        Capture("direct-fft");
        _ocean.EnvironmentRate = 0;
        _ocean._Process(RenderStep);
        Capture("paused");
        _ocean.EnvironmentRate = 20;
        _ocean.SetSeaState(Vector2.Right);
        _ocean._Process(RenderStep);
        Capture("resumed-fast");
    }

    private void Capture(string stage)
    {
        _cache?.BeginStep();
        CheckSite(stage, CoastSites.Length, FixedWorldSite);
        for (int index = 0; index < CoastSites.Length; index++)
        {
            Vector2 site = CoastSites[index];
            Vector3 world = _ocean.ToGlobal(new Vector3(site.X, 0, site.Y));
            CheckSite(stage, index, new Vector2(world.X, world.Z));
        }
        _cache?.CheckGridBoundary(_ocean, CoastSites.Length);
    }

    private void CheckSite(string stage, int site, Vector2 world)
    {
        float height = _ocean.SampleHeight(world);
        DriftWater drift = _ocean.SampleDrift(world);
        if (!float.IsFinite(height) || !float.IsFinite(drift.Height) || !drift.Velocity.IsFinite())
            throw new InvalidDataException($"Nonfinite sea at {stage}/{site}.");
        _cache?.Check(site, world, height, drift);
        foreach (float value in new[] { world.X, world.Y, height, drift.Height, drift.Velocity.X, drift.Velocity.Y })
        {
            if (_reference == null) _output.Write(value);
            else RequireBits(_reference.ReadSingle(), value, $"{stage}/{site}");
        }
        _samples++;
    }

    private static void RequireBits(float expected, float actual, string location)
    {
        if (BitConverter.SingleToInt32Bits(expected) != BitConverter.SingleToInt32Bits(actual))
            throw new InvalidDataException($"Water query mismatch at {location}: {actual:R} vs reference {expected:R}.");
    }

    // The reference build predates the sampler. Bind its real entry points only in the candidate process.
    private sealed class CacheProbe
    {
        private readonly object _sampler;
        private readonly MethodInfo _side;
        private readonly object _east, _south;
        private readonly Func<int, Vector2, float, DriftWater> _center;
        private readonly Func<long[]> _totals;
        internal readonly Action BeginStep;

        public CacheProbe(Ocean sea, int count)
        {
            var type = typeof(Ocean).Assembly.GetType("ShoreWaterSampler", throwOnError: true);
            _sampler = Activator.CreateInstance(type, sea, count) ?? throw new MissingMethodException(type.Name);
            MethodInfo Method(string name) => type.GetMethod(name) ?? throw new MissingMethodException(type.Name, name);
            BeginStep = Method("BeginPhysicsStep").CreateDelegate<Action>(_sampler);
            _center = Method("Center").CreateDelegate<Func<int, Vector2, float, DriftWater>>(_sampler);
            _totals = Method("Totals").CreateDelegate<Func<long[]>>(_sampler);
            _side = Method("Side");
            var axis = _side.GetParameters()[1].ParameterType;
            _east = Enum.Parse(axis, "East");
            _south = Enum.Parse(axis, "South");
        }

        internal void Check(int index, Vector2 world, float height, DriftWater drift)
        {
            DriftWater dry = _center(index, world, float.MaxValue);
            RequireBits(height, dry.Height, "dry center");
            if (dry.Velocity != Vector2.Zero) throw new InvalidDataException("Dry shore point acquired velocity.");
            DriftWater wet = _center(index, world, float.MinValue);
            RequireBits(drift.Height, wet.Height, "wet center");
            RequireBits(drift.Velocity.X, wet.Velocity.X, "flow east");
            RequireBits(drift.Velocity.Y, wet.Velocity.Y, "flow south");
            foreach (object axis in new[] { _east, _south })
                RequireBits(height, (float)_side.Invoke(_sampler, [index, axis, world]), "slope probe");
        }

        internal void CheckExactPosition(Vector2 site)
        {
            const int MovedCounter = 7, CenterHitCounter = 4;
            BeginStep();
            _center(0, site, float.MinValue);
            long[] before = _totals();
            _center(0, site, float.MinValue);
            _center(0, new Vector2(MathF.BitIncrement(site.X), site.Y), float.MinValue);
            long[] after = _totals();
            if (after[MovedCounter] != before[MovedCounter] + 1 || after[CenterHitCounter] != before[CenterHitCounter] + 1)
                throw new InvalidDataException("An identical query must hit once and a one-ULP move must miss once.");
        }

        internal void CheckGridBoundary(Ocean sea, int index)
        {
            float radius = sea.UniformGridRadius;
            foreach (float distance in new[] { MathF.BitDecrement(radius), radius, MathF.BitIncrement(radius), radius + Ocean.OrbitDifferenceM })
            {
                foreach (var direction in new[] { Vector2.Right, Vector2.Left, Vector2.Down, Vector2.Up, Vector2.One, -Vector2.One })
                {
                    var p = sea.ToGlobal(new Vector3(direction.X * distance, 0, direction.Y * distance));
                    var site = new Vector2(p.X, p.Z);
                    Check(index, site, sea.SampleHeight(site), sea.SampleDrift(site));
                }
            }
        }
    }
}
