using Godot;
using System.Collections.Generic;
using System.IO;

internal sealed class StationDetailStreaming(WatchStation station)
{
    private sealed class Detail(StationDetailModel model)
    {
        internal readonly StationDetailModel Model = model;
        internal PackedScene Scene = ResourceLoader.GetCachedRef(model.ModelPath) as PackedScene;
        internal VoyageSceneSlot Reader;
        internal Node3D Staged;
        internal RegionalGraphicsWarmup Warmup;
        internal bool InProgress => Reader != null || Staged != null;
    }

    private const float NearbyMeters = 96f;
    private const double DistantDelaySeconds = 5.0;
    private readonly List<Detail> _pending = [];
    private readonly int _initialDraw = Engine.GetFramesDrawn();
    private bool _firstDraw = DisplayServer.GetName() == "headless";
    private double _seconds;

    internal void Enqueue(StationDetailModel model) => _pending.Add(new(model));

    internal bool HasPendingWithin(Node root)
    {
        foreach (var detail in _pending)
            if (root.IsAncestorOf(detail.Model)) return true;
        return false;
    }

    internal void Tick(Vector3 eye, double seconds, Node previewRoot = null)
    {
        if (_pending.Count == 0) return;
        if (!_firstDraw && Engine.GetFramesDrawn() <= _initialDraw) return;
        _firstDraw = true;
        _seconds += seconds;
        if (NextDetail(eye, previewRoot) is { } next) Advance(next);
    }

    private Detail NextDetail(Vector3 eye, Node previewRoot)
    {
        float nearest = previewRoot != null || _seconds >= DistantDelaySeconds
            ? float.PositiveInfinity : NearbyMeters * NearbyMeters;
        Detail next = null;
        foreach (var detail in _pending)
        {
            if (previewRoot != null && !previewRoot.IsAncestorOf(detail.Model)) continue;
            if (detail.InProgress) return detail;
            float distance = eye.DistanceSquaredTo(detail.Model.GlobalPosition);
            if (distance >= nearest) continue;
            nearest = distance;
            next = detail;
        }
        return next;
    }

    private void Advance(Detail detail)
    {
        if (detail.Scene == null)
        {
            Read(detail);
            return;
        }
        if (detail.Warmup is { IsComplete: false, CanAdvance: false }) return;
        if (!ClaimFrame()) return;
        if (detail.Staged == null) detail.Staged = detail.Model.InstantiateModel(detail.Scene);
        else if (detail.Warmup == null) detail.Warmup = RegionalGraphicsWarmup.Create(station, detail.Staged);
        else if (!detail.Warmup.IsComplete) detail.Warmup.Advance();
        else Attach(detail);
    }

    private bool ClaimFrame() => RegionalStreamFrameBudget.TryClaimScenery(station, RegionalStreamLane.StationDetail);

    private void Read(Detail detail)
    {
        if (detail.Reader == null)
        {
            if (!ClaimFrame()) return;
            detail.Reader = new(detail.Model.ModelPath, Vector2.Zero, VoyageSceneSlot.Layer.Near);
            detail.Reader.Request();
        }
        else if (detail.Reader.State == VoyageSceneSlot.Phase.Reading) detail.Reader.Poll();
        if (detail.Reader.State == VoyageSceneSlot.Phase.Reading) return;
        if (detail.Reader.State == VoyageSceneSlot.Phase.Failed)
        {
            _pending.Remove(detail);
            throw new InvalidDataException($"Cannot stream station detail {detail.Reader.Failure}.");
        }
        detail.Scene = detail.Reader.Release();
        detail.Reader = null;
    }

    private void Attach(Detail detail)
    {
        detail.Warmup.Dispose();
        detail.Warmup = null;
        detail.Model.Attach(detail.Staged);
        detail.Staged = null;
        _pending.Remove(detail);
    }

    internal void Pause(SceneTree tree)
    {
        foreach (var detail in _pending)
        {
            detail.Warmup?.Dispose();
            detail.Warmup = null;
            if (detail.Staged is { } staged)
                RegionalStreamFrameBudget.Retire(tree, station, RegionalStreamLane.StationDetail, staged);
            detail.Staged = null;
            detail.Reader?.Drain(tree);
            detail.Reader = null;
        }
    }
}
