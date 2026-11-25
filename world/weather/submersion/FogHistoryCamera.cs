using Godot;
using System.Collections.Generic;
using System;

public partial class FogHistoryCamera : Camera3D
{
    // The twenty editor-visible layers stay available to game cameras.
    private const uint HistoryLayer = 1u << 20;
    private readonly CaptureLighting _lighting = new();
    private readonly HashSet<VisualInstance3D> _sources = new();
    private readonly HashSet<VisualInstance3D> _marked = new();
    private Node _station;
    private Viewport _target;

    internal void Bind(Node station)
    {
        ArgumentNullException.ThrowIfNull(station);
        if (_station == station) return;
        if (_station != null) Disconnect();
        _station = station;
        CullMask = HistoryLayer;
        foreach (var light in station.FindChildren("*", "Light3D", true, false)) Register(light);
        foreach (var fog in station.FindChildren("*", "FogVolume", true, false)) Register(fog);
        GetTree().NodeAdded += Register;
        GetTree().NodeRemoved += Unregister;
    }

    internal void Draw(Camera3D eye)
    {
        foreach (var source in _sources)
        {
            if ((source.Layers & eye.CullMask & ~HistoryLayer) == 0)
                Unmark(source);
            else if ((source.Layers & HistoryLayer) == 0)
            {
                source.Layers |= HistoryLayer;
                _marked.Add(source);
            }
        }
        PrepareLighting(eye);
        WaterlineView.AlignProjection(this, eye, eye.Far);
        _target = eye.GetViewport();
        // Only the renderer borrows this camera. Input, audio and gameplay still observe the player's camera.
        RenderingServer.ViewportAttachCamera(_target.GetViewportRid(), GetCameraRid());
    }

    internal void PrepareLighting(Camera3D eye)
    {
        var air = _lighting.GetFor(eye);
        air.BackgroundMode = Godot.Environment.BGMode.Color;
        if (Environment != air) Environment = air;
    }

    internal void Restore()
    {
        if (_target == null) return;
        if (GodotObject.IsInstanceValid(_target))
            RenderingServer.ViewportAttachCamera(_target.GetViewportRid(), _target.GetCamera3D()?.GetCameraRid() ?? default);
        _target = null;
        foreach (var source in _marked) source.Layers &= ~HistoryLayer;
        _marked.Clear();
    }

    private void Register(Node node)
    {
        if (node is not VisualInstance3D source || node is not (Light3D or FogVolume)) return;
        for (var parent = node.GetParent(); parent != _station; parent = parent.GetParent())
            if (parent == null || parent is WatchStation) return;
        _sources.Add(source);
    }

    private void Unregister(Node node)
    {
        if (node is VisualInstance3D source && _sources.Remove(source)) Unmark(source);
    }

    private void Unmark(VisualInstance3D source)
    {
        if (_marked.Remove(source)) source.Layers &= ~HistoryLayer;
    }

    public override void _ExitTree()
    {
        if (_station != null) Disconnect();
    }

    private void Disconnect()
    {
        Restore();
        GetTree().NodeAdded -= Register;
        GetTree().NodeRemoved -= Unregister;
        _sources.Clear();
        _station = null;
    }
}
