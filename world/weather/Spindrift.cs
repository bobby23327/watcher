using Godot;
using System;

[Tool]
public partial class Spindrift : GpuParticles3D, IEnvironmentPlayback
{
    public const float MaxHeightM = 62.0f;
    public const float MinHeightM = -4.0f;
    public const float MaxSurveyRadiusM = 320.0f;
    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        set
        {
            _environmentRate = value;
            if (Visible) SpeedScale = value;
        }
    }
    public static readonly Godot.Collections.Array<string> SurfaceInputs = new()
    {
        "wave_clock",
        "squall",
        "wave_scale",
        "orbital_steepness",
        "shoreline_extent",
        "offshore_rise_m",
        "crest_front_domain",
        "ocean_wind",
        "fft_sea_times",
        "fft_swell_peak_m",
        "swell_shelter_domain",
        "swell_shelter_blend",
        "fft_sea_gains",
        "particle_wave_times",
        "particle_wave_gain"
    };
    public static readonly Godot.Collections.Array<string> SurfaceTextures = new()
        { "fft_sea_field", "particle_wave_field", "coastal_bed", "crest_front_field", "swell_shelter_field" };

    public void UpdateFrom(Camera3D observer, ShaderMaterial water, bool sheltered, float meanHeight = 0)
    {
        if (!(water != null && water.Shader != null))
            throw new InvalidOperationException("Breaking spray requires a water shader material.");
        var calm = (float)water.GetShaderParameter("anomaly");
        if (sheltered || calm >= 0.99f || !CanSeeSea(observer, meanHeight))
        {
            if (Visible)
            {
                Visible = false;
                Emitting = false;
                SpeedScale = 0.0f;
            }
            return;
        }
        SyncSurface(water);
        FollowObserver(observer);
        ((ShaderMaterial)ProcessMaterial).SetShaderParameter("sea_activity", 1.0f - calm);
        if (!Visible)
        {
            Visible = true;
            SpeedScale = _environmentRate;
            Restart();
            Emitting = true;
        }
    }

    private void FollowObserver(Camera3D observer)
    {
        var eye = observer.GlobalPosition;
        var forward = -observer.GlobalBasis.Z;
        GlobalPosition = new Vector3(eye.X, 0.0f, eye.Z);
        var heading = new Vector2(forward.X, forward.Z);
        if (heading.LengthSquared() < 0.0001f)
        {
            heading = new Vector2(observer.GlobalBasis.X.X, observer.GlobalBasis.X.Z).Orthogonal();
        }
        ((ShaderMaterial)ProcessMaterial).SetShaderParameter("observer_heading", heading.Normalized());
    }

    private bool CanSeeSea(Camera3D observer, float meanHeight)
    {
        if (!GodotObject.IsInstanceValid(observer))
            return false;
        var eye = observer.GlobalPosition;
        float height = eye.Y - meanHeight;
        return height >= MinHeightM && height < MaxHeightM && Mathf.Max(Mathf.Abs(eye.X), Mathf.Abs(eye.Z)) < MaxSurveyRadiusM;
    }

    private void SyncSurface(ShaderMaterial water)
    {
        foreach (StringName parameter in SurfaceInputs)
        {
            ((ShaderMaterial)ProcessMaterial).SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        }
        foreach (StringName parameter in SurfaceTextures)
        {
            Texture2D field = (Texture2D)water.GetShaderParameter(parameter);
            if (((ShaderMaterial)ProcessMaterial).GetShaderParameter(parameter).AsGodotObject() != field)
            {
                ((ShaderMaterial)ProcessMaterial).SetShaderParameter(parameter, field);
            }
        }
    }
}
