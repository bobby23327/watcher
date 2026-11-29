using Godot;
using System;

internal sealed class VoyageBlowhole(VoyageObstacle obstacle)
{
    internal const float WarningSeconds = 2.1f;
    internal const float EruptionSeconds = 1.1f;
    internal const float WarningRange = 105f;
    internal const float ImpactRadius = 8f;
    private const float ActivationPressure = 0.24f;
    private readonly float _period = 13f + Mathf.PosMod(obstacle.Seed, 8);
    private readonly float _offset = Mathf.PosMod(obstacle.Seed, 197) * 0.1f;
    private double _cycle = double.NegativeInfinity;
    private double _skippedCycle = double.NegativeInfinity;
    private bool _warned;
    internal VoyageObstacle Obstacle { get; } = obstacle;
    internal float Age { get; private set; }
    internal float Pressure { get; private set; }
    internal bool Warning => Pressure >= ActivationPressure && Age < WarningSeconds;
    internal bool Erupting => Pressure >= ActivationPressure && Age >= WarningSeconds && Age < WarningSeconds + EruptionSeconds;
    internal MeshInstance3D WaterColumn;
    internal MeshInstance3D SurgeColumn;

    internal void Seek(float waveSeconds)
    {
        _skippedCycle = CycleAt(waveSeconds);
        _cycle = _skippedCycle;
        Pressure = 0f;
        _warned = false;
    }

    internal void Observe(float waveSeconds, float head)
    {
        double cycle = CycleAt(waveSeconds);
        if (cycle != _cycle)
        {
            _cycle = cycle;
            Pressure = 0f;
            _warned = false;
        }
        Age = (float)(waveSeconds + _offset - cycle * _period);
        if (cycle != _skippedCycle && Age < WarningSeconds)
            Pressure = Mathf.Max(Pressure, Mathf.SmoothStep(0.14f, 1.65f, head));
    }

    internal bool TakeWarning()
    {
        if (_warned || !Warning) return false;
        _warned = true;
        return true;
    }

    internal ulong EventId => ((ulong)(uint)Obstacle.Seed << 32) | (uint)((long)_cycle + 1);

    private double CycleAt(float waveSeconds) => Math.Floor(((double)waveSeconds + _offset) / _period);
}
