using Godot;
using System;
using System.Diagnostics;
using System.Threading;
using Watcher.Domain.Environment;

public partial class PatrolAuditCounters : RefCounted
{
    private WatchStation _station;
    private Surf _surf;
    private int _strikes;
    private readonly long[] _snapshotTicks = new long[Enum.GetValues<FftSea.SnapshotStage>().Length];
    private long _snapshotPublications;

    public void MeasureFftSnapshots(WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        station.Ocean.Sea.GetNode<FftSea>("FFTSea").SnapshotMeasured = RecordSnapshotStage;
    }

    private void RecordSnapshotStage(FftSea.SnapshotStage stage, long ticks)
    {
        Interlocked.Add(ref _snapshotTicks[(int)stage], ticks);
        if (stage == FftSea.SnapshotStage.TextureUpdate) _snapshotPublications++;
    }

    public double[] TakeFftSnapshotMetrics()
    {
        double ticksToMicroseconds = 1_000_000d / Stopwatch.Frequency;
        var result = new double[_snapshotTicks.Length + 1];
        for (int index = 0; index < _snapshotTicks.Length; index++)
            result[index] = Interlocked.Exchange(ref _snapshotTicks[index], 0) * ticksToMicroseconds;
        result[^1] = _snapshotPublications;
        _snapshotPublications = 0;
        return result;
    }

    public long MainBytes() => GC.GetAllocatedBytesForCurrentThread();
    public long ProcessBytes(bool precise) => GC.GetTotalAllocatedBytes(precise);
    public Vector3I Collections() => new(GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));

    public bool UsesFixedFrameClock()
    {
        // Godot filters its own switches out of OS.GetCmdlineArgs before the scene script runs.
        foreach (string option in System.Environment.GetCommandLineArgs())
        {
            if (option == "--") break;
            if (option == "--fixed-fps" || option.StartsWith("--fixed-fps=", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    public Vector2I GullSweeps(Gulls flock)
    {
        ArgumentNullException.ThrowIfNull(flock);
        var (exact, broad) = flock.SweepStats;
        return new(exact, broad);
    }

    public void BeginPeak(WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        _station = station;
        _surf = station.Ocean.GetNode<Surf>("Sea/Surf");
        _surf.RockStruck += CountStrike;
    }

    private void CountStrike(Vector3 position, float speed) => _strikes++;

    public Vector4 PeakSample()
    {
        var birds = _station.Ocean.Birds;
        int offshore = 0;
        for (int i = 0; i < Gulls.FlockSize; i++)
            if (birds.Observe(i).Mode == GullActivity.Offshore) offshore++;
        var air = _station.Ocean.Conditions;
        return new(air.WindSpeed, air.RainRate, _strikes, offshore);
    }

    public void EndPeak() => _surf.RockStruck -= CountStrike;
}
