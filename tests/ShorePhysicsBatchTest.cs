using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ShorePhysicsBatchTest : AsyncSceneTest
{
    private const int PhysicsHz = 60, WarmupSteps = 160, MeasuredSteps = 960, StormRate = 20, ReplaySeed = 40352;
    private const double AfternoonHour = 15;
    private const string OutputVariable = "SHORE_TIMING_PATH";
    private static readonly Vector3 SouthShoreEye = new(0.05f, 3.919519f, 22.3f), SouthShoreAim = new(-6, 2.22f, 52);
    private WatchStation _station;
    private ShoreBody[] _bodies;
    private ShoreWaterSampler _serial, _batch;
    private ShoreWaterObservation[] _reference;
    private long _startFrame;

    protected override async Task RunTest()
    {
        if (Engine.PhysicsTicksPerSecond != PhysicsHz)
            throw new InvalidOperationException("The shore storm replay requires 60 Hz physics.");
        string output = System.Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrWhiteSpace(output))
            throw new ArgumentException($"Set {OutputVariable} to a writable filename.");
        using var result = new StreamWriter(output);
        try
        {
            PrepareStorm();
            await MeasureStorm(result);
        }
        finally { _station?.Free(); }
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private async Task MeasureStorm(StreamWriter result)
    {
        result.WriteLine("step,frame,serial_ticks,batch_ticks,serial_bytes,batch_bytes");
        for (int step = 0; step < WarmupSteps + MeasuredSteps; step++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            MeasureStep(step, result);
            CheckSamples(step);
        }
        long[] counts = _batch.Totals();
        if (!_serial.Totals().SequenceEqual(counts))
            throw new InvalidDataException("Batch observation changed the number of water queries.");
        GD.Print($"SHORE_BATCH_OK rate={StormRate} bodies={_bodies.Length} hz={Stopwatch.Frequency} steps={MeasuredSteps} queries={string.Join(",", counts)}");
    }

    private void PrepareStorm()
    {
        GD.Seed(ReplaySeed);
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _station.InitialPreset = WeatherPreset.Squall;
        Root.AddChild(_station);
        var ocean = _station.Ocean.GetNode<Ocean>("Sea");
        ocean.EnableVoyage();
        var camera = new Camera3D { Position = SouthShoreEye };
        _station.AddChild(camera);
        camera.LookAt(SouthShoreAim);
        camera.MakeCurrent();
        if (_station.Clock.SetHour(AfternoonHour) != Error.Ok || _station.Clock.SetRateMultiplier(StormRate) != Error.Ok)
            throw new InvalidOperationException("Unable to activate the fixed storm rate.");
        var coast = _station.Coast.Strandline;
        _bodies = Enumerable.Range(0, coast.GetBoneCount())
            .Select(index => coast.GetNode<ShoreBody>(coast.GetBoneName(index).ToString())).ToArray();
        _reference = new ShoreWaterObservation[_bodies.Length];
        _serial = new ShoreWaterSampler(ocean, _bodies.Length);
        _batch = new ShoreWaterSampler(ocean, _bodies.Length);
        if (!_batch.CanBatch(_bodies.Length))
            throw new InvalidOperationException("The storm test requires enough shoreline pieces and CPUs to batch.");
    }

    private void MeasureStep(int step, StreamWriter result)
    {
        long frame = (long)Engine.GetProcessFrames();
        if (step == WarmupSteps) _startFrame = frame;
        (long Ticks, long Bytes) serial, batch;
        // Reverse order between steps to balance the effect of warm sample data in the CPU cache.
        if ((step & 1) == 0)
        {
            serial = MeasureSerial();
            batch = MeasureBatch();
        }
        else
        {
            batch = MeasureBatch();
            serial = MeasureSerial();
        }
        if (step >= WarmupSteps)
            result.WriteLine(FormattableString.Invariant($"{step - WarmupSteps},{frame - _startFrame},{serial.Ticks},{batch.Ticks},{serial.Bytes},{batch.Bytes}"));
    }

    private (long Ticks, long Bytes) MeasureSerial()
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        _serial.BeginPhysicsStep();
        for (int index = 0; index < _bodies.Length; index++)
        {
            var probe = _bodies[index].CaptureWaterProbe();
            _reference[index] = _serial.Observe(index, in probe);
        }
        return (Stopwatch.GetTimestamp() - start, GC.GetAllocatedBytesForCurrentThread() - bytes);
    }

    private (long Ticks, long Bytes) MeasureBatch()
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        _batch.BeginPhysicsStep();
        for (int index = 0; index < _bodies.Length; index++)
        {
            var probe = _bodies[index].CaptureWaterProbe();
            _batch.Queue(index, in probe);
        }
        _batch.ResolveQueued();
        return (Stopwatch.GetTimestamp() - start, GC.GetAllocatedBytesForCurrentThread() - bytes);
    }

    private void CheckSamples(int step)
    {
        for (int slot = 0; slot < _bodies.Length; slot++)
        {
            var (index, sample) = _batch.GetResolved(slot);
            if (index != slot || sample != _reference[index])
                throw new InvalidDataException($"Shore sample mismatch at step {step}, queue slot {slot}.");
        }
    }
}
