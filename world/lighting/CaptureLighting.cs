using Godot;

internal sealed class CaptureLighting
{
    private Environment _source;
    private Environment _capture;

    public Environment GetFor(Camera3D observer, bool includeVolumeFog = true)
    {
        var source = observer.Environment ?? observer.GetWorld3D().Environment ?? observer.GetWorld3D().FallbackEnvironment;
        if (source != _source)
        {
            _source = source;
            _capture = source == null ? null : MakeCapture(source);
        }
        if (source != null) SyncWeather(source, _capture, includeVolumeFog);
        return _capture;
    }

    private static Environment MakeCapture(Environment source)
    {
        var copy = (Environment)source.Duplicate(false);
        // Secondary lighting passes use scene radiance before the observer's lens processing.
        copy.SsrEnabled = false;
        copy.SsaoEnabled = false;
        copy.SsilEnabled = false;
        copy.GlowEnabled = false;
        copy.AdjustmentEnabled = false;
        return copy;
    }

    private static void SyncWeather(Environment source, Environment copy, bool includeVolumeFog)
    {
        copy.Sky = source.Sky;
        copy.AmbientLightSource = source.AmbientLightSource;
        copy.AmbientLightSkyContribution = source.AmbientLightSkyContribution;
        copy.AmbientLightColor = source.AmbientLightColor;
        copy.AmbientLightEnergy = source.AmbientLightEnergy;
        copy.BackgroundEnergyMultiplier = source.BackgroundEnergyMultiplier;
        copy.FogLightColor = source.FogLightColor;
        copy.FogLightEnergy = source.FogLightEnergy;
        copy.FogSkyAffect = source.FogSkyAffect;
        copy.FogAerialPerspective = source.FogAerialPerspective;
        copy.FogDensity = source.FogDensity;
        copy.FogEnabled = source.FogEnabled;
        copy.VolumetricFogEnabled = includeVolumeFog && source.VolumetricFogEnabled;
        copy.VolumetricFogDensity = source.VolumetricFogDensity;
    }
}
