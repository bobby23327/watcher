using Godot;
using Watcher.Domain.Coast;
using System;
using System.Collections.Generic;

public partial class OffshoreFlotsam : Node3D, IEnvironmentPlayback
{
    [Signal] public delegate void PassageChangedEventHandler(long arrivalId, StringName typeId, DriftItem.Passage passage, Vector3 worldPosition);
    [Export] public FlotsamSupply Supply { get; set; }
    public IReadOnlyList<DriftItem> ActiveItems => _items;
    private readonly List<DriftItem> _items = new();
    private readonly RandomNumberGenerator _rng = new();
    private const float ObserveSeconds = 1f / 12f;
    private const int SourceAttempts = 12;
    private IDriftSea _sea;
    private OperatingWaters _operatingWaters;
    private long _serial;
    private double _clock, _lastObservation;
    private float _remaining, _rate = 1;
    private bool _voyageDormant;
    private bool WaterPaused => _rate == 0f || _voyageDormant;

    public float EnvironmentRate
    {
        set
        {
            if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            bool wasPaused = WaterPaused;
            _rate = value;
            ApplyWaterPause(wasPaused);
        }
    }

    internal void SetVoyageDormant(bool dormant)
    {
        if (_voyageDormant == dormant) return;
        bool wasPaused = WaterPaused;
        _voyageDormant = dormant;
        ApplyWaterPause(wasPaused);
        SetPhysicsProcess(!dormant && _sea != null);
    }

    private void ApplyWaterPause(bool wasPaused)
    {
        bool paused = WaterPaused;
        if (paused == wasPaused) return;
        foreach (var item in _items) item.PauseWater(paused);
        _lastObservation = _clock - ObserveSeconds;
    }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Supply);
        _operatingWaters = Supply.Validate();
        _rng.Seed = (ulong)Supply.Seed;
        _remaining = NextInterval();
        SetPhysicsProcess(_sea != null && !_voyageDormant);
    }

    public void BindOcean(IDriftSea sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        _sea = sea;
        SetPhysicsProcess(!_voyageDormant);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_rate == 0) return;
        float seconds = (float)delta * _rate;
        _clock += seconds;
        AdvanceSupply(seconds);
        float interval = (float)(_clock - _lastObservation);
        bool observe = interval >= ObserveSeconds;
        if (observe) _lastObservation = _clock;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            if (!GodotObject.IsInstanceValid(item) || item.IsQueuedForDeletion()) { _items.RemoveAt(i); continue; }
            if (observe && ObserveItem(item, i, interval)) continue;
            item.ApplyWater();
        }
    }

    private bool ObserveItem(DriftItem item, int index, float interval)
    {
        var local = ToLocal(item.GlobalPosition);
        var site = new CoastXZ(new(local.X, local.Z));
        if (item.State == DriftItem.Passage.Afloat && !_operatingWaters.Contains(site))
        {
            _items.RemoveAt(index);
            Notify(item, DriftItem.Passage.LeftWaters);
            item.QueueFree();
            return true;
        }
        item.Observe(_sea, _clock);
        if (item.CheckSupport(interval)) Notify(item, item.State);
        return false;
    }

    private void AdvanceSupply(float seconds)
    {
        if (_items.Count >= Supply.Capacity || _sea.WaveRmsMeters < Supply.RoughSeaRmsM) return;
        _remaining -= seconds;
        if (_remaining > 0) return;
        _remaining = NextInterval();
        var area = Supply.SourceArea;
        for (int i = 0; i < SourceAttempts; i++)
        {
            var local = area.Position + area.Size * new Vector2(_rng.Randf(), _rng.Randf());
            var site = SiteLayout.Horizontal(ToGlobal(new Vector3(local.X, 0, local.Y)));
            float depth = _sea.MeanDepthAt(site);
            if (depth < Supply.WaterDepthM.X || depth > Supply.WaterDepthM.Y) continue;
            var water = _sea.SampleDrift(site);
            var position = new Vector3(site.X, water.Height, site.Y);
            if (!HasOpenWater(position)) continue;
            Release(position, water.Velocity);
            return;
        }
    }

    private bool HasOpenWater(Vector3 surface)
    {
        // A trough over a sandbank or a pier above the sea cannot supply floating cargo.
        using var ray = PhysicsRayQueryParameters3D.Create(surface + Vector3.Up * 32, surface + Vector3.Down * 0.8f, 1);
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
        return hit.Count == 0;
    }

    private void Release(Vector3 position, Vector2 waterVelocity)
    {
        var scene = Supply.Cargo[_rng.RandiRange(0, Supply.Cargo.Length - 1)];
        var item = scene.Instantiate<DriftItem>();
        item.ArrivalId = ++_serial;
        item.Position = ToLocal(position - Vector3.Up * item.HalfSize.Y);
        item.Rotation = Vector3.Up * _rng.RandfRange(-Mathf.Pi, Mathf.Pi);
        AddChild(item);
        _items.Add(item);
        item.Launch(waterVelocity);
        item.Observe(_sea, _clock);
        Notify(item, DriftItem.Passage.Afloat);
    }

    private float NextInterval() => _rng.RandfRange(Supply.IntervalSeconds.X, Supply.IntervalSeconds.Y);

    private void Notify(DriftItem item, DriftItem.Passage state) =>
        EmitSignal(SignalName.PassageChanged, item.ArrivalId, item.TypeId, (int)state, item.GlobalPosition);
}
