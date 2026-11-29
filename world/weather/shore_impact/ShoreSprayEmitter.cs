using Godot;
using System;

internal sealed class ShoreSprayEmitter : IDisposable
{
    private readonly MultiMeshInstance3D _owner;
    private readonly Action _prepare;
    private readonly MultiMeshInstance3D _sheets;
    private uint? _nativeLayers;
    internal ShoreSprayHalfView View { get; }
    internal ShoreSprayViewLayers.Source Source { get; }
    internal bool Enabled { get; private set; }
    internal CoastalMistVolume.Capture MistFor(Camera3D eye) => (_owner as Surf)?.FroxelMist?.ForHalfView(eye);

    internal ShoreSprayEmitter(MultiMeshInstance3D owner, ShaderMaterial material, ShoreSprayHalfView view,
        ShoreSprayViewLayers.Source source, Action prepare)
    {
        _owner = owner;
        _prepare = prepare;
        View = view;
        Source = source;
        _sheets = new MultiMeshInstance3D { Name = "HalfSpraySheets", Visible = false,
            Layers = ShoreSprayViewLayers.CaptureLayer(Source), MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = owner.CustomAabb };
        owner.AddChild(_sheets);
    }

    internal void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        if (enabled) _prepare?.Invoke();
        Enabled = enabled;
        View.Refresh();
    }

    internal uint PublicLayersFor(Camera3D eye) => Enabled && IsVisibleTo(eye) ? _owner.Layers : 0;

    internal bool Sync(Camera3D eye, bool allowCapture)
    {
        bool active = allowCapture && PublicLayersFor(eye) != 0;
        if (_sheets.Visible != active) _sheets.Visible = active;
        if (!active)
        {
            Restore();
            return false;
        }
        if (_sheets.Multimesh != _owner.Multimesh) _sheets.Multimesh = _owner.Multimesh;
        if (_sheets.CustomAabb != _owner.CustomAabb) _sheets.CustomAabb = _owner.CustomAabb;
        // The public mask remains available for waterline and auxiliary camera decisions.
        if (_nativeLayers != _owner.Layers)
        {
            RenderingServer.InstanceSetLayerMask(_owner.GetInstance(), ShoreSprayViewLayers.AuxiliaryLayer(Source));
            _nativeLayers = _owner.Layers;
        }
        return true;
    }

    private bool IsVisibleTo(Camera3D eye)
    {
        if (eye == null || !_owner.IsVisibleInTree() || (_owner.Layers & eye.CullMask) == 0) return false;
        if (Source == ShoreSprayViewLayers.Source.Coast) return true;
        float limit = _owner.VisibilityRangeEnd;
        return _owner.Multimesh.VisibleInstanceCount != 0 && (limit <= 0f ||
            eye.GlobalPosition.DistanceSquaredTo(_owner.GlobalPosition) < limit * limit);
    }

    private void Restore()
    {
        if (!_nativeLayers.HasValue) return;
        RenderingServer.InstanceSetLayerMask(_owner.GetInstance(), _owner.Layers);
        _nativeLayers = null;
    }

    public void Dispose()
    {
        Enabled = false;
        if (GodotObject.IsInstanceValid(_owner)) Restore();
        if (GodotObject.IsInstanceValid(_sheets))
        {
            _sheets.Visible = false;
            _sheets.QueueFree();
        }
        if (GodotObject.IsInstanceValid(View)) View.Unregister(this);
    }
}
