using Godot;

public partial class MaritimeLight
{
    private static readonly StringName UniformLunarBrightness = "lunar_brightness";
    private static readonly StringName UniformLunarCycleActive = "lunar_cycle_active";
    private static readonly StringName UniformLunarDirection = "lunar_direction";

    [ExportGroup("Daylight Appearance")]
    [Export] public MaritimeAtmosphereMode AtmosphereMode { get; set; } = MaritimeAtmosphereMode.Painted;
    [Export] public bool PhysicalOpaqueAerialPerspective { get; set; } = true;
    [Export] public bool RefractSolarDisc { get; set; }
    [Export] public bool PerceptualTwilightPalette { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float RainScatteringDirectionality { get; set; }
    [Export] public MaritimeDisplayMode DisplayMode { get; set; } = MaritimeDisplayMode.Legacy;
    [Export] public OilPaintEffect.FinishMode PainterlyFinish { get; set; } = OilPaintEffect.FinishMode.Classic;
    [Export] public bool ProtectOpaqueSpecular { get; set; }
    [Export] public CloudRenderEffect.JitterMode CloudJitter { get; set; } = CloudRenderEffect.JitterMode.InterleavedGradient;

    private MaritimeAtmosphere _atmosphere;
    private LunarObservation? _publishedMoon;
    private float _authoredVolumetricAnisotropy;
    private bool _authoredDistanceFog;
    private MaritimeAerialPerspective _aerialPass;

    internal void BindDaylightWater(ShaderMaterial water) => _atmosphere.ApplyTo(water);

    internal void BindPainterlyFinish(OilPaintEffect paint)
    {
        System.ArgumentNullException.ThrowIfNull(paint);
        OffshorePaint = paint;
        paint.Finish = PainterlyFinish;
        paint.ProtectOpaqueSpecular = ProtectOpaqueSpecular;
        paint.SetSolarAltitude(_lastSolarDirection.Y);
    }

    private void InitializeAtmosphere()
    {
        _atmosphere = new MaritimeAtmosphere(this, Clouds);
        _atmosphere.Configure(AtmosphereMode, RefractSolarDisc, PerceptualTwilightPalette, RainScatteringDirectionality);
        _authoredVolumetricAnisotropy = Environment.VolumetricFogAnisotropy;
        _authoredDistanceFog = Environment.FogEnabled;
    }

    private void UpdateAtmosphere(Vector3 sun, Vector2 weather, float rainRate)
    {
        const float DownpourRate = 40f;
        const float RainForwardScattering = 0.67f;
        float eyeHeight = GetViewport().GetCamera3D()?.GetCameraTransform().Origin.Y ?? 0f;
        _atmosphere.Update(sun, eyeHeight, weather);
        if (RainScatteringDirectionality > 0f)
        {
            float weight = RainScatteringDirectionality * Mathf.SmoothStep(0, DownpourRate, rainRate);
            float anisotropy = Mathf.Lerp(_authoredVolumetricAnisotropy, RainForwardScattering, weight);
            var environment = Environment;
            if (environment.VolumetricFogAnisotropy != anisotropy) environment.VolumetricFogAnisotropy = anisotropy;
        }
    }

    internal void UseVoyageVisibility()
    {
        if (_cloudRenderer != null) _voyageVisibility = true;
    }

    private void UpdateAerialPerspective() => PublishAerialPerspective(HorizonFogMix(1f));

    private void PublishAerialPerspective(float perspective)
    {
        var environment = Environment;
        if (_atmosphere.UsesPhysicalLook || _voyageVisibility)
        {
            bool customAerial = _aerialPass != null && (_voyageVisibility || PhysicalOpaqueAerialPerspective);
            _atmosphere.SetAerialCompositorEnabled(customAerial, _voyageVisibility);
            bool nativeFog = _authoredDistanceFog && !customAerial;
            if (environment.FogEnabled != nativeFog) environment.FogEnabled = nativeFog;
            perspective = HorizonFogMix(1f);
        }
        if (environment.FogAerialPerspective != perspective) environment.FogAerialPerspective = perspective;
    }

    private void PublishMoon(LunarObservation moon)
    {
        if (moon == _publishedMoon) return;
        if (moon.IsSynodic || _publishedMoon?.IsSynodic == true)
        {
            CloudShaderSource.Set(Clouds, UniformLunarCycleActive, moon.IsSynodic);
            CloudShaderSource.Set(Clouds, UniformLunarDirection, moon.Direction);
            CloudShaderSource.Set(Clouds, UniformLunarBrightness, moon.Brightness);
        }
        _publishedMoon = moon;
    }

    private void UpdatePainterlyFinish(float altitude)
    {
        OffshorePaint?.SetSolarAltitude(altitude);
    }
}
