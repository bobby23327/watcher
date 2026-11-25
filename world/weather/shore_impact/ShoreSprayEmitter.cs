using Godot;
using System;

internal sealed class ShoreSprayEmitter : IDisposable
{
    private readonly Surf _owner;
    private readonly CoastalSprayDraw _draw;
    private readonly MultiMeshInstance3D _sheets;
    private uint? _nativeLayers;
    internal ShoreSprayHalfView View { get; }
    internal bool Enabled { get; private set; }

    internal ShoreSprayEmitter(Surf owner, CoastalSprayDraw draw, ShoreSprayHalfView view)
    {
        _owner = owner;
        _draw = draw;
        View = view;
        _sheets = new MultiMeshInstance3D { Name = "HalfSpraySheets", Visible = false,
            Layers = ShoreSprayViewLayers.Capture, MaterialOverride = draw.BindOffscreen(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = owner.CustomAabb };
        owner.AddChild(_sheets);
    }

    internal void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        if (enabled) _draw.CopyOffscreenInputs();
        Enabled = enabled;
        View.Refresh();
    }

    internal uint Sync(Camera3D eye, bool disabled)
    {
        bool active = Enabled && !disabled && eye != null && _owner.IsVisibleInTree() && (_owner.Layers & eye.CullMask) != 0;
        if (_sheets.Visible != active) _sheets.Visible = active;
        if (!active)
        {
            Restore();
            return 0;
        }
        if (_sheets.Multimesh != _owner.Multimesh) _sheets.Multimesh = _owner.Multimesh;
        // The public mask remains available for waterline and auxiliary camera decisions.
        if (_nativeLayers != _owner.Layers)
        {
            RenderingServer.InstanceSetLayerMask(_owner.GetInstance(), ShoreSprayViewLayers.NativeAuxiliary);
            _nativeLayers = _owner.Layers;
        }
        return _owner.Layers;
    }

    private void Restore()
    {
        if (!_nativeLayers.HasValue) return;
        RenderingServer.InstanceSetLayerMask(_owner.GetInstance(), _owner.Layers);
        _nativeLayers = null;
    }

    public void Dispose()
    {
        Restore();
        _sheets.Visible = false;
        _sheets.QueueFree();
        if (GodotObject.IsInstanceValid(View)) View.Unregister(this);
    }
}
