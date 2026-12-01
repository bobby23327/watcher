using Godot;
using System;

public partial class LayeredRain
{
    private static readonly StringName SolarRainEnabled = "rain_solar_lighting";
    private SeaCloudShadows _rainSolarShadows;

    internal void SetSolarRainLighting(SeaCloudShadows shadows, Vector3 toSun, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(shadows);
        if (!toSun.IsFinite() || !toSun.IsNormalized())
            throw new ArgumentException("Expected a unit solar direction.", nameof(toSun));
        if (!enabled)
        {
            ClearSolarRainLighting();
            return;
        }
        if (_rainSolarShadows == shadows) return;
        if (!IsInsideTree() || !IsNodeReady() || !IsInstanceValid(shadows) || !shadows.IsInsideTree()
            || shadows.GetTree() != GetTree() || !shadows.CanCapture)
            throw new InvalidOperationException("Solar rain lighting requires ready rain and cloud shadows in the same scene tree.");

        ClearSolarRainLighting();
        NodeSignal.Connect(shadows, SignalName.TreeExiting, this, MethodName.ClearSolarRainLighting);
        // The cache keeps the current solar direction and the atlas carriers in the same receiver update.
        shadows.BindCloudReceiver(_midStreaks);
        shadows.BindCloudReceiver(_nearStreaks);
        _rainSolarShadows = shadows;
        SetSolarRainEnabled(true);
    }

    private void ClearSolarRainLighting()
    {
        if (_rainSolarShadows is not { } shadows) return;
        _rainSolarShadows = null;
        SetSolarRainEnabled(false);
        NodeSignal.Disconnect(shadows, SignalName.TreeExiting, this, MethodName.ClearSolarRainLighting);
        shadows.UnbindCloudReceiver(_midStreaks);
        shadows.UnbindCloudReceiver(_nearStreaks);
    }

    private void SetSolarRainEnabled(bool enabled)
    {
        _midStreaks.SetShaderParameter(SolarRainEnabled, enabled);
        _nearStreaks.SetShaderParameter(SolarRainEnabled, enabled);
    }
}
