using Godot;
using System;

internal sealed class ShoreSprayEmitter : IDisposable
{
    private enum SprayParts { Sheets = 1, Mist }
    private static readonly StringName SprayPartsParameter = "spray_parts";
    private readonly MultiMeshInstance3D _owner;
    private readonly CoastalSprayDraw _coast;
    private readonly MultiMeshInstance3D _sheets;
    private MultiMeshInstance3D _nativeMist;
    private uint? _nativeLayers;
    internal ShoreSprayHalfView View { get; }
    internal ShoreSprayViewLayers.Source Source { get; }
    internal bool Enabled { get; private set; }
    internal bool DrawsNativeMist => _nativeMist?.Visible == true;
    internal CoastalMistVolume.Capture MistFor(Camera3D eye) => (_owner as Surf)?.FroxelMist?.ForHalfView(eye);

    internal ShoreSprayEmitter(MultiMeshInstance3D owner, ShaderMaterial material, ShoreSprayHalfView view,
        ShoreSprayViewLayers.Source source, CoastalSprayDraw coast)
    {
        _owner = owner;
        _coast = coast;
        View = view;
        Source = source;
        _sheets = new MultiMeshInstance3D { Name = "HalfSpraySheets", Visible = false,
            Layers = ShoreSprayViewLayers.CaptureLayer(Source), MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = owner.CustomAabb };
        owner.AddChild(_sheets);
        if (coast != null) _sheets.SetInstanceShaderParameter(SprayPartsParameter, (int)SprayParts.Sheets);
    }

    internal void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        if (enabled) _coast?.CopyOffscreenInputs();
        Enabled = enabled;
        View.Refresh();
    }

    internal uint PublicLayersFor(Camera3D eye) => Enabled && IsVisibleTo(eye) ? _owner.Layers : 0;

    internal bool Sync(Camera3D eye, bool allowCapture)
    {
        bool active = allowCapture && PublicLayersFor(eye) != 0;
        if (_sheets.Visible != active) _sheets.Visible = active;
        SyncNativeMist(active && _coast?.DrawsEllipsoidMist == true);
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

    private void SyncNativeMist(bool active)
    {
        if (!active)
        {
            if (DrawsNativeMist) _nativeMist.Hide();
            return;
        }
        // The receiver's opaque depth is available while drawing native transparency.
        _nativeMist ??= CreateNativeMist();
        if (_nativeMist.Multimesh != _owner.Multimesh) _nativeMist.Multimesh = _owner.Multimesh;
        if (_nativeMist.CustomAabb != _owner.CustomAabb) _nativeMist.CustomAabb = _owner.CustomAabb;
        if (!_nativeMist.Visible) _nativeMist.Show();
    }

    private MultiMeshInstance3D CreateNativeMist()
    {
        var mist = new MultiMeshInstance3D { Name = "ShoreMist", Layers = ShoreSprayViewLayers.PrimaryMist,
            MaterialOverride = _owner.MaterialOverride, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _owner.AddChild(mist);
        mist.SetInstanceShaderParameter(SprayPartsParameter, (int)SprayParts.Mist);
        return mist;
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
        if (GodotObject.IsInstanceValid(_nativeMist))
        {
            _nativeMist.Hide();
            _nativeMist.QueueFree();
        }
        if (GodotObject.IsInstanceValid(View)) View.Unregister(this);
    }
}
