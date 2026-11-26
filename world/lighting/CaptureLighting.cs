using Godot;
using System.Collections.Generic;

internal sealed class CaptureLighting
{
    private struct WeatherValues
    {
        internal Environment.AmbientSource AmbientMode;
        internal Color AmbientColor, FogColor;
        internal float AmbientSky, AmbientEnergy, BackgroundEnergy, FogEnergy, FogSky, FogAerial, FogDensity, VolumeDensity;
        internal bool FogEnabled, VolumeEnabled;
    }

    private WeatherValues _previous;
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

    private void SyncWeather(Environment source, Environment copy, bool includeVolumeFog)
    {
        var sky = source.Sky;
        if (copy.Sky != sky) copy.Sky = sky;
        SyncAmbientLight(source, copy);
        SyncDistanceFog(source, copy);
        bool volume = includeVolumeFog && source.VolumetricFogEnabled;
        if (Changed(ref _previous.VolumeEnabled, volume) || copy.VolumetricFogEnabled != volume)
            copy.VolumetricFogEnabled = volume;
        float density = source.VolumetricFogDensity;
        if (Changed(ref _previous.VolumeDensity, density) || !SameBits(copy.VolumetricFogDensity, density))
            copy.VolumetricFogDensity = density;
    }

    private void SyncAmbientLight(Environment source, Environment copy)
    {
        var mode = source.AmbientLightSource;
        if (Changed(ref _previous.AmbientMode, mode) || copy.AmbientLightSource != mode)
            copy.AmbientLightSource = mode;
        float sky = source.AmbientLightSkyContribution;
        if (Changed(ref _previous.AmbientSky, sky) || !SameBits(copy.AmbientLightSkyContribution, sky))
            copy.AmbientLightSkyContribution = sky;
        var color = source.AmbientLightColor;
        if (Changed(ref _previous.AmbientColor, color) || !SameBits(copy.AmbientLightColor, color))
            copy.AmbientLightColor = color;
        float energy = source.AmbientLightEnergy;
        if (Changed(ref _previous.AmbientEnergy, energy) || !SameBits(copy.AmbientLightEnergy, energy))
            copy.AmbientLightEnergy = energy;
        float background = source.BackgroundEnergyMultiplier;
        if (Changed(ref _previous.BackgroundEnergy, background) || !SameBits(copy.BackgroundEnergyMultiplier, background))
            copy.BackgroundEnergyMultiplier = background;
    }

    private void SyncDistanceFog(Environment source, Environment copy)
    {
        var color = source.FogLightColor;
        if (Changed(ref _previous.FogColor, color) || !SameBits(copy.FogLightColor, color))
            copy.FogLightColor = color;
        float energy = source.FogLightEnergy;
        if (Changed(ref _previous.FogEnergy, energy) || !SameBits(copy.FogLightEnergy, energy))
            copy.FogLightEnergy = energy;
        float sky = source.FogSkyAffect;
        if (Changed(ref _previous.FogSky, sky) || !SameBits(copy.FogSkyAffect, sky))
            copy.FogSkyAffect = sky;
        float aerial = source.FogAerialPerspective;
        if (Changed(ref _previous.FogAerial, aerial) || !SameBits(copy.FogAerialPerspective, aerial))
            copy.FogAerialPerspective = aerial;
        float density = source.FogDensity;
        if (Changed(ref _previous.FogDensity, density) || !SameBits(copy.FogDensity, density))
            copy.FogDensity = density;
        bool enabled = source.FogEnabled;
        if (Changed(ref _previous.FogEnabled, enabled) || copy.FogEnabled != enabled)
            copy.FogEnabled = enabled;
    }

    // A changed source can be written directly. Otherwise the copy still needs checking for external edits.
    private static bool Changed<T>(ref T previous, T current) where T : unmanaged
    {
        bool changed = !EqualityComparer<T>.Default.Equals(previous, current);
        previous = current;
        return changed;
    }

    private static bool SameBits(float a, float b) =>
        System.BitConverter.SingleToInt32Bits(a) == System.BitConverter.SingleToInt32Bits(b);

    private static bool SameBits(Color a, Color b) =>
        SameBits(a.R, b.R) && SameBits(a.G, b.G) && SameBits(a.B, b.B) && SameBits(a.A, b.A);
}
