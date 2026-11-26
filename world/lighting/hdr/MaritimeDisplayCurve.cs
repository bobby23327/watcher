using Godot;
using System;

public enum MaritimeDisplayMode
{
    Legacy,
    SharedAgx,
}

internal sealed class MaritimeDisplayCurve
{
    private readonly Godot.Environment _air;
    private readonly Godot.Environment.ToneMapper _sdrTonemapper;
    private readonly bool _sdrAdjustments;
    private MaritimeDisplayMode _mode;
    private bool _hdrEnabled;

    public MaritimeDisplayCurve(Godot.Environment air, MaritimeDisplayMode mode = MaritimeDisplayMode.Legacy)
    {
        ArgumentNullException.ThrowIfNull(air);
        _air = air;
        _sdrTonemapper = air.TonemapMode;
        _sdrAdjustments = air.AdjustmentEnabled;
        SetMode(mode);
    }

    public void SetHdrEnabled(bool enabled)
    {
        _hdrEnabled = enabled;
        Apply();
    }

    public void SetMode(MaritimeDisplayMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        _mode = mode;
        Apply();
    }

    private void Apply()
    {
        bool legacySdr = _mode == MaritimeDisplayMode.Legacy && !_hdrEnabled;
        _air.TonemapMode = legacySdr ? _sdrTonemapper : Godot.Environment.ToneMapper.Agx;
        _air.AdjustmentEnabled = legacySdr && _sdrAdjustments;
    }
}
