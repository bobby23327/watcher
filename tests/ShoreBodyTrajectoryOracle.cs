using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public partial class ShoreBodyTrajectoryOracle : AsyncSceneTest
{
    private const int PhysicsHz = 60, PieceCount = 446, TickCount = 576;
    private const int PauseAt = 128, ResumeAt = 152, FastAt = 192, NormalAt = 272;
    private const int SeaFrameTicks = 8;
    private const double PhysicsStep = 1.0 / PhysicsHz;
    private const float CargoX = 1100, CargoAreaLeft = 1000;
    private const string OutputVariable = "SHORE_TRAJECTORY_PATH";
    private readonly AnalyticSea _sea = new();
    private readonly float _gravity = ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle();
    private Strandline _strand;
    private ShoreBody[] _bodies;
    private DriftItem _cargo;
    private BinaryWriter _writer;
    private double _clock;
    private int _rate = 1, _groundings, _refloats, _firstPhysics, _firstRender;

    protected override async Task RunTest()
    {
        if (Engine.PhysicsTicksPerSecond != PhysicsHz) throw new InvalidOperationException("Trajectory requires 60 Hz physics.");
        string path = System.Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException($"Set {OutputVariable} to a writable filename.");
        using var writer = new BinaryWriter(File.Create(path));
        _writer = writer;
        LoadCoast();
        LoadCargo();
        WriteHeader();
        for (int tick = 0; tick < TickCount; tick++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            Step(tick);
        }
        if (_groundings == 0 || _refloats == 0) throw new InvalidOperationException($"Cargo transitions missing: {_groundings} landings, {_refloats} refloats.");
        GD.Print($"SHORE_TRAJECTORY_OK ticks={TickCount} bodies={PieceCount} cargo={_cargo.ArrivalId} groundings={_groundings} refloats={_refloats} path={path}");
        Quit();
    }

    private void LoadCoast()
    {
        var coast = GD.Load<PackedScene>("res://world/island/littoral/littoral.tscn").Instantiate<Node3D>();
        Root.AddChild(coast);
        _strand = coast.GetNode<Strandline>("ShingleAndWrack");
        _bodies = Enumerable.Range(0, _strand.GetBoneCount()).Select(i => _strand.GetNode<ShoreBody>(_strand.GetBoneName(i).ToString())).ToArray();
        if (_bodies.Length != PieceCount) throw new InvalidOperationException($"Expected {PieceCount} authored bodies, found {_bodies.Length}.");
        _strand.BindOcean(_sea);
        _strand.SetPhysicsProcess(false);
    }

    private void LoadCargo()
    {
        var ground = new StaticBody3D { Position = new(CargoX, -0.25f, 0) };
        ground.SetMeta(GroundSurface.Metadata, new GroundSurface { SupportsStranding = true });
        ground.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(60, 0.5f, 60) } });
        Root.AddChild(ground);
        _cargo = GD.Load<PackedScene>("res://world/island/flotsam/cargo_board.tscn").Instantiate<DriftItem>();
        _cargo.Position = new(CargoX, 0.25f, 0);
        _cargo.ArrivalId = 1;
        Root.AddChild(_cargo);
        _cargo.Launch(Vector2.Zero);
    }

    private void WriteHeader()
    {
        _writer.Write(Encoding.ASCII.GetBytes("STR3"));
        _writer.Write(PieceCount);
        _writer.Write(TickCount);
        foreach (var body in _bodies.Append<ShoreBody>(_cargo))
        {
            _writer.Write(body.Name.ToString());
            _writer.Write((byte)body.Kind);
            _writer.Write(body.Response.DistributedLift);
            Write(body.HalfSize);
        }
    }

    private void Step(int tick)
    {
        int physics = (int)Engine.GetPhysicsFrames(), render = (int)Engine.GetProcessFrames();
        if (tick == 0) { _firstPhysics = physics; _firstRender = render; }
        if (physics - _firstPhysics != tick) throw new InvalidOperationException($"Missed Jolt tick {tick}.");
        SetRate(tick);
        _sea.Publish(tick);
        _clock += PhysicsStep * _rate;
        _strand._PhysicsProcess(PhysicsStep);
        bool changed = ObserveCargo();
        _writer.Write(tick);
        _writer.Write(render - _firstRender);
        _writer.Write(_rate);
        _writer.Write(_clock);
        _writer.Write(_sea.ShoreQueryVersion);
        _writer.Write((int)_cargo.State);
        _writer.Write(changed);
        _writer.Write(_cargo.ArrivalId);
        _sea.WriteCounters(_writer);
        for (int i = 0; i < _bodies.Length; i++) WriteBody(_bodies[i], _strand.GetBonePose(i), tick);
        WriteBody(_cargo, _cargo.Transform, tick);
    }

    private void SetRate(int tick)
    {
        int next = tick < PauseAt || tick >= ResumeAt && tick < FastAt || tick >= NormalAt ? 1 : tick < ResumeAt ? 0 : 20;
        if (_rate == next) return;
        if ((_rate == 0) != (next == 0)) _cargo.PauseWater(next == 0);
        _strand.EnvironmentRate = next;
        _rate = next;
    }

    private bool ObserveCargo()
    {
        if (_rate == 0) return false;
        _cargo.Observe(_sea, _clock);
        bool changed = _cargo.CheckSupport((float)(PhysicsStep * _rate));
        _cargo.ApplyWater();
        if (changed && _cargo.State == DriftItem.Passage.Stranded) _groundings++;
        if (changed && _cargo.State == DriftItem.Passage.Afloat) _refloats++;
        return changed;
    }

    private void WriteBody(ShoreBody body, Transform3D display, int tick)
    {
        var sample = new Sample(body);
        bool fresh = sample.Observed && sample.Time == _clock && _rate > 0;
        if (tick == ResumeAt && (!fresh || sample.Rise != 0)) throw new InvalidOperationException($"Resume history on {body.Name}: fresh={fresh}, rise={sample.Rise}.");
        int flags = (sample.Observed ? 1 : 0) | (sample.Wet ? 2 : 0) | (body.Freeze ? 4 : 0) | (sample.Released ? 8 : 0) | (fresh ? 16 : 0);
        _writer.Write((byte)flags);
        _writer.Write(sample.Time);
        Write(body.GlobalTransform);
        Write(body.LinearVelocity);
        Write(body.AngularVelocity);
        Write(display);
        Write(sample.Site);
        _writer.Write(sample.Height);
        Write(sample.Gradient);
        _writer.Write(sample.Rise);
        Write(sample.Wet && sample.Observed ? sample.Flow : Vector2.Zero);
        _writer.Write(body.FloatSupport);
        WriteLoads(body, sample);
    }

    private void WriteLoads(ShoreBody body, in Sample sample)
    {
        Vector3 force = default, moment = default;
        Vector3 half = body.HalfSize;
        Vector3 corner = new(half.X * 0.72f, 0, half.Z * 0.60f);
        Span<Vector3> points = stackalloc Vector3[4] { corner, -corner, new(corner.X, 0, -corner.Z), new(-corner.X, 0, corner.Z) };
        int probes = body.Response.DistributedLift ? 4 : 1;
        if (probes == 1) points[0] = new(half.X * 0.13f, half.Y * 0.45f, 0);
        for (int i = 0; i < 4; i++)
        {
            var load = Vector3.Zero;
            Vector3 arm = body.GlobalBasis * points[i];
            if (i < probes && sample.Observed && sample.Wet && _rate != 0)
                load = ProbeLoad(body, sample, arm, 1f / probes);
            force += load;
            moment += arm.Cross(load);
            Write(load);
        }
        Write(force);
        Write(moment);
    }

    private Vector3 ProbeLoad(ShoreBody body, in Sample sample, Vector3 arm, float share)
    {
        Vector3 point = body.GlobalPosition + arm;
        float water = sample.Height + sample.Gradient.Dot(new Vector2(point.X, point.Z) - sample.Site);
        float immersed = Mathf.Clamp(0.5f + (water - point.Y) / (2 * body.HalfSize.Y), 0, 1);
        Vector3 waterSpeed = new(sample.Flow.X, sample.Rise, sample.Flow.Y);
        Vector3 relative = waterSpeed - (body.LinearVelocity + body.AngularVelocity.Cross(arm));
        return (relative * body.Response.DragPerSecond + Vector3.Up * (_gravity * body.Response.FullLiftToWeight)) * (immersed * share * body.Mass);
    }

    private void Write(Transform3D pose) { Write(pose.Origin); Write(pose.Basis.X); Write(pose.Basis.Y); Write(pose.Basis.Z); }
    private void Write(Vector3 v) { _writer.Write(v.X); _writer.Write(v.Y); _writer.Write(v.Z); }
    private void Write(Vector2 v) { _writer.Write(v.X); _writer.Write(v.Y); }

    private static Func<ShoreBody, T> Read<T>(string name)
    {
        var field = typeof(ShoreBody).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(ShoreBody).FullName, name);
        return body => (T)field.GetValue(body);
    }

    private readonly record struct Sample(bool Observed, bool Wet, bool Released, double Time, Vector2 Site, float Height, Vector2 Gradient, float Rise, Vector2 Flow)
    {
        private static readonly Func<ShoreBody, bool> Seen = Read<bool>("_observed"), Near = Read<bool>("_nearWater"), Active = Read<bool>("_released");
        private static readonly Func<ShoreBody, double> Clock = Read<double>("_lastSample");
        private static readonly Func<ShoreBody, float> Elevation = Read<float>("_height"), Swash = Read<float>("_rise");
        private static readonly Func<ShoreBody, Vector2> Origin = Read<Vector2>("_sampleAt"), Slope = Read<Vector2>("_gradient"), Velocity = Read<Vector2>("_current");
        public Sample(ShoreBody body) : this(Seen(body), Near(body), Active(body), Clock(body), Origin(body), Elevation(body), Slope(body), Swash(body),
            Seen(body) && Near(body) ? Velocity(body) : Vector2.Zero) { }
    }

    private sealed class AnalyticSea : IDriftSea, IShoreWaterField
    {
        private const float CoastDx = 0.032f, CoastDz = -0.019f;
        private int _phase = -1, _centres, _velocity, _height, _legacy;
        public ulong ShoreQueryVersion { get; private set; }
        public bool SupportsParallelReads => true;
        public float WaveRmsMeters => 1.6f;
        public float MeanDepthAt(Vector2 site) => 5;

        public void Publish(int tick)
        {
            _centres = _velocity = _height = _legacy = 0;
            if (tick >= PauseAt && tick < ResumeAt) return;
            int phase = tick / SeaFrameTicks;
            if (_phase == phase) return;
            _phase = phase;
            ShoreQueryVersion++;
        }

        private float Elevation(Vector2 site)
        {
            int tick = _phase * SeaFrameTicks;
            if (site.X > CargoAreaLeft) return tick < 40 || tick >= 400 ? 1.25f : -1f;
            float level = tick < 32 ? -3 : tick < 112 ? Mathf.Lerp(-3, 3.4f, (tick - 32) / 80f) :
                tick < 264 ? 3.4f : tick < 336 ? Mathf.Lerp(3.4f, -3, (tick - 264) / 72f) : tick < 400 ? -3 : 2.1f;
            return level + CoastDx * site.X + CoastDz * site.Y;
        }

        private Vector2 Flow(Vector2 site) => site.X > CargoAreaLeft ? Vector2.Zero :
            new(0.8f * Mathf.Cos(_phase * 0.21f), 1.2f * Mathf.Sin(_phase * 0.36f));
        public float SampleHeight(Vector2 site) { _height++; return Elevation(site); }
        public DriftWater SampleDrift(Vector2 site) { _legacy++; return new(Elevation(site), Flow(site)); }
        public ShoreWaterPoint ResolveShorePoint(Vector2 site)
        {
            Interlocked.Increment(ref _centres);
            return new(Elevation(site), site, site, false);
        }

        public Vector2 ShoreVelocity(in ShoreWaterPoint point)
        {
            Interlocked.Increment(ref _velocity);
            return Flow(point.Local);
        }

        internal void WriteCounters(BinaryWriter output)
        {
            output.Write(_legacy); output.Write(_centres); output.Write(_velocity); output.Write(_height);
        }
    }
}
