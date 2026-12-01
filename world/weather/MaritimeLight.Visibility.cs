using Godot;
using System;

public partial class MaritimeLight
{
    private static readonly StringName FarSeaEnabled = "maritime_far_sea_enabled";
    private static readonly StringName SeaLevelKm = "maritime_sea_level_km";
    private float? _voyageSeaLevelKm;

    internal void PublishVoyageSeaGeometry(ShaderMaterial water, float seaLevelKm)
    {
        ArgumentNullException.ThrowIfNull(water);
        if (!float.IsFinite(seaLevelKm)) throw new ArgumentOutOfRangeException(nameof(seaLevelKm));
        if (_voyageSeaLevelKm == seaLevelKm) return;
        if (!_voyageSeaLevelKm.HasValue)
        {
            Clouds.SetShaderParameter(FarSeaEnabled, true);
            water.SetShaderParameter(FarSeaEnabled, true);
            _cloudRenderer?.Invalidate();
        }
        Clouds.SetShaderParameter(SeaLevelKm, seaLevelKm);
        water.SetShaderParameter(SeaLevelKm, seaLevelKm);
        _voyageSeaLevelKm = seaLevelKm;
    }
}
