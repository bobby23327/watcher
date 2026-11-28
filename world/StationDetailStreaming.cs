using Godot;
using System.Collections.Generic;
using System.IO;

internal sealed class StationDetailStreaming
{
    private const float NearbyMeters = 96f;
    private const double DistantDelaySeconds = 5.0;
    private readonly List<StationDetailModel> _pending = [];
    private readonly int _initialDraw = Engine.GetFramesDrawn();
    private bool _firstDraw = DisplayServer.GetName() == "headless";
    private double _seconds;
    private StationDetailModel _target;
    private VoyageSceneSlot _reader;

    internal void Enqueue(StationDetailModel model) => _pending.Add(model);

    internal void Tick(Vector3 eye, double seconds)
    {
        if (_pending.Count == 0 && _reader == null) return;
        if (!_firstDraw && Engine.GetFramesDrawn() <= _initialDraw) return;
        _firstDraw = true;
        _seconds += seconds;
        if (_reader != null) ContinueRead();
        else if (NextDetail(eye) is { } next) BeginRead(next);
    }

    private StationDetailModel NextDetail(Vector3 eye)
    {
        float nearest = _seconds >= DistantDelaySeconds ? float.PositiveInfinity : NearbyMeters * NearbyMeters;
        StationDetailModel next = null;
        foreach (var model in _pending)
        {
            float distance = eye.DistanceSquaredTo(model.GlobalPosition);
            if (distance >= nearest) continue;
            nearest = distance;
            next = model;
        }
        return next;
    }

    private void BeginRead(StationDetailModel model)
    {
        _pending.Remove(model);
        _target = model;
        _reader = new(model.ModelPath, Vector2.Zero, VoyageSceneSlot.Layer.Near);
        _reader.Request();
        RequireRead();
    }

    private void ContinueRead()
    {
        if (_reader.State == VoyageSceneSlot.Phase.Reading)
        {
            _reader.Poll();
            RequireRead();
            return;
        }
        var scene = _reader.Release();
        var target = _target;
        _reader = null;
        _target = null;
        target.Install(scene);
    }

    private void RequireRead()
    {
        if (_reader.State != VoyageSceneSlot.Phase.Failed) return;
        var failure = _reader.Failure;
        _reader = null;
        _target = null;
        throw new InvalidDataException($"Cannot stream station detail {failure}.");
    }

    internal void Pause(SceneTree tree)
    {
        if (_reader == null) return;
        _pending.Add(_target);
        var reader = _reader;
        _target = null;
        _reader = null;
        if (reader.State != VoyageSceneSlot.Phase.Reading) return;
        // Consume the engine's pending request after a scene switch without blocking teardown.
        tree.ProcessFrame += Drain;

        void Drain()
        {
            reader.Poll();
            if (reader.State != VoyageSceneSlot.Phase.Reading) tree.ProcessFrame -= Drain;
        }
    }
}
