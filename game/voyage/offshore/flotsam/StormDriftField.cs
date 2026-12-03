using Godot;
using System;
using System.Collections.Generic;

internal sealed class StormDriftField
{
    internal const int Capacity = 36;
    private const int PerSource = 4;
    private const int IntegrationStepsPerFrame = 40;
    private const float ReleaseClearance = 850f;
    private const float RetentionSeconds = 4f * IslandClock.DaySeconds;
    private const float SightDistance = 510f;
    private const ulong SeedDomain = 0xfba4ef921726c5b1UL;

    internal sealed class Item(OffshoreDriftSource source)
    {
        internal readonly OffshoreDriftSource Source = source;
        internal FlotsamDrift.Track Track;
        internal readonly List<Vector2I> Cells = new(8);
        internal readonly float Yaw = YawFor(source.Id);
        internal double Expiry => Source.ReleasedAt + RetentionSeconds;
        internal FlotsamDriftPoint At(double now) => Track.At(now - Source.ReleasedAt);
        internal void Advance(FlotsamDrift drift)
        {
            Track ??= new(new(new(Source.X, Source.Z), new(Source.WindX, Source.WindZ), Source.TideHour));
            Track.Advance(drift);
        }
    }

    private static float YawFor(ulong id) => OffshoreSeed.Unit(ref id) * Mathf.Tau;

    private readonly VoyageChart _chart;
    private FlotsamDrift _drift;
    private readonly Dictionary<ulong, Item> _items = new(Capacity);
    private readonly Queue<Item> _pending = new(Capacity);
    private readonly Dictionary<Vector2I, List<Item>> _index = new();
    private readonly HashSet<ulong> _seen = new(Capacity);
    private readonly List<Item> _expired = new(Capacity);
    private bool _stormActive;
    private Vector2 _wind;
    private double _nextExpiry = double.PositiveInfinity;
    private ulong _lastBuildFrame = ulong.MaxValue;

    internal StormDriftField(VoyageChart chart) => _chart = chart;
    internal bool HasIndexedItems => _index.Count > 0;
    internal bool HasPendingTracks => _pending.Count > 0;

    internal void ObserveStorm(bool formal, bool squall, Vector2 wind, double now, double hour,
        ulong seed, Vector2 player, Vector2 boat)
    {
        if (!formal) return;
        if (squall)
        {
            _stormActive = true;
            _wind = wind;
            return;
        }
        if (!_stormActive) return;
        _stormActive = false;
        Release(now, hour, seed, player, boat);
    }

    private void Release(double now, double hour, ulong seed, Vector2 player, Vector2 boat)
    {
        if (_items.Count == Capacity) return;
        _drift ??= new(_chart);
        ulong random = OffshoreSeed.Mix(seed ^ SeedDomain ^ (ulong)BitConverter.DoubleToInt64Bits(now));
        for (int i = 0; i < PerSource; i++)
        foreach (var source in _drift.Currents.StormSources)
        {
            if (_items.Count == Capacity) return;
            Vector2 at = source.Position + new Vector2(OffshoreSeed.Unit(ref random), OffshoreSeed.Unit(ref random)) * source.Size;
            if (at.DistanceSquaredTo(player) < ReleaseClearance * ReleaseClearance ||
                at.DistanceSquaredTo(boat) < ReleaseClearance * ReleaseClearance) continue;
            ulong id;
            do id = OffshoreSeed.Next(ref random);
            while (id is 0 or ulong.MaxValue || _items.ContainsKey(id));
            Enqueue(new(id, now, at.X, at.Y, _wind.X, _wind.Y, hour));
        }
    }

    private void Enqueue(OffshoreDriftSource source)
    {
        var item = new Item(source);
        _items.Add(source.Id, item);
        _pending.Enqueue(item);
        _nextExpiry = Math.Min(_nextExpiry, item.Expiry);
    }

    internal void Step(double now)
    {
        if (now >= _nextExpiry) Expire(now);
        if (_pending.Count == 0) return;
        ulong frame = Engine.GetProcessFrames();
        if (frame == _lastBuildFrame) return;
        _lastBuildFrame = frame;
        Build(IntegrationStepsPerFrame);
    }

    private void Build(int budget)
    {
        while (budget > 0 && _pending.TryPeek(out var item))
        {
            item.Advance(_drift);
            budget--;
            if (!item.Track.Complete) continue;
            _pending.Dequeue();
            if (_items.ContainsKey(item.Source.Id)) Index(item);
        }
    }

    private void Index(Item item)
    {
        foreach (var point in item.Track.Points)
        {
            var cell = VoyageChartIndex.Cell(point.ChartXZ);
            if (item.Cells.Contains(cell)) continue;
            item.Cells.Add(cell);
            if (!_index.TryGetValue(cell, out var bucket)) _index.Add(cell, bucket = new());
            bucket.Add(item);
        }
    }

    internal void GatherAfloat(double now, Vector2 boat, List<FlotsamVisualItem> output, int limit)
    {
        if (_index.Count == 0) return;
        _seen.Clear();
        var center = VoyageChartIndex.Cell(boat);
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
        {
            if (!_index.TryGetValue(center + new Vector2I(x, z), out var bucket)) continue;
            foreach (var item in bucket)
            {
                if (output.Count >= limit) return;
                if (!_seen.Add(item.Source.Id)) continue;
                var point = item.At(now);
                if (point.State != FlotsamDriftState.Afloat) continue;
                float distance = boat.DistanceSquaredTo(point.ChartXZ);
                if (distance >= SightDistance * SightDistance) continue;
                float fade = 1f - Mathf.SmoothStep(480f, SightDistance, Mathf.Sqrt(distance));
                output.Add(new(item.Source.Id, FlotsamKind.Driftwood, point.ChartXZ, 1f, item.Yaw, fade, item.Yaw));
            }
        }
    }

    internal void GatherStranded(double now, Vector2 player, float range, List<Item> output, int limit)
    {
        output.Clear();
        if (_index.Count == 0) return;
        _seen.Clear();
        var min = VoyageChartIndex.Cell(player - Vector2.One * range);
        var max = VoyageChartIndex.Cell(player + Vector2.One * range);
        for (int z = min.Y; z <= max.Y; z++)
        for (int x = min.X; x <= max.X; x++)
        {
            if (!_index.TryGetValue(new(x, z), out var bucket)) continue;
            foreach (var item in bucket)
            {
                if (output.Count == limit) return;
                var point = item.At(now);
                if (point.State == FlotsamDriftState.Stranded && _seen.Add(item.Source.Id) &&
                    point.ChartXZ.DistanceSquaredTo(player) < range * range) output.Add(item);
            }
        }
    }

    internal bool Collect(ulong id)
    {
        if (!_items.Remove(id, out var item)) return false;
        RemoveIndex(item);
        return true;
    }

    private void RemoveIndex(Item item)
    {
        foreach (var cell in item.Cells)
        {
            var bucket = _index[cell];
            bucket.Remove(item);
            if (bucket.Count == 0) _index.Remove(cell);
        }
    }

    private void Expire(double now)
    {
        _expired.Clear();
        _nextExpiry = double.PositiveInfinity;
        foreach (var item in _items.Values)
        {
            if (item.Expiry <= now) _expired.Add(item);
            else _nextExpiry = Math.Min(item.Expiry, _nextExpiry);
        }
        foreach (var item in _expired) Collect(item.Source.Id);
    }

    internal OffshoreDriftState Capture()
    {
        if (_items.Count == 0 && !_stormActive) return null;
        var sources = new OffshoreDriftSource[_items.Count];
        int index = 0;
        foreach (var item in _items.Values) sources[index++] = item.Source;
        return new(_stormActive, _wind.X, _wind.Y, sources);
    }

    internal void Restore(OffshoreDriftState state)
    {
        _items.Clear();
        _pending.Clear();
        _index.Clear();
        _nextExpiry = double.PositiveInfinity;
        _stormActive = state?.StormActive ?? false;
        _wind = state == null ? Vector2.Zero : new(state.WindX, state.WindZ);
        if (state == null || state.Sources.Length == 0) return;
        _drift ??= new(_chart);
        foreach (var source in state.Sources) Enqueue(source);
    }
}
