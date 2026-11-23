using Godot;
using System;

internal sealed class MaritimeDisplayCurve
{
    private readonly Godot.Environment _air;
    private readonly Godot.Environment.ToneMapper _sdrTonemapper;
    private readonly bool _sdrAdjustments;

    public MaritimeDisplayCurve(Godot.Environment air)
    {
        ArgumentNullException.ThrowIfNull(air);
        _air = air;
        _sdrTonemapper = air.TonemapMode;
        _sdrAdjustments = air.AdjustmentEnabled;
    }

    public void SetHdrEnabled(bool enabled)
    {
        _air.TonemapMode = enabled ? Godot.Environment.ToneMapper.Agx : _sdrTonemapper;
        _air.AdjustmentEnabled = !enabled && _sdrAdjustments;
    }
}
